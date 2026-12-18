package gateway

import (
	"net"
	"net/http"
	"strconv"
	"testing"
	"time"

	"github.com/yetone/magpie/internal/settings"
)

// Stand in for a WSL network with a second loopback address. A working
// primary gateway must leave the same port free on the simulated adapter.
func TestMobiusLoopback(t *testing.T) {
	fresh(t)
	fakeWSLNet(t, "::1/128")
	t.Setenv("MAGPIE_ADDR", "")
	addr := freeAddr(t)
	_, port, _ := net.SplitHostPort(addr)
	st := settings.Load()
	st.Port, _ = strconv.Atoi(port)
	if err := settings.Save(st); err != nil {
		t.Fatal(err)
	}
	stop, done, err := listeningOrRefused(t, New())
	if err != nil {
		t.Fatal(err)
	}
	defer func() { stop(); <-done }()
	client := http.Client{Timeout: 5 * time.Second}
	res, err := client.Get("http://" + addr + "/")
	if err != nil {
		t.Fatal(err)
	}
	res.Body.Close()
	ln, err := net.Listen("tcp6", "[::1]:"+port)
	if err != nil {
		t.Fatalf("extra gateway listener on simulated WSL adapter: %v", err)
	}
	ln.Close()
}
