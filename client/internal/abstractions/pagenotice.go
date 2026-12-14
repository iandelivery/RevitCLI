package abstractions

import (
	"fmt"
	"io"
)

// PageNotice writes the next-page hint to w when a paged command response
// reports has_more. v is the command response object, whose data holds
// has_more, offset and count. Anything else prints nothing.
func PageNotice(w io.Writer, v interface{}) {
	r, _ := v.(map[string]interface{})
	d, _ := r["data"].(map[string]interface{})
	if more, _ := d["has_more"].(bool); !more {
		return
	}
	offset, hasOffset := d["offset"].(float64)
	count, hasCount := d["count"].(float64)
	if !hasOffset || !hasCount {
		fmt.Fprintln(w, "has_more: true. Run again with a higher --offset for the next page.")
		return
	}
	fmt.Fprintf(w, "has_more: true. Run again with --offset %d for the next page.\n", int(offset)+int(count))
}
