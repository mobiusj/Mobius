package main

import "C"
import (
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"github.com/pelletier/go-toml/v2"
	"github.com/pelletier/go-toml/v2/unstable"
	"github.com/yetone/magpie/internal/agent"
	"github.com/yetone/magpie/internal/gateway"
	"github.com/yetone/magpie/internal/groupshare"
	"github.com/yetone/magpie/internal/gui"
	"github.com/yetone/magpie/internal/library"
	"github.com/yetone/magpie/internal/notices"
	"os"
	"slices"
	"strconv"
	"strings"
	"sync"
	"time"
	"unsafe"
)

var lock sync.Mutex
var server *gui.Web

//export MobiusResources
func MobiusResources(request *C.char, out *C.char, capacity C.int) (size C.int) {
	defer func() {
		if recover() != nil {
			size = -1
		}
	}()
	result, err := library.MobiusTransfer([]byte(C.GoString(request)))
	if err != nil || len(result) > int(capacity) {
		return -1
	}
	return C.int(copy(unsafe.Slice((*byte)(unsafe.Pointer(out)), int(capacity)), result))
}

//export MobiusStart
func MobiusStart(out *C.char, capacity C.int) C.int {
	lock.Lock()
	defer lock.Unlock()
	if server == nil {
		// The desktop does not subscribe users to upstream partner feeds.
		if err := os.Setenv("MAGPIE_PARTNERS", "off"); err != nil {
			return 0
		}
		notices.Text = thirdParty
		web, err := gui.StartWeb("127.0.0.1:0", version)
		if err != nil {
			return 0
		}
		server = web
	}
	if len(server.Link) > int(capacity) {
		return 0
	}
	return C.int(copy(unsafe.Slice((*byte)(unsafe.Pointer(out)), int(capacity)), server.Link))
}

//export MobiusPort
func MobiusPort() C.int {
	if gui.ServedGateway() == nil {
		return 0
	}
	p, _ := strconv.Atoi(gateway.Port())
	return C.int(p)
}

//export MobiusPreview
func MobiusPreview(id *C.char) C.int {
	if err := agent.DryRun(C.GoString(id)); err != nil {
		return 1
	}
	return 0
}

type deskState struct {
	Fields   map[string]string
	Items    []library.MobiusItem
	Clients  []string
	Revision string
}

func snapshot() (deskState, error) {
	var s deskState
	agents, err := agent.DetectedKnown()
	if err != nil {
		return s, err
	}
	s.Fields = map[string]string{}
	s.Clients = []string{}
	h := sha256.New()
	for _, a := range agents {
		if !slices.Contains([]string{"codex", "claude", "gemini", "opencode"}, a.ID) {
			continue
		}
		s.Clients = append(s.Clients, a.ID)
		if b, err := os.ReadFile(a.Path); err == nil {
			h.Write(b)
		}
		for k, v := range a.Values() {
			if f := a.Field(k); f != nil && !f.Own && (k == "model" || k == "effort") {
				s.Fields[a.ID+"."+k] = v
			}
		}
	}
	s.Items, err = library.MobiusItems()
	json.NewEncoder(h).Encode(s)
	s.Revision = fmt.Sprintf("%x", h.Sum(nil))
	return s, err
}
func traceSummary() any {
	gw := gui.ServedGateway()
	if gw == nil {
		return nil
	}
	rows := []any{}
	for _, c := range gw.Recent() {
		rows = append(rows, map[string]any{"Time": c.Time.Format(time.RFC3339), "Agent": c.Agent, "Provider": c.Provider, "Model": c.Model, "Code": c.Status, "Ms": c.Millis, "First": c.TTFT, "Tokens": c.Usage.Input + c.Usage.Output, "Retry": c.Fallback != "", "Masked": c.Masked != nil})
		if len(rows) >= 200 {
			break
		}
	}
	return map[string]any{"Active": gw.Busy().Requests, "Rows": rows}
}

var deskMu sync.Mutex

func gatewayClients() any {
	clients := []string{}
	owners := []string{}
	for _, a := range agent.All() {
		if a.Nested {
			continue
		}
		here, known := a.DetectedAnswer()
		if !known {
			return nil
		}
		endpoint := a.MobiusEndpoint()
		if endpoint || here && (a.Wired() || a.Routed != nil && a.Routed()) {
			clients = append(clients, a.Name)
			owners = append(owners, fmt.Sprintf("%s:%s:%t:%s", a.ID, a.Path, endpoint, a.MobiusPeer()))
		}
	}
	slices.Sort(clients)
	slices.Sort(owners)
	identity, _ := json.Marshal(owners)
	return map[string]any{"Clients": clients, "Revision": fmt.Sprintf("%x", sha256.Sum256(identity))}
}

