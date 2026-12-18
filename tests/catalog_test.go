package main

import (
	"context"
	"encoding/json"
	"io"
	"log"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	modelcatalog "github.com/yetone/magpie/internal/catalog"
	"github.com/yetone/magpie/internal/gui"
	"github.com/yetone/magpie/internal/plugin"
)

// Stand in for the plugin host in the isolated process. Any launch is
// observable even if the caller omits its network request from the preview.
func TestMain(m *testing.M) {
	if os.Getenv("MOBIUS_TEST_PLUGIN_LAUNCH") == "1" && len(os.Args) > 1 && !strings.HasPrefix(os.Args[1], "-test.") {
		marker := filepath.Join(os.Getenv("USERPROFILE"), "plugin-started")
		if err := os.WriteFile(marker, []byte("started"), 0600); err != nil {
			os.Exit(2)
		}
		os.Exit(0)
	}
	os.Exit(m.Run())
}

// Supply the remote HTTP responses in process. No socket, proxy, or real account.
type catalogTransport func(*http.Request) *http.Response

func (fn catalogTransport) RoundTrip(r *http.Request) (*http.Response, error) { return fn(r), nil }

func TestMobiusDirectoryCancellation(t *testing.T) {
	root := t.TempDir()
	for _, key := range []string{"USERPROFILE", "HOME", "LOCALAPPDATA", "APPDATA", "XDG_CACHE_HOME", "XDG_CONFIG_HOME"} {
		t.Setenv(key, root)
	}
	started, stopped := make(chan struct{}, 1), make(chan struct{}, 1)
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		started <- struct{}{}
		<-r.Context().Done()
		stopped <- struct{}{}
	}))
	defer server.Close()
	defer server.CloseClientConnections()
	t.Setenv("MAGPIE_PLUGIN_MARKET", server.URL)
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	go plugin.Market(ctx)
	select {
	case <-started:
	case <-time.After(2 * time.Second):
		t.Fatal("loopback directory not reached")
	}
	cancel()
	select {
	case <-stopped:
	case <-time.After(time.Second):
		t.Fatal("directory still connected after cancellation")
	}
}

