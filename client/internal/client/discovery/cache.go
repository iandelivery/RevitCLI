// Package discovery implements schema-driven command discovery: fetching
// command schemas from the bridge server, caching them locally, and building
// dynamic CLI commands from the schema. Mirrors C# RevitCliClient.Discovery.
package discovery

import (
	"encoding/json"
	"log"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"

	"revit-cli/internal/models"
)

// SchemaCache provides local file caching for command schemas with TTL-based
// expiration, stale-cache fallback, and per-server keys.
// Mirrors C# RevitCliClient.Discovery.SchemaCache.
type SchemaCache struct {
	serverKey string
	cachePath string
	etagPath  string
	mu        sync.Mutex
}

const cacheTTL = 30 * time.Minute

// NewSchemaCache creates a cache instance for a specific server URL.
// If serverURL is empty, uses the global default cache path.
func NewSchemaCache(serverURL string) *SchemaCache {
	key := computeServerKey(serverURL)
	dir := cacheDir()

	var cachePath, etagPath string
	if key == "default" {
		cachePath = filepath.Join(dir, "schema-cache.json")
		etagPath = filepath.Join(dir, "schema-etag.txt")
	} else {
		serverDir := filepath.Join(dir, "servers")
		cachePath = filepath.Join(serverDir, "schema-cache_"+key+".json")
		etagPath = filepath.Join(serverDir, "schema-etag_"+key+".txt")
	}

	return &SchemaCache{
		serverKey: key,
		cachePath: cachePath,
		etagPath:  etagPath,
	}
}

// Load returns the cached schema if it exists and is not expired.
// Returns nil if cache is missing or expired.
func (c *SchemaCache) Load() *models.CommandSchema {
	c.mu.Lock()
	defer c.mu.Unlock()

	return c.loadLocked()
}

// loadLocked is the internal implementation of Load. Caller must hold c.mu.
func (c *SchemaCache) loadLocked() *models.CommandSchema {
	info, err := os.Stat(c.cachePath)
	if err != nil {
		return nil
	}
	if time.Since(info.ModTime()) > cacheTTL {
		return nil
	}

	data, err := os.ReadFile(c.cachePath)
	if err != nil {
		return nil
	}
	var schema models.CommandSchema
	if err := json.Unmarshal(data, &schema); err != nil {
		return nil
	}
	return &schema
}

// LoadStale returns the cached schema regardless of TTL. Used as fallback
// when the bridge is unreachable.
func (c *SchemaCache) LoadStale() *models.CommandSchema {
	c.mu.Lock()
	defer c.mu.Unlock()

	data, err := os.ReadFile(c.cachePath)
	if err != nil {
		return nil
	}
	var schema models.CommandSchema
	if err := json.Unmarshal(data, &schema); err != nil {
		return nil
	}
	return &schema
}

// Save writes the schema to the local cache using atomic write (temp file + rename)
// to prevent corruption if the process crashes mid-write. It returns the error so
// the caller can keep the saved ETag in step with the saved list.
func (c *SchemaCache) Save(schema *models.CommandSchema) error {
	c.mu.Lock()
	defer c.mu.Unlock()

	if err := os.MkdirAll(filepath.Dir(c.cachePath), 0o755); err != nil {
		return err
	}
	data, err := json.MarshalIndent(schema, "", "  ")
	if err != nil {
		return err
	}

	tmpPath := c.cachePath + ".tmp"
	if err := os.WriteFile(tmpPath, data, 0o644); err != nil {
		return err
	}
	if err := os.Rename(tmpPath, c.cachePath); err != nil {
		os.Remove(tmpPath)
		return err
	}
	return nil
}

// LoadEtag returns the stored ETag for conditional requests.
func (c *SchemaCache) LoadEtag() string {
	c.mu.Lock()
	defer c.mu.Unlock()

	return c.readEtagLocked()
}

