package gui

import (
	"context"
	"crypto/rand"
	"crypto/sha256"
	"encoding/json"
	"net/http"
	"net/url"
	"slices"
	"strings"
	"sync"
	"time"

	"github.com/yetone/magpie/internal/agent"
	"github.com/yetone/magpie/internal/catalog"
	"github.com/yetone/magpie/internal/plugin"
	"github.com/yetone/magpie/internal/provider"
)

// A single pending review per desktop handler. Only the opaque ticket and
// display names/origins leave the engine. Consume the ticket before any I/O.
type catalogReview struct {
	mu      sync.Mutex
	ticket  string
	expires time.Time
	digest  [sha256.Size]byte
}

// provider.All and the local model caches consult plugin.Cached. On a
// cold cache even that read normally launches a plugin host. Share the
// pause across overlapping previews and refreshes, restoring the prior
// policy only when the last one finishes. Explicit plugin actions still run.
var catalogReaders struct {
	sync.Mutex
	active     int
	background bool
}

func pausePluginListing() func() {
	catalogReaders.Lock()
	if catalogReaders.active == 0 {
		catalogReaders.background = plugin.ListInBackground(false)
	}
	catalogReaders.active++
	catalogReaders.Unlock()
	return func() {
		catalogReaders.Lock()
		defer catalogReaders.Unlock()
		catalogReaders.active--
		if catalogReaders.active == 0 {
			plugin.ListInBackground(catalogReaders.background)
		}
	}
}

type catalogRecipient struct {
	provider  provider.Provider
	endpoints []string
}

func catalogRecipients() ([]catalogRecipient, [sha256.Size]byte, error) {
	// A page can hold provider data across reads. Invalidate that cache even
	// when the edit came from outside Mobius, including same-size replacements.
	provider.Changed()
	if err := provider.FileError(); err != nil {
		return nil, [sha256.Size]byte{}, err
	}
	all := provider.All()
	selected := make([]catalogRecipient, 0, len(all))
	hash := sha256.New()
	enc := json.NewEncoder(hash)
	for _, p := range all {
		endpoints := catalogEndpoints(p)
		// Account is excluded from Provider's JSON. Include its identity along
		// with all endpoint, key and header settings in the private digest.
		if err := enc.Encode([]any{p, p.Account, endpoints}); err != nil {
			return nil, [sha256.Size]byte{}, err
		}
		if len(endpoints) > 0 {
			selected = append(selected, catalogRecipient{p, endpoints})
		}
	}
	return selected, [sha256.Size]byte(hash.Sum(nil)), nil
}

// Only accept providers whose entire fetch goes through the pinned HTTP
// list readers. In particular ListAsks excludes accounts (including plugins),
// and a mixed decision provider can trigger an additional System One query.
func catalogEndpoints(p provider.Provider) []string {
	if p.Off || p.Account != nil || p.Decides() || !p.ListAsks() || !p.Ready() {
		return nil
	}
	if p.IsRemoteMagpie() || p.IsCline() || p.IsKilo() || p.IsAzure() || p.IsVertex() || p.IsBedrock() || p.PlansMixed() {
		return nil
	}
	if len(p.Addresses) != 0 || len(p.Resolve) != 0 || p.Socket != "" {
		return nil
	}
	var endpoints []string
	if override := strings.TrimSpace(p.ModelsURL); override != "" {
		endpoints = append(endpoints, override)
	} else {
		for _, protocol := range p.Speaks() {
			base := p.Base(protocol)
			switch protocol {
			case provider.Chat, provider.Responses, "anthropic":
				endpoints = append(endpoints, catalog.MobiusListURLs(base, protocol == "anthropic")...)
			case provider.Gemini:
				endpoints = append(endpoints, strings.TrimRight(base, "/")+"/models")
			default:
				return nil
			}
		}
	}
	for _, endpoint := range endpoints {
		u, err := url.Parse(endpoint)
		if err != nil || (u.Scheme != "https" && u.Scheme != "http") || u.Hostname() == "" ||
			u.User != nil || u.RawQuery != "" || u.ForceQuery || u.Fragment != "" || !strings.HasSuffix(u.Path, "/models") || u.String() != endpoint {
			return nil
		}
	}
	return endpoints
}

