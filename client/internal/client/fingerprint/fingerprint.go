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
// the command name and the canonical JSON of the parameters (object keys
// sorted), as lowercase hex cut to IDLength characters. The same input
// always yields the same id.
func Derive(key, command string, parameters interface{}) (string, error) {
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
	h := sha256.New()
	fmt.Fprintf(h, "%s\n%s\n", key, command)
	h.Write(params)
	return hex.EncodeToString(h.Sum(nil))[:IDLength], nil
}

func canonical(parameters interface{}) ([]byte, error) {
	if parameters == nil {
		return []byte("null"), nil
	}
	return json.Marshal(parameters)
}
