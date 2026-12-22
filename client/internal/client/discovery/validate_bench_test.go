package discovery

import (
	"encoding/json"
	"strconv"
	"testing"

	"revit-cli/internal/models"
)

// benchSchema mirrors the parameter set of the largest schema in the
// cache: twenty scalar parameters across the three typed kinds plus one
// array flag.
func benchSchema() models.CommandDef {
	def := models.CommandDef{Name: "bench"}
	for i := 0; i < 7; i++ {
		def.Parameters = append(def.Parameters,
			models.CommandParamSchema{Name: "int_" + strconv.Itoa(i), Type: "int"},
			models.CommandParamSchema{Name: "double_" + strconv.Itoa(i), Type: "double"},
			models.CommandParamSchema{Name: "bool_" + strconv.Itoa(i), Type: "bool"},
		)
	}
	return def
}

func benchArgs() []string {
	args := []string{}
	for i := 0; i < 7; i++ {
		args = append(args,
			"--int_"+strconv.Itoa(i), strconv.Itoa(i),
			"--double_"+strconv.Itoa(i), strconv.Itoa(i)+".5",
			"--bool_"+strconv.Itoa(i), "true")
	}
	return args
}

// BenchmarkValidateOldGate is the trunk baseline: parseArgs's per-flag
// coercion plus the scalar type-noun gate the validator replaces. The
// strconv calls are the pre-C3 coerce body, inlined so the baseline keeps
// measuring the code that shipped before this branch.
func BenchmarkValidateOldGate(b *testing.B) {
	def := benchSchema()
	args := benchArgs()
	b.ReportAllocs()
	for i := 0; i < b.N; i++ {
		params := NewDynamicCommand(def).parseArgs(args)
		for _, p := range def.Parameters {
			raw, _ := params[p.Name].(string)
			converted := false
			switch p.Type {
			case "int":
				if _, err := strconv.Atoi(raw); err == nil {
					converted = true
				}
			case "double":
				if _, err := strconv.ParseFloat(raw, 64); err == nil {
					converted = true
				}
			case "bool":
				if _, err := strconv.ParseBool(raw); err == nil {
					converted = true
				}
			}
			if raw != "" && !converted {
				b.Fatalf("unexpected unconverted %s", p.Name)
			}
		}
	}
}

// BenchmarkValidateNewGate is the PR path: parseArgs plus the full
// schema-driven validation with canonical typing.
func BenchmarkValidateNewGate(b *testing.B) {
	def := benchSchema()
	args := benchArgs()
	b.ReportAllocs()
	for i := 0; i < b.N; i++ {
		params := NewDynamicCommand(def).parseArgs(args)
		result := ValidateParameters(def.Parameters, params)
		if !result.OK {
			b.Fatalf("unexpected refusal %q", result.Error)
		}
	}
}

// BenchmarkValidateCaseFile walks the whole shared case file once per
// iteration: the worst fixed cost a single command can pay.
func BenchmarkValidateCaseFile(b *testing.B) {
	cases := loadCaseFile(b)
	b.ReportAllocs()
	for i := 0; i < b.N; i++ {
		for _, tc := range cases {
			if !tc.Present || tc.Value == nil {
				continue
			}
			var value interface{}
			if err := json.Unmarshal([]byte(*tc.Value), &value); err != nil {
				b.Fatalf("decode %s: %v", *tc.Value, err)
			}
			params := map[string]interface{}{tc.Parameter.Name: value}
			ValidateParameters([]models.CommandParamSchema{tc.Parameter}, params)
		}
	}
}