// Return just the refreshed rows. The usual page reload would start
// background account discovery, upstream status and exchange-rate lookups.
func refreshCatalogLists(ctx context.Context, recipients []catalogRecipient, approved [sha256.Size]byte) ([]providerJSON, int, bool) {
	// Live caches are keyed by ID alone. Keep the responses in memory until
	// every request has settled and the approved addresses still match.
	pending := make(map[string]func() error)
	partial := 0
	for _, recipient := range recipients {
		if ctx.Err() != nil {
			return nil, 0, false
		}
		c, cancel := context.WithTimeout(ctx, 8*time.Second)
		err := recipient.provider.MobiusList(catalog.MobiusScope(c, recipient.endpoints),
			func(id, base string, models []catalog.Model, sides map[string][]catalog.Model) error {
				pending[id] = func() error { return catalog.SaveLiveSides(id, base, models, sides) }
				return nil
			})
		if err == catalog.ErrPartialList {
			partial++
		}
		if err != nil || c.Err() != nil {
			delete(pending, recipient.provider.ID)
		}
		cancel()
	}
	current, digest, err := catalogRecipients()
	if err != nil || digest != approved || ctx.Err() != nil {
		return nil, 0, false
	}
	rows := make([]providerJSON, 0, len(pending))
	if len(pending) == 0 {
		return rows, partial, true
	}
	uses := agentUses(agent.DetectedIn(heldAgents()), groupsOnce(provider.GroupFinder()))
	desktop := desktopNumbers(uses)
	for _, recipient := range current {
		p := recipient.provider
		if save := pending[p.ID]; save != nil && save() == nil {
			rows = append(rows, providerInfoWith(p, p.Listing(), uses, desktop))
		}
	}
	return rows, partial, true
}

func catalogOrigins(endpoints []string) []string {
	var origins []string
	for _, endpoint := range endpoints {
		u, _ := url.Parse(endpoint)
		origin := u.Scheme + "://" + u.Host
		if !slices.Contains(origins, origin) {
			origins = append(origins, origin)
		}
	}
	return origins
}

func (review *catalogReview) preview(w http.ResponseWriter, r *http.Request) {
	defer pausePluginListing()()
	ps, digest, err := catalogRecipients()
	if err != nil {
		http.Error(w, "provider read failed", http.StatusConflict)
		return
	}
	recipients := make([]string, len(ps))
	for i, recipient := range ps {
		p := recipient.provider
		name := p.Name
		if name == "" {
			name = p.ID
		}
		recipients[i] = strings.Join(append([]string{name}, catalogOrigins(recipient.endpoints)...), " · ")
	}
	ticket := rand.Text()
	review.mu.Lock()
	review.ticket, review.expires, review.digest = ticket, time.Now().Add(5*time.Minute), digest
	review.mu.Unlock()
	w.Header().Set("Cache-Control", "no-store")
	writeJSON(w, map[string]any{"ticket": ticket, "recipients": recipients})
}

func (review *catalogReview) consume(r *http.Request) ([sha256.Size]byte, bool) {
	var in struct{ Ticket string }
	if json.NewDecoder(r.Body).Decode(&in) != nil || in.Ticket == "" {
		return [sha256.Size]byte{}, false
	}
	review.mu.Lock()
	defer review.mu.Unlock()
	if in.Ticket != review.ticket || !time.Now().Before(review.expires) {
		return [sha256.Size]byte{}, false
	}
	review.ticket = ""
	return review.digest, true
}

func catalogConflict(w http.ResponseWriter) {
	w.Header().Set("Content-Type", "application/json")
	w.WriteHeader(http.StatusConflict)
	writeJSON(w, map[string]any{"changed": true, "error": "catalog review expired"})
}
