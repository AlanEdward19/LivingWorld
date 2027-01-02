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
4. No menu: **Mundo livre** cria o mundo, e **Modo carreira** começa no corpo de alguém com poderes. **Continuar** só aparece quando há um mundo seu para voltar.

Se o Godot não for achado, o lançador explica: defina `GODOT_BIN` com o caminho do executável e abra de novo
(Windows: `set GODOT_BIN=C:\caminho\Godot_v4.7-stable_win64.exe`; macOS/Linux: `export GODOT_BIN=/caminho/Godot`).

Só a API (sem o jogo): `bash scripts/play.sh --api-only` (ou `run.cmd` no Windows, que chama o mesmo script). Porta 5214 ou a
próxima livre; porta e token de admin ficam em `api.state`, no diretório de dados (`LW_DATA_DIR` troca):
macOS `~/Library/Application Support/LivingWorld`, Windows `%APPDATA%\LivingWorld`, Linux `~/.local/share/LivingWorld`.
Um cliente aberto à parte (`godot --path client/godot`) acha essa API pelo `api.state`; senão oferece ligar o mundo
(`Contract/local_server.gd`: o servidor `server/<rid>/` ao lado do executável exportado, senão a API já compilada). `LW_API_URL` e `LW_ADMIN_TOKEN` trocam o endereço e o token.

## Teclas essenciais

Clique: ver · duplo clique: entrar · botão direito: mover · roda: zoom · **WASD**: andar · **E**: agir no que está na frente (observando,
jogar com a pessoa escolhida; segurar: tudo o que dá) · **Tab**: quem você é, ou o mundo · **C**: câmera, ou camadas · **1–9**: barra de atalhos ·
**F1 a F7**: pausa e velocidade · **?**: o que vale agora · **Esc**: menu. Tabela completa em [docs/controles.md](docs/controles.md).

## Índice

