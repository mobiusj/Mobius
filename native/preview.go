package agent

import (
	"crypto/sha256"
	"encoding/json"
	"errors"
	"fmt"
	"github.com/pelletier/go-toml/v2"
	"github.com/yetone/magpie/internal/edit"
	"github.com/yetone/magpie/internal/gateway"
	"os"
	"path/filepath"
	"strings"
)

type MobiusChange struct{ Agent, Action, Field, Value string }

func MobiusGatewayOwner(endpoint, path string) string {
	address := strings.TrimSuffix(endpoint, "/")
	if address == "http://127.0.0.1:3425"+path {
		return "可能由 Magpie"
	}
	if address == gateway.URL()+path {
		return "Mobius"
	}
	if endpoint == "" {
		return "管理方待核对"
	}
	return "其他网关"
}

type MobiusCodexScope struct {
	Model          *string
	Effort         *string `toml:"model_reasoning_effort"`
	ModelProvider  *string `toml:"model_provider"`
	OpenAIBaseURL  *string `toml:"openai_base_url"`
	ModelProviders map[string]struct {
		BaseURL *string `toml:"base_url"`
	} `toml:"model_providers"`
	Projects map[string]struct{ Trust_level string }
}

// A project may override only the selector or only the selected provider's URL.
// A model-only file has no owner of its own and can be edited independently.
func (doc MobiusCodexScope) Owner(shared MobiusCodexScope) string {
	provider := ""
	if shared.ModelProvider != nil {
		provider = *shared.ModelProvider
	}
	if doc.ModelProvider != nil {
		provider = *doc.ModelProvider
	}
	local, declared := doc.ModelProviders[provider]
	if doc.ModelProvider == nil && doc.OpenAIBaseURL == nil && !declared {
		return ""
	}
	switch provider {
	case "magpie":
		return "Magpie"
	case "mobius":
		if doc.OpenAIBaseURL != nil && MobiusGatewayOwner(*doc.OpenAIBaseURL, gateway.CodexPath) != "Mobius" {
			return "管理方待核对"
		}
		endpoint := local.BaseURL
		if endpoint == nil {
			endpoint = shared.ModelProviders[provider].BaseURL
		}
		if endpoint == nil {
			return "管理方待核对"
		}
		return MobiusGatewayOwner(*endpoint, "/v1")
	case "", "openai":
		endpoint := doc.OpenAIBaseURL
		if endpoint == nil {
			endpoint = shared.OpenAIBaseURL
		}
		if endpoint != nil {
			return MobiusGatewayOwner(*endpoint, gateway.CodexPath)
		}
	}
	return "其他提供方"
}

func (a *Agent) MobiusSharedOwner() string {
	switch a.ID {
	case "gemini":
		u, _ := edit.GetEnvFile(filepath.Join(a.Dir, ".env"), "GOOGLE_GEMINI_BASE_URL")
		return MobiusGatewayOwner(u, "")
	case "opencode":
		return MobiusGatewayOwner(openCodeBaseURL(a.Path, magpieID), "/v1")
	}
	return ""
}

func (a *Agent) MobiusEndpoint() bool {
	switch a.ID {
	case "claude":
		u, _ := edit.GetJSON(a.Path, "env.ANTHROPIC_BASE_URL")
		return MobiusGatewayOwner(u, "") == "Mobius"
	case "codex":
		data, err := os.ReadFile(a.Path)
		var doc MobiusCodexScope
		return err == nil && toml.Unmarshal(data, &doc) == nil && doc.Owner(MobiusCodexScope{}) == "Mobius"
	case "opencode", "gemini":
		return a.MobiusSharedOwner() == "Mobius"
	}
	return false
}

func (a *Agent) MobiusPeer() string {
	var owner string
	switch a.ID {
	case "codex":
		data, err := os.ReadFile(a.Path)
		if os.IsNotExist(err) {
			return ""
		}
		var doc MobiusCodexScope
		if err != nil || toml.Unmarshal(data, &doc) != nil {
			return "管理方待核对"
		}
		owner = doc.Owner(MobiusCodexScope{})
	case "opencode", "gemini":
		owner = a.MobiusSharedOwner()
		if owner == "管理方待核对" {
			return ""
		}
	case "claude":
		if u, found := edit.GetJSON(a.Path, "env.ANTHROPIC_BASE_URL"); found {
			owner = MobiusGatewayOwner(u, "")
		}
	}
	if owner == "Mobius" {
		return ""
	}
	return owner
}

func (a *Agent) mobiusRevision(change MobiusChange) string {
	h := sha256.New()
	json.NewEncoder(h).Encode(change)
	fmt.Fprintln(h, gateway.URL(), a.Path)
	for _, path := range []string{a.Path, stashPath(), filepath.Join(filepath.Dir(a.Path), "mobius-models.json")} {
		if b, err := os.ReadFile(path); err == nil {
			fmt.Fprintf(h, "%d:", len(b))
			h.Write(b)
		} else {
			fmt.Fprint(h, "-")
		}
	}
	return fmt.Sprintf("%x", h.Sum(nil))
}
func (a *Agent) MobiusConfirm(rev, action, field, value string) error {
	if action == "disconnect" && a.MobiusPeer() != "" {
		return errors.New("客户端已由其他网关接管，请刷新")
	}
	if rev != a.mobiusRevision(MobiusChange{a.ID, action, field, value}) {
		return errors.New("配置已更新，请重新预览")
	}
	return nil
}
func MobiusPlan(change MobiusChange) (map[string]any, error) {
	a, err := Find(change.Agent)
	if err != nil {
		return nil, err
	}
	exe, err := os.Executable()
	if err != nil {
		return nil, err
	}
	rev := a.mobiusRevision(change)
	result := map[string]any{"revision": rev, "peer": a.MobiusPeer(), "name": a.Name, "action": change.Action}
	if a.Path != "" {
		result["file"] = filepath.Base(a.Path)
	}
	if a.Native == nil || change.Action == "disconnect" {
		changes, err := mobiusPreview(a, exe, change)
		if err == nil {
			result["changes"] = changes
		}
	}
	if a.mobiusRevision(change) != rev {
		return nil, errors.New("配置已更新，请重新预览")
	}
	return result, nil
}
func mobiusDryApply(a *Agent) error {
	var c MobiusChange
	if json.Unmarshal([]byte(os.Getenv("MOBIUS_PREVIEW")), &c) != nil || c.Agent != a.ID {
		return errors.New("invalid preview")
	}
	sandbox := os.Getenv("MAGPIE_TEST_SANDBOX")
	rel, err := filepath.Rel(sandbox, a.Path)
	if err != nil || !filepath.IsLocal(rel) || !strings.HasPrefix(filepath.Base(sandbox), "mobius-preview-") || sandbox != os.Getenv("USERPROFILE") {
		return errors.New("outside preview")
	}
	switch c.Action {
	case "connect":
		_, err = a.ConnectHow()
		return err
	case "set":
		return a.Pick(c.Field, strings.TrimSpace(c.Value))
	case "disconnect":
		return a.Disconnect()
	}
	return errors.New("invalid action")
}
