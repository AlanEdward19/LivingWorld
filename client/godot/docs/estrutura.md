# Cliente Godot: estrutura do projeto

> Parte do [README](../README.md).

## Estrutura

| Pasta | Papel |
| --- | --- |
| `Contract/` | Única camada que fala HTTP/WebSocket: snapshot, deltas por `sequence`, `replay`, reconexão, `ApiClient` (todas as demais rotas); valida contra `tests/contracts/shape.*.json` |
| `Store/` | Estado local reconstruível (`WorldStore`) e rótulos de ação vindos do servidor |
| `Contract/world_reader.gd` | Camada única de leitura: todo painel recebe este objeto; ficha do NPC em cache por hora do mundo |
| `Store/entity_registry.gd` | Registro local de entidades {kind, id}, nomes do catálogo e vínculos aprendidos das fichas |
| `Scenes/` | `app.gd` (raiz e ligação) · `app_ui.gd` (montagem) · `session.gd` (escopos) · `selection.gd` (clique e dica) · `inspector.gd` · `window_router.gd` · `follow_director.gd` · `shortcuts.gd` · câmera, interior, ciclo do dia, painéis |
| `Scenes/render/` | Um renderizador por tipo: terreno (+ `season_palette.gd`), cidade (densidade), prédio (+ `building_dress.gd`), NPC, processo, lavoura, fauna, espólio/objeto (MultiMesh), marcador de evento; `world_view.gd` coordena e escolhe o LOD |
| `Scenes/multiverse/` | Viajar no tempo (#695, #1167): a régua, o risco, o preparo e a chegada de quem joga, o diário, a tela inteira de quem administra e a passagem entre dois mundos; ver [multiverso](multiverso.md) |
| `Scenes/npc_look.gd`, `npc_props.gd` | Corpo pelo estado (função pura, testável) e as peças geradas por código |
| `Scenes/inspector_describe.gd`, `event_timeline.gd`, `event_story.gd`, `topic_icon.gd` | Texto e links de cada tipo de ficha; a lista de acontecimentos (frase da API, hora em palavras, filtro por assunto) com Próximo e Assistir |
| `Scenes/grid.gd`, `render/hill_mesh.gd` | #308: a altura do chão que o motor diz (tudo pousa por `Grid.to_world`/`lift_at`) e a malha em blocos com níveis de detalhe |
| `Scenes/cave_places.gd`, `Scenes/underground.gd`, `render/{strata,cave_mesh,mine_renderer}.gd` | #308: corte do chão, gruta por dentro e bocas de mina; capturas com `underground:section,75`, `underground:cave,2`, `underground:walk,4` e `hills` |
| `audio/`, `tools/` | Sons e músicas prontos (#540) e o código que os sintetiza (`bash scripts/make-audio.sh`; `tools/` não vai no jogo exportado) |
| `tests/` | Testes headless (`bash scripts/client-test.sh [--filter arquivo::teste]`), com transporte falso |

Capturas e demos automáticas: `bash scripts/godot-dev.sh --path client/godot -- --steps "wait:2;city;wait:1;shot:/tmp/a.png;quit"` (ver `Scenes/dev_steps.gd`); do menu, `--steps "menu;new;step:3;shot:…"` (`Scenes/menu/menu_steps.gd`); `menu;resume;…` (#246) Continua o mundo que a API já tem, sem recriar, e segue com passos do jogo (dois dias no mesmo mundo; termine com `unplayer`).

**Preferências de uma execução isolada (#587, AD-397).** O jogo normal guarda `settings.cfg` e `player.cfg` no `user://`
(Windows: `%APPDATA%/Godot/app_userdata/Living World`). Execução de desenvolvimento nunca grava ali: com `LW_USER_DIR` as
preferências ficam nessa pasta; sem ela, `--steps` usa `<temp do sistema>/livingworld-steps-<pid>`, apagada ao sair (a linha
`user-dir:` da saída diz qual). `scripts/godot-dev.sh` (e por ele `client-test.sh` e `client-stress.sh`) isola também o
`user://` do motor (logs, cache de shaders, arquivos dos testes) numa pasta temporária apagada no fim, ou em `LW_USER_DIR`
mantida; a API segue `LW_API_URL`/`LW_DATA_DIR` como antes. Passos `volume:N` e `prefs` do menu: `Scenes/menu/menu_steps.gd`.