func desk(input string) any {
	var req struct {
		Launch   gateway.MobiusLaunch
		Action   string
		Document []byte
		Shared   []byte
		Root     string
		Endpoint string
		State    deskState
		Port     int
	}
	if json.Unmarshal([]byte(input), &req) != nil {
		return nil
	}
	if req.Action == "version" {
		return version
	}
	if req.Action == "shared-scope" && (req.Root == "gemini" || req.Root == "opencode") {
		a, err := agent.Find(req.Root)
		if err != nil {
			return nil
		}
		return map[string]string{"Path": a.Path, "Owner": a.MobiusSharedOwner()}
	}
	if req.Action == "claude-scope" {
		return agent.MobiusGatewayOwner(req.Endpoint, "")
	}
	if req.Action == "codex-scope" {
		var doc, shared agent.MobiusCodexScope
		if toml.Unmarshal(req.Document, &doc) != nil || len(req.Shared) != 0 && toml.Unmarshal(req.Shared, &shared) != nil {
			return nil
		}
		var trusted bool
		for root, project := range doc.Projects {
			if strings.EqualFold(root, req.Root) {
				trusted = project.Trust_level == "trusted"
				break
			}
		}
		owner := doc.Owner(shared)
		result := map[string]any{"Model": doc.Model, "Owner": owner, "Trusted": trusted}
		result["Effort"] = doc.Effort
		// Use the parser's byte spans so edits leave other sections, comments and newlines intact.
		var parser unstable.Parser
		parser.Reset(req.Document)
		for parser.NextExpression() {
			e := parser.Expression()
			if e.Kind != unstable.KeyValue {
				break
			}
			k := e.Key()
			if !k.Next() {
				continue
			}
			key := k.Node()
			if k.Next() {
				continue
			}
			prefix := ""
			switch string(key.Data) {
			case "model_reasoning_effort":
				prefix = "Effort"
			case "model":
			default:
				continue
			}
			span := e.Value().Raw
			result[prefix+"Key"] = key.Raw.Offset
			result[prefix+"Offset"] = span.Offset
			result[prefix+"Length"] = span.Length
		}
		return result
	}
	if req.Action == "observe" || req.Action == "release" || req.Action == "evidence" {
		return gateway.MobiusObserve(req.Action, req.Launch)
	}
	if req.Action == "gateway-status" || req.Action == "gateway-drain" || req.Action == "gateway-cancel" || req.Action == "gateway-hold" || req.Action == "gateway-resume" {
		gw := gui.ServedGateway()
		port, _ := strconv.Atoi(gateway.Port())
		owned := gw != nil && port > 0 && gw.Addr() == "127.0.0.1:"+strconv.Itoa(port)
		if (req.Action == "gateway-drain" || req.Action == "gateway-resume") && (!owned || port != req.Port) {
			return nil
		}
		active, blocked := gateway.MobiusAdmission(req.Action)
		return map[string]any{"Port": port, "Owned": owned, "Active": active, "Blocked": blocked}
	}
	if req.Action == "gateway-clients" {
		return gatewayClients()
	}
	if req.Action == "trace" {
		return traceSummary()
	}
	if req.Action == "proxy" {
		groupshare.MobiusPort.Store(int32(req.Port))
		return true
	}
	deskMu.Lock()
	defer deskMu.Unlock()
	current, err := snapshot()
	if err != nil {
		return nil
	}
	if req.Action == "read" {
		return current
	}
	next := req.State
	if req.Action != "apply" || next.Revision != current.Revision {
		return "conflict"
	}
	return applyAssignments(current, next)
}

func applyAssignments(current, next deskState) string {
	// The desktop confirms model changes through the scoped journal. This
	// compatibility action only accepts resource membership changes.
	if len(next.Fields) != 0 || len(next.Items) != len(current.Items) {
		return "conflict"
	}
	changed := false
	for i, item := range current.Items {
		wanted := next.Items[i]
		if item.Kind != wanted.Kind || item.Name != wanted.Name {
			return "conflict"
		}
		for _, id := range slices.Concat(item.Agents, wanted.Agents) {
			if slices.Contains(item.Agents, id) == slices.Contains(wanted.Agents, id) {
				continue
			}
			changed = true
			a, err := agent.Find(id)
			if err != nil || !slices.Contains(current.Clients, id) || a.MobiusPeer() != "" {
				return "owner"
			}
		}
	}
	if !changed {
		return "ok"
	}
	return library.MobiusAssign(current.Items, next.Items)
}

//export MobiusDesk
func MobiusDesk(input *C.char, out *C.char, capacity C.int) (size C.int) {
	defer func() {
		if recover() != nil {
			size = -1
		}
	}()
	b, err := json.Marshal(desk(C.GoString(input)))
	if err != nil || len(b) > int(capacity) {
		return -1
	}
	return C.int(copy(unsafe.Slice((*byte)(unsafe.Pointer(out)), int(capacity)), b))
}

//export MobiusStop
func MobiusStop() {
	lock.Lock()
	defer lock.Unlock()
	if server != nil {
		server.Close()
		server = nil
	}
}
