package catalog

import (
	"context"
	"errors"
	"net/http"
	"slices"
	"strings"
)

// ErrPartialList means only some of the provider's enabled keys returned a list.
var ErrPartialList = errors.New("incomplete provider model list")

// Only the desktop refresh carries these exact list endpoints. Each
// provider gets a separate set, even when two share the same origin.
type mobiusEndpointsKey struct{}

func MobiusScope(ctx context.Context, endpoints []string) context.Context {
	return context.WithValue(ctx, mobiusEndpointsKey{}, endpoints)
}

func MobiusReviewed(ctx context.Context) bool {
	return ctx.Value(mobiusEndpointsKey{}) != nil
}

// Use the pinned list reader's own candidates, including /v1 fallbacks.
func MobiusListURLs(base string, anthropic bool) []string {
	return listURLs(strings.TrimRight(strings.TrimSpace(base), "/"), anthropic)
}

func MobiusRequest(req *http.Request) (*http.Response, error) {
	endpoints, ok := req.Context().Value(mobiusEndpointsKey{}).([]string)
	if !ok {
		return http.DefaultClient.Do(req)
	}
	// Only the list readers generate query strings (opaque page cursors).
	// Reviewed URLs cannot include a user-supplied query or fragment.
	u := *req.URL
	u.RawQuery = ""
	if req.Method != http.MethodGet || req.Body != nil || !slices.Contains(endpoints, u.String()) {
		return nil, errors.New("unreviewed model list request")
	}
	client := *http.DefaultClient
	client.CheckRedirect = func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }
	return client.Do(req)
}
