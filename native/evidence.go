package gateway

import (
	"encoding/json"
	"net/http"
	"net/url"
	"regexp"
	"strings"
	"sync"
	"time"

	"github.com/yetone/magpie/internal/proc"
	"github.com/yetone/magpie/internal/provider"
)

// Only registered desktop launches participate. No identifiers are added to
// a client's traffic, the usage ledger, or the gateway's ordinary diagnostics.
type MobiusLaunch struct {
	PID            int
	Birth          int64
	Client         string
	Session        string
	ID             string
	ObserveContext bool
}

// Times are offsets in milliseconds from the same request origin. Only
// collected for a matched launch, never copied from another global route.
type projectSpan struct {
	Kind       string
	Start, End float64
	Service    string
	Status     int
}

type projectTrace struct {
	Spans     []projectSpan
	SpanCount int
}

func (t *projectTrace) add(kind string, origin, start, end time.Time, service string, status int) {
	if start.Before(origin) || !end.After(start) {
		return
	}
	t.SpanCount++
	if len(t.Spans) < 32 {
		t.Spans = append(t.Spans, projectSpan{kind, float64(start.Sub(origin)) / 1e6, float64(end.Sub(origin)) / 1e6, service, status})
	}
}

func (t *projectTrace) attempt(call Call, target provider.Provider, began, ended time.Time, nt *netTrace) {
	t.add("try", call.Time, began, ended, projectService(target, call.To), call.Status)
	nt.mu.Lock()
	conn := nt.last
	nt.mu.Unlock()
	kind := "connect"
	if conn.reused {
		kind = "reuse"
	}
	t.add(kind, call.Time, conn.getConn, conn.gotConn, "", 0)
}

type projectReply struct {
	projectTrace
	CaptureLimit           int
	Truncated              bool
	Started                time.Time
	Finished               *time.Time
	Status                 int
	Complete               bool
	FirstText, Queue       int64
	Tries                  int
	Service, Model         string
	Masked                 bool
	ContextPending         bool
	ContextEnded           *time.Time
	ContextFailed          bool
	contextID, contextName string
	observeContext         bool
}

type projectWatch struct {
	registered time.Time
	reply      *projectReply
}

var projectCalls = struct {
	sync.Mutex
	active map[MobiusLaunch]*projectWatch
}{active: make(map[MobiusLaunch]*projectWatch)}

func MobiusObserve(action string, launch MobiusLaunch) any {
	projectCalls.Lock()
	defer projectCalls.Unlock()
	switch action {
	case "observe":
		if launch.PID <= 0 || launch.Birth <= 0 || launch.ID == "" {
			return false
		}
		projectCalls.active[launch] = &projectWatch{registered: time.Now()}
	case "release":
		delete(projectCalls.active, launch)
	case "evidence":
		if watch := projectCalls.active[launch]; watch != nil && watch.reply != nil {
			return *watch.reply
		}
		return projectReply{}
	}
	return true
}

