package main

import (
	"bytes"
	"os"
	"path/filepath"
	"slices"
	"testing"

	"github.com/yetone/magpie/internal/library"
)

func TestMobiusAssignmentRace(t *testing.T) {
	home := t.TempDir()
	for _, key := range []string{"USERPROFILE", "HOME", "LOCALAPPDATA", "APPDATA", "XDG_CONFIG_HOME", "CLAUDE_CONFIG_DIR", "PATH"} {
		t.Setenv(key, home)
	}
	codex := filepath.Join(home, ".codex")
	t.Setenv("CODEX_HOME", codex)
	dir := filepath.Join(home, ".config", "mobius")
	for _, folder := range []string{codex, dir} {
		if err := os.MkdirAll(folder, 0700); err != nil {
			t.Fatal(err)
		}
	}
	if err := os.WriteFile(filepath.Join(codex, "config.toml"), []byte("model='gpt-5'\n"), 0600); err != nil {
		t.Fatal(err)
	}
	data := []byte(`{"subagents":[{"name":"lab-agent","description":"review","prompt":"Review the sample"}]}`)
	if err := os.WriteFile(filepath.Join(dir, "library.json"), data, 0600); err != nil {
		t.Fatal(err)
	}
	current, ok := desk(`{"Action":"read"}`).(deskState)
	if !ok || !slices.Contains(current.Clients, "codex") || len(current.Items) != 1 || len(current.Items[0].Agents) != 0 {
		t.Fatal("expected one unassigned resource")
	}
	next := current
	next.Fields = nil
	next.Items = slices.Clone(current.Items)
	next.Items[0].Agents = []string{"codex"}

	path := filepath.Join(codex, "agents", "lab-agent.toml")
	if err := os.MkdirAll(filepath.Dir(path), 0700); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(path, []byte("# user file"), 0600); err != nil {
		t.Fatal(err)
	}
	// The library commits, then reports a client file conflict. Only this
	// operation's new binding should be rolled back.
	status := applyAssignments(current, next)
	final, err := os.ReadFile(path)
	state := desk(`{"Action":"read"}`).(deskState)
	if status != "failed" || err != nil || string(final) != "# user file" || len(state.Items[0].Agents) != 0 {
		t.Fatal("sync failure did not restore the binding and preserve the user's file")
	}
	if err := os.Remove(path); err != nil {
		t.Fatal(err)
	}

	// The resource page commits the same binding between the desktop's
	// initial snapshot and the library lock taken during the desktop apply.
	if result, err := library.SubagentAgentsSet("lab-agent", []string{"codex"}); err != nil || len(result.Problems) != 0 {
		t.Fatal("resource page failed to assign")
	}
	user, err := os.ReadFile(path)
	if err != nil || !bytes.Contains(user, []byte("Review the sample")) {
		t.Fatal("resource page did not install client file")
	}
	status = applyAssignments(current, next)
	final, err = os.ReadFile(path)
	state = desk(`{"Action":"read"}`).(deskState)
	if status != "conflict" || err != nil || !bytes.Equal(final, user) || !slices.Equal(state.Items[0].Agents, []string{"codex"}) {
		t.Fatalf("expected conflict preserving user assignment, got %v, client file present %t, bindings %d", status, err == nil, len(state.Items[0].Agents))
	}
}
