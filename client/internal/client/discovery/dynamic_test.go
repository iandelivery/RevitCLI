package discovery

import (
	"context"
	"io"
	"os"
	"strings"
	"testing"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/models"
)

func TestHandle_HelpFlagPrintsAndSkipsExecution(t *testing.T) {
	def := models.CommandDef{
		Name:        "set_section_box",
		Description: "Adjust the section box",
		Parameters: []models.CommandParamSchema{
			{Name: "min_x", Type: "double", Required: true},
			{Name: "max_x", Type: "double", Default: 10000.0, ShortFlag: "mx"},
		},
		SupportsDryRun: true,
		Examples:       []string{"revit-cli set_section_box --min-x 0"},
	}
	called := false
	send := abstractions.SendCommandFunc(func(_ context.Context, _ string, _ interface{}, _ ...map[string]interface{}) int {
		called = true
		return 0
	})

	code := NewDynamicCommand(def).Handle(context.Background(), []string{"--help"}, send)
	if code != 0 {
		t.Fatalf("got exit %d, want 0", code)
	}
	if called {
		t.Error("help must not send the command")
	}

	code = NewDynamicCommand(def).Handle(context.Background(), []string{"-h"}, send)
	if code != 0 {
		t.Fatalf("-h: got exit %d, want 0", code)
	}
	if called {
		t.Error("-h must not send the command")
	}
}

func TestHandle_DryRunGatedBySchema(t *testing.T) {
	unsupported := models.CommandDef{
		Name: "get_elements",
		Parameters: []models.CommandParamSchema{
			{Name: "category", Type: "string", Required: true},
		},
	}
	called := false
	send := abstractions.SendCommandFunc(func(_ context.Context, _ string, _ interface{}, _ ...map[string]interface{}) int {
		called = true
		return 0
	})

	code := NewDynamicCommand(unsupported).Handle(context.Background(), []string{"--category", "OST_Walls", "--dry-run"}, send)
	if code != 1 {
		t.Fatalf("unsupported --dry-run: got exit %d, want 1", code)
	}
	if called {
		t.Error("unsupported --dry-run must fail before contacting the bridge")
	}

	supported := models.CommandDef{
		Name:           "create_wall",
		SupportsDryRun: true,
		Parameters: []models.CommandParamSchema{
			{Name: "level_id", Type: "int", Required: true},
		},
	}
	var sent map[string]interface{}
	forward := abstractions.SendCommandFunc(func(_ context.Context, _ string, params interface{}, _ ...map[string]interface{}) int {
		sent, _ = params.(map[string]interface{})
		return 0
	})

	code = NewDynamicCommand(supported).Handle(context.Background(), []string{"--level-id", "3001", "--dry-run"}, forward)
	if code != 0 {
		t.Fatalf("supported --dry-run: got exit %d, want 0", code)
	}
	if sent == nil || sent["dry_run"] != true {
		t.Errorf("dry_run not forwarded for a supporting command: %v", sent)
	}
}

// Tests for DynamicCommand.parseArgs flag matching. Parameter names use
// underscores (min_x) but the documented CLI convention uses dashes
// (--min-x), so both spellings must bind.
func TestParseArgs_underscoreFlagBinds(t *testing.T) {
	d := NewDynamicCommand(sectionBoxDef())
	params := d.parseArgs([]string{"--min_x", "0", "--max_x", "10000"})

	if v, ok := params["min_x"]; !ok || v != 0.0 {
		t.Errorf("min_x: got %v (%T), want 0.0", v, v)
	}
	if v, ok := params["max_x"]; !ok || v != 10000.0 {
		t.Errorf("max_x: got %v (%T), want 10000.0", v, v)
	}
}

func TestParseArgs_dashFlagBinds(t *testing.T) {
	d := NewDynamicCommand(sectionBoxDef())
	params := d.parseArgs([]string{"--min-x", "0", "--max-x", "10000"})

	if v, ok := params["min_x"]; !ok || v != 0.0 {
		t.Errorf("min_x: got %v (%T), want 0.0", v, v)
	}
	if v, ok := params["max_x"]; !ok || v != 10000.0 {
		t.Errorf("max_x: got %v (%T), want 10000.0", v, v)
	}
}

func TestParseArgs_shortFlagBinds(t *testing.T) {
	def := models.CommandDef{
		Name: "example",
		Parameters: []models.CommandParamSchema{
			{Name: "level_id", Type: "int", ShortFlag: "l"},
		},
	}
	params := NewDynamicCommand(def).parseArgs([]string{"-l", "3001"})

	if v, ok := params["level_id"]; !ok || v != 3001 {
		t.Errorf("level_id: got %v (%T), want 3001", v, v)
	}
}

