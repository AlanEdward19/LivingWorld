# Servidor do LivingWorld

Quem liga o servidor é dono do mundo que roda nele. `bash scripts/play.sh` liga a API e abre o jogo;
`bash scripts/play.sh --api-only` (ou `run.cmd` no Windows, que chama o mesmo script) liga só a API, na porta 5214 ou na próxima livre; porta e token de admin ficam em `api.state` (`%APPDATA%\LivingWorld` no Windows).
Um cliente aberto à parte aponta para ela com `LW_API_URL=http://<máquina>:<porta>`.

## Conta Claude

Serve para **conversar com os moradores pelo Claude** (#1458; [ADR-0057](adr/ADR-0057-conversa-com-npc-pelo-claude.md)). Sem conta, eles
respondem pelas regras do mundo. A IA só entra na conversa de um jogador com um morador
e, se quem administra ligar a opção (vem desligada), nas crônicas da cidade.

### Ligar

No jogo, **Conta Claude** (no título, nas Opções ou na janela de conversa):

1. Leia o que é enviado e quem paga, e marque que entendeu.
2. **Abrir a página de chaves no navegador** leva a `platform.claude.com/keys/api-keys`. Entre na sua conta do Console e crie uma chave
   pessoal, de um workspace, com validade.
3. Cole a chave, escolha o modelo e o teto de gasto por dia e aperte **Ligar**. Vale na hora, sem reiniciar.

Na mesma tela: testar a conexão (não gasta tokens), trocar modelo e teto, desligar e esquecer a chave.

### Quem paga

- O jogador, direto à Anthropic, com o crédito de API da organização dele no Console. O login da assinatura do claude.ai não pode ser usado
  por outros programas; Max, Ultra e Team incluem crédito mensal de API, resgatado no claude.ai.
- Só a fala de quem abriu o servidor, no mesmo computador, usa a conta dele. Quem entra de fora conversa pelas regras.

### Onde a chave fica

No Windows, no Gerenciador de Credenciais (`LivingWorld/claude-api-key`), só para a sua conta do Windows. Nos outros sistemas ela vale até
fechar o jogo. Nunca vai para log, save, resposta da API ou arquivo do jogo.

### Quando algo dá errado

A conversa diz o motivo e segue pelas regras: chave recusada, teto do dia, sem crédito, limite de pedidos, sem conexão
([códigos](domain/llm-claude.md)). Para medir a sua conta fora do jogo: `bash scripts/llm-benchmark.sh`.

### Para quem desenvolve

`LLM_PROVIDER`: vazio ou `rules`, `ollama`, `fake`, `null`; `claude` não liga nada. `LLM_KEY_VAULT=memory` deixa a chave fora do cofre e
`LLM_CLAUDE_BASE_URL` aponta para uma API de mentira neste computador.
