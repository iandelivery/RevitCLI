package discovery

import (
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"revit-cli/internal/models"
)

// validationCase mirrors one entry of contracts/param-validation.json: the
// schema of one parameter, whether the request carries it, its value as a
// raw JSON token in a string field, the expected verdict and, for invalid
// cases, the exact bridge error text. normalized is the canonical token the
// validator must send for a valid case; extra_keys models a request that
// carries keys no schema declares.
type validationCase struct {
	Name       string                    `json:"name"`
	Parameter  models.CommandParamSchema `json:"parameter"`
	Present    bool                      `json:"present"`
	Value      *string                   `json:"value"`
	Valid      bool                      `json:"valid"`
	Error      string                    `json:"error"`
	Normalized *string                   `json:"normalized"`
	ExtraKeys  []string                  `json:"extra_keys"`
}

type validationCaseFile struct {
	Comment string           `json:"$comment"`
	Cases   []validationCase `json:"cases"`
}

// findCaseFile walks up from the package directory to the repository root
// looking for contracts/param-validation.json, so the test runs from any
// checkout depth and from `go test .` in the package directory.
func findCaseFile(t testing.TB) string {
	t.Helper()
	dir, err := os.Getwd()
	if err != nil {
		t.Fatalf("cwd: %v", err)
	}
	for {
		candidate := filepath.Join(dir, "contracts", "param-validation.json")
		if _, err := os.Stat(candidate); err == nil {
			return candidate
		}
		parent := filepath.Dir(dir)
		if parent == dir {
			t.Fatal("walked to the filesystem root without finding contracts/param-validation.json")
		}
		dir = parent
	}
}

func loadCaseFile(t testing.TB) []validationCase {
	t.Helper()
	raw, err := os.ReadFile(findCaseFile(t))
	if err != nil {
		t.Fatalf("read case file: %v", err)
	}
	var file validationCaseFile
	if err := json.Unmarshal(raw, &file); err != nil {
		t.Fatalf("decode case file: %v", err)
	}
	if len(file.Cases) == 0 {
		t.Fatal("the case file carries no cases")
	}
	return file.Cases
}

// TestValidate_CaseFileParity runs every shared case through the Go
// validator and requires the same verdict, the same error text and, for
// valid cases, the same canonical token the bridge normalizes to.
func TestValidate_CaseFileParity(t *testing.T) {
	for _, tc := range loadCaseFile(t) {
		t.Run(tc.Name, func(t *testing.T) {
			params := map[string]interface{}{}
			if tc.Present {
				var value interface{}
				if tc.Value == nil {
					t.Fatalf("case %q is present but carries no value token", tc.Name)
				}
				if err := json.Unmarshal([]byte(*tc.Value), &value); err != nil {
					t.Fatalf("case %q: decode value token %s: %v", tc.Name, *tc.Value, err)
				}
				params[tc.Parameter.Name] = value
			}
			for _, key := range tc.ExtraKeys {
				params[key] = "zzz"
			}

			result := ValidateParameters([]models.CommandParamSchema{tc.Parameter}, params)

			if result.OK != tc.Valid {
				t.Fatalf("verdict %v (%q), want valid=%v", result.OK, result.Error, tc.Valid)
			}
			if !tc.Valid && result.Error != tc.Error {
				t.Fatalf("error %q, want %q", result.Error, tc.Error)
			}
			if tc.Valid {
				if tc.Normalized == nil {
					if _, ok := result.Normalized[tc.Parameter.Name]; !ok && tc.Present {
						if tc.Value != nil && *tc.Value != "null" {
							t.Fatalf("valid case dropped the parameter from the normalized copy")
						}
					}
					return
				}
				got, err := json.Marshal(result.Normalized[tc.Parameter.Name])
				if err != nil {
					t.Fatalf("marshal normalized: %v", err)
				}
				var want interface{}
				if err := json.Unmarshal([]byte(*tc.Normalized), &want); err != nil {
					t.Fatalf("decode normalized token %s: %v", *tc.Normalized, err)
				}
				wantJSON, _ := json.Marshal(want)
				if string(got) != string(wantJSON) {
					t.Fatalf("normalized %s, want %s", got, wantJSON)
				}
			}
		})
	}
}

