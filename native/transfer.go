package library

import (
	"archive/zip"
	"bytes"
	"encoding/json"
	"errors"
	"io"
	"io/fs"
	"maps"
	"net/url"
	"os"
	"path/filepath"
	"slices"
	"strings"

	"github.com/pelletier/go-toml/v2"
	"github.com/yetone/magpie/internal/redact"
)

// Scans expose only inventory. An explicit preview returns the selected ZIP in memory.
type desktopRow struct {
	Kind, Name, Source string
	Saved, Conflict    bool
}
type desktopResult struct {
	Rows          []desktopRow
	Done, Skipped int
}
type desktopRequest struct {
	Action, File string
	Keys         []string
}
type desktopItem struct {
	desktopRow
	folder string
	server *Server
	agent  *Subagent
	files  map[string][]byte
}

func (r desktopRow) key() string { return r.Kind + ":" + r.Name }

const (
	fileLimit  = 8 << 20
	totalLimit = 96 << 20
	entryLimit = 5000
)

var invalidPack = errors.New("invalid resource pack")

func MobiusTransfer(input []byte) ([]byte, error) {
	var req desktopRequest
	if err := json.Unmarshal(input, &req); err != nil {
		return nil, err
	}
	var result desktopResult
	var items []*desktopItem
	if req.Action == "restore" {
		pack, err := readDesktopPack(req.File)
		if err != nil {
			return nil, err
		}
		items = pack
	} else {
		l, err := loadLocked()
		if err != nil {
			return nil, err
		}
		all := desktopInventory(l)
		if req.Action == "scan" {
			result.Rows = make([]desktopRow, 0, len(all))
			for _, i := range all {
				result.Rows = append(result.Rows, i.desktopRow)
			}
			return json.Marshal(result)
		}
		wanted := make(map[string]bool)
		for _, key := range req.Keys {
			wanted[key] = true
		}
		result.Skipped = len(wanted)
		for _, item := range all {
			if !wanted[item.key()] || item.Conflict || (item.Saved && req.Action == "import") {
				continue
			}
			delete(wanted, item.key())
			items = append(items, item)
			result.Skipped--
		}
	}
	switch req.Action {
	case "preview":
		if len(items) == 0 || result.Skipped != 0 {
			return nil, invalidPack
		}
		var snapshot bytes.Buffer
		if err := encodeDesktopPack(&snapshot, items); err != nil {
			return nil, err
		}
		return snapshot.Bytes(), nil
	case "export":
		if len(items) == 0 {
			return nil, invalidPack
		}
		if err := writeDesktopPack(req.File, items); err != nil {
			return nil, err
		}
		result.Done = len(items)
	case "import", "restore":
		if err := addDesktopItems(items, &result); err != nil {
			return nil, err
		}
	default:
		return nil, invalidPack
	}
	return json.Marshal(result)
}

