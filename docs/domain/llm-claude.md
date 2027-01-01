# Conversa pelo Claude, pela conta do jogador

Detalhe de [llm-contract.md](llm-contract.md) para o provedor Claude (#303, #329, #60;
[ADR-0057](../adr/ADR-0057-conversa-com-npc-pelo-claude.md)). As regras duras seguem em
[`rules/llm-boundary.md`](../../rules/llm-boundary.md): a LLM só propõe, o motor valida e aplica.

## Quem paga e quem limita

Só a conversa de um jogador com um morador chama o Claude, pela **conta do próprio jogador**, ligada em **Conta Claude** (título, Opções ou
janela de conversa): uma chave de API dele, criada no Console e guardada no cofre do sistema (`ClaudeAccount`, `IKeyVault`; por que não
outro login: [ADR-0057](../adr/ADR-0057-conversa-com-npc-pelo-claude.md)). Nada é enviado antes do aceite; a tela diz o que vai.

- **Teto por dia em dinheiro** (`LlmSpendCap`, padrão US$ 0,25): antes de cada chamada reserva o pior caso, depois acerta com o uso
  informado pela API. Pelo relógio do computador; sobrevive a fechar o jogo. Preços em `ClaudeModels`, com a data em que foram lidos.
- **Modelos**: Haiku 5.5 (padrão, uma conversa de 6 falas sai por uns US$ 0,0014) e Sonnet 5.6 (uns US$ 0,05). São estimativas.
- **De quem é a fala** (`AccountOwner`): só a de quem abriu o servidor, no mesmo computador. Os outros conversam pelas regras.
- **Crônicas da cidade** (`chronicles` em `/settings`, desligado de fábrica): a IA reconta o texto do motor; ver a emenda da ADR-0057.
- `POST /llm/account/link`, `/settings`, `/test` e `DELETE /llm/account` valem só para ele; `GET /llm/status` diz `remote` aos outros.
- Fora da chave, o que se guarda é `conta-claude.json`, ao lado dos mundos: ligada, aceite, modelo, teto e gasto do dia.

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
| `budget` | o teto do dia não deixa outra chamada | até o dia virar ou o teto mudar |
| `auth-expired` | 401: a chave venceu ou foi apagada | até outra chave ou um teste bom (no máximo 1 min) |
| `rate-limited` | 429: limite de pedidos da conta | `retry-after` (sem ele, 30 s) |
| `no-credit` | 402, teto de gasto, organização suspensa, "credit balance" | `retry-after` (sem ele, 2 min) |
| `offline` | rede caída, DNS, conexão recusada, `EgressGuard` | 10 s |
| `overloaded` | 529/503 | `retry-after` (sem ele, 10 s) |
| `timeout` | a API não respondeu no tempo (6 s) | — |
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
lista) com a conta de quem o roda (cadeia do SDK, `ant auth login`) e reporta latência por turno (p50/p95/máx), taxa de reserva, taxa de rejeitadas e tokens.
Fora do gate: o projeto não tem conta, quem mede é o jogador. O gate o testa contra um servidor falso local
(`scripts/test-llm-benchmark.sh`: 20 turnos, 15% de reserva, 10% de rejeitadas, sem rede nem credencial).

## Testes

`AiOnlyInConversationTests` (quem pode chamar um provedor), `PlayerClaudeAccountTests` (chave, cofre, teto), `LlmStatusEndpointTests` (de quem é
a conta), `PlayerAccountTests` (cada erro, espera e medidor, com relógio do teste), `ClaudeConversationTests`, `ClaudeAccountTests`,
o critério de rede bloqueada com par de mutação, a resposta gravada em `tests/fixtures/claude/` e o hash igual pela mesma
resposta aprovada. Cliente: `test_conversation.gd` e `test_claude_account.gd`.
