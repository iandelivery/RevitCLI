package client

import (
	"context"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"

	"revit-cli/internal/client/auth"
)

func TestFetchHost_LivenessAloneIsARefusedRead(t *testing.T) {
	auth.SetCacheDir(t.TempDir())
	t.Cleanup(func() { auth.SetCacheDir("") })
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		_, _ = w.Write([]byte(`{"status":"ok","timestamp":"2026-12-21T00:00:00.0000000+08:00","read_only":false}`))
	}))
	defer srv.Close()

	host, err := FetchHost(context.Background(), nil, srv.URL)
	if err == nil || !strings.Contains(err.Error(), "API key") {
		t.Fatalf("FetchHost = %+v, %v; want a refusal that names the API key", host, err)
	}
}
