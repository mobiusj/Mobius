package gateway

import (
	"net"
	"net/http/httptest"
	"os"
	"os/exec"
	"testing"
	"testing/synctest"
	"time"

	"github.com/yetone/magpie/internal/proc"
	"github.com/yetone/magpie/internal/provider"
)

// A stalled desktop does not poll or release the launch. Exercise the gateway
// registration, actual loopback process identity and observable tool receipt.
func TestMobiusContextWindow(t *testing.T) {
	if address := os.Getenv("MOBIUS_TEST_LOOPBACK"); address != "" {
		conn, err := net.Dial("tcp4", "127.0.0.1:"+address)
		if err != nil {
			t.Fatal(err)
		}
		defer conn.Close()
		conn.SetDeadline(time.Now().Add(10 * time.Second))
		conn.Read(make([]byte, 1))
		return
	}
	listener, err := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatal(err)
	}
	defer listener.Close()
	client := exec.Command(os.Args[0], "-test.run=^TestMobiusContextWindow$")
	_, port, _ := net.SplitHostPort(listener.Addr().String())
	client.Env = append(os.Environ(), "MOBIUS_TEST_LOOPBACK="+port)
	if err := client.Start(); err != nil {
		t.Fatal(err)
	}
	defer client.Wait()
	listener.SetDeadline(time.Now().Add(5 * time.Second))
	server, err := listener.Accept()
	if err != nil {
		t.Fatal(err)
	}
	defer server.Close()
	birth, err := proc.Started(client.Process.Pid)
	if err != nil {
		t.Fatal(err)
	}
	launch := MobiusLaunch{PID: client.Process.Pid, Birth: birth.UnixNano() / 100, Client: "claude", ID: "launch", Session: "simulated", ObserveContext: true}
	r := httptest.NewRequest("POST", "/v1/messages", nil)
	r.RemoteAddr = server.RemoteAddr().String()
	r.Header.Set("X-Claude-Code-Session-Id", launch.Session)
	r = r.WithContext(callerConn(r.Context(), server))
	const result = `{"tools":[{"name":"demo"}],"messages":[{"role":"assistant","content":[{"type":"tool_use","id":"use","name":"mcp__context7__query-docs"}]},{"role":"user","content":[{"type":"tool_result","tool_use_id":"use","content":"ok"}]}]}`
	const reply = `data: {"type":"message_start"}

data: {"type":"content_block_start","content_block":{"type":"tool_use","id":"use","name":"mcp__context7__query-docs"}}

data: {"type":"message_delta","delta":{"stop_reason":"tool_use"}}

data: {"type":"message_stop"}

`
	t.Run("retry during attribution", func(t *testing.T) {
		synctest.Test(t, func(t *testing.T) {
			MobiusObserve("observe", launch)
			call := Call{Agent: "claude", From: provider.Anthropic, Time: time.Now()}
			time.Sleep(time.Millisecond)
			MobiusObserve("release", launch)
			retry := launch
			retry.ID = "retry"
			MobiusObserve("observe", retry)
			defer MobiusObserve("release", retry)
			// The gateway timestamps a request before checking the loopback owner.
			projectCall(r, call, sessionMetadata{}, []byte(result))
			if !MobiusObserve("evidence", retry).(projectReply).Started.IsZero() {
				t.Fatal("an earlier request claimed the retry registration")
			}
			time.Sleep(time.Millisecond)
			call.Time = time.Now()
			projectCall(r, call, sessionMetadata{}, []byte(result))
			if !MobiusObserve("evidence", retry).(projectReply).Started.Equal(call.Time) {
				t.Fatal("first request of retry missing")
			}
		})
	})
	for _, tc := range []struct {
		name            string
		elapsed, queued time.Duration
		accepted        bool
	}{
		{"at deadline", 5 * time.Minute, 0, true},
		{"after deadline", 5*time.Minute + time.Nanosecond, 0, false},
		{"queued across deadline", 4 * time.Minute, 2 * time.Minute, false},
	} {
		t.Run(tc.name, func(t *testing.T) {
			synctest.Test(t, func(t *testing.T) {
				MobiusObserve("observe", launch)
				defer MobiusObserve("release", launch)
				call := Call{Agent: "claude", From: provider.Anthropic, To: provider.Anthropic, Status: 200, Time: time.Now(), ResponseBody: reply}
				first := projectCall(r, call, sessionMetadata{}, []byte(result))
				first.finish(call, provider.Provider{}, 0, 1, projectTrace{})
				if !MobiusObserve("evidence", launch).(projectReply).ContextPending {
					t.Fatal("missing pending tool observation")
				}
				time.Sleep(tc.elapsed)
				call.Time = time.Now()
				time.Sleep(tc.queued)
				projectCall(r, call, sessionMetadata{}, []byte(result))
				evidence := MobiusObserve("evidence", launch).(projectReply)
				if evidence.ContextPending || (evidence.ContextEnded != nil) != tc.accepted {
					t.Fatalf("pending=%v accepted=%v", evidence.ContextPending, evidence.ContextEnded != nil)
				}
			})
		})
	}
}