func TestParseArgs_idsShortFlagBindsIntArray(t *testing.T) {
	def := models.CommandDef{
		Name: "set_section_box",
		Parameters: []models.CommandParamSchema{
			{Name: "element_ids", Type: "int[]", ShortFlag: "ids"},
		},
	}
	params := NewDynamicCommand(def).parseArgs([]string{"-ids", "12345,12346,12347"})

	got, ok := params["element_ids"].([]interface{})
	if !ok {
		t.Fatalf("element_ids: got %v (%T), want []interface{}", params["element_ids"], params["element_ids"])
	}
	want := []interface{}{12345, 12346, 12347}
	if len(got) != len(want) {
		t.Fatalf("element_ids: got %v, want %v", got, want)
	}
	for i := range want {
		if got[i] != want[i] {
			t.Errorf("element_ids[%d]: got %d, want %d", i, got[i], want[i])
		}
	}
}

func TestParseArgs_absentParamsOmitted(t *testing.T) {
	d := NewDynamicCommand(sectionBoxDef())
	params := d.parseArgs([]string{"--min_x", "0"})

	if _, ok := params["max_x"]; ok {
		t.Error("max_x should be absent when flag is not given")
	}
}

func TestParseArgs_boolCoercion(t *testing.T) {
	def := models.CommandDef{
		Name: "set_section_box",
		Parameters: []models.CommandParamSchema{
			{Name: "enable", Type: "bool", Default: true},
		},
	}
	params := NewDynamicCommand(def).parseArgs([]string{"--enable", "false"})

	if v, ok := params["enable"]; !ok || v != false {
		t.Errorf("enable: got %v (%T), want false", v, v)
	}
}

// A bare boolean flag without a value means true ("doc_close --all"),
// while an explicit value still wins ("doc_close --all false" is false)
// and an absent flag falls back to the schema default.
func TestParseArgs_bareBoolFlagMeansTrue(t *testing.T) {
	def := models.CommandDef{
		Name: "doc_close",
		Parameters: []models.CommandParamSchema{
			{Name: "all", Type: "bool"},
			{Name: "save", Type: "bool", Default: false},
		},
	}
	d := NewDynamicCommand(def)

	params := d.parseArgs([]string{"--all"})
	if v, ok := params["all"]; !ok || v != true {
		t.Errorf("bare --all: got %v (%T), want true", v, v)
	}
	if v, ok := params["save"]; !ok || v != false {
		t.Errorf("absent --save: got %v (%T), want schema default false", v, v)
	}

	params = d.parseArgs([]string{"--all", "false"})
	if v, ok := params["all"]; !ok || v != false {
		t.Errorf("--all false: got %v (%T), want false", v, v)
	}

	params = d.parseArgs([]string{"--all=true"})
	if v, ok := params["all"]; !ok || v != true {
		t.Errorf("--all=true: got %v (%T), want true", v, v)
	}
}

func sectionBoxDef() models.CommandDef {
	return models.CommandDef{
		Name: "set_section_box",
		Parameters: []models.CommandParamSchema{
			{Name: "min_x", Type: "double"},
			{Name: "max_x", Type: "double"},
		},
	}
}

func getElementsDef() models.CommandDef {
	return models.CommandDef{
		Name: "get_elements",
		Parameters: []models.CommandParamSchema{
			{Name: "category", Type: "string"},
			{Name: "link", Type: "string"},
			{Name: "limit", Type: "int", Default: 500},
			{Name: "offset", Type: "int", Default: 0},
		},
	}
}

// Flags that match no schema parameter are reported; globals, help, dry-run,
// bound long/dashed/short forms, and value tokens are not.
func TestUnknownFlags_reportsUnboundFlags(t *testing.T) {
	d := NewDynamicCommand(getElementsDef())
	args := []string{
		"--element_ids", "5", "--category", "OST_Walls",
		"--url", "http://127.0.0.1:1", "--no-wait", "--dry-run",
		"--element-ids", "7",
	}
	got := d.UnknownFlags(args)

	want := []string{"--element_ids", "--element-ids"}
	if len(got) != len(want) {
		t.Fatalf("got %v, want %v", got, want)
	}
	for i := range want {
		if got[i] != want[i] {
			t.Errorf("unknown[%d]: got %q, want %q", i, got[i], want[i])
		}
	}
}

func TestUnknownFlags_emptyWhenAllBound(t *testing.T) {
	d := NewDynamicCommand(sectionBoxDef())
	args := []string{"--min_x=0", "--max-x", "-100", "--help"}

	if got := d.UnknownFlags(args); len(got) != 0 {
		t.Errorf("got %v, want none", got)
	}
}