func projectCall(r *http.Request, call Call, meta sessionMetadata, body []byte) *projectReply {
	if call.Via != "" || observedKind(call.Agent, call.Kind, body) != "" || subOf(r.Header) != "" || !local(r) {
		return nil
	}
	session := nativeSessionOf(r.Header)
	switch call.Agent {
	case "codex":
		if call.From != provider.Responses || meta.Turn == "" || (meta.Source != "" && meta.Source != "user") || (session == "" && meta.Thread == "") {
			return nil
		}
	case "claude":
		session = r.Header.Get("X-Claude-Code-Session-Id")
		if call.From != provider.Anthropic || session == "" {
			return nil
		}
	default:
		return nil
	}
	c, ok := r.Context().Value(connCallerKey{}).(*connCaller)
	if !ok || !c.server.Addr().Unmap().IsLoopback() {
		return nil
	}
	projectCalls.Lock()
	watching := len(projectCalls.active) > 0
	projectCalls.Unlock()
	if !watching {
		return nil
	}
	pid, err := proc.ConnOwner(c.client, c.server)
	projectCalls.Lock()
	defer projectCalls.Unlock()
	if err != nil {
		return nil
	}
	for launch, watch := range projectCalls.active {
		// Retrying can replace a registration while ConnOwner is in progress.
		if call.Time.Before(watch.registered) {
			continue
		}
		previous := watch.reply
		if launch.PID != pid || launch.Client != call.Agent || previous != nil && !previous.ContextPending {
			continue
		}
		if launch.Client == "claude" && !strings.EqualFold(launch.Session, session) {
			continue
		}
		if launch.Client == "codex" && launch.Session != "" {
			if session != "" && !strings.EqualFold(launch.Session, session) ||
				meta.Thread != "" && !strings.EqualFold(launch.Session, meta.Thread) {
				continue
			}
		}
		birth, err := proc.Started(pid)
		if err != nil || birth.UnixNano()/100 != launch.Birth {
			continue
		}
		if previous != nil {
			// Enforce consent here even when the desktop has stopped polling.
			// Wall time also covers sleep on systems whose monotonic clock pauses.
			deadline := previous.Finished.Add(5 * time.Minute)
			now := time.Now()
			if now.After(deadline) || now.UTC().After(deadline.UTC()) || call.Time.After(deadline) {
				previous.ContextPending = false
				return nil
			}
			if !call.Time.After(*previous.Finished) {
				return nil
			}
			// Only inspect a follow-up from the same verified process and session.
			// Do not hold the registry lock while reading the two final messages.
			projectCalls.Unlock()
			failed, matched := contextResult(body, previous.contextID, previous.contextName)
			projectCalls.Lock()
			if projectCalls.active[launch] == watch && previous.ContextPending && matched {
				previous.ContextPending = false
				ended := call.Time
				previous.ContextEnded = &ended
				previous.ContextFailed = failed
			}
			return nil
		}
		reply := &projectReply{Started: call.Time, observeContext: launch.ObserveContext && launch.Client == "claude"}
		watch.reply = reply
		return reply
	}
	return nil
}

func (reply *projectReply) finish(call Call, target provider.Provider, queued int64, tries int, trace projectTrace) {
	if reply == nil {
		return
	}
	now := time.Now()
	result := projectReply{observeContext: reply.observeContext, Finished: &now, Status: call.Status, FirstText: call.FirstText, Queue: queued, Tries: tries,
		Masked: call.Masked != nil && call.Masked.N > 0, projectTrace: trace, CaptureLimit: callBodyLimit, Truncated: call.ResponseTruncated,
		Service: projectService(target, call.To)}
	if call.Status == 200 && call.To != "" && call.Error == "" && !call.ResponseTruncated && !call.Canceled {
		result.Complete = readProjectReply(&result, call)
		result.ContextPending = result.Complete && result.contextID != ""
	}
	projectCalls.Lock()
	result.Started = reply.Started
	*reply = result
	projectCalls.Unlock()
}

func projectService(target provider.Provider, to provider.Protocol) string {
	if to != "" {
		endpoint, err := url.Parse(target.Base(to))
		if err == nil {
			switch strings.ToLower(endpoint.Hostname()) {
			case "chatgpt.com", "api.openai.com":
				return "OpenAI"
			case "api.anthropic.com":
				return "Anthropic"
			case "generativelanguage.googleapis.com":
				return "Google"
			case "127.0.0.1", "::1", "localhost":
				return "本机服务"
			}
		}
	}
	return ""
}

// Require the protocol's positive final event, even on 200, and parse only
// metadata from the gateway's already bounded response capture.
var publicModel = regexp.MustCompile(`^(gpt-[0-9]|o[134]|claude-(sonnet|opus|haiku)|gemini-[0-9])[a-z0-9.-]{0,25}$`)

var privateModel = regexp.MustCompile(`token|secret|password|api.key|sk-|[a-z0-9]{24}`)

