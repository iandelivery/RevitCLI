package abstractions

import (
	"testing"
)

func TestFindArg_FindsLongFlag(t *testing.T) {
	args := []string{"--name", "wall"}
	val, ok := FindArg(args, "--name", "-n")
	if !ok {
		t.Fatal("expected ok=true")
	}
	if val != "wall" {
		t.Fatalf("expected 'wall', got %q", val)
	}
}

func TestFirstPositional_Plain(t *testing.T) {
	name, rest := FirstPositional([]string{"create_wall"})
	if name != "create_wall" {
		t.Fatalf("expected 'create_wall', got %q", name)
	}
	if len(rest) != 0 {
		t.Fatalf("expected empty rest, got %v", rest)
	}
}

func TestFirstPositional_SkipsGlobalFlagsWithValue(t *testing.T) {
	name, rest := FirstPositional([]string{"--revit", "2019", "schema-cmd"})
	if name != "schema-cmd" {
		t.Fatalf("expected 'schema-cmd', got %q", name)
	}
	if len(rest) != 0 {
		t.Fatalf("expected empty rest, got %v", rest)
	}
}

func TestFirstPositional_SkipsInlineGlobalFlags(t *testing.T) {
	name, rest := FirstPositional([]string{"--url=http://localhost:5011", "--pid", "42", "check", "--json"})
	if name != "check" {
		t.Fatalf("expected 'check', got %q", name)
	}
	if len(rest) != 1 || rest[0] != "--json" {
		t.Fatalf("expected rest ['--json'], got %v", rest)
	}
}

func TestFirstPositional_SkipsSubCommandBooleanFlags(t *testing.T) {
	name, _ := FirstPositional([]string{"--refresh", "commands"})
	if name != "commands" {
		t.Fatalf("expected 'commands', got %q", name)
	}
}

func TestFirstPositional_NoneFound(t *testing.T) {
	name, rest := FirstPositional([]string{"--revit", "2019"})
	if name != "" {
		t.Fatalf("expected empty name, got %q", name)
	}
	if rest != nil {
		t.Fatalf("expected nil rest, got %v", rest)
	}
}

func TestFirstPositionalAt_ReturnsIndexAndRest(t *testing.T) {
	args := []string{"--revit", "2019", "create_wall", "--dry-run"}
	idx, name, rest := FirstPositionalAt(args)
	if idx != 2 {
		t.Fatalf("expected index 2, got %d", idx)
	}
	if name != "create_wall" {
		t.Fatalf("expected 'create_wall', got %q", name)
	}
	if len(rest) != 1 || rest[0] != "--dry-run" {
		t.Fatalf("expected rest ['--dry-run'], got %v", rest)
	}
}

func TestFirstPositionalAt_NoneFound(t *testing.T) {
	idx, name, rest := FirstPositionalAt([]string{"--revit", "2019"})
	if idx != -1 || name != "" || rest != nil {
		t.Fatalf("expected (-1, \"\", nil), got (%d, %q, %v)", idx, name, rest)
	}
}

func TestFirstPositionalAt_SkipsExpectDocumentValue(t *testing.T) {
	idx, name, rest := FirstPositionalAt([]string{"--expect-document", "A.rvt", "create_wall"})
	if idx != 2 || name != "create_wall" {
		t.Fatalf("expected (2, \"create_wall\"), got (%d, %q)", idx, name)
	}
	if rest == nil || len(rest) != 0 {
		t.Fatalf("expected empty rest, got %v", rest)
	}
}

func TestHasLeadingFlag_DetectsFlagBeforeCommand(t *testing.T) {
	args := []string{"--dry-run", "create_wall"}
	if !HasLeadingFlag(args, 1, "--dry-run") {
		t.Fatal("expected HasLeadingFlag=true for leading --dry-run")
	}
}

func TestHasLeadingFlag_SkipsGlobalFlagValues(t *testing.T) {
	args := []string{"--request-id", "--dry-run", "create_wall"}
	if HasLeadingFlag(args, 2, "--dry-run") {
		t.Fatal("--dry-run here is the value of --request-id, not a flag")
	}
	args = []string{"--url=http://localhost:5011", "--dry-run", "create_wall"}
	if !HasLeadingFlag(args, 2, "--dry-run") {
		t.Fatal("expected HasLeadingFlag=true with inline global flag")
	}
}

func TestHasLeadingFlag_FalseAfterCommand(t *testing.T) {
	args := []string{"create_wall", "--dry-run"}
	if HasLeadingFlag(args, 0, "--dry-run") {
		t.Fatal("expected HasLeadingFlag=false when index is 0")
	}
}

