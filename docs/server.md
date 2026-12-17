# Servidor do LivingWorld

Quem liga o servidor é dono do mundo que roda nele. `bash scripts/play.sh` liga a API e abre o jogo;
`bash scripts/play.sh --api-only` (ou `run.cmd` no Windows, que chama o mesmo script) liga só a API, na porta 5214 ou na próxima livre; porta e token de admin ficam em `api.state` (`%APPDATA%\LivingWorld` no Windows).
Um cliente aberto à parte aponta para ela com `LW_API_URL=http://<máquina>:<porta>`.

## Conta Claude no servidor

Serve para **conversar com os NPCs pelo Claude** (#303, #329; [ADR-0057](adr/ADR-0057-conversa-com-npc-pelo-claude.md)).
Sem conta, a conversa continua: os NPCs respondem pelas regras do mundo.

**Cada servidor usa a conta de quem o liga.** A conta fica só no computador do servidor; o servidor nunca guarda nem
repassa credencial de ninguém, e o jogo (cliente) nunca vê token. Quem entra no servidor de outra pessoa não precisa de conta.

### Quem paga

- O uso da API é cobrado numa organização do **Claude Console**. A assinatura do claude.ai, sozinha, não paga chamadas de API.
- Os planos **Max, Ultra e Team** incluem crédito mensal de API: vincule-o uma vez à sua organização do Console
  (no claude.ai, Configurações → Faturamento). Sem isso, a organização do Console precisa de crédito próprio.
- O servidor tem teto de gasto: `LLM_MAX_TOKENS_PER_REPLY` (400), `LLM_MAX_TOKENS_PER_SESSION` (20 000) e
  `LLM_MAX_TOKENS_PER_DAY` (300 000). O modelo padrão é `claude-haiku-5-5` (`LLM_MODEL` troca).

### Ligar a conta (uma vez por computador)

1. **Instale o `ant`** (a CLI da Anthropic):
   - Windows, com Go 1.25+: `go install github.com/anthropics/anthropic-cli/v2/cmd/ant@latest`
     (o `ant.exe` vai para `%USERPROFILE%\go\bin`; ponha essa pasta no PATH).
   - Windows sem Go: baixe o zip do Windows em `github.com/anthropics/anthropic-cli/releases`,
     extraia o `ant.exe` numa pasta do PATH.
   - macOS: `brew install anthropics/tap/ant`. Linux: o `.tar.gz` da mesma página de releases.
2. **Entre na conta**: `ant auth login`. Abre o navegador; entre na conta Claude e escolha a organização e o
   workspace. O perfil fica em `%APPDATA%\Anthropic` (Windows) ou `~/.config/anthropic` (macOS/Linux).
   Num servidor sem navegador: `ant auth login --no-browser` mostra o link e pede o código de volta.
3. **Ligue o servidor com o Claude**: `LLM_PROVIDER=claude bash scripts/play.sh` (no `cmd` do Windows:
   `set LLM_PROVIDER=claude` antes do `run.cmd`). Pode entrar na conta com o servidor já ligado: não precisa reiniciar.
4. **Confira**: no menu do jogo, **Conta Claude** mostra se a conta está ligada, a organização e o workspace, o modelo e
   o orçamento do dia, com **Verificar de novo**. Pela linha de comando: `ant auth status` ou `GET /llm/status`.

### Quando algo dá errado

- **"Nenhuma conta Claude ligada"**: rode `ant auth login` no computador do servidor e aperte **Verificar de novo**.
- **"A conta expirou"** (a API recusou com 401): o login vence de tempos em tempos; rode `ant auth login` de novo.
- **Uma variável vence o perfil**: `ANTHROPIC_API_KEY` ou `ANTHROPIC_AUTH_TOKEN` no ambiente passam na frente da conta
  (no `ant`, até vazias). Para usar a conta, remova-as do ambiente do servidor; `ant auth status` diz qual venceu.
- **Workspace errado**: o login fica preso a uma organização e um workspace; `ant auth login` de novo escolhe outro.
- **Limite, crédito, rede** (#60): a conversa diz "limite de pedidos", "sem crédito" ou "sem conexão" e segue pelas regras;
  o servidor espera o `retry-after` da API sem insistir. O gasto da conta aparece na conversa e em **Conta Claude**; para
  medir a sua conta: `bash scripts/llm-benchmark.sh` ([llm-claude.md](domain/llm-claude.md)).

### Alternativa: chave de API

Quem prefere chave define `ANTHROPIC_API_KEY` no ambiente do servidor ou, no projeto da API,
`dotnet user-secrets set Anthropic:ApiKey <chave>` (fora do repositório). A chave configurada vence o perfil.
Nunca coloque chave em arquivo versionado nem no `.env` do repositório.

### O que o servidor mostra e esconde

`GET /llm/status`: `provider`, `state` (`linked`, `not-linked`, `expired`, `off`), `credential` (`profile`, `token`,
`key`, `federation`, `none`), `profile`, `organization`, `workspace`, `model`, `budgetLeftToday`, `budgetPerDay`,
`lastFallback`, `help`, `retryInSeconds` e `usage` (#60: o gasto da sessão). Nunca o token nem a chave; o log diz só o tipo
da credencial.
Contrato: [llm-contract.md](domain/llm-contract.md).
