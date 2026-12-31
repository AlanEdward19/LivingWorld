# ADR-0057: Conversa com NPC pelo Claude (SDK oficial, chave local, orçamento e reserva nas regras)

- **Status**: aceito; emendado em 2026-12-07 (#329: a conta Claude do servidor substitui a chave como caminho principal) e em
  2026-12-17 (#60: a conta é do jogador; erros da conta, gasto visível e benchmark) e em **2026-12-31 (#1458: ligada pela tela, com a
  chave do jogador no cofre do sistema, e só na conversa dele; vale sobre o que as partes anteriores dizem de login, chave e teto)**
- **Data**: 2026-12-07
- **Decisores**: dono (pedido em #303), agente de implementação

## Contexto
O dono quer falar com os NPCs do sandbox em linguagem natural usando a conta Claude (#303; relacionadas #60, #90, #207).
Já havia `ILlmProvider` com `RuleBasedLlmProvider` (padrão, sem LLM) e `OllamaLlmProvider` (local). A LLM só propõe
(rules/llm-boundary.md): o motor valida e aplica. Uma API paga traz três riscos novos: vazar a chave, gastar sem teto e
travar a conversa quando a rede falha.

## Decisão
- **Dependência nova: o SDK oficial `Anthropic` (NuGet, 13.18.0) em `LivingWorld.AI`** — não HTTP à mão. O SDK aceita
  `HttpClient` injetado (o `EgressGuard` do gate e o handler falso dos testes continuam valendo), tipa pedido e resposta
  (saída estruturada, cache, uso de tokens) e acompanha a API sem nós mantermos o formato do fio.
- **`LLM_PROVIDER=claude`** liga o `AnthropicLlmProvider`; sem isso nada muda (regras). Nunca liga sozinho por haver chave.
- **Chave** só de `ANTHROPIC_API_KEY` (ambiente) ou `Anthropic:ApiKey` no user-secrets do usuário
  (`UserSecretsId=livingworld-api`, fora do repositório, carregado em qualquer ambiente). Nunca em arquivo versionado,
  teste, log ou resposta: o log leva só o tipo do erro, `AnthropicOptions.ToString` esconde a chave, e o `BaseUrl` é
  explícito (não herda `ANTHROPIC_BASE_URL` de outra ferramenta). `MaxRetries=0`.
- **Modelo padrão `claude-haiku-5-5`** (configurável em `LLM_MODEL`): fala de 1 a 3 frases não precisa de mais; é o mais
  rápido e barato (US$ 0,10 / 0,50 por milhão de tokens de entrada/saída). Sem pensamento estendido e esforço `low`.
- **Orçamento**: `LLM_MAX_TOKENS_PER_REPLY` (400), `LLM_MAX_TOKENS_PER_SESSION` (20 000), `LLM_MAX_TOKENS_PER_DAY`
  (300 000, dia UTC do relógio do hospedeiro), `LLM_TIMEOUT_MS` (6 000; o orquestrador espera +1 s).
- **Reserva**: sem chave, orçamento estourado, tempo, erro ou resposta fora do contrato → `LlmUnavailableException` com o
  motivo; o `ConversationOrchestrator` pergunta ao `RuleBasedLlmProvider` pelo mesmo funil (validação + efeitos) e a resposta
  HTTP diz `source`/`fallback`. A conversa nunca quebra.
- **Propostas**: intenção de lista fechada (`ConversationVocabulary`) e uma ação, `end_conversation`, que o motor aplica
  fechando a sessão. O motor escolhe o subconjunto permitido pelo estado (`ConversationProposals`; sem casa, não convida).
- **Cache**: as regras do papel são um bloco de sistema fixo com `cache_control`; o estado do NPC vem num segundo bloco.

## Alternativas consideradas
- HTTP à mão (como o Ollama) — sem dependência, mas reimplementa tipos, erros e campos que mudam; a skill da API recomenda o SDK.
- Ligar o Claude sempre que houver chave — quem tem a variável para outra ferramenta gastaria sem pedir.
- Arquivo de chave na pasta do jogo — fácil de commitar por engano.

## Consequências
- **Positivas**: conversa de verdade, coerente com o estado do motor; custo baixo e com teto; a simulação sem LLM fica idêntica.
- **Negativas / trade-offs**: dependência (e suas transitivas `Microsoft.Extensions.AI.Abstractions`, `System.Net.ServerSentEvents`);
  a saída da LLM aprovada entra como memória episódica do NPC (já era assim com qualquer provedor), então um mundo com
  conversa pelo Claude não é reprodutível byte a byte — só o DTO aprovado entra, e só pela conversa do jogador.
- **Follow-ups**: propostas com consumidor no mundo além de encerrar (convite que abre a porta, promessa que vira
  compromisso), registrar a conversa no log de comandos do jogador para o replay de mundo salvo.

## Emenda (#329, 2026-12-07): a conta Claude do servidor no lugar da chave
- **Caminho principal**: cada pessoa que liga um servidor usa a **própria conta** — `ant auth login` (OAuth do Console no
  navegador) grava um perfil em `%APPDATA%\Anthropic` / `~/.config/anthropic`; sem chave configurada, o `AnthropicClient` é
  construído sem credencial e o SDK resolve pela cadeia padrão (`ANTHROPIC_API_KEY` → `ANTHROPIC_AUTH_TOKEN` → perfil OAuth →
  federação), renovando o token sozinho. **Sem atualizar o SDK**: o `Anthropic` 13.18.0 já resolve o perfil (verificado com
  `AnthropicCredentials.Resolve` num diretório de perfil de teste). A chave segue como alternativa e vence o perfil.
- O servidor nunca guarda nem repassa credencial; o cliente não vê token; quem entra num servidor alheio não precisa de conta.
- Reservas novas: `no-credential` (nada resolve; substitui `no-key`) e `auth-expired` (401 ou renovação recusada; o cliente
  é refeito no pedido seguinte, então um novo login vale sem reiniciar). `GET /llm/status` diz estado, tipo da credencial,
  perfil, organização e workspace (da configuração, nunca do arquivo de credenciais), modelo, orçamento e a última reserva.
- O uso é cobrado na organização do Console; a assinatura do claude.ai não paga API, mas Max/Ultra/Team trazem crédito
  mensal de API que o dono vincula à organização. Passo a passo: [server.md](../server.md).

## Emenda (#60, 2026-12-17): a conta é do jogador
- **Decisão do dono**: a LLM do jogo roda pela conta Claude do próprio jogador (quem liga o servidor), nunca por uma conta do
  projeto. Sem provider hospedado nosso, sem orçamento de custo do projeto e sem limite por minuto do nosso lado: quem limita é
  a conta do jogador. O teto de tokens por dia segue como proteção do próprio jogador.
- **Erros da conta com nome** (`LlmFallbackReason`): `rate-limited` (429), `no-credit` (402, teto de gasto, organização suspensa,
  "credit balance"), `auth-expired` (401 ou renovação recusada), `offline` (rede caída ou o `EgressGuard`), `overloaded` (529/503),
  `timeout`, `invalid`. Todos caem nas regras pelo mesmo funil, sem criar fato. O provedor respeita o `retry-after` (ou
  `retry-after-ms`; teto de 10 min) e, sem ele, espera 30 s (limite), 2 min (crédito), 10 s (rede, sobrecarga) ou até um novo
  login (1 min no máximo): nesse tempo responde a reserva na hora, sem ir à rede. O cabeçalho é lido por um `DelegatingHandler`
  em volta do transporte (o SDK não o expõe na exceção); o provedor recebe o `HttpMessageHandler`, não o `HttpClient`.
- **Gasto visível** (`LlmUsageMeter`, só medida): latência e tokens de cada chamada, inclusive a rejeitada depois. Nas rotas que já
  existiam, campos novos opcionais: `usage` em `POST /conversations/send` (turno, conversa, sessão, espera) e `retryInSeconds` e
  `usage` (chamadas, tokens, p50/p95, reservas por motivo) em `GET /llm/status`. Nenhuma rota nova. O cliente mostra uma linha
  discreta na conversa e o resumo na tela **Conta Claude**.
- **Benchmark fora do gate**: `scripts/llm-benchmark.sh` (comando `llm-benchmark` dos Workers) roda 5 conversas fixas de 4 turnos
  com a conta de quem o roda e reporta latência p50/p95/máx, taxa de reserva, de rejeitadas e tokens. O gate o testa contra um
  servidor falso local (`scripts/test-llm-benchmark.sh`); a medida com a conta real é do jogador: o projeto não tem conta.

## Emenda (#1458, 2026-12-31): ligar pelo jogo, e a IA só na conversa do jogador
- **Decisão do dono**: a IA só é chamada quando um jogador conversa com um morador, a mente que ele possui incluída. Nomes, narrativa,
  pensamento e conversa entre moradores saem das regras. `AiOnlyInConversationTests` falha se outro código chamar um provedor.
- **Exceção, só por opção** (dono, 31/12): «Crônicas da cidade escritas por IA», desligada de fábrica. O texto do motor (`ChronicleProse`) sai na
  hora; a IA o reconta em segundo plano (`ChronicleRetelling`: uma por vez, 20 por dia, no mesmo teto) e só vale se não tiver nome nem número a
  mais ou a menos. Fica em memória, fora do estado e do hash. Decide quem abriu o servidor.
- **O login permitido é a chave de API do próprio jogador**, criada no Console:
  - a assinatura do claude.ai é proibida a produto de terceiro ([termos](https://code.claude.com/docs/en/legal-and-compliance));
  - "Sign in with Claude" só identifica, não paga chamada ([doc](https://platform.claude.com/docs/en/manage-claude/oauth-apps/sign-in-with-claude));
  - a cobrança vinculada exige aplicativo registrado, segredo num servidor nosso e a nossa organização na frente
    ([doc](https://platform.claude.com/docs/en/manage-claude/oauth-apps/linked-billing)): fica para o dono decidir;
  - a chave pessoal é o caminho indicado para ferramenta que só a pessoa usa ([doc](https://platform.claude.com/docs/en/manage-claude/api-keys)).
- **Cofre** (`IKeyVault`): Gerenciador de Credenciais do Windows, por `advapi32`, sem dependência nova. Nos outros sistemas a chave vale só
  até fechar o jogo; nunca vai a disco. `ANTHROPIC_API_KEY`, user-secrets e `LLM_PROVIDER=claude` não ligam mais nada no jogo (o benchmark
  segue pela cadeia do SDK).
- **Quem paga** (`AccountOwner`): só a fala de quem abriu o servidor, no mesmo computador e com o token da sessão. Os outros jogadores
  conversam pelas regras; levar a conta deles pediria a chamada sair do jogo de cada um (não feito).
- **Teto por dia em dinheiro** (padrão US$ 0,25), reservado pelo pior caso antes de cada chamada, no lugar dos tetos de tokens por conversa e dia.