func desktopInventory(l *Library) []*desktopItem {
	rows := []*desktopItem{}
	byKey := map[string]*desktopItem{}
	add := func(item *desktopItem) {
		k := strings.ToLower(item.key())
		if old := byKey[k]; old != nil {
			if !old.Saved && (old.agent == nil || item.agent == nil || old.agent.Prompt != item.agent.Prompt || old.agent.Description != item.agent.Description) {
				old.Conflict = true
			}
			return
		}
		byKey[k] = item
		rows = append(rows, item)
	}
	saved := func(kind, name string) desktopRow {
		return desktopRow{Kind: kind, Name: name, Source: "资源库", Saved: true}
	}
	for _, s := range l.Skills {
		if s.Bundle == "" {
			add(&desktopItem{desktopRow: saved("技能", s.Name), folder: skillDir(s.Name)})
		}
	}
	for _, s := range l.MCP {
		if s.Bundle == "" && s.Plugin == "" && s.Bridge == "" {
			add(&desktopItem{desktopRow: saved("MCP", s.Name), server: s})
		}
	}
	for _, s := range l.Subagents {
		if s.Bundle == "" {
			add(&desktopItem{desktopRow: saved("子代理", s.Name), agent: s})
		}
	}
	for _, f := range foundSkills(l) {
		sources := slices.Concat(f.Agents, f.Copies, f.Others)
		if f.Shared != "" {
			sources = append(sources, ".agents")
		}
		if f.Library != "" {
			sources = append(sources, "资源目录")
		}
		row := desktopRow{Kind: "技能", Name: f.Name, Source: strings.Join(sources, " · "), Conflict: len(f.Others) > 0}
		add(&desktopItem{desktopRow: row, folder: f.real})
	}
	targets := Targets()
	for _, f := range foundServersOf(l, targets) {
		if f.Own {
			continue
		}
		sources := slices.Concat(f.Server.Agents, f.Others)
		row := desktopRow{Kind: "MCP", Name: f.Server.Name, Source: strings.Join(sources, " · "), Conflict: len(f.Others) > 0}
		add(&desktopItem{desktopRow: row, server: f.Server})
	}
	dirs := map[string]string{filepath.Join(claudeDir(), "agents"): "claude", filepath.Join(codexDir(), "agents"): "codex", filepath.Join(home(), ".config", "opencode", "agents"): "opencode"}
	for _, target := range targets {
		if target.Agent.WSL != "" {
			continue
		}
		if spec, _ := subagentSpecOf(target); spec != nil && spec.dir != "" {
			dirs[spec.dir] = target.Agent.ID
		}
	}
	for dir, source := range dirs {
		entries, _ := os.ReadDir(dir)
		for _, entry := range entries {
			info, err := entry.Info()
			if err != nil || !info.Mode().IsRegular() || info.Size() > maxSubagentFile {
				continue
			}
			p := filepath.Join(dir, entry.Name())
			var agent *Subagent
			switch strings.ToLower(filepath.Ext(p)) {
			case ".md":
				agent, _ = readSubagentAt(p)
			case ".toml":
				var role struct{ Name, Description, Model, Developer_instructions, Model_reasoning_effort string }
				b, err := os.ReadFile(p)
				if err != nil || toml.Unmarshal(b, &role) != nil {
					continue
				}
				if role.Name == "" {
					role.Name = strings.TrimSuffix(entry.Name(), filepath.Ext(p))
				}
				agent = &Subagent{Name: role.Name, Description: role.Description, Prompt: role.Developer_instructions, Model: role.Model, Effort: role.Model_reasoning_effort}
			}
			if agent != nil && agent.check() == nil {
				add(&desktopItem{desktopRow: desktopRow{Kind: "子代理", Name: agent.Name, Source: source}, agent: agent})
			}
		}
	}
	return rows
}

func packPath(rel string) bool {
	if !localFile(rel) || strings.ContainsAny(rel, "\\:") {
		return false
	}
	for _, part := range strings.Split(rel, "/") {
		n := strings.ToLower(part)
		if n == "" || n == "." || strings.TrimRight(n, ". ") != n || n == ".git" || n == "node_modules" || n == ".venv" || n == "__pycache__" || n == ".env" || strings.HasPrefix(n, ".env.") || n == ".npmrc" || strings.HasSuffix(n, ".pem") || strings.HasSuffix(n, ".key") {
			return false
		}
	}
	return true
}
func (item *desktopItem) skillFiles(left *int64) error {
	if item.files != nil {
		return nil
	}
	files := map[string][]byte{}
	err := filepath.WalkDir(item.folder, func(p string, d fs.DirEntry, err error) error {
		if err != nil {
			return err
		}
		rel, err := filepath.Rel(item.folder, p)
		if err != nil {
			return err
		}
		if rel == "." {
			return nil
		}
		rel = filepath.ToSlash(rel)
		if !packPath(rel) {
			if d.IsDir() {
				return filepath.SkipDir
			}
			return nil
		}
		info, err := d.Info()
		if err != nil {
			return err
		}
		if linkEntry(info) {
			if d.IsDir() {
				return filepath.SkipDir
			}
			return nil
		}
		if !info.Mode().IsRegular() {
			return nil
		}
		if info.Size() > fileLimit || info.Size() > *left || len(files) >= entryLimit {
			return invalidPack
		}
		f, err := os.Open(p)
		if err != nil {
			return err
		}
		defer f.Close()
		b, err := io.ReadAll(io.LimitReader(f, fileLimit+1))
		if err != nil || len(b) > fileLimit || int64(len(b)) > *left {
			return invalidPack
		}
		*left -= int64(len(b))
		if strings.EqualFold(rel, "SKILL.md") {
			rel = "SKILL.md"
		}
		files[rel] = b
		return nil
	})
	if err != nil || len(files["SKILL.md"]) == 0 {
		return invalidPack
	}
	item.files = files
	return nil
}

