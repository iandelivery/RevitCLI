package discovery

import (
	"fmt"
	"math"
	"regexp"
	"strconv"
	"strings"

	"revit-cli/internal/models"
)

// ValidationResult carries the first failed rule's exact wire text, or the
// normalized copy of the parameters where every accepted value holds its
// canonical JSON type: numbers for integers and doubles, booleans for the
// numeric boolean spellings. Mirrors C# RevitCliBridge.Abstractions.ParamValidator.
type ValidationResult struct {
	OK         bool
	Error      string
	Normalized map[string]interface{}
}

var (
	intText    = regexp.MustCompile(`^[+-]?([0-9]+(\.[0-9]+)?|\.[0-9]+)$`)
	doubleText = regexp.MustCompile(`^[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)([eE][+-]?[0-9]+)?$`)
)

const (
	int32Max = float64(2147483647)
	int32Min = float64(-2147483648)
)

// ValidateParameters walks the schema in order over the request's parameter
// map: required and null, the integer, boolean and double grammars, enum
// matching with in-place normalization to the canonical spelling,
// element-by-element arrays, minimum and maximum. Unknown keys are ignored
// and pass through untouched. The first failing rule wins, with the same
// sentence the bridge answers.
func ValidateParameters(schemas []models.CommandParamSchema, params map[string]interface{}) ValidationResult {
	normalized := make(map[string]interface{}, len(params))
	for key, value := range params {
		normalized[key] = value
	}
	for _, schema := range schemas {
		raw, present := normalized[schema.Name]
		if !present || raw == nil {
			if schema.Required {
				return refusal(fmt.Sprintf("Parameter '%s' is required.", schema.Name))
			}
			delete(normalized, schema.Name)
			continue
		}
		value, err := validateValue(schema, raw)
		if err != nil {
			return refusal(err.Error())
		}
		normalized[schema.Name] = value
	}
	return ValidationResult{OK: true, Normalized: normalized}
}

func refusal(text string) ValidationResult {
	return ValidationResult{OK: false, Error: text}
}

// refusalError is a bridge wire sentence, not a Go-style error message: it
// carries the trailing period the shared case file expects.
type refusalError string

func (e refusalError) Error() string { return string(e) }

func validateValue(schema models.CommandParamSchema, value interface{}) (interface{}, error) {
	switch schema.Type {
	case "int":
		number, ok := parseIntValue(value)
		if !ok {
			return nil, refusalError(fmt.Sprintf("Parameter '%s' must be an integer.", schema.Name))
		}
		if text := checkRange(schema, schema.Name, number); text != "" {
			return nil, refusalError(fmt.Sprintf("%s", text))
		}
		return int(number), nil
	case "double":
		number, ok := parseDoubleValue(value)
		if !ok {
			return nil, refusalError(fmt.Sprintf("Parameter '%s' must be a number.", schema.Name))
		}
		if text := checkRange(schema, schema.Name, number); text != "" {
			return nil, refusalError(fmt.Sprintf("%s", text))
		}
		return number, nil
	case "bool":
		parsed, ok := parseBoolValue(value)
		if !ok {
			return nil, refusalError(fmt.Sprintf("Parameter '%s' must be a boolean.", schema.Name))
		}
		return parsed, nil
	case "string":
		text, ok := scalarText(value)
		if !ok {
			return nil, refusalError(fmt.Sprintf("Parameter '%s' must be a string.", schema.Name))
		}
		canonical, err := matchEnum(schema, text)
		if err != nil {
			return nil, err
		}
		return canonical, nil
	case "int[]", "double[]":
		items, ok := value.([]interface{})
		if !ok {
			return nil, refusalError(fmt.Sprintf("Parameter '%s' must be %s.", schema.Name, arrayNoun(schema.Type)))
		}
		output := make([]interface{}, 0, len(items))
		for i, item := range items {
			name := fmt.Sprintf("%s[%d]", schema.Name, i)
			if item == nil || isSequence(item) {
				return nil, refusalError(fmt.Sprintf("Parameter '%s' must be %s.", name, elementNoun(schema.Type)))
			}
			number, ok := parseIntValue(item)
			if schema.Type == "int[]" && !ok {
				return nil, refusalError(fmt.Sprintf("Parameter '%s' must be an integer.", name))
			}
			if schema.Type == "double[]" {
				number, ok = parseDoubleValue(item)
				if !ok {
					return nil, refusalError(fmt.Sprintf("Parameter '%s' must be a number.", name))
				}
			}
			if text := checkRange(schema, name, number); text != "" {
				return nil, refusalError(fmt.Sprintf("%s", text))
			}
			if schema.Type == "int[]" {
				output = append(output, int(number))
			} else {
				output = append(output, number)
			}
		}
		return output, nil
	case "double[][][]":
		groups, ok := value.([]interface{})
		if !ok {
			return nil, refusalError(fmt.Sprintf("Parameter '%s[0]' must be a number.", schema.Name))
		}
		output := make([]interface{}, 0, len(groups))
		for g, groupValue := range groups {
			points, ok := groupValue.([]interface{})
			if !ok {
				return nil, refusalError(fmt.Sprintf("Parameter '%s[%d]' must be a number.", schema.Name, g))
			}
			group := make([]interface{}, 0, len(points))
			for p, pointValue := range points {
				coords, ok := pointValue.([]interface{})
				if !ok {
					return nil, refusalError(fmt.Sprintf("Parameter '%s[%d][%d]' must be a number.", schema.Name, g, p))
				}
				point := make([]interface{}, 0, len(coords))
				for c, coord := range coords {
					if coord == nil || isSequence(coord) {
						return nil, refusalError(fmt.Sprintf("Parameter '%s[%d][%d][%d]' must be a number.", schema.Name, g, p, c))
					}
					number, ok := parseDoubleValue(coord)
					if !ok {
						return nil, refusalError(fmt.Sprintf("Parameter '%s[%d][%d][%d]' must be a number.", schema.Name, g, p, c))
					}
					point = append(point, number)
				}
				group = append(group, point)
			}
			output = append(output, group)
		}
		return output, nil
	default:
		return value, nil
	}
}