func TestFindArg_FindsShortAlias(t *testing.T) {
	args := []string{"-n", "wall"}
	val, ok := FindArg(args, "--name", "-n")
	if !ok {
		t.Fatal("expected ok=true for short alias")
	}
	if val != "wall" {
		t.Fatalf("expected 'wall', got %q", val)
	}
}

func TestFindArg_ReturnsFalseWhenMissing(t *testing.T) {
	args := []string{"--other", "x"}
	_, ok := FindArg(args, "--name", "-n")
	if ok {
		t.Fatal("expected ok=false when flag is absent")
	}
}

func TestFindArg_RejectsFlagLikeValue(t *testing.T) {
	args := []string{"--name", "--other", "value"}
	_, ok := FindArg(args, "--name")
	if ok {
		t.Fatal("expected ok=false when next arg looks like a flag")
	}
}

func TestFindArg_ReturnsFalseWhenFlagIsLastArg(t *testing.T) {
	args := []string{"--name"}
	_, ok := FindArg(args, "--name")
	if ok {
		t.Fatal("expected ok=false when flag has no value")
	}
}

func TestHasFlag_DetectsPresence(t *testing.T) {
	args := []string{"--json", "extra"}
	if !HasFlag(args, "--json") {
		t.Fatal("expected HasFlag=true for --json")
	}
	if HasFlag(args, "--xml") {
		t.Fatal("expected HasFlag=false for absent --xml")
	}
}

func TestHasFlag_AcceptsMultipleAliases(t *testing.T) {
	args := []string{"-j"}
	if !HasFlag(args, "--json", "-j") {
		t.Fatal("expected HasFlag=true via -j alias")
	}
}

func TestGetInt_ParsesValidInteger(t *testing.T) {
	args := []string{"--count", "42"}
	n, ok := GetInt(args, "--count", "-c")
	if !ok {
		t.Fatal("expected ok=true")
	}
	if n != 42 {
		t.Fatalf("expected 42, got %d", n)
	}
}

func TestGetInt_ReturnsFalseForNonNumeric(t *testing.T) {
	args := []string{"--count", "abc"}
	_, ok := GetInt(args, "--count")
	if ok {
		t.Fatal("expected ok=false for non-numeric value")
	}
}

func TestGetDouble_ParsesFloat(t *testing.T) {
	args := []string{"--offset", "1.5"}
	d, ok := GetDouble(args, "--offset")
	if !ok {
		t.Fatal("expected ok=true")
	}
	if d != 1.5 {
		t.Fatalf("expected 1.5, got %f", d)
	}
}

func TestTryParseValue_IntFirst(t *testing.T) {
	v := TryParseValue("42")
	i, ok := v.(int)
	if !ok {
		t.Fatalf("expected int, got %T", v)
	}
	if i != 42 {
		t.Fatalf("expected 42, got %d", i)
	}
}

func TestTryParseValue_FloatSecond(t *testing.T) {
	v := TryParseValue("3.14")
	d, ok := v.(float64)
	if !ok {
		t.Fatalf("expected float64, got %T", v)
	}
	if d != 3.14 {
		t.Fatalf("expected 3.14, got %f", d)
	}
}

func TestTryParseValue_FallsBackToString(t *testing.T) {
	v := TryParseValue("hello")
	s, ok := v.(string)
	if !ok {
		t.Fatalf("expected string, got %T", v)
	}
	if s != "hello" {
		t.Fatalf("expected 'hello', got %q", s)
	}
}

func TestParseIDs_HandlesCommaSeparated(t *testing.T) {
	ids := ParseIDs("1,2,3,4")
	expected := []int{1, 2, 3, 4}
	if len(ids) != len(expected) {
		t.Fatalf("expected %v, got %v", expected, ids)
	}
	for i, id := range ids {
		if id != expected[i] {
			t.Fatalf("at index %d: expected %d, got %d", i, expected[i], id)
		}
	}
}

func TestParseIDs_HandlesWhitespace(t *testing.T) {
	ids := ParseIDs(" 1 , 2 , 3 ")
	if len(ids) != 3 || ids[0] != 1 || ids[1] != 2 || ids[2] != 3 {
		t.Fatalf("expected [1 2 3], got %v", ids)
	}
}

func TestParseIDs_ReturnsNilForInvalid(t *testing.T) {
	if ids := ParseIDs("1,abc,3"); ids != nil {
		t.Fatalf("expected nil for invalid segment, got %v", ids)
	}
}

func TestParseIDs_ReturnsNilForEmpty(t *testing.T) {
	if ids := ParseIDs(""); ids != nil {
		t.Fatalf("expected nil for empty input, got %v", ids)
	}
}