// A portable pack contains definitions and files, never client assignments.
type mobiusPackManifest struct {
	Format    string
	Skills    []string
	MCP       []*Server
	Subagents []*Subagent
}

func portableServer(s *Server) *Server {
	c := &Server{Name: s.Name, Transport: s.Transport, Command: s.Command, Args: slices.Clone(s.Args), URL: s.URL, Env: map[string]string{}, Headers: map[string]string{}}
	for k := range s.Env {
		c.Env[k] = ""
	}
	for k := range s.Headers {
		c.Headers[k] = ""
	}
	if u, err := url.Parse(c.URL); err == nil && c.URL != "" {
		u.User = nil
		u.RawQuery = ""
		u.Fragment = ""
		c.URL = u.String()
	}
	for i, arg := range c.Args {
		c.Args[i] = redact.Scrub(arg)
	}
	return c
}
func portableAgent(a *Subagent) *Subagent {
	return &Subagent{Name: a.Name, Description: a.Description, Prompt: a.Prompt, Model: a.Model, Effort: a.Effort, Skills: a.Skills, MCP: a.MCP}
}
func writeDesktopPack(path string, items []*desktopItem) error {
	f, err := os.CreateTemp(filepath.Dir(path), ".mobius-*.tmp")
	if err != nil {
		return err
	}
	defer os.Remove(f.Name())
	defer f.Close()
	if err := encodeDesktopPack(f, items); err != nil {
		return err
	}
	if err := f.Close(); err != nil {
		return err
	}
	return os.Rename(f.Name(), path)
}

func encodeDesktopPack(output io.Writer, items []*desktopItem) error {
	z := zip.NewWriter(output)
	var count int
	left := int64(totalLimit)
	put := func(name string, b []byte) error {
		count++
		if count > entryLimit || len(b) > fileLimit {
			return invalidPack
		}
		w, err := z.Create(name)
		if err != nil {
			return err
		}
		_, err = w.Write(b)
		return err
	}
	manifest := mobiusPackManifest{Format: "Mobius.Resources/1"}
	slices.SortFunc(items, func(a, b *desktopItem) int { return strings.Compare(a.key(), b.key()) })
	for _, item := range items {
		switch item.Kind {
		case "MCP":
			manifest.MCP = append(manifest.MCP, portableServer(item.server))
		case "子代理":
			manifest.Subagents = append(manifest.Subagents, portableAgent(item.agent))
		case "技能":
			if !packPath(item.Name) || item.skillFiles(&left) != nil {
				return invalidPack
			}
			manifest.Skills = append(manifest.Skills, item.Name)
			for _, rel := range slices.Sorted(maps.Keys(item.files)) {
				if err := put("skills/"+item.Name+"/"+rel, item.files[rel]); err != nil {
					return err
				}
			}
		}
	}
	b, err := json.MarshalIndent(manifest, "", "  ")
	if err != nil || int64(len(b)) > left {
		return invalidPack
	}
	if err := put("mobius.json", b); err != nil {
		return err
	}
	return z.Close()
}

func readDesktopPack(path string) ([]*desktopItem, error) {
	z, err := zip.OpenReader(path)
	if err != nil {
		return nil, err
	}
	defer z.Close()
	if len(z.File) > entryLimit {
		return nil, invalidPack
	}
	left := int64(totalLimit)
	seen := map[string]bool{}
	files := map[string]map[string][]byte{}
	var m mobiusPackManifest
	for _, f := range z.File {
		k := strings.ToLower(f.Name)
		if !packPath(f.Name) || seen[k] || !f.Mode().IsRegular() || f.UncompressedSize64 > fileLimit || int64(f.UncompressedSize64) > left {
			return nil, invalidPack
		}
		seen[k] = true
		r, err := f.Open()
		if err != nil {
			return nil, err
		}
		b, err := io.ReadAll(io.LimitReader(r, fileLimit+1))
		r.Close()
		if err != nil || uint64(len(b)) != f.UncompressedSize64 {
			return nil, invalidPack
		}
		left -= int64(len(b))
		if f.Name == "mobius.json" {
			if err := json.Unmarshal(b, &m); err != nil {
				return nil, err
			}
			continue
		}
		parts := strings.SplitN(f.Name, "/", 3)
		if len(parts) != 3 || parts[0] != "skills" {
			return nil, invalidPack
		}
		if files[parts[1]] == nil {
			files[parts[1]] = map[string][]byte{}
		}
		files[parts[1]][parts[2]] = b
	}
	if m.Format != "Mobius.Resources/1" || len(m.Skills) != len(files) {
		return nil, invalidPack
	}
	var items []*desktopItem
	for _, name := range m.Skills {
		if !packPath(name) || checkName("skill", name) != nil || len(files[name]["SKILL.md"]) == 0 {
			return nil, invalidPack
		}
		items = append(items, &desktopItem{desktopRow: desktopRow{Kind: "技能", Name: name}, files: files[name]})
		delete(files, name)
	}
	for _, s := range m.MCP {
		if s == nil {
			return nil, invalidPack
		}
		server := portableServer(s)
		server.Hidden = true
		if server.check() != nil {
			return nil, invalidPack
		}
		items = append(items, &desktopItem{desktopRow: desktopRow{Kind: "MCP", Name: server.Name}, server: server})
	}
	for _, a := range m.Subagents {
		if a == nil {
			return nil, invalidPack
		}
		agent := portableAgent(a)
		if agent.check() != nil {
			return nil, invalidPack
		}
		items = append(items, &desktopItem{desktopRow: desktopRow{Kind: "子代理", Name: agent.Name}, agent: agent})
	}
	if len(items) == 0 || len(items) > entryLimit {
		return nil, invalidPack
	}
	return items, nil
}

