package gateway

import (
	"net/http"
	"sync"
)

// Count the entire HTTP handler lifetime, including requests still reading
// their body. Both listeners use Front, including the management page port.
var admission struct {
	sync.Mutex
	active  int
	blocked bool
}

func mobiusAdmission(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		admission.Lock()
		if admission.blocked {
			admission.Unlock()
			http.Error(w, "Mobius gateway paused", http.StatusServiceUnavailable)
			return
		}
		admission.active++
		admission.Unlock()
		defer func() {
			admission.Lock()
			admission.active--
			admission.Unlock()
		}()
		next.ServeHTTP(w, r)
	})
}

func MobiusAdmission(action string) (int, bool) {
	admission.Lock()
	defer admission.Unlock()
	switch action {
	case "gateway-drain", "gateway-hold":
		admission.blocked = true
	case "gateway-cancel", "gateway-resume":
		admission.blocked = false
	}
	return admission.active, admission.blocked
}