func readProjectReply(result *projectReply, call Call) bool {
	type metadata struct {
		Model, Status string
		StopReason    string `json:"stop_reason"`
		Error         any
	}
	var complete, failed, messageStarted, messageEnded, toolUse bool
	contextCount := 0
	err := readSSE(strings.NewReader(call.ResponseBody), func(name, data string) error {
		if data == "[DONE]" {
			return nil
		}
		var e struct {
			Type              string
			Error             any
			Response, Message metadata
			Delta             json.RawMessage
		}
		if err := json.Unmarshal([]byte(data), &e); err != nil {
			return err
		}
		if name == "error" || e.Error != nil || e.Response.Error != nil {
			failed = true
		}
		switch e.Type {
		case "error", "response.failed", "response.incomplete":
			failed = true
		case "response.completed":
			complete = call.From == provider.Responses && e.Response.Status == "completed"
			result.Model = e.Response.Model
		case "message_start":
			messageStarted = true
			result.Model = e.Message.Model
		case "content_block_start":
			if !result.observeContext || !messageStarted || messageEnded {
				break
			}
			var block struct {
				Content struct{ Type, ID, Name string } `json:"content_block"`
			}
			if json.Unmarshal([]byte(data), &block) == nil && block.Content.Type == "tool_use" {
				switch block.Content.Name {
				case "mcp__context7__resolve-library-id", "mcp__context7__query-docs":
					contextCount++
					if len(block.Content.ID) <= 128 {
						result.contextID, result.contextName = block.Content.ID, block.Content.Name
					}
				}
			}
		case "message_delta":
			var delta metadata
			if err := json.Unmarshal(e.Delta, &delta); err != nil {
				return err
			}
			// message_stop also follows truncation, refusal and paused turns.
			toolUse = delta.StopReason == "tool_use"
			switch delta.StopReason {
			case "end_turn", "stop_sequence", "tool_use":
				messageEnded = messageStarted
			case "":
				messageEnded = false
			default:
				failed = true
			}
		case "message_stop":
			complete = call.From == provider.Anthropic && messageStarted && messageEnded
		}
		return nil
	})
	if !toolUse || contextCount != 1 {
		result.contextID = ""
	}
	if call.Usage.Served != "" {
		result.Model = call.Usage.Served
	}
	if !publicModel.MatchString(result.Model) || privateModel.MatchString(result.Model) {
		result.Model = ""
	}
	return complete && !failed && err == nil
}

// The matching tool_use must be the assistant message immediately preceding
// this user result. A replay buried in earlier conversation history is not evidence.
func contextResult(body []byte, id, name string) (failed, matched bool) {
	var request struct{ Messages []json.RawMessage }
	if len(body) > 4<<20 || decodeJSONFacts(body, &request) != nil || len(request.Messages) < 2 {
		return false, false
	}
	type block struct {
		Type, Name, ID string
		ToolID         string          `json:"tool_use_id"`
		IsError        json.RawMessage `json:"is_error"`
		Content        json.RawMessage
	}
	var assistant, user struct {
		Role    string
		Content []block
	}
	n := len(request.Messages)
	if decodeJSONFacts(request.Messages[n-2], &assistant) != nil || assistant.Role != "assistant" ||
		decodeJSONFacts(request.Messages[n-1], &user) != nil || user.Role != "user" {
		return false, false
	}
	calls := 0
	for _, item := range assistant.Content {
		if item.ID == id {
			if item.Type != "tool_use" || item.Name != name {
				return false, false
			}
			calls++
		}
	}
	if calls != 1 {
		return false, false
	}
	for _, result := range user.Content {
		if result.Type != "tool_result" || result.ToolID != id {
			continue
		}
		if matched {
			return false, false
		}
		switch string(result.IsError) {
		case "true":
			failed, matched = true, true
		case "", "false":
			var text string
			var parts []struct{ Type, Text string }
			if decodeJSONFacts(result.Content, &text) == nil {
				matched = strings.TrimSpace(text) != ""
			} else if decodeJSONFacts(result.Content, &parts) == nil {
				for _, part := range parts {
					if part.Type == "text" && strings.TrimSpace(part.Text) != "" {
						matched = true
						break
					}
				}
			}
			if !matched {
				return false, false
			}
		default:
			return false, false
		}
	}
	return failed, matched
}
