package discovery

import (
	"context"
	"fmt"
	"os"
	"strconv"
	"strings"

	"revit-cli/internal/abstractions"
	"revit-cli/internal/models"
)

// DynamicCommand is a CliCommand implementation built from schema metadata.
// It replaces all hard-coded handler classes — a single type handles any
// discovered command by constructing parameters from CLI args and forwarding
// to the bridge. Mirrors C# RevitCliClient.Discovery.DynamicCommand.
type DynamicCommand struct {
	def models.CommandDef

	// SuggestCommands, when set, resolves a schema parameter name to the
	// commands that declare it. It is consulted only when the caller passed
	// a flag the command does not know, so the error can point at the
	// commands that accept it. main wires it to the full-schema fetcher.
	SuggestCommands func(param string) []string
}

// NewDynamicCommand creates a DynamicCommand from a schema CommandDef.
func NewDynamicCommand(def models.CommandDef) *DynamicCommand {
	return &DynamicCommand{def: def}
}

// Metadata returns the command metadata derived from the schema.
func (d *DynamicCommand) Metadata() abstractions.CommandMetadata {
	examples := d.def.Examples
	if examples == nil {
		examples = []string{}
	}
	return abstractions.CommandMetadata{
		Name:        d.def.Name,
		Description: d.def.Description,
		Usage:       d.buildUsage(),
		Category:    abstractions.MapCategory(d.def.Category),
		Examples:    examples,
	}
}

// Handle parses CLI args against the schema, validates required parameters
// and the declared types of present values, and forwards the command to the
// bridge via sendCommand. --help and -h print the schema-derived help block
// and return 0 without contacting the bridge.
// Mirrors C# DynamicCommand.HandleAsync.
func (d *DynamicCommand) Handle(ctx context.Context, args []string, send abstractions.SendCommandFunc) int {
	if abstractions.HasFlag(args, "--help", "-h") {
		fmt.Print(d.buildHelp())
		return 0
	}

	if unknown := d.UnknownFlags(args); len(unknown) > 0 {
		for _, flag := range unknown {
			fmt.Fprintf(os.Stderr, "Error: unknown parameter '%s' for '%s'\n", flag, d.def.Name)
		}
		names := make([]string, len(d.def.Parameters))
		for i, p := range d.def.Parameters {
			names[i] = p.Name
		}
		fmt.Fprintf(os.Stderr, "Known parameters: %s\n", strings.Join(names, ", "))
		if d.SuggestCommands != nil {
			param := normalizeParamFlag(unknown[0])
			if cmds := d.SuggestCommands(param); len(cmds) > 0 {
				fmt.Fprintf(os.Stderr, "Commands accepting '%s': %s\n", param, strings.Join(cmds, ", "))
			}
		}
		fmt.Fprintf(os.Stderr, "Usage: revit-cli %s\n", d.buildUsage())
		return 1
	}

	params := d.parseArgs(args)

	var missing []string
	for _, p := range d.def.Parameters {
		if p.Required {
			if _, ok := params[p.Name]; !ok {
				missing = append(missing, p.Name)
			}
		}
	}
	if len(missing) > 0 {
		for _, name := range missing {
			fmt.Fprintf(os.Stderr, "Error: --%s is required\n", name)
		}
		fmt.Fprintf(os.Stderr, "Usage: %s\n", d.buildUsage())
		return 1
	}

	validation := ValidateParameters(d.def.Parameters, params)
	if !validation.OK {
		fmt.Fprintf(os.Stderr, "Error: %s\n", validation.Error)
		fmt.Fprintf(os.Stderr, "Usage: %s\n", d.buildUsage())
		return 1
	}
	params = validation.Normalized

	if abstractions.HasFlag(args, "--dry-run") {
		if !d.def.SupportsDryRun {
			fmt.Fprintf(os.Stderr, "Error: command '%s' does not support --dry-run\n", d.def.Name)
			fmt.Fprintf(os.Stderr, "Usage: revit-cli %s\n", d.buildUsage())
			return 1
		}
		params["dry_run"] = true
	}

	return send(ctx, d.def.Name, params)
}

// UnknownFlags returns the flag-like args that match no schema parameter,
// in order of first appearance. Excluded: the bound long, dashed, and
// short forms of every declared parameter, global flags (in both the
// "--flag value" and "--flag=value" forms), --help/-h, --dry-run,
// --no-wait, and value tokens (anything that is not flag-like, including
// negative numbers).
func (d *DynamicCommand) UnknownFlags(args []string) []string {
	bound := map[string]bool{
		"--help": true, "-h": true, "--dry-run": true, "--no-wait": true,
	}
	for _, p := range d.def.Parameters {
		bound["--"+p.Name] = true
		if dashed := strings.ReplaceAll(p.Name, "_", "-"); dashed != p.Name {
			bound["--"+dashed] = true
		}
		if p.ShortFlag != "" {
			bound["-"+p.ShortFlag] = true
		}
	}

	var unknown []string
	for _, a := range args {
		if !flagLike(a) {
			continue
		}
		name := a
		if i := strings.Index(a, "="); i >= 0 {
			name = a[:i]
		}
		if bound[a] || bound[name] || abstractions.IsGlobalValueFlag(a) {
			continue
		}
		unknown = append(unknown, name)
	}
	return unknown
}

// flagLike reports whether arg looks like a flag rather than a value,
// using the same rule as FindArg: starts with "-" and is not numeric
// ("-100" and "-0.5" are values).
func flagLike(a string) bool {
	if !strings.HasPrefix(a, "-") || len(a) < 2 {
		return false
	}
	_, err := strconv.ParseFloat(a, 64)
	return err != nil
}