// Stage files before taking the library lock. Commit the new index once, keeping
// existing rows, agent assignments and client configuration intact.
func addDesktopItems(items []*desktopItem, result *desktopResult) error {
	if len(items) == 0 {
		return nil
	}
	if err := os.MkdirAll(Dir(), 0755); err != nil {
		return err
	}
	stage, err := os.MkdirTemp(Dir(), ".mobius-")
	if err != nil {
		return err
	}
	defer os.RemoveAll(stage)
	left := int64(totalLimit)
	staged := map[*desktopItem]string{}
	valid := []*desktopItem{}
	for _, item := range items {
		switch item.Kind {
		case "技能":
			if checkName("skill", item.Name) != nil || !packPath(item.Name) {
				return invalidPack
			}
			if item.folder == "" || !strings.EqualFold(item.folder, skillDir(item.Name)) {
				if item.skillFiles(&left) != nil {
					result.Skipped++
					continue
				}
				dir, err := os.MkdirTemp(stage, "skill-")
				if err != nil {
					return err
				}
				if err := writeSkill(dir, &CarriedSkill{Files: item.files}); err != nil {
					return err
				}
				staged[item] = dir
			}
		case "MCP":
			item.server.Agents = nil
			item.server.Hidden = true
			if item.server.check() != nil {
				result.Skipped++
				continue
			}
		case "子代理":
			item.agent.Agents = nil
		}
		valid = append(valid, item)
	}
	mu.Lock()
	defer mu.Unlock()
	l, err := load()
	if err != nil {
		return err
	}
	existing := map[string]bool{}
	for _, s := range l.Skills {
		existing[strings.ToLower("技能:"+s.Name)] = true
	}
	for _, s := range l.MCP {
		existing[strings.ToLower("MCP:"+s.Name)] = true
	}
	for _, s := range l.Subagents {
		existing[strings.ToLower("子代理:"+s.Name)] = true
	}
	var installed []string
	committed := false
	defer func() {
		if !committed {
			for _, dir := range installed {
				os.RemoveAll(dir)
			}
		}
	}()
	for _, item := range valid {
		k := strings.ToLower(item.key())
		if existing[k] {
			result.Skipped++
			continue
		}
		switch item.Kind {
		case "技能":
			if dir := staged[item]; dir != "" {
				if err := os.MkdirAll(skillsDir(), 0755); err != nil {
					return err
				}
				dest := skillDir(item.Name)
				if _, err := os.Lstat(dest); !os.IsNotExist(err) {
					result.Skipped++
					continue
				}
				if err := os.Rename(dir, dest); err != nil {
					return err
				}
				installed = append(installed, dest)
			}
			l.Skills = append(l.Skills, &Skill{Name: item.Name})
		case "MCP":
			l.MCP = append(l.MCP, item.server)
		case "子代理":
			l.Subagents = append(l.Subagents, item.agent)
		}
		existing[k] = true
		result.Done++
	}
	if result.Done > 0 {
		if err := l.save(); err != nil {
			return err
		}
	}
	committed = true
	return nil
}
