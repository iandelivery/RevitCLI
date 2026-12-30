package builtin

import (
	"context"
	"encoding/json"
	"net/url"
	"os"
	"path/filepath"
	"sort"
	"strconv"
	"strings"
	"testing"
	"time"

	"revit-cli/internal/client/auth"
	"revit-cli/internal/instance"
)

func startHealthInstance(t *testing.T, srvURL, apiKey string) {
	t.Helper()
	dir := t.TempDir()
	t.Setenv("REVIT_CLI_DATA_DIR", dir)
	auth.SetCacheDir(dir)
	t.Cleanup(func() { auth.SetCacheDir("") })

	instancesDir := filepath.Join(dir, "instances")
	if err := os.MkdirAll(instancesDir, 0o755); err != nil {
		t.Fatal(err)
	}
	parsed, err := url.Parse(srvURL)
	if err != nil {
		t.Fatal(err)
	}
	port, err := strconv.Atoi(parsed.Port())
	if err != nil {
		t.Fatal(err)
	}
	entry := map[string]interface{}{
		"pid":      os.Getpid(),
		"version":  2019,
		"port":     port,
		"document": "health.rvt",
	}
	if apiKey != "" {
		entry["api_key"] = apiKey
	}
	data, err := json.Marshal(entry)
	if err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(filepath.Join(instancesDir, "revit-2019.json"), data, 0o644); err != nil {
		t.Fatal(err)
	}
	auth.SetFallbackResolver(instance.APIKeyFor)
	t.Cleanup(func() { auth.SetFallbackResolver(nil) })
}

func TestConfigureCheck_JournalHealthTravelsWithTheKey(t *testing.T) {
	body := `{"status":"ok","timestamp":"2026-12-30T00:00:00Z","read_only":false,` +
		`"journals":{"data_dir":"d:/rc-data","log_dir":"C:/Logs/RevitCliBridge",` +
		`"write_failures":{"decisions":0,"failures":2,"operations":0,"log":0}}}`
	var hit recordedRequest
	srv := recordingServer(t, 200, body, &hit)
	startHealthInstance(t, srv.URL, "health-key")

	code, stdout, _ := runCommand(t, ConfigureHandler{}, []string{"check"})

	if code != 0 {
		t.Fatalf("exit code = %d, want 0", code)
	}
	if hit.Auth != "Bearer health-key" {
		t.Fatalf("authorization = %q, want the registry key as bearer", hit.Auth)
	}
	if !strings.Contains(stdout, "journal write failures: decisions 0 failures 2 operations 0 log 0") {
		t.Fatalf("stdout = %q, want the journal write-failures line", stdout)
	}
	if !strings.Contains(stdout, "Log directory:") || !strings.Contains(stdout, "C:/Logs/RevitCliBridge") {
		t.Fatalf("stdout = %q, want the log directory line", stdout)
	}
}

func TestConfigureCheck_LivenessOnlyBodyShowsNoJournalHealth(t *testing.T) {
	body := `{"status":"ok","timestamp":"2026-12-30T00:00:00Z","read_only":false}`
	srv := recordingServer(t, 200, body, nil)
	startHealthInstance(t, srv.URL, "")

	code, stdout, _ := runCommand(t, ConfigureHandler{}, []string{"check"})

	if code != 0 {
		t.Fatalf("exit code = %d, want 0", code)
	}
	if strings.Contains(stdout, "journal write failures") {
		t.Fatalf("stdout = %q, want no journal write-failures line", stdout)
	}
	if strings.Contains(stdout, "Log directory:") {
		t.Fatalf("stdout = %q, want no log directory line", stdout)
	}
}

func TestConfigureCheck_AllZeroCountersStillNameTheLogFolder(t *testing.T) {
	body := `{"status":"ok","timestamp":"2026-12-30T00:00:00Z","read_only":false,` +
		`"journals":{"data_dir":"d:/rc-data","log_dir":"C:/Logs/RevitCliBridge",` +
		`"write_failures":{"decisions":0,"failures":0,"operations":0,"log":0}}}`
	srv := recordingServer(t, 200, body, nil)
	startHealthInstance(t, srv.URL, "health-key")

	code, stdout, _ := runCommand(t, ConfigureHandler{}, []string{"check"})

	if code != 0 {
		t.Fatalf("exit code = %d, want 0", code)
	}
	if strings.Contains(stdout, "journal write failures") {
		t.Fatalf("stdout = %q, want no journal write-failures line", stdout)
	}
	if !strings.Contains(stdout, "Log directory:") || !strings.Contains(stdout, "C:/Logs/RevitCliBridge") {
		t.Fatalf("stdout = %q, want the log directory line", stdout)
	}
}

func TestPerf_StatusCommandWallTime(t *testing.T) {
	const trunkMedianMs = 446
	body := `{"status":"ok","timestamp":"2026-12-30T00:00:00Z","read_only":false,` +
		`"journals":{"data_dir":"d:/rc-data","log_dir":"C:/Logs/RevitCliBridge",` +
		`"write_failures":{"decisions":0,"failures":0,"operations":0,"log":0}}}`
	srv := recordingServer(t, 200, body, nil)
	startHealthInstance(t, srv.URL, "health-key")

	for i := 0; i < 3; i++ {
		_ = ConfigureHandler{}.Handle(context.Background(), []string{"check"}, noopSend)
	}
	samples := make([]float64, 0, 15)
	for i := 0; i < 15; i++ {
		start := time.Now()
		_ = ConfigureHandler{}.Handle(context.Background(), []string{"check"}, noopSend)
		samples = append(samples, float64(time.Since(start).Milliseconds()))
	}
	sort.Float64s(samples)
	median := samples[len(samples)/2]
	t.Logf("status command wall time median over 15 runs: %.0f ms (min %.0f, max %.0f, trunk %d)",
		median, samples[0], samples[len(samples)-1], trunkMedianMs)
	if median > trunkMedianMs+50 {
		t.Fatalf("median %.0f ms exceeds the trunk median %d ms by more than 50 ms", median, trunkMedianMs)
	}
}