| Assunto | Onde |
| --- | --- |
| Menu, mundos salvos e o que vem do servidor | [docs/menu-e-servidor.md](docs/menu-e-servidor.md) |
| Controles e painéis (tabela completa) | [docs/controles.md](docs/controles.md) |
| Estrutura de pastas, capturas e demos (`--steps`) | [docs/estrutura.md](docs/estrutura.md) |
| Do mapa ao planeta, à galáxia e ao multiverso (#689) | [docs/cosmos.md](docs/cosmos.md) |
| O que cai do céu, visto do chão (#904) | [docs/ceu-visto-do-chao.md](docs/ceu-visto-do-chao.md) |
| Luz, matéria, água, ar, vida e movimento; níveis em Opções (#1320) | [docs/mundo-vivo.md](docs/mundo-vivo.md) |
| Poderes: efeitos, formas, som, painel e passos `fx:` (#692) | [docs/poderes.md](docs/poderes.md) |
| Viajar no tempo e mudar de linha (#695) | [docs/multiverso.md](docs/multiverso.md) |
| Português e inglês: catálogos, extrator e como traduzir (#1373) | [docs/idiomas.md](docs/idiomas.md) |
| O corpo das pessoas e como refazer o molde (#1188) | [docs/pessoas.md](docs/pessoas.md) |
| Aparência pelo estado, rua, rota e tempo do dia | [docs/aparencia-e-cidade.md](docs/aparencia-e-cidade.md) |
| Piso de desempenho (ADR-0047) e método de medição | [docs/desempenho.md](docs/desempenho.md) |
| Medições por entrega (antes/depois, FPS) | [docs/desempenho-por-pr.md](docs/desempenho-por-pr.md) |
| Travadas durante movimento e trocas de cidade (#1597) | [Perfil de viagens](../../docs/domain/city-travel-performance.md) |
| Medições por entrega, continuação (#527 em diante) | [docs/desempenho-por-pr-2.md](docs/desempenho-por-pr-2.md) |
| Medições por entrega, continuação (#574 em diante; FPS por opção de Gráficos) | [docs/desempenho-por-pr-3.md](docs/desempenho-por-pr-3.md) |
| Medições por entrega, continuação (#615 em diante) | [docs/desempenho-por-pr-4.md](docs/desempenho-por-pr-4.md) |
| Troca de vista e painéis sem quadro parado (#536) | [docs/desempenho-troca-de-vista.md](docs/desempenho-troca-de-vista.md) |
| Quadros residuais da troca de vista e da entrada (#561) | [docs/desempenho-quadros-residuais.md](docs/desempenho-quadros-residuais.md) |
| Multidão de perto: pose pelo tamanho na tela (#564) | [docs/desempenho-multidao.md](docs/desempenho-multidao.md) |
| Histórico de desempenho até 2026-11-09 | [docs/desempenho-historico.md](docs/desempenho-historico.md) |
| Servidor, API e conta Claude | [docs/server.md](../../docs/server.md) |

Ícone do jogo (#510): desenhado em `icon/icon.svg` (e `icon/icon_small.svg` para 16–32 px); `bash scripts/make-icon.sh` gera o `.ico` e o `.icns`
que os presets de exportação usam. A janela usa o mesmo ícone (`config/icon`, e o `.ico` no Windows); não roda nada por quadro.

Testes do cliente: `bash scripts/client-test.sh [--filter arquivo::teste]` (com `GODOT_BIN` definido se o Godot não estiver no
lugar padrão), com `user://` isolado (#587: capturas por `scripts/godot-dev.sh`, ver [estrutura](docs/estrutura.md)). Regra do projeto: nenhuma melhoria pode custar FPS; meça antes e depois (`--steps "stress:500"`) e registre em
[docs/desempenho-por-pr-4.md](docs/desempenho-por-pr-4.md).

**FPS pareado contra a main (#457, #528)**: `bash scripts/client-stress.sh --compare` (ou `--compare <ref>`; padrão `origin/main`) sobe uma
API própria (build Release do ramo, porta `LW_STRESS_PORT` 5293, banco temporário: a API e o `api.state` do jogador não são tocados), cria um
worktree temporário da ref, acha o Godot por `scripts/find-godot.sh` e roda N pares alternados (`--rounds`, padrão 5) de cinco cenários:
`stress:500` (sintético, sem vsync; a montagem da multidão sai à parte, em `montagem_ms`), a **casa do sandbox por dentro** (#828, abaixo) e a **vista da cidade sem vsync** nos mundos do menu
**Vila (150)** e **Cidade (400)** (`city;novsync;perf:8`; mundo pausado, a mesma cena em toda rodada) e a **praça** (#564: a Cidade às 17h,
câmera de gente perto da multidão, `praca:20,30`). Lê a linha do passo `perf` (#527):
média, p1/p5 (FPS no percentil 99/95 do tempo de quadro), pior quadro, travadas > 33/50/100 ms, draw calls e memória. Regressão = mediana
mais de 3% abaixo na média (`--tol`) ou 5% no p1 (`--p1-tol`; não no `stress`, cujo p1 sintético é só informativo) **e** mais da metade dos
pares abaixo disso; queda vista é confirmada com mais N pares e o veredito sai dos 2N (exit 1; 4 com menos de 3 pares válidos). Piso AAA (`FLOORS` no script, RTX 3050), que reprova sozinho (exit 1): Cidade média ≥ 90 e p1 ≥ 50; Vila média e p1 ≥ 60; casa
média ≥ 255 e p1 ≥ 170; praça média ≥ 60 e p1 ≥ 45; `stress` ≥ 50. Um piso pode ficar "pendente #N" (medido e impresso, sem reprovar) até a issue que o cumpre entrar.
**Casa (#828)**: o script cria a mesma casa a cada rodada (07:00) e solta o mundo a 0,01 tick/s: o motor aceita o corpo e o relógio fica
parado. O passo `casa` entra no corpo e imprime a cena (`casa: corpo=… relogio=… gente=…`). A rodada falha se o corpo não estiver dentro
(`dentro=` do `perf`), se a cena mudar entre rodadas ou se um `useverb:` não acontecer (com ele em `LW_STRESS_HOUSE_STEPS`,
o mundo anda a 20 ticks/s e o `perf` espera o corpo começar o uso).
O piso da casa vem da medida por dentro na RTX 3050 (mediana 284 FPS, p1 201), com 10% e 15% de folga. Ref sem o passo `casa`: mede só o ramo.
**Motor diferente da ref (#683)**: se `src/`, `scenarios/` ou o build mudaram (também sem commit), a API da ref é compilada do worktree e cada
braço roda na sua (a da ref na porta seguinte, ou `LW_STRESS_BASE_PORT`), com o mesmo período, a mesma semente e a mesma hora; na praça só anda
o mundo do braço medido. Motor igual: uma API só. A linha `API:` e a linha do resultado dizem qual foi o caso.
`--only city,village` escolhe cenários, `--no-house` pula a casa; limite por rodada `LW_GODOT_LIMIT_S` (180 s). Veredito, piso e leitura
da linha testados em `scripts/test-client-stress.sh`.

**Vídeo e fotos de gameplay para avaliação (#591, AD-400)**: `bash scripts/gameplay-reel.sh [--out DIR] [--only cena,cena] [--list]` sobe
uma API própria (porta dada pelo sistema, dados num temporário; #613: duas gravações juntas não se misturam), roda o jogo real com `--write-movie` (AVI MJPEG nativo, 1600×900, 30 qps fixos) e um
roteiro `--steps` por mundo (menu e criação, chegada, casa, conversa, rua em 3ª/1ª pessoa, pular, trabalho, Vila de dia e de noite, painéis, praça
da Cidade). Só a cena pronta entra (`rec:`/`cut` marcam os quadros; carregamento fica fora) e o mundo anda no tempo do vídeo (`pace`: o
quadro gravado leva um tempo real fixo e o motor corre o mesmo k). Sai um AVI por cena, `reel.avi`, `fotos/`, `index.md` e `relatorio.md`
(saltos de relógio, gente teleportando, câmera que salta). `--only` para depois da última cena pedida (#617). Passos em `Scenes/dev/reel_steps.gd`; sem GPU, `scripts/test-gameplay-reel.sh`.
