package client

import (
	"context"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"

	"revit-cli/internal/client/auth"
)

func TestFetchHost_AnswerWithoutTheHostStateIsARefusedRead_AndNamesBothCauses(t *testing.T) {
	auth.SetCacheDir(t.TempDir())
	t.Cleanup(func() { auth.SetCacheDir("") })
	for _, payload := range []string{
		`{"status":"ok","timestamp":"2026-12-21T00:00:00.0000000+08:00","read_only":false}`,
		`{"status":"ok","timestamp":"2026-12-21T00:00:00.0000000+08:00","read_only":false,"host":null,"pending_decisions":0,"decision":null}`,
	} {
		srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
			_, _ = w.Write([]byte(payload))
		}))

		host, err := FetchHost(context.Background(), nil, srv.URL)
		srv.Close()
		if err == nil || !strings.Contains(err.Error(), "the key was not accepted, or the bridge has no host state yet") {
			t.Fatalf("FetchHost = %+v, %v; want a refusal that names both causes", host, err)
		}
	}
}

func TestFetchHost_SendsTheConfiguredKey_AndReadsTheHostObjectItUnlocks(t *testing.T) {
	auth.SetCacheDir(t.TempDir())
	t.Cleanup(func() { auth.SetCacheDir("") })
	var authorization string
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		authorization = r.Header.Get("Authorization")
		if authorization == "" {
			_, _ = w.Write([]byte(`{"status":"ok","timestamp":"2026-12-21T00:00:00Z","read_only":true}`))
			return
		}
		_, _ = w.Write([]byte(`{"status":"ok","host":{"ui_state":"waiting_for_user","active_task":"t1","bridge_instance_id":"inst-1"},"pending_decisions":1}`))
	}))
	defer srv.Close()
	if err := auth.SetAPIKey(srv.URL, "key-1"); err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = auth.SetAPIKey(srv.URL, "") })

	host, err := FetchHost(context.Background(), nil, srv.URL)
	if err != nil {
		t.Fatal(err)
	}
	if authorization != "Bearer key-1" {
		t.Fatalf("Authorization = %q, want the configured key", authorization)
	}
	if host.UiState != "waiting_for_user" || host.BridgeInstanceID != "inst-1" || host.PendingDecisions != 1 {
		t.Fatalf("host = %+v", host)
	}
}
