package fingerprint

import (
	"regexp"
	"testing"
)

func TestDeriveIsStableAndDistinct(t *testing.T) {
	params := map[string]interface{}{"start_x": 0, "start_y": 0, "name": "wall"}
	first, err := Derive("step-1", "create_wall", params)
	if err != nil {
		t.Fatal(err)
	}
	again, err := Derive("step-1", "create_wall", map[string]interface{}{"name": "wall", "start_y": 0, "start_x": 0})
	if err != nil {
		t.Fatal(err)
	}
	if first != again {
		t.Fatalf("key order changed the id: %q vs %q", first, again)
	}

	other, err := Derive("step-2", "create_wall", params)
	if err != nil {
		t.Fatal(err)
	}
	if other == first {
		t.Fatal("a different key produced the same id")
	}
	renamed, err := Derive("step-1", "create_walls", params)
	if err != nil {
		t.Fatal(err)
	}
	if renamed == first {
		t.Fatal("a different command produced the same id")
	}
	changed, err := Derive("step-1", "create_wall", map[string]interface{}{"start_x": 1, "start_y": 0, "name": "wall"})
	if err != nil {
		t.Fatal(err)
	}
	if changed == first {
		t.Fatal("a different parameter produced the same id")
	}
	withDefault, err := Derive("step-1", "create_wall", nil)
	if err != nil {
		t.Fatal(err)
	}
	if withDefault == first {
		t.Fatal("nil parameters produced the id of a parameterized step")
	}
}

func TestDeriveShape(t *testing.T) {
	id, err := Derive("key", "get_elements", map[string]interface{}{"category": "OST_Walls"})
	if err != nil {
		t.Fatal(err)
	}
	if len(id) != IDLength {
		t.Fatalf("id %q has %d characters, want %d", id, len(id), IDLength)
	}
	if !regexp.MustCompile(`^[0-9a-f]+$`).MatchString(id) {
		t.Fatalf("id %q is not lowercase hex", id)
	}
}

func TestDeriveRefusesEmptyInput(t *testing.T) {
	if _, err := Derive("", "ping", nil); err == nil {
		t.Fatal("an empty key was accepted")
	}
	if _, err := Derive("key", "", nil); err == nil {
		t.Fatal("an empty command was accepted")
	}
	if _, err := Derive("key", "ping", make(chan int)); err == nil {
		t.Fatal("an unserializable parameter was accepted")
	}
}