// LoadEtagForList returns the stored ETag only when the cached schema file
// exists. A stamp without a list validates nothing: sending it produces a 304
// that yields no schema while the bridge is up.
func (c *SchemaCache) LoadEtagForList() string {
	c.mu.Lock()
	defer c.mu.Unlock()

	if _, err := os.Stat(c.cachePath); err != nil {
		return ""
	}
	return c.readEtagLocked()
}

func (c *SchemaCache) readEtagLocked() string {
	data, err := os.ReadFile(c.etagPath)
	if err != nil {
		return ""
	}
	return strings.TrimSpace(string(data))
}

// SaveEtag persists the ETag from a server response.
func (c *SchemaCache) SaveEtag(etag string) {
	c.mu.Lock()
	defer c.mu.Unlock()

	if err := os.MkdirAll(filepath.Dir(c.etagPath), 0o755); err != nil {
		log.Printf("[cache] cannot create dir for etag: %v", err)
		return
	}
	if err := os.WriteFile(c.etagPath, []byte(etag), 0o644); err != nil {
		log.Printf("[cache] cannot write etag: %v", err)
	}
}

// Touch updates the cache file's modification time, effectively extending the TTL.
// Used when the server returns 304 Not Modified.
func (c *SchemaCache) Touch() error {
	c.mu.Lock()
	defer c.mu.Unlock()

	return os.Chtimes(c.cachePath, time.Now(), time.Now())
}

// CacheDir exposes the resolved cache directory so other packages
// (e.g. configure check) can report which path is in use.
func CacheDir() string {
	return filepath.Join(DataDir(), "cache")
}

// InstancesDir returns the directory where instance registry files are stored.
// Uses the same cascading strategy as the cache directory.
func InstancesDir() string {
	return filepath.Join(DataDir(), "instances")
}

// RunsDir returns the directory where the client keeps its run journals,
// one JSON Lines file per run.
func RunsDir() string {
	return filepath.Join(DataDir(), "runs")
}

// DataDir returns the base revit-cli data directory using a cascading strategy:
//
//  1. REVIT_CLI_DATA_DIR environment variable (explicit override for
//     headless/CI contexts)
//  2. %LOCALAPPDATA%\revit-cli (best Windows practice for local app data)
//  3. %USERPROFILE%\.revit-cli (standard CLI dot-folder fallback)
//  4. <executable directory>\.revit-cli (portable mode)
func DataDir() string {
	if dir := os.Getenv("REVIT_CLI_DATA_DIR"); dir != "" {
		return dir
	}

	if localAppData := os.Getenv("LOCALAPPDATA"); localAppData != "" {
		dir := filepath.Join(localAppData, "revit-cli")
		if tryCreateDir(dir) {
			return dir
		}
	}

	if userProfile := os.Getenv("USERPROFILE"); userProfile != "" {
		dir := filepath.Join(userProfile, ".revit-cli")
		if tryCreateDir(dir) {
			return dir
		}
	}

	if exePath, err := os.Executable(); err == nil {
		dir := filepath.Join(filepath.Dir(exePath), ".revit-cli")
		if tryCreateDir(dir) {
			return dir
		}
		return dir
	}

	return ".revit-cli"
}

func cacheDir() string {
	return CacheDir()
}

func tryCreateDir(dir string) bool {
	err := os.MkdirAll(dir, 0o755)
	return err == nil
}

func computeServerKey(serverURL string) string {
	if serverURL == "" {
		return "default"
	}
	s := serverURL
	s = strings.TrimPrefix(s, "http://")
	s = strings.TrimPrefix(s, "https://")
	hostPort := strings.SplitN(s, "/", 2)[0]
	if hostPort == "" {
		return "default"
	}
	hostPort = strings.ReplaceAll(hostPort, ".", "_")
	hostPort = strings.ReplaceAll(hostPort, ":", "_")
	hostPort = strings.ReplaceAll(hostPort, "[", "")
	hostPort = strings.ReplaceAll(hostPort, "]", "")
	return hostPort
}
