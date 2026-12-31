// Package instance provides discovery of running Revit bridge instances
// by reading registry files from the revit-cli data directory.
package instance

import (
	"encoding/json"
	"fmt"
	"net/url"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"sort"
	"strconv"
	"strings"

	"revit-cli/internal/client/discovery"
)

// InstanceInfo mirrors the C# InstanceRegistry.InstanceInfo struct.
type InstanceInfo struct {
	Pid           int    `json:"pid"`
	Version       int    `json:"version"`
	Port          int    `json:"port"`
	Document      string `json:"document,omitempty"`
	StartedAt     string `json:"started_at"`
	Hostname      string `json:"hostname"`
	CommandsCount int    `json:"commands_count"`
	ApiKey        string `json:"api_key,omitempty"`
	// DefaultTimeoutSeconds is the bridge's default_timeout_seconds as it
	// was when the bridge started. Bridges that predate the field carry 0.
	DefaultTimeoutSeconds int `json:"default_timeout_seconds,omitempty"`
}

// APIKeyFor returns the API key carried by a discovered instance whose port
// matches the port in baseURL. Registry files written by bridges without
// api_key support, and mocks, carry no key and yield "".
func APIKeyFor(baseURL string) string {
	for _, inst := range instancesAtPort(baseURL) {
		if inst.ApiKey != "" {
			return inst.ApiKey
		}
	}
	return ""
}

// DefaultTimeoutFor returns the default_timeout_seconds a discovered
// instance whose port matches baseURL published, or 0 when none did.
func DefaultTimeoutFor(baseURL string) int {
	for _, inst := range instancesAtPort(baseURL) {
		if inst.DefaultTimeoutSeconds > 0 {
			return inst.DefaultTimeoutSeconds
		}
	}
	return 0
}

func instancesAtPort(baseURL string) []InstanceInfo {
	parsed, err := url.Parse(baseURL)
	if err != nil {
		return nil
	}
	port := parsed.Port()
	if port == "" {
		return nil
	}
	var matches []InstanceInfo
	for _, inst := range Discover() {
		if inst.Port > 0 && strconv.Itoa(inst.Port) == port {
			matches = append(matches, inst)
		}
	}
	return matches
}

// InstancesDir returns the path to the instances registry directory.
// Uses the same cascading strategy as the schema cache.
func InstancesDir() string {
	return discovery.InstancesDir()
}

// Discover reads all instance registry files and returns the alive instances.
// Stale files (whose PID no longer exists) are cleaned up.
func Discover() []InstanceInfo {
	dir := InstancesDir()
	entries, err := os.ReadDir(dir)
	if err != nil {
		return nil
	}

	var instances []InstanceInfo
	for _, entry := range entries {
		if entry.IsDir() || filepath.Ext(entry.Name()) != ".json" {
			continue
		}
		if !matchInstanceFile(entry.Name()) {
			continue
		}

		path := filepath.Join(dir, entry.Name())
		data, err := os.ReadFile(path)
		if err != nil {
			continue
		}

		var info InstanceInfo
		if err := json.Unmarshal(data, &info); err != nil {
			continue
		}

		if !isProcessAlive(info.Pid) {
			os.Remove(path)
			continue
		}

		instances = append(instances, info)
	}

	sort.Slice(instances, func(i, j int) bool {
		if instances[i].Version != instances[j].Version {
			return instances[i].Version > instances[j].Version
		}
		return instances[i].Pid < instances[j].Pid
	})

	return instances
}

// ResolveURL determines the bridge URL using the following priority:
//  1. Explicit --url flag (already resolved by caller)
//  2. --pid <pid> — find instance with matching PID
//  3. --revit <version> — find first instance of that version
//  4. Auto-discover — if exactly one instance is alive, use it
//  5. No instances — exit with actionable guidance (no port fallback:
//     no bridge version ever listens on a fixed default port)
func ResolveURL(explicitURL string, pidFlag int, revitFlag int) string {
	if explicitURL != "" {
		return explicitURL
	}

	instances := Discover()

	if pidFlag > 0 {
		for _, inst := range instances {
			if inst.Pid == pidFlag {
				return fmt.Sprintf("http://localhost:%d", inst.Port)
			}
		}
		fmt.Fprintf(os.Stderr, "No running Revit instance with PID %d found.\n", pidFlag)
		os.Exit(1)
	}

	if revitFlag > 0 {
		for _, inst := range instances {
			if inst.Version == revitFlag {
				return fmt.Sprintf("http://localhost:%d", inst.Port)
			}
		}
		fmt.Fprintf(os.Stderr, "No running Revit %d instance found.\n", revitFlag)
		os.Exit(1)
	}

	if len(instances) == 1 {
		return fmt.Sprintf("http://localhost:%d", instances[0].Port)
	}

	if len(instances) > 1 {
		fmt.Fprintln(os.Stderr, "Multiple Revit instances detected. Specify which one to use:")
		PrintInstances(instances)
		fmt.Fprintln(os.Stderr, "\nUse --pid <pid> or --revit <version> to select an instance.")
		os.Exit(1)
	}

	fmt.Fprintln(os.Stderr, "No running Revit bridge instance found.")
	fmt.Fprintln(os.Stderr, "Start Revit and enable the bridge (Revit CLI Bridge tab > Settings button), then try again.")
	fmt.Fprintln(os.Stderr, "Run 'revit-cli list' to see running instances.")
	os.Exit(1)
	return ""
}

// PrintInstances formats instance info as a table.
func PrintInstances(instances []InstanceInfo) {
	if len(instances) == 0 {
		fmt.Println("No running Revit instances found.")
		return
	}

	fmt.Printf("  %-6s %-8s %-6s %s\n", "PID", "VERSION", "PORT", "DOCUMENT")
	for _, inst := range instances {
		doc := inst.Document
		if doc == "" {
			doc = "-"
		}
		fmt.Printf("  %-6d %-8d %-6d %s\n", inst.Pid, inst.Version, inst.Port, doc)
	}
}

func matchInstanceFile(name string) bool {
	if len(name) < 6 || name[:6] != "revit-" {
		return false
	}
	return filepath.Ext(name) == ".json"
}

func isProcessAlive(pid int) bool {
	if runtime.GOOS == "windows" {
		return isWindowsProcessAlive(pid)
	}
	proc, err := os.FindProcess(pid)
	if err != nil {
		return false
	}
	return proc.Signal(nil) == nil
}

func isWindowsProcessAlive(pid int) bool {
	cmd := exec.Command("tasklist", "/FI", fmt.Sprintf("PID eq %d", pid), "/NH", "/FO", "CSV")
	output, err := cmd.Output()
	if err != nil {
		return true
	}
	line := strings.TrimSpace(string(output))
	if line == "" || strings.HasPrefix(line, "INFO:") {
		return false
	}
	return strings.Contains(line, fmt.Sprintf("%d", pid))
}

// ParseVersion parses a Revit version string (e.g. "2022") to int.
func ParseVersion(s string) (int, bool) {
	v, err := strconv.Atoi(s)
	if err != nil || v < 2019 || v > 2099 {
		return 0, false
	}
	return v, true
}
