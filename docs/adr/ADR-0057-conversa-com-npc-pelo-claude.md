# ADR-0057: Conversa com NPC pelo Claude (SDK oficial, chave local, orçamento e reserva nas regras)

- **Status**: aceito; emendado em 2026-12-07 (#329: a conta Claude do servidor substitui a chave como caminho principal)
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