// An inline unknown flag is reported by name, without its "=value" tail.
func TestUnknownFlags_inlineUnknownReportsNameOnly(t *testing.T) {
	d := NewDynamicCommand(getElementsDef())

	got := d.UnknownFlags([]string{"--element_ids=5"})
	if len(got) != 1 || got[0] != "--element_ids" {
		t.Errorf("got %v, want [--element_ids]", got)
	}
}

// Negative numbers are values, not flags.
func TestUnknownFlags_negativeNumberIsValue(t *testing.T) {
	d := NewDynamicCommand(getElementsDef())

	if got := d.UnknownFlags([]string{"--offset", "-100"}); len(got) != 0 {
		t.Errorf("got %v, want none", got)
	}
}

// CommandsAcceptingParam matches the schema parameter name (underscore
// form), skips the command that rejected the flag, and caps the list.
func TestCommandsAcceptingParam_matchesExcludesCaps(t *testing.T) {
	commands := []models.CommandDef{
		{Name: "get_element_by_id", Parameters: []models.CommandParamSchema{{Name: "element_id"}}},
		{Name: "get_element_boxes", Parameters: []models.CommandParamSchema{{Name: "element_ids"}}},
		{Name: "hide_elements", Parameters: []models.CommandParamSchema{{Name: "element_ids"}}},
		{Name: "delete_elements", Parameters: []models.CommandParamSchema{{Name: "element_ids"}}},
		{Name: "clear_temporary_isolate", Parameters: []models.CommandParamSchema{{Name: "element_ids"}}},
		{Name: "get_elements"},
	}

	got := CommandsAcceptingParam("element_ids", commands, "get_elements")
	want := []string{"get_element_boxes", "hide_elements", "delete_elements"}
	if len(got) != len(want) {
		t.Fatalf("got %v, want %v", got, want)
	}
	for i := range want {
		if got[i] != want[i] {
			t.Errorf("suggestion[%d]: got %q, want %q", i, got[i], want[i])
		}
	}
}

// A dash-spelled flag normalizes to the schema's underscore name.
func TestNormalizeParamFlag(t *testing.T) {
	cases := map[string]string{
		"--element-ids": "element_ids",
		"--element_ids": "element_ids",
		"element_ids":   "element_ids",
		"-ids":          "ids",
	}
	for in, want := range cases {
		if got := normalizeParamFlag(in); got != want {
			t.Errorf("normalizeParamFlag(%q): got %q, want %q", in, got, want)
		}
	}
}

// An unknown parameter fails client-side with a command suggestion and the
// command is never sent.
func TestHandle_unknownParamFailsWithoutExecute(t *testing.T) {
	def := getElementsDef()
	called := false
	send := abstractions.SendCommandFunc(func(_ context.Context, _ string, _ interface{}, _ ...map[string]interface{}) int {
		called = true
		return 0
	})
	suggested := ""
	d := NewDynamicCommand(def)
	d.SuggestCommands = func(param string) []string {
		suggested = param
		return []string{"get_element_boxes"}
	}

	code := d.Handle(context.Background(), []string{"--element_ids", "5", "--category", "OST_Walls"}, send)
	if code != 1 {
		t.Fatalf("got exit %d, want 1", code)
	}
	if called {
		t.Error("unknown parameter must fail before contacting the bridge")
	}
	if suggested != "element_ids" {
		t.Errorf("suggestion lookup got %q, want element_ids", suggested)
	}
}

func typedDef() models.CommandDef {
	return models.CommandDef{
		Name: "typed",
		Parameters: []models.CommandParamSchema{
			{Name: "label", Type: "string"},
			{Name: "template_id", Type: "int"},
			{Name: "ratio", Type: "double"},
			{Name: "enabled", Type: "bool"},
		},
	}
}

func captureStderr(t *testing.T, fn func()) string {
	t.Helper()
	r, w, err := os.Pipe()
	if err != nil {
		t.Fatalf("pipe: %v", err)
	}
	orig := os.Stderr
	os.Stderr = w
	fn()
	w.Close()
	os.Stderr = orig
	out, err := io.ReadAll(r)
	if err != nil {
		t.Fatalf("read stderr: %v", err)
	}
	return string(out)
}

