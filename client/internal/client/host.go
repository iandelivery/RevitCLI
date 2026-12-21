package client

import (
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"time"

	"revit-cli/internal/client/auth"
)

// HostDialog is the dialog the host is showing, as the bridge last saw it.
type HostDialog struct {
	Source      string   `json:"source"`
	DialogID    string   `json:"dialog_id"`
	Title       string   `json:"title"`
	Text        string   `json:"text"`
	Buttons     []string `json:"buttons"`
	Destructive bool     `json:"destructive"`
	InCommand   string   `json:"in_command"`
}

// HostSnapshot is the host state GET /api/health publishes to a caller
// whose API key the bridge accepted.
type HostSnapshot struct {
	UiState          string        `json:"ui_state"`
	ActiveTask       string        `json:"active_task"`
	QueueDepth       int           `json:"queue_depth"`
	Dialog           *HostDialog   `json:"dialog"`
	LastPumpMs       int           `json:"last_pump_ms"`
	BridgeInstanceID string        `json:"bridge_instance_id"`
	PendingDecisions int           `json:"pending_decisions"`
	Decision         *HostDecision `json:"decision"`
}

// HostDecision names the oldest pending decision of a health payload.
type HostDecision struct {
	DecisionID string `json:"decision_id"`
	Kind       string `json:"kind"`
	TaskID     string `json:"task_id"`
	ExpiresAt  string `json:"expires_at"`
}

// FetchHost reads GET /api/health, the public endpoint, and returns the
// host state it carries. The bridge adds the host object only for a caller
// whose API key it accepted, and answers a null one until its first host
// probe and while it stops, so a connection failure, any status other
// than 200 and a payload without the host object are all errors, and a
// caller treats them as a refused health check.
func FetchHost(ctx context.Context, httpClient *http.Client, baseURL string) (*HostSnapshot, error) {
	if httpClient == nil {
		httpClient = &http.Client{Timeout: 5 * time.Second}
	}
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, baseURL+"/api/health", nil)
	if err != nil {
		return nil, err
	}
	auth.WithAuth(req, baseURL)
	resp, err := httpClient.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("GET /api/health answered %d", resp.StatusCode)
	}
	var health struct {
		Host             *HostSnapshot `json:"host"`
		PendingDecisions int           `json:"pending_decisions"`
	}
	if err := json.NewDecoder(resp.Body).Decode(&health); err != nil {
		return nil, err
	}
	if health.Host == nil {
		return nil, fmt.Errorf("GET /api/health answered without the host state: the key was not accepted, or the bridge has no host state yet (starting or stopping)")
	}
	health.Host.PendingDecisions = health.PendingDecisions
	return health.Host, nil
}

// FetchDocumentTitle returns the title of the active document, or ""
// when none is open or the bridge does not answer.
func FetchDocumentTitle(ctx context.Context, httpClient *http.Client, baseURL string) string {
	if httpClient == nil {
		httpClient = &http.Client{Timeout: 5 * time.Second}
	}
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, baseURL+"/api/documents", nil)
	if err != nil {
		return ""
	}
	auth.WithAuth(req, baseURL)
	resp, err := httpClient.Do(req)
	if err != nil {
		return ""
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return ""
	}
	var payload struct {
		Documents []struct {
			Title    string  `json:"title"`
			Path     *string `json:"path"`
			IsActive bool    `json:"is_active"`
		} `json:"documents"`
		ActivePath *string `json:"active_path"`
	}
	if err := json.NewDecoder(resp.Body).Decode(&payload); err != nil {
		return ""
	}
	for _, d := range payload.Documents {
		if d.IsActive {
			return d.Title
		}
	}
	if payload.ActivePath != nil {
		for _, d := range payload.Documents {
			if d.Path != nil && *d.Path == *payload.ActivePath {
				return d.Title
			}
		}
	}
	return ""
}
