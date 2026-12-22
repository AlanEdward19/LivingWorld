# Conversa pelo Claude, pela conta do jogador

Detalhe de [llm-contract.md](llm-contract.md) para o provedor Claude (#303, #329, #60;
[ADR-0057](../adr/ADR-0057-conversa-com-npc-pelo-claude.md)). As regras duras seguem em
[`rules/llm-boundary.md`](../../rules/llm-boundary.md): a LLM só propõe, o motor valida e aplica.

## Quem paga e quem limita

A LLM roda pela **conta Claude do jogador** (quem liga o servidor), nunca por uma conta do projeto (decisão do dono,
2026-12-17). Sem provider hospedado nosso, sem orçamento de custo do projeto e sem limite por minuto do nosso lado.
Liga com `LLM_PROVIDER=claude`; a credencial é o perfil de `ant auth login` (cadeia do SDK; passo a passo em
[server.md](../server.md)), com `ANTHROPIC_API_KEY` ou user-secrets `Anthropic:ApiKey` como alternativa.
Padrão `claude-haiku-5-5`; o teto de tokens por resposta, conversa e dia protege o próprio jogador.

## Contexto e propostas

O contexto vem do estado do motor: necessidade que aperta, humor do catálogo, doença sentida (nunca o nome), sintomas em
palavras por intensidade (#320), atividade, casa, hora, laço/afeto/confiança com quem fala, crenças, memórias e o fio da
conversa. As regras do papel são o prefixo com cache; o estado vem depois. Intenção de lista fechada e uma ação,
`end_conversation`, que o motor aplica fechando a sessão; o que o estado não permite (convidar sem casa, dar ouro) rejeita a
resposta inteira. Desmaiado não conversa: o motor recusa ou encerra sem chamar provedor (`unconscious`). A fala responde primeiro ao que
foi perguntado ("Como vai?" → "Vou levando."), e o resto vem depois, com no máximo uma pergunta no fim (#631): regra do papel no Claude
e a mesma ordem na reserva por regras (`RuleBasedLlmProvider`).

## Erros da conta (#60)

Todo erro cai nas regras pelo mesmo funil (validação e efeitos), sem travar e sem criar fato no mundo:

| Código | Quando | Espera sem ir à rede |
|---|---|---|
| `no-credential` | nenhuma conta ligada nem chave | — (liga sem reiniciar) |
| `auth-expired` | 401 ou renovação do login recusada | até um novo `ant auth login` (no máximo 1 min) |
| `rate-limited` | 429: limite de pedidos da conta | `retry-after` (sem ele, 30 s) |
| `no-credit` | 402, teto de gasto, organização suspensa, "credit balance" | `retry-after` (sem ele, 2 min) |
| `offline` | rede caída, DNS, conexão recusada, `EgressGuard` | 10 s |
| `overloaded` | 529/503 | `retry-after` (sem ele, 10 s) |
| `timeout` | a API não respondeu no tempo (`LLM_TIMEOUT_MS`) | — |
| `invalid` | resposta fora do schema ou proposta que o motor não aceita | — |
| `error` | outro erro (500...) | só com `retry-after` |

O `retry-after` (ou `retry-after-ms`) tem teto de 10 min. O cliente diz o porquê, quando o Claude volta e o que fazer.

## Gasto visível (#60)

`LlmUsageMeter` mede cada chamada (latência e tokens, inclusive a rejeitada depois); nunca entra no mundo. Nas rotas que já
existiam, campos novos opcionais: `usage` em `POST /conversations/send` (`latencyMs`, `tokens`, `conversationTurns`,
`conversationTokens`, `conversationLatencyMs`, `sessionTokens`, `retryInSeconds`; nulo sem o Claude) e `retryInSeconds` e
`usage` (chamadas, tokens de entrada/saída/cache, latência p50/p95, falas, reservas por motivo) em `GET /llm/status`. A janela
de conversa mostra uma linha discreta ("Claude 0,8 s · 1.660 tokens · conversa 3.320 · sessão 21.300"); a tela **Conta
Claude**, o resumo da sessão.

## Benchmark (#60)

`bash scripts/llm-benchmark.sh` roda 5 conversas fixas de 4 turnos (saudação, cuidado, injeção, texto longo, pedido fora da
lista) com a conta de quem o roda e reporta latência por turno (p50/p95/máx), taxa de reserva, taxa de rejeitadas e tokens.
Fora do gate: o projeto não tem conta, quem mede é o jogador. O gate o testa contra um servidor falso local
(`scripts/test-llm-benchmark.sh`: 20 turnos, 15% de reserva, 10% de rejeitadas, sem rede nem credencial).

## Testes

`PlayerAccountTests` (cada erro, espera e medidor, com relógio do teste), `ClaudeConversationTests`, `ClaudeAccountTests`,
o critério de rede bloqueada com par de mutação, a resposta gravada em `tests/fixtures/claude/` e o hash igual pela mesma
resposta aprovada. Cliente: `test_conversation.gd` e `test_claude_account.gd`.