// A typed flag whose value cannot convert to the declared type fails with
// exit 1 before the bridge is contacted, with the shared case file's error
// sentence.
func TestHandle_unconvertibleTypedFlagFailsWithoutSend(t *testing.T) {
	cases := []struct {
		args []string
		want string
	}{
		{[]string{"--template_id", "abc"}, "Error: Parameter 'template_id' must be an integer.\n"},
		{[]string{"--template_id="}, "Error: Parameter 'template_id' must be an integer.\n"},
		{[]string{"--template_id", " 3 "}, "Error: Parameter 'template_id' must be an integer.\n"},
		{[]string{"--template_id", "0x10"}, "Error: Parameter 'template_id' must be an integer.\n"},
		{[]string{"--ratio", "wide"}, "Error: Parameter 'ratio' must be a number.\n"},
		{[]string{"--ratio", "1_000"}, "Error: Parameter 'ratio' must be a number.\n"},
		{[]string{"--ratio", "0x1p4"}, "Error: Parameter 'ratio' must be a number.\n"},
		{[]string{"--enabled", "maybe"}, "Error: Parameter 'enabled' must be a boolean.\n"},
		{[]string{"--enabled", "t"}, "Error: Parameter 'enabled' must be a boolean.\n"},
		{[]string{"--enabled", "T"}, "Error: Parameter 'enabled' must be a boolean.\n"},
		{[]string{"--enabled", "2"}, "Error: Parameter 'enabled' must be a boolean.\n"},
	}
	for _, tc := range cases {
		called := false
		send := abstractions.SendCommandFunc(func(_ context.Context, _ string, _ interface{}, _ ...map[string]interface{}) int {
			called = true
			return 0
		})

		var code int
		stderr := captureStderr(t, func() {
			code = NewDynamicCommand(typedDef()).Handle(context.Background(), tc.args, send)
		})

		if code != 1 {
			t.Errorf("%v: got exit %d, want 1", tc.args, code)
		}
		if called {
			t.Errorf("%v: an unconvertible value must fail before contacting the bridge", tc.args)
		}
		if !strings.Contains(stderr, tc.want) {
			t.Errorf("%v: stderr %q, want it to contain %q", tc.args, stderr, tc.want)
		}
		if !strings.Contains(stderr, "Usage: ") {
			t.Errorf("%v: stderr %q, want a usage line", tc.args, stderr)
		}
	}
}

// A typed flag whose value converts is sent as the converted value, and a
// number given to a string parameter stays a string.
func TestHandle_convertibleTypedFlagsAreSentCoerced(t *testing.T) {
	cases := []struct {
		args []string
		name string
		want interface{}
	}{
		{[]string{"--template_id", "42"}, "template_id", 42},
		{[]string{"--ratio", "1.5"}, "ratio", 1.5},
		{[]string{"--enabled", "true"}, "enabled", true},
		{[]string{"--enabled"}, "enabled", true},
		{[]string{"--label", "42"}, "label", "42"},
	}
	for _, tc := range cases {
		var sent map[string]interface{}
		forward := abstractions.SendCommandFunc(func(_ context.Context, _ string, params interface{}, _ ...map[string]interface{}) int {
			sent, _ = params.(map[string]interface{})
			return 0
		})

		code := NewDynamicCommand(typedDef()).Handle(context.Background(), tc.args, forward)

		if code != 0 {
			t.Errorf("%v: got exit %d, want 0", tc.args, code)
		}
		if got := sent[tc.name]; got != tc.want {
			t.Errorf("%v: %s: got %v (%T), want %v (%T)", tc.args, tc.name, got, got, tc.want, tc.want)
		}
	}
}

// A typed flag that is not given is not a type error, whether the schema
// declares no default, a typed default, or a string default that parses.
func TestHandle_absentTypedFlagIsNotATypeError(t *testing.T) {
	cases := []struct {
		def  models.CommandDef
		args []string
		name string
		want interface{}
	}{
		{
			def: models.CommandDef{Name: "view", Parameters: []models.CommandParamSchema{
				{Name: "template_id", Type: "int"},
			}},
			name: "template_id",
			want: nil,
		},
		{
			def: models.CommandDef{Name: "paged", Parameters: []models.CommandParamSchema{
				{Name: "limit", Type: "int", Default: 500},
			}},
			name: "limit",
			want: 500,
		},
		{
			def: models.CommandDef{Name: "door", Parameters: []models.CommandParamSchema{
				{Name: "count", Type: "int", Default: "5"},
			}},
			name: "count",
			want: 5,
		},
	}
	for _, tc := range cases {
		var sent map[string]interface{}
		forward := abstractions.SendCommandFunc(func(_ context.Context, _ string, params interface{}, _ ...map[string]interface{}) int {
			sent, _ = params.(map[string]interface{})
			return 0
		})

		var code int
		stderr := captureStderr(t, func() {
			code = NewDynamicCommand(tc.def).Handle(context.Background(), tc.args, forward)
		})

		if code != 0 {
			t.Errorf("%s: got exit %d, want 0", tc.def.Name, code)
		}
		if stderr != "" {
			t.Errorf("%s: got stderr %q, want none", tc.def.Name, stderr)
		}
		if got, ok := sent[tc.name]; ok != (tc.want != nil) || got != tc.want {
			t.Errorf("%s: %s: got %v (present %v), want %v", tc.def.Name, tc.name, got, ok, tc.want)
		}
	}
}
