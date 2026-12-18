package library

import (
	"errors"
	"slices"
)

type MobiusItem struct {
	Kind, Name string
	Agents     []string
}

func readAssignments(l *Library) []MobiusItem {
	out := []MobiusItem{}
	add := func(kind, name string, agents []string) {
		out = append(out, MobiusItem{kind, name, append([]string{}, agents...)})
	}
	for _, x := range l.MCP {
		add("MCP", x.Name, x.Agents)
	}
	for _, x := range l.Skills {
		add("技能", x.Name, x.Agents)
	}
	for _, x := range l.Subagents {
		add("子代理", x.Name, x.Agents)
	}
	return out
}
func MobiusItems() ([]MobiusItem, error) {
	mu.Lock()
	defer mu.Unlock()
	l, err := load()
	if err != nil {
		return nil, err
	}
	return readAssignments(l), nil
}

// The pinned changeLocked returns a Result only after its first save.
// A failed comparison has no rollback rights, even if the user's new
// bindings happen to match our proposal.
func MobiusAssign(previous, next []MobiusItem) string {
	var revision uint64
	conflict := errors.New("resource changed")
	write := func(before, after []MobiusItem) (*Result, error) {
		return change(func(l *Library) error {
			// Use the library's lock generation to reject an intervening
			// operation (including a change away and back to the same value).
			if revision != 0 && mu.held != revision+1 {
				return conflict
			}
			revision = mu.held
			items := readAssignments(l)
			if len(items) != len(before) || len(items) != len(after) {
				return conflict
			}
			for i, x := range items {
				y, z := before[i], after[i]
				if x.Kind != y.Kind || x.Kind != z.Kind || x.Name != y.Name || x.Name != z.Name || !slices.Equal(x.Agents, y.Agents) {
					return conflict
				}
			}
			i := 0
			for _, x := range l.MCP {
				x.Agents = after[i].Agents
				i++
			}
			for _, x := range l.Skills {
				x.Agents = after[i].Agents
				i++
			}
			for _, x := range l.Subagents {
				x.Agents = after[i].Agents
				i++
			}
			return nil
		})
	}
	verified := func(expected []MobiusItem) bool {
		mu.Lock()
		defer mu.Unlock()
		if mu.held != revision+1 {
			return false
		}
		l, err := load()
		return err == nil && slices.EqualFunc(readAssignments(l), expected, func(a, b MobiusItem) bool {
			return a.Kind == b.Kind && a.Name == b.Name && slices.Equal(a.Agents, b.Agents)
		})
	}
	result, err := write(previous, next)
	if err == conflict {
		return "conflict"
	}
	if result == nil {
		return "failed"
	}
	if err == nil && len(result.Problems) == 0 {
		if verified(next) {
			return "ok"
		}
		return "partial"
	}
	restored, err := write(next, previous)
	if err == nil && restored != nil && len(restored.Problems) == 0 && verified(previous) {
		return "failed"
	}
	return "partial"
}
