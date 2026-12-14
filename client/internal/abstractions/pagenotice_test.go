package abstractions

import (
	"bytes"
	"strings"
	"testing"
)

func TestPageNotice_HintFromTheDataNumbers(t *testing.T) {
	cases := []struct {
		name string
		v    interface{}
		want string
	}{
		{"cut page", map[string]interface{}{"data": map[string]interface{}{"has_more": true, "offset": float64(10), "count": float64(5)}},
			"has_more: true. Run again with --offset 15 for the next page.\n"},
		{"last page", map[string]interface{}{"data": map[string]interface{}{"has_more": false, "offset": float64(10), "count": float64(5)}}, ""},
		{"no numbers", map[string]interface{}{"data": map[string]interface{}{"has_more": true}},
			"has_more: true. Run again with a higher --offset for the next page.\n"},
		{"no data", map[string]interface{}{"status": "success"}, ""},
		{"not an object", "plain text", ""},
		{"nil", nil, ""},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			var b bytes.Buffer
			PageNotice(&b, tc.v)
			if got := b.String(); got != tc.want {
				t.Fatalf("got %q, want %q", got, tc.want)
			}
		})
	}
}

func TestPageNotice_SingleLine(t *testing.T) {
	var b bytes.Buffer
	PageNotice(&b, map[string]interface{}{"data": map[string]interface{}{"has_more": true, "offset": float64(0), "count": float64(1)}})
	if n := strings.Count(b.String(), "\n"); n != 1 {
		t.Fatalf("want exactly one line, got %d newlines in %q", n, b.String())
	}
}
