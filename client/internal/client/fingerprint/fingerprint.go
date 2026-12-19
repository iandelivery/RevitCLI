// Package fingerprint derives the request id of a logical step from a
// stable key, so a re-run of the same step replays the bridge's task
// instead of running twice.
package fingerprint

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
)

// IDLength is the length of the request ids the bridge mints itself:
// eight lowercase hex characters.
const IDLength = 8

// Derive returns the request id of a logical step: the SHA-256 of the key,
// the command name, the canonical JSON of the parameters (object keys
// sorted) and the canonical JSON of the top-level request fields, such as
// units, expected_document or a raw payload's dry_run, as lowercase hex
// cut to IDLength characters. The same input always yields the same id,
// and a changed field yields another one, so a request that means
// something else never replays the first task.
func Derive(key, command string, parameters interface{}, topLevel map[string]interface{}) (string, error) {
	if key == "" {
		return "", fmt.Errorf("fingerprint key must not be empty")
	}
	if command == "" {
		return "", fmt.Errorf("command name must not be empty")
	}
	params, err := canonical(parameters)
	if err != nil {
		return "", fmt.Errorf("cannot serialize the parameters of %s: %w", command, err)
	}
	fields, err := canonical(topLevel)
	if err != nil {
		return "", fmt.Errorf("cannot serialize the request fields of %s: %w", command, err)
	}
	h := sha256.New()
	fmt.Fprintf(h, "%s\n%s\n", key, command)
	h.Write(params)
	h.Write([]byte("\n"))
	h.Write(fields)
	return hex.EncodeToString(h.Sum(nil))[:IDLength], nil
}

func canonical(parameters interface{}) ([]byte, error) {
	if parameters == nil {
		return []byte("null"), nil
	}
	return json.Marshal(parameters)
}
