# Cliente Godot — Living World

Cliente gráfico só de leitura (ADR-0022). O motor (`src/LivingWorld.Api`) é dono do estado, do tempo e do
determinismo; este projeto só desenha o que a API projeta. Godot 4.7 (qualquer build; o .NET do Godot não é usado), tudo em GDScript.

## Como jogar (primeira vez)

Sem instalar nada: baixe o zip da sua plataforma nas [Releases](https://github.com/AlanEdward19/LivingWorld/releases), extraia e
abra `LivingWorld.exe` / `LivingWorld.app` / `LivingWorld.x86_64` (ADR-0066). Do repositório, com o código:

1. **Instale** o [.NET SDK 10](https://dotnet.microsoft.com/download) e o [Godot 4](https://godotengine.org/download).
   No Windows, também o Git for Windows (`winget install Git.Git`): o lançador usa o Git Bash.
2. **Abra o jogo** com dois cliques no lançador da raiz do projeto:

| Sistema | Lançador | Onde o Godot é achado sozinho |
| --- | --- | --- |
| Windows | `Jogar.cmd` | `GODOT_BIN`, `%LOCALAPPDATA%\Programs`, `Downloads`, `C:\Godot*`, `Godot*_win64*.exe` no PATH |
| macOS | `Jogar.command` | `GODOT_BIN`, `/Applications` ou `~/Applications` (Godot.app / Godot_mono.app), PATH |
| Linux | `bash scripts/play.sh` | `GODOT_BIN`, `godot` / `godot4` no PATH, `~/Downloads`, `~/Applications` |

3. Na primeira vez ele compila a API (~1 min). Depois liga o mundo, abre o menu e, ao fechar o jogo, desliga só o que ligou.
4. No menu: **Novo mundo** (ou o início rápido) cria o mundo. **Continuar** só aparece quando há um mundo seu para voltar.

Se o Godot não for achado, o lançador explica: defina `GODOT_BIN` com o caminho do executável e abra de novo
(Windows: `set GODOT_BIN=C:\caminho\Godot_v4.7-stable_win64.exe`; macOS/Linux: `export GODOT_BIN=/caminho/Godot`).

Só a API (sem o jogo): `bash scripts/play.sh --api-only` (ou `run.cmd` no Windows, que chama o mesmo script). Porta 5214 ou a
próxima livre; porta e token de admin ficam em `api.state`, no diretório de dados (`LW_DATA_DIR` troca):
macOS `~/Library/Application Support/LivingWorld`, Windows `%APPDATA%\LivingWorld`, Linux `~/.local/share/LivingWorld`.
Um cliente aberto à parte (`godot --path client/godot`) acha essa API pelo `api.state`; senão oferece ligar o mundo
(`Contract/local_server.gd`: o servidor `server/<rid>/` ao lado do executável exportado, senão a API já compilada). `LW_API_URL` e `LW_ADMIN_TOKEN` trocam o endereço e o token.

## Teclas essenciais

Clique: ver · duplo clique: entrar · botão direito: mover · roda: zoom · **I**: encarnar a pessoa selecionada ·
**WASD**: andar · **E**: interagir · **Tab**: ordens · **C**: 1ª/3ª pessoa · **0 1 2 3**: pausa e velocidade ·
**F1**: todos os atalhos · **Esc**: pausa. Tabela completa em [docs/controles.md](docs/controles.md).

## Índice

| Assunto | Onde |
| --- | --- |
| Menu, mundos salvos e o que vem do servidor | [docs/menu-e-servidor.md](docs/menu-e-servidor.md) |
| Controles e painéis (tabela completa) | [docs/controles.md](docs/controles.md) |
| Estrutura de pastas, capturas e demos (`--steps`) | [docs/estrutura.md](docs/estrutura.md) |
| Aparência pelo estado, rua, rota e tempo do dia | [docs/aparencia-e-cidade.md](docs/aparencia-e-cidade.md) |
| Piso de desempenho (ADR-0047) e método de medição | [docs/desempenho.md](docs/desempenho.md) |
| Medições por entrega (antes/depois, FPS) | [docs/desempenho-por-pr.md](docs/desempenho-por-pr.md) |
| Medições por entrega, continuação (#527 em diante) | [docs/desempenho-por-pr-2.md](docs/desempenho-por-pr-2.md) |
| Troca de vista e painéis sem quadro parado (#536) | [docs/desempenho-troca-de-vista.md](docs/desempenho-troca-de-vista.md) |
| Histórico de desempenho até 2026-11-09 | [docs/desempenho-historico.md](docs/desempenho-historico.md) |
| Servidor, API e conta Claude | [docs/server.md](../../docs/server.md) |

Ícone do jogo (#510): desenhado em `icon/icon.svg` (e `icon/icon_small.svg` para 16–32 px); `bash scripts/make-icon.sh` gera o `.ico` e o `.icns`
que os presets de exportação usam. A janela usa o mesmo ícone (`config/icon`, e o `.ico` no Windows); não roda nada por quadro.

Testes do cliente: `bash scripts/client-test.sh [--filter arquivo::teste]` (com `GODOT_BIN` definido se o Godot não estiver no
lugar padrão). Regra do projeto: nenhuma melhoria pode custar FPS; meça antes e depois (`--steps "stress:500"`) e registre em
[docs/desempenho-por-pr-2.md](docs/desempenho-por-pr-2.md).

**FPS pareado contra a main (#457)**: com uma API no ar (`LW_API_URL`, padrão `http://localhost:5000`), `bash scripts/client-stress.sh --compare`
(ou `--compare <ref>`; padrão `origin/main`) cria um worktree temporário da ref, acha o Godot por `scripts/find-godot.sh` (Windows, macOS, Linux),
roda N pares alternados (`--rounds`, padrão 5; cada par inverte quem vai primeiro) de `stress:500` e da casa aberta (`menu;sandbox;wait:3;fps:5`,
que cria um mundo sandbox na API) e imprime medianas, pior quadro, a linha pronta para `desempenho-por-pr.md` e o veredito. Regressão = mediana
do ramo atual mais de 3% abaixo (`--tol` ou `LW_STRESS_TOL`) **e** mais da metade dos pares acima dessa queda: um par ruim da máquina dividida
não reprova, queda real e constante sim (exit 1; 4 se sobrarem menos de 3 pares válidos). `--no-house` pula a casa. O pior quadro do `stress`
inclui o quadro de montagem dos 500 NPCs. Rodada tem limite de tempo (`LW_GODOT_LIMIT_S`, 180 s). O veredito é testado em `scripts/test-client-stress.sh`.