func TestMobiusCatalogConsent(t *testing.T) {
	root := t.TempDir()
	for _, key := range []string{"USERPROFILE", "HOME", "LOCALAPPDATA", "APPDATA", "XDG_CONFIG_HOME", "CLAUDE_CONFIG_DIR", "CODEX_HOME", "PATH"} {
		t.Setenv(key, root)
	}
	t.Setenv("MAGPIE_PARTNERS", "off")
	config := filepath.Join(root, ".config", "mobius")
	if err := os.MkdirAll(config, 0700); err != nil {
		t.Fatal(err)
	}
	const approved = `{"providers":[{"id":"demo","name":"Demo","chat":"http://127.0.0.1:1111/v1","key":"dummy-local-only"}]}`
	save := func(data string) {
		if err := os.WriteFile(filepath.Join(config, "providers.json"), []byte(data), 0600); err != nil {
			t.Fatal(err)
		}
	}
	save(approved)
	old := http.DefaultClient
	defer func() { http.DefaultClient = old }()
	var catalog, vendor, unexpected, inference int
	var redirect string
	var sameOrigin bool
	var vendorEdit string
	var unavailableKey string
	var extra, supplements int
	var redirectResponses int
	vendorList := `{"data":[{"id":"demo-model"}]}`
	edit := strings.ReplaceAll(approved, ":1111/", ":2222/")
	http.DefaultClient = &http.Client{Transport: catalogTransport(func(r *http.Request) *http.Response {
		if r.Method != http.MethodGet || r.Body != nil {
			inference++
		}
		if r.URL.Host == redirect {
			redirectResponses++
		}
		if r.URL.Path == "/moved" {
			unexpected++
		} else if r.URL.Host == redirect && sameOrigin {
			return &http.Response{Request: r, Header: http.Header{"Location": {"/moved"}}, StatusCode: 302, Body: http.NoBody}
		} else if r.URL.Host == redirect {
			return &http.Response{Request: r, Header: http.Header{"Location": {"http://127.0.0.1:4444/moved"}}, StatusCode: 302, Body: http.NoBody}
		}
		body := vendorList
		if r.URL.Host == "models.dev" {
			body = `{"demo":{"name":"Demo","models":{}}}`
			if r.URL.RequestURI() != "/api.json" {
				supplements++
			}
			if r.URL.Path == "/api.json" {
				catalog++
				// The edit occurs after submission, while models.dev is still responding.
				if edit != "" {
					save(edit)
				}
			}
		} else {
			vendor++
			if unavailableKey == "all" || (unavailableKey != "" && r.Header.Get("Authorization") == "Bearer "+unavailableKey) {
				return &http.Response{Request: r, Header: make(http.Header), StatusCode: 503, Body: http.NoBody}
			}
			if vendorEdit != "" {
				save(vendorEdit)
			}
			if r.URL.Host != "127.0.0.1:1111" {
				unexpected++
			}
			if r.URL.RequestURI() != "/v1/models" {
				if r.URL.RequestURI() != "/models" {
					unexpected++
				}
				extra++
				return &http.Response{Request: r, Header: make(http.Header), StatusCode: 404, Body: http.NoBody}
			}
		}
		return &http.Response{Request: r, Header: make(http.Header), StatusCode: 200, Body: io.NopCloser(strings.NewReader(body))}
	})}
	handler := gui.Handler(nil, nil)
	call := func(method, path, body string) *httptest.ResponseRecorder {
		w := httptest.NewRecorder()
		req := httptest.NewRequest(method, path, strings.NewReader(body))
		req.Header.Set("Content-Type", "application/json")
		handler.ServeHTTP(w, req)
		return w
	}
	plan := call("POST", "/api/mobius/catalog", "{}")
	if strings.Contains(plan.Body.String(), "dummy-local-only") || plan.Code != 200 || !strings.Contains(plan.Body.String(), ":1111") {
		t.Fatalf("preview did not show the approved recipient: status %d", plan.Code)
	}
	result := call("POST", "/api/sync", plan.Body.String())
	if result.Code != 409 || catalog != 1 || vendor != 0 {
		t.Fatalf("changed recipient should stop refresh: status %d, catalog %d, vendor requests %d", result.Code, catalog, vendor)
	}

	edit = strings.Replace(approved, `}]`, `},{"id":"added","name":"Added","chat":"http://127.0.0.1:3333/v1","key":"dummy-local-only"}]`, 1)
	save(approved)
	plan = call("POST", "/api/mobius/catalog", "{}")
	result = call("POST", "/api/sync", plan.Body.String())
	if result.Code != 409 || catalog != 2 || vendor != 0 {
		t.Fatalf("added recipient should stop refresh: status %d, catalog %d, vendor requests %d", result.Code, catalog, vendor)
	}

	edit = ""
	save(approved)
	plan = call("POST", "/api/mobius/catalog", "{}")
	result = call("POST", "/api/sync", plan.Body.String())
	if result.Code != 200 || catalog != 3 || vendor != 1 || unexpected != 0 {
		t.Fatalf("new confirmation should reach only the approved recipient: status %d, catalog %d, vendor requests %d, unexpected %d", result.Code, catalog, vendor, unexpected)
	}
	var update struct {
		Partial int
		Rows    []struct {
			ID     string
			Models []struct{ ID string }
		}
	}
	if err := json.Unmarshal(result.Body.Bytes(), &update); err != nil || len(update.Rows) != 1 ||
		update.Rows[0].ID != "demo" || len(update.Rows[0].Models) != 1 || update.Rows[0].Models[0].ID != "demo-model" {
		t.Fatal("sync should return the refreshed provider row without a second page load")
	}
	for _, body := range []string{plan.Body.String(), "{}"} {
		result = call("POST", "/api/sync", body)
		if result.Code != 409 || catalog != 3 || vendor != 1 {
			t.Fatal("a used or missing confirmation must send nothing")
		}
	}

	// A list can shrink temporarily. The cache should follow the vendor,
	// while the model the user picked stays in the provider configuration.
	readFile := func(path string) string {
		t.Helper()
		data, err := os.ReadFile(path)
		if err != nil {
			t.Fatal(err)
		}
		return string(data)
	}
	configPath := filepath.Join(config, "providers.json")
	cachePath := modelcatalog.LivePath("demo")
	const both = `{"data":[{"id":"model-a"},{"id":"model-b"}]}`
	const onlyB = `{"data":[{"id":"model-b"}]}`
	refresh := func(list string) *httptest.ResponseRecorder {
		vendorList = list
		preview := call("POST", "/api/mobius/catalog", "{}")
		return call("POST", "/api/sync", preview.Body.String())
	}
	checkList := func(list string, count int) {
		t.Helper()
		before := readFile(configPath)
		response := refresh(list)
		if err := json.Unmarshal(response.Body.Bytes(), &update); response.Code != 200 || err != nil || len(update.Rows) != 1 || update.Rows[0].ID != "demo" || update.Partial != 0 {
			t.Fatalf("list refresh returned status %d, rows %d, partial %d", response.Code, len(update.Rows), update.Partial)
		}
		var cache struct{ Models []struct{ ID string } }
		if err := json.Unmarshal([]byte(readFile(cachePath)), &cache); err != nil || len(cache.Models) != count ||
			cache.Models[count-1].ID != "model-b" || (count == 2 && cache.Models[0].ID != "model-a") {
			t.Fatalf("expected %d cached models ending in model-b", count)
		}
		if readFile(configPath) != before {
			t.Fatalf("list refresh rewrote providers.json for a list of size %d", count)
		}
	}
	checkList(both, 2)
	picked := strings.Replace(approved, `"id":"demo"`, `"id":"demo","models":["model-a"]`, 1)
	save(picked)
	checkList(onlyB, 1)
	checkList(both, 2)

	// The old address responds after the user edits the same provider ID.
	// Neither its row nor its live cache may replace the user's new state.
	checkConflict := func(edited string) {
		t.Helper()
		beforeCache := readFile(cachePath)
		vendorEdit = edited
		response := refresh(onlyB)
		vendorEdit = ""
		configChanged := readFile(configPath) != edited
		cacheChanged := readFile(cachePath) != beforeCache
		if response.Code != 409 || !strings.Contains(response.Body.String(), `"changed":true`) ||
			strings.Contains(response.Body.String(), `"rows"`) || configChanged || cacheChanged {
			t.Fatalf("late list after edit: status %d, config changed %t, cache changed %t",
				response.Code, configChanged, cacheChanged)
		}
	}
	checkConflict(strings.ReplaceAll(picked, ":1111/", ":2222/"))

	// Exercise the merged list reader too, with a matching auto-include
	// rule and an edit to just the selection during the supplier request.
	multi := strings.Replace(picked, `"models":["model-a"]`,
		`"models":["model-b"],"keys":[{"key":"dummy-local-second"}],"autoInclude":["model-a"]`, 1)
	save(multi)
	vendor = 0
	checkList(onlyB, 1)
	checkList(both, 2)
	if vendor != 4 {
		t.Fatalf("two list refreshes with two keys made %d requests", vendor)
	}
	// Both keys have cached models. Fast list failures still leave time
	// for a write, but neither a success row nor a fresh timestamp is due.
	beforeCache := readFile(cachePath)
	for _, failure := range []struct {
		key     string
		partial int
	}{{"all", 0}, {"dummy-local-second", 1}, {"dummy-local-only", 1}} {
		vendor, unavailableKey = 0, failure.key
		result = refresh(onlyB)
		var failed struct {
			Rows    []json.RawMessage
			Partial int
		}
		if err := json.Unmarshal(result.Body.Bytes(), &failed); err != nil {
			t.Fatal(err)
		}
		cacheChanged := readFile(cachePath) != beforeCache
		if result.Code != 200 || vendor != 2 || failed.Rows == nil || len(failed.Rows) != 0 ||
			failed.Partial != failure.partial || cacheChanged || readFile(configPath) != multi {
			t.Fatalf("unavailable keys: status %d, requests %d, rows %d, partial %d (want %d), cache changed %t",
				result.Code, vendor, len(failed.Rows), failed.Partial, failure.partial, cacheChanged)
		}
	}
	vendor, unavailableKey = 0, ""
	checkList(onlyB, 1)
	if vendor != 2 {
		t.Fatalf("retry: requests %d", vendor)
	}
	checkList(both, 2)
	checkConflict(strings.Replace(multi, "model-b", "model-a", 1))

	// A named model missing from a dedicated provider's list normally
	// triggers a paid POST. A mixed provider can ask another origin.
	save(`{"providers":[
		{"id":"dedicated","name":"Dedicated","decide":"http://127.0.0.1:3333/v1","models":["test-decision"],"key":"dummy-local-only"},
		{"id":"mixed","name":"Mixed","chat":"http://127.0.0.1:1111/v1","decide":"https://openrouter.ai/api/v1","key":"dummy-local-only"},
		{"id":"demo","name":"Demo","chat":"http://127.0.0.1:1111/v1","key":"dummy-local-only"}
	]}`)
	plan = call("POST", "/api/mobius/catalog", "{}")
	vendor = 0
	result = call("POST", "/api/sync", plan.Body.String())
	if result.Code != 200 || vendor != 1 || unexpected != 0 || inference != 0 ||
		strings.Contains(plan.Body.String(), "Dedicated") || strings.Contains(plan.Body.String(), "Mixed") {
		t.Fatalf("list-only review: status %d, vendor %d, unapproved %d, non-GET %d", result.Code, vendor, unexpected, inference)
	}

	// The general-purpose fetch probes chat/completions after a fallback
	// and adds a Codex-specific query for a Responses endpoint.
	save(`{"providers":[
		{"id":"root","name":"Root","chat":"http://127.0.0.1:1111","key":"dummy-local-only"},
		{"id":"resp","name":"Responses","responses":"http://127.0.0.1:1111/v1","key":"dummy-local-only"}
	]}`)
	vendor, extra = 0, 0
	plan = call("POST", "/api/mobius/catalog", "{}")
	result = call("POST", "/api/sync", plan.Body.String())
	if result.Code != 200 || vendor != 3 || extra != 1 || inference != 0 || unexpected != 0 {
		t.Fatalf("only explicit list paths: status %d, requests %d, other paths %d, non-GET %d", result.Code, vendor, extra, inference)
	}

	// The review must exclude ambiguous overrides, alternative destinations
	// and custom fetchers. The ordinary list must still be readable.
	save(`{"providers":[
		{"id":"demo","name":"Demo","chat":"http://127.0.0.1:1111/v1","key":"dummy-local-only"},
		{"id":"override","name":"Override","chat":"http://127.0.0.1:1111/v1","modelsURL":"http://127.0.0.1:4444/v1/chat/completions","key":"dummy-local-only"},
		{"id":"failover","name":"Failover","chat":"http://127.0.0.1:1111/v1","addresses":["http://127.0.0.1:3333"],"key":"dummy-local-only"},
		{"id":"special","name":"Special","preset":"kilo","chat":"http://127.0.0.1:3333/v1","key":"dummy-local-only"}
	]}`)
	vendor, extra = 0, 0
	plan = call("POST", "/api/mobius/catalog", "{}")
	result = call("POST", "/api/sync", plan.Body.String())
	if result.Code != 200 || vendor != 1 || unexpected != 0 || inference != 0 || extra != 0 || supplements != 0 ||
		strings.Contains(plan.Body.String(), "Override") || strings.Contains(plan.Body.String(), "Failover") || strings.Contains(plan.Body.String(), "Special") {
		t.Errorf("unexpected refresh traffic: status %d, vendor %d, unexpected %d, non-GET %d, extra %d, supplements %d", result.Code, vendor, unexpected, inference, extra, supplements)
	}
	save(approved)

	for index, host := range []string{"models.dev", "127.0.0.1:1111", "127.0.0.1:1111", "models.dev"} {
		sameOrigin = index >= 2
		unexpected, redirectResponses = 0, 0
		redirect = host
		plan = call("POST", "/api/mobius/catalog", "{}")
		call("POST", "/api/sync", plan.Body.String())
		if unexpected != 0 || redirectResponses != 1 {
			t.Fatalf("expected one redirect response and no followup from %s, same origin %t", host, sameOrigin)
		}
	}

	// A cold plugin cache can launch a host on a simple read of providers.
	exe, err := os.Executable()
	if err != nil {
		t.Fatal(err)
	}
	marker := filepath.Join(root, "plugin-started")
	t.Setenv("MAGPIE_BUN", exe)
	t.Setenv("MOBIUS_TEST_PLUGIN_LAUNCH", "1")
	defer log.SetOutput(log.Writer())
	log.SetOutput(io.Discard)
	for file, body := range map[string]string{
		"plugins.json":          `{"plugins":[{"spec":"local-only"}]}`,
		"plugin-auth.json":      `{"cold":{"type":"api","key":"dummy-local-only"}}`,
		"plugin-providers.json": `[{"id":"cold","name":"ColdPlugin","spec":"local-only","methods":[{"type":"api"}],"models":[{"id":"local-model"}]}]`,
	} {
		if err := os.WriteFile(filepath.Join(config, file), []byte(body), 0600); err != nil {
			t.Fatal(err)
		}
	}
	redirect = ""
	vendor = 0
	plan = call("POST", "/api/mobius/catalog", "{}")
	result = call("POST", "/api/sync", plan.Body.String())
	plugin.Refreshed()
	if _, err := os.Stat(marker); !os.IsNotExist(err) || strings.Contains(plan.Body.String(), "ColdPlugin") ||
		result.Code != 200 || vendor != 1 || inference != 0 || unexpected != 0 {
		t.Fatalf("cold plugin must stay idle: status %d, vendor %d, launched %t", result.Code, vendor, err == nil)
	}
}