// normalizeParamFlag converts a typed flag to the schema's parameter-name
// form: leading dashes dropped, remaining dashes become underscores.
func normalizeParamFlag(flag string) string {
	return strings.ReplaceAll(strings.TrimLeft(flag, "-"), "-", "_")
}

// CommandsAcceptingParam returns the names of commands whose schema
// declares a parameter with the given name, in schema order, excluding
// exclude, capped at three.
func CommandsAcceptingParam(param string, commands []models.CommandDef, exclude string) []string {
	var names []string
	for _, def := range commands {
		if def.Name == exclude {
			continue
		}
		for _, p := range def.Parameters {
			if p.Name == param {
				names = append(names, def.Name)
				break
			}
		}
		if len(names) == 3 {
			break
		}
	}
	return names
}

// parseArgs extracts parameter values from CLI args using the schema's
// parameter definitions and short flags. Mirrors C# DynamicCommand.ParseArgs.
func (d *DynamicCommand) parseArgs(args []string) map[string]interface{} {
	result := make(map[string]interface{})

	for _, p := range d.def.Parameters {
		flags := []string{"--" + p.Name}
		if dashed := strings.ReplaceAll(p.Name, "_", "-"); dashed != p.Name {
			flags = append(flags, "--"+dashed)
		}
		if p.ShortFlag != "" {
			flags = append(flags, "-"+p.ShortFlag)
		}

		val, ok := abstractions.FindArg(args, flags...)
		if ok {
			result[p.Name] = coerce(val, p.Type)
		} else if p.Type == "bool" && abstractions.HasFlag(args, flags...) {
			result[p.Name] = true
		} else if p.Default != nil {
			result[p.Name] = p.Default
		}
	}

	return result
}

// buildHelp renders the help block for this command from the schema:
// name, description, usage line, parameter details, dry-run support,
// and examples. Everything it prints comes from the CommandDef, so help
// works offline from the stale schema cache.
func (d *DynamicCommand) buildHelp() string {
	var sb strings.Builder

	fmt.Fprintf(&sb, "%s\n", d.def.Name)
	if d.def.Description != "" {
		fmt.Fprintf(&sb, "%s\n", d.def.Description)
	}
	fmt.Fprintf(&sb, "\nUsage:\n  revit-cli %s\n", d.buildUsage())

	if len(d.def.Parameters) > 0 {
		sb.WriteString("\nParameters:\n")
		for _, p := range d.def.Parameters {
			line := fmt.Sprintf("  --%s <%s>", p.Name, p.Type)
			if p.Required {
				line += " (required)"
			} else if p.Default != nil {
				line += fmt.Sprintf(" (default: %v)", p.Default)
			}
			if p.UnitKind != "" {
				line += fmt.Sprintf("  [unit kind: %s]", p.UnitKind)
			}
			if p.ShortFlag != "" {
				line += fmt.Sprintf("  [-%s]", p.ShortFlag)
			}
			sb.WriteString(line + "\n")
		}
	}

	if d.def.SupportsDryRun {
		sb.WriteString("\n  --dry-run executes the command and rolls back the transaction\n")
	}

	if len(d.def.Examples) > 0 {
		sb.WriteString("\nExamples:\n")
		for _, ex := range d.def.Examples {
			fmt.Fprintf(&sb, "  %s\n", ex)
		}
	}

	return sb.String()
}

// buildUsage constructs a usage string from the schema's parameters.
// Mirrors C# DynamicCommand.BuildUsage.
func (d *DynamicCommand) buildUsage() string {
	var parts []string
	parts = append(parts, d.def.Name)

	for _, p := range d.def.Parameters {
		if p.Required {
			parts = append(parts, fmt.Sprintf("--%s <%s>", p.Name, p.Type))
		}
	}
	for _, p := range d.def.Parameters {
		if !p.Required {
			parts = append(parts, fmt.Sprintf("[--%s <%s>]", p.Name, p.Type))
		}
	}
	if d.def.SupportsDryRun {
		parts = append(parts, "[--dry-run]")
	}
	return strings.Join(parts, " ")
}

// coerce parses flag text with the same grammars the validator enforces,
// so a spelling either side accepts behaves the same; anything the grammar
// refuses stays a string for the validator to refuse by name.
func coerce(value, typ string) interface{} {
	switch typ {
	case "int":
		if n, ok := parseIntValue(value); ok {
			return int(n)
		}
		return value
	case "double":
		if f, ok := parseDoubleValue(value); ok {
			return f
		}
		return value
	case "bool":
		if b, ok := parseBoolValue(value); ok {
			return b
		}
		return value
	case "int[]":
		arr := make([]interface{}, 0)
		for _, part := range strings.Split(value, ",") {
			part = strings.TrimSpace(part)
			if n, ok := parseIntValue(part); ok {
				arr = append(arr, int(n))
			} else {
				arr = append(arr, part)
			}
		}
		return arr
	case "string[]":
		var arr []string
		for _, part := range strings.Split(value, ",") {
			arr = append(arr, strings.TrimSpace(part))
		}
		return arr
	case "double[]":
		arr := make([]interface{}, 0)
		for _, part := range strings.Split(value, ",") {
			part = strings.TrimSpace(part)
			if f, ok := parseDoubleValue(part); ok {
				arr = append(arr, f)
			} else {
				arr = append(arr, part)
			}
		}
		return arr
	case "bool[]":
		arr := make([]interface{}, 0)
		for _, part := range strings.Split(value, ",") {
			part = strings.TrimSpace(part)
			if b, ok := parseBoolValue(part); ok {
				arr = append(arr, b)
			} else {
				arr = append(arr, part)
			}
		}
		return arr
	default:
		return value
	}
}