// parseIntValue accepts typed integral numbers in Int32 range and the
// string grammar of the command contract: an optional sign, digits with an
// optional fractional part or a leading-dot fraction, no exponent, no
// padding, no other base.
func parseIntValue(value interface{}) (float64, bool) {
	switch typed := value.(type) {
	case bool:
		return 0, false
	case int:
		number := float64(typed)
		return number, number >= int32Min && number <= int32Max
	case int64:
		number := float64(typed)
		return number, number >= int32Min && number <= int32Max
	case float64:
		if !isIntegral(typed) {
			return 0, false
		}
		return typed, typed >= int32Min && typed <= int32Max
	case string:
		if !intText.MatchString(typed) {
			return 0, false
		}
		parsed, err := strconv.ParseFloat(typed, 64)
		if err != nil || !isIntegral(parsed) {
			return 0, false
		}
		return parsed, parsed >= int32Min && parsed <= int32Max
	default:
		return 0, false
	}
}

// parseDoubleValue accepts typed finite numbers and the string grammar of
// the command contract: an optional sign, digits with optional fraction or
// a leading-dot fraction, one decimal exponent. strconv.ParseFloat is only
// consulted on text that already passed the grammar, so hex floats, NaN,
// Inf and underscore separators never reach it; an exponent that overflows
// still refuses through the finite check.
func parseDoubleValue(value interface{}) (float64, bool) {
	switch typed := value.(type) {
	case bool:
		return 0, false
	case int:
		return float64(typed), true
	case int64:
		return float64(typed), true
	case float64:
		return typed, isFinite(typed)
	case string:
		if !doubleText.MatchString(typed) {
			return 0, false
		}
		parsed, err := strconv.ParseFloat(typed, 64)
		if err != nil || !isFinite(parsed) {
			return 0, false
		}
		return parsed, true
	default:
		return 0, false
	}
}

// parseBoolValue is the bridge's boolean set, not strconv.ParseBool: the
// words true and false in any case, the digits 0 and 1, and no other
// spelling. Strings are trimmed; numbers accept exactly 0 or 1.
func parseBoolValue(value interface{}) (bool, bool) {
	switch typed := value.(type) {
	case bool:
		return typed, true
	case string:
		text := strings.TrimSpace(typed)
		if strings.EqualFold(text, "true") {
			return true, true
		}
		if strings.EqualFold(text, "false") {
			return false, true
		}
		if text == "0" {
			return false, true
		}
		if text == "1" {
			return true, true
		}
		return false, false
	case int:
		return boolOfNumber(float64(typed))
	case int64:
		return boolOfNumber(float64(typed))
	case float64:
		return boolOfNumber(typed)
	default:
		return false, false
	}
}

func boolOfNumber(number float64) (bool, bool) {
	if number == 0 {
		return false, true
	}
	if number == 1 {
		return true, true
	}
	return false, false
}

func isIntegral(number float64) bool {
	return isFinite(number) && number == math.Trunc(number)
}

func isFinite(number float64) bool {
	return !math.IsNaN(number) && !math.IsInf(number, 0)
}

func isSequence(value interface{}) bool {
	switch value.(type) {
	case []interface{}, map[string]interface{}:
		return true
	}
	return false
}

func scalarText(value interface{}) (string, bool) {
	switch typed := value.(type) {
	case string:
		return typed, true
	case bool:
		return strconv.FormatBool(typed), true
	case int:
		return strconv.Itoa(typed), true
	case int64:
		return strconv.FormatInt(typed, 10), true
	case float64:
		return strconv.FormatFloat(typed, 'g', -1, 64), true
	default:
		return "", false
	}
}

func matchEnum(schema models.CommandParamSchema, text string) (string, error) {
	if len(schema.EnumValues) == 0 {
		return text, nil
	}
	for _, option := range schema.EnumValues {
		if strings.EqualFold(option, text) {
			return option, nil
		}
	}
	return "", refusalError(fmt.Sprintf("Parameter '%s' must be one of: %s.", schema.Name, strings.Join(schema.EnumValues, ", ")))
}

func checkRange(schema models.CommandParamSchema, name string, number float64) string {
	if schema.Minimum != nil && number < *schema.Minimum {
		return fmt.Sprintf("Parameter '%s' must be at least %s.", name, boundText(*schema.Minimum))
	}
	if schema.Maximum != nil && number > *schema.Maximum {
		return fmt.Sprintf("Parameter '%s' must be at most %s.", name, boundText(*schema.Maximum))
	}
	return ""
}

func boundText(bound float64) string {
	if bound == math.Trunc(bound) && math.Abs(bound) < 1e15 {
		return strconv.FormatInt(int64(bound), 10)
	}
	return strconv.FormatFloat(bound, 'g', -1, 64)
}

func arrayNoun(typeName string) string {
	switch typeName {
	case "int[]":
		return "an integer array"
	case "double[]":
		return "a number array"
	default:
		return "an array"
	}
}

func elementNoun(typeName string) string {
	if typeName == "int[]" {
		return "an integer"
	}
	return "a number"
}
