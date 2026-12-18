import {readFileSync, writeFileSync} from 'node:fs';
import {stripTypeScriptTypes} from 'node:module';
import {runInNewContext} from 'node:vm';

const source = name => readFileSync(process.argv[2] + '/cc-switch/src/' + name, 'utf8');
const config = name => source('config/' + name + '.ts');
const constants = source('utils/grokBuildConfig.ts').match(/export const GROK_BUILD_DEFAULT_MODEL = [^;]+;/)[0];
function load(ts, context, expression = '') {
  const js = stripTypeScriptTypes(ts.replace(/^import [^;]+;/gm, '')).replace(/^export /gm, '');
  return runInNewContext(js + '\n' + expression, context, {timeout:3000});
}

const clients = {codex:'Codex',claude:'Claude Code',claudeDesktop:'Claude Desktop',gemini:'Gemini CLI',
  grokBuild:'Grok Build',opencode:'OpenCode',openclaw:'OpenClaw',hermes:'Hermes',pi:'Pi',mcode:'MCode'};
const pi = {};
const result = [];
for (const [key, client] of Object.entries(clients)) {
  if (key === 'pi') {
    for (const file of ['piModelCatalog','piThinkingProfiles']) load(config(file), pi);
  }
  const context = key === 'pi' || key === 'mcode' ? pi : {};
  if (key === 'grokBuild') load(constants, context);
  // MCode exports both a Pi supplement and the actual merged client list.
  const name = key === 'claude' ? 'providerPresets' : key + 'ProviderPresets';
  const rows = load(config(key + 'ProviderPresets'), context, name);
  for (const row of rows.filter(x=>!x.hidden && x.name)) {
    const cfg = row.settingsConfig ?? {};
    const endpoint = row.baseUrl ?? row.baseURL ?? cfg.options?.baseURL ?? cfg.env?.ANTHROPIC_BASE_URL
      ?? cfg.env?.GOOGLE_GEMINI_BASE_URL ?? cfg.baseUrl ?? cfg.base_url
      ?? row.config?.match?.(/base_url = "([^"]+)"/)?.[1] ?? row.endpointCandidates?.[0];
    const address = endpoint?.split(/[?#]/)[0] ?? '';
    if (address && (!/^https?:\/\//.test(address) || /[@\s]/.test(address))) throw new Error(client + ': invalid endpoint');
    const model = cfg.env?.ANTHROPIC_MODEL?.replace(/\[1m\]$/i, '') ?? cfg.env?.GEMINI_MODEL ?? row.model
      ?? row.config?.match?.(/^model = "([^"]+)"/m)?.[1] ?? row.modelCatalog?.[0]?.model
      ?? row.modelRoutes?.[0]?.upstreamModel
      ?? (Array.isArray(cfg.models) ? cfg.models[0]?.id : Object.keys(cfg.models ?? {})[0]) ?? '';
    const format = row.apiFormat ?? cfg.api ?? cfg.api_mode ?? cfg.npm ?? row.config?.match?.(/wire_api = "([^"]+)"/)?.[1];
    const protocol = address.includes('{') ? 'manual'
      : /anthropic/.test(format) ? 'anthropic'
      : /gemini|google/.test(format) || key==='gemini' ? 'gemini'
      : /chat|completions|openai-compatible/.test(format) ? 'openai'
      : /responses/.test(format) || format==='@ai-sdk/openai' || key==='codex' ? 'responses'
      : key==='claude' ? 'anthropic' : 'manual';
    result.push({Client:client, Name:row.name, Endpoint:address, Model:model,
      Official:!!row.isOfficial || row.category==='official', Protocol:protocol,
      RequiresLogin:!!(row.requiresOAuth || row.providerType)});
  }
}
if (new Set(result.map(r=>r.Client)).size!==10) throw new Error('Incomplete preset catalogue');
writeFileSync(new URL('../.build/engine/presets.json',import.meta.url),JSON.stringify(result));
console.log(`CC Switch: ${result.length} templates / 10 clients`);
