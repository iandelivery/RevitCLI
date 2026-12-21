package builtin

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"net/http"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/client"
	"revit-cli/internal/client/auth"
)

// ReadOnlyHandler queries or toggles the bridge's read-only lock.
//   - Without flags: shows current state (GET /api/read-only)
//   - With --enable or --disable: toggles the setting (POST /api/read-only)
type ReadOnlyHandler struct {
	BaseURL string
	Client  *http.Client
}

func (h ReadOnlyHandler) Metadata() abstractions.CommandMetadata {
	return abstractions.CommandMetadata{
		Name:        "read-only",
		Description: "Query or toggle the bridge's read-only lock (blocks write commands while on)",
		Usage:       "read-only [--enable | --disable]",
		Category:    abstractions.CategorySystem,
		Examples: []string{
			"revit-cli.exe read-only",
			"revit-cli.exe read-only --enable",
			"revit-cli.exe read-only --disable",
		},
	}
}

func (h ReadOnlyHandler) Handle(ctx context.Context, args []string, send abstractions.SendCommandFunc) int {
	enable := abstractions.HasFlag(args, "--enable")
	disable := abstractions.HasFlag(args, "--disable")

	if enable && disable {
		printErr("Error: --enable and --disable are mutually exclusive")
		return 1
	}

	if !enable && !disable {
		return h.query()
	}

	enabled := enable
	return h.set(enabled)
}

func (h ReadOnlyHandler) query() int {
	out, code, err := httpGet(h.Client, h.BaseURL, "/api/read-only")
	if err != nil {
		printErr(fmt.Sprintf("Cannot query read-only mode: %v", err))
		return 1
	}
	fmt.Println(out)
	return code
}

func (h ReadOnlyHandler) set(enabled bool) int {
	body, _ := json.Marshal(map[string]bool{"enabled": enabled})
	req, err := http.NewRequest(http.MethodPost, h.BaseURL+"/api/read-only", bytes.NewReader(body))
	if err != nil {
		printErr(fmt.Sprintf("Cannot build request: %v", err))
		return 1
	}
	req.Header.Set("Content-Type", client.JSONContentType)
	auth.WithAuth(req, h.BaseURL)

	resp, err := h.Client.Do(req)
	if err != nil {
		printErr(fmt.Sprintf("Cannot set read-only mode: %v", err))
		return 1
	}
	defer resp.Body.Close()

	respBody, err := io.ReadAll(resp.Body)
	if err != nil {
		printErr(fmt.Sprintf("Cannot read response: %v", err))
		return 1
	}

	var obj interface{}
	if err := json.Unmarshal(respBody, &obj); err == nil {
		pretty, err := json.MarshalIndent(obj, "", "  ")
		if err == nil {
			fmt.Println(string(pretty))
		} else {
			fmt.Println(string(respBody))
		}
	} else {
		fmt.Println(string(respBody))
	}

	return exitCodeFromStatus(resp.StatusCode)
}