// The validator sends accepted values as their canonical JSON type: a
// number for 3 and "3.0", a boolean for 1 and "true".
func TestValidate_CanonicalTypes(t *testing.T) {
	cases := []struct {
		schema models.CommandParamSchema
		value  string
		want   string
	}{
		{models.CommandParamSchema{Name: "p", Type: "int"}, "3", "3"},
		{models.CommandParamSchema{Name: "p", Type: "int"}, "\"3\"", "3"},
		{models.CommandParamSchema{Name: "p", Type: "int"}, "3.0", "3"},
		{models.CommandParamSchema{Name: "p", Type: "int"}, "\"3.0\"", "3"},
		{models.CommandParamSchema{Name: "p", Type: "double"}, "\"1.5\"", "1.5"},
		{models.CommandParamSchema{Name: "p", Type: "bool"}, "1", "true"},
		{models.CommandParamSchema{Name: "p", Type: "bool"}, "\"0\"", "false"},
	}
	for _, tc := range cases {
		var value interface{}
		if err := json.Unmarshal([]byte(tc.value), &value); err != nil {
			t.Fatalf("decode %s: %v", tc.value, err)
		}
		result := ValidateParameters([]models.CommandParamSchema{tc.schema}, map[string]interface{}{"p": value})
		if !result.OK {
			t.Fatalf("%s %s: unexpected refusal %q", tc.schema.Type, tc.value, result.Error)
		}
		got, _ := json.Marshal(result.Normalized["p"])
		if string(got) != tc.want {
			t.Errorf("%s %s: sent %s, want %s", tc.schema.Type, tc.value, got, tc.want)
		}
	}
}

// An array with one bad element is refused as a whole, naming the index —
// the element is no longer dropped with a warning.
func TestValidate_ArrayRefusesWholeAndNamesIndex(t *testing.T) {
	var value interface{}
	if err := json.Unmarshal([]byte(`[1,2,"x"]`), &value); err != nil {
		t.Fatal(err)
	}
	schema := models.CommandParamSchema{Name: "element_ids", Type: "int[]"}
	result := ValidateParameters([]models.CommandParamSchema{schema}, map[string]interface{}{"element_ids": value})
	if result.OK {
		t.Fatal("an int[] with a bad element must be refused")
	}
	if result.Error != "Parameter 'element_ids[2]' must be an integer." {
		t.Fatalf("error %q, want the index named", result.Error)
	}
	if _, ok := result.Normalized["element_ids"]; ok {
		t.Fatalf("a refused parameter must not stay in the normalized copy: %v", result.Normalized["element_ids"])
	}
}

// A cached schema round-trips the minimum and maximum bounds the bridge
// now serializes.
func TestSchemaRoundTripsMinimumMaximum(t *testing.T) {
	schema := models.CommandParamSchema{Name: "limit", Type: "int", Minimum: floatPtr(1), Maximum: floatPtr(5000)}
	def := models.CommandDef{Name: "get_views", Parameters: []models.CommandParamSchema{schema}}
	blob, err := json.Marshal(def)
	if err != nil {
		t.Fatalf("marshal: %v", err)
	}
	var back models.CommandDef
	if err := json.Unmarshal(blob, &back); err != nil {
		t.Fatalf("unmarshal: %v", err)
	}
	if len(back.Parameters) != 1 || back.Parameters[0].Minimum == nil || back.Parameters[0].Maximum == nil {
		t.Fatalf("bounds lost on round trip: %s", blob)
	}
	if *back.Parameters[0].Minimum != 1 || *back.Parameters[0].Maximum != 5000 {
		t.Fatalf("bounds corrupted: min %v max %v", *back.Parameters[0].Minimum, *back.Parameters[0].Maximum)
	}
	if !strings.Contains(string(blob), "\"minimum\":1") || !strings.Contains(string(blob), fmt.Sprintf("%s", "\"maximum\":5000")) {
		t.Fatalf("bounds not serialized: %s", blob)
	}
}

func floatPtr(v float64) *float64 { return &v }
