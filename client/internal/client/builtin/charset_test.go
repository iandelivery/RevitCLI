package builtin

import (
	"context"
	"io"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"

	"revit-cli/internal/client"
)

type jsonPost struct {
	Method      string
	Path        string
	ContentType string
	Body        string
}

// TestJSONPosts_NameTheUTF8Charset covers every site that sets a JSON
// Content-Type: the SSE execute, postJSON and the two callers whose bodies
// carry a dialog button label, and the raw-mode and read-only toggles. A
// non-ASCII label must arrive as the bytes sent, which only a named utf-8
// charset guarantees on the bridge side.
func TestJSONPosts_NameTheUTF8Charset(t *testing.T) {
	cases := []struct {
		name     string
		path     string
		wantBody string
		reply    string
		send     func(ctx context.Context, baseURL string, httpClient *http.Client) int
	}{
		{"execute", "/api/execute", `"text":"公制"`,
			`{"task_id":"t1","status":"completed","outcome":"applied","result":{"status":"success","data":{}}}`,
			func(ctx context.Context, baseURL string, _ *http.Client) int {
				c := client.NewSseClient(baseURL)
				c.NoWait = true
				return c.Execute(ctx, "create_text_note", map[string]interface{}{"text": "公制"})
			}},
		{"postJSON", "/api/decisions", `"note":"公制"`, `{"decision":null}`,
			func(ctx context.Context, baseURL string, httpClient *http.Client) int {
				_, status, err := postJSON(ctx, httpClient, baseURL, "/api/decisions", map[string]string{"note": "公制"}, "")
				if err != nil {
					t.Fatal(err)
				}
				return exitCodeFromStatus(status)
			}},
		{"decide", "/api/decisions/d_1/decide", `"choice":"公制"`, `{"outcome":"decided","decision":{"decision_id":"d_1"}}`,
			func(ctx context.Context, baseURL string, httpClient *http.Client) int {
				return DecideHandler{BaseURL: baseURL, Client: httpClient}.Handle(ctx, []string{"d_1", "公制"}, nil)
			}},
		{"task answer", "/api/task/t1/answer", `"button":"公制"`, `{"task_id":"t1","status":"completed"}`,
			func(ctx context.Context, baseURL string, httpClient *http.Client) int {
				return TaskHandler{BaseURL: baseURL, Client: httpClient}.Handle(ctx, []string{"answer", "t1", "--button", "公制"}, nil)
			}},
		{"raw-mode", "/api/raw-mode", `"enabled":true`, `{"enabled":true}`,
			func(ctx context.Context, baseURL string, httpClient *http.Client) int {
				return RawModeHandler{BaseURL: baseURL, Client: httpClient}.Handle(ctx, []string{"--enable"}, nil)
			}},
		{"read-only", "/api/read-only", `"enabled":true`, `{"read_only":true}`,
			func(ctx context.Context, baseURL string, httpClient *http.Client) int {
				return ReadOnlyHandler{BaseURL: baseURL, Client: httpClient}.Handle(ctx, []string{"--enable"}, nil)
			}},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			t.Setenv("REVIT_CLI_DATA_DIR", t.TempDir())
			var got jsonPost
			srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
				data, _ := io.ReadAll(r.Body)
				got = jsonPost{Method: r.Method, Path: r.URL.RequestURI(), ContentType: r.Header.Get("Content-Type"), Body: string(data)}
				w.Header().Set("Content-Type", "application/json")
				_, _ = w.Write([]byte(tc.reply))
			}))
			t.Cleanup(srv.Close)

			if code := tc.send(context.Background(), srv.URL, srv.Client()); code != 0 {
				t.Fatalf("%s exited %d", tc.name, code)
			}
			if got.Method != http.MethodPost || got.Path != tc.path {
				t.Fatalf("request = %s %s, want POST %s", got.Method, got.Path, tc.path)
			}
			if got.ContentType != client.JSONContentType {
				t.Fatalf("Content-Type = %q, want %q", got.ContentType, client.JSONContentType)
			}
			if !strings.Contains(got.Body, tc.wantBody) {
				t.Fatalf("body = %s, want it to carry %s as sent", got.Body, tc.wantBody)
			}
		})
	}
}
