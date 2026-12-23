# Cliente Godot: poderes (efeitos, formas, som e painel)

> Parte do [README](../README.md). Decisão: [ADR-0075](../../../docs/adr/ADR-0075-efeitos-de-poder-interpretados-do-dado.md). Issue #692, épico #687.

## Quem faz o quê (`Scenes/power/`)

| Arquivo | Papel |
| --- | --- |
| `presentation.gd` | lê o bloco `Presentation` com tolerância; erro cita o campo |
| `power_layer.gd` · `power_fx.gd` · `kinds/*.gd` | camada única com orçamento e reaproveitamento; um efeito vivo; um desenho por `kind` |
| `power_body.gd` · `power_poses.gd` · `form_mesh.gd` | forma vestida no corpo; poses com IK; cabelos e peças gerados |
| `power_director.gd` | traduz `NpcVisual.power` em efeito, forma e pose; um por mundo |
| `power_synth.gd` · `power_sound.gd` | gera as camadas de som do dado; toca no lugar do efeito |
| `power_hud.gd` · `power_play.gd` · `power_icons.gd` | painel e roda; teclas e pedidos ao motor; ícones por tipo |
| `power_wire.gd` | única ligação com o app; sem o bloco não cria nada |

Rotas lidas: `GET /extraordinary/presentation` (o bloco), `GET /players/{id}/powers` e `POST …/powers/{use,charge,form}` (ADR-0073).

## Como cada campo aparece

- `colors`: principal, borda e detalhe (as que faltam saem da principal). `width` em metros; `scale` multiplica o tamanho.
- `noise` 0 a 1: raios na aura, chicote no feixe, rasgo no portal. `light`: luz lançada na rua. `intensity` e `light` saturam.
- `durationMs` 0: dura enquanto o motor mantiver o uso; num golpe, a duração natural do tipo.
- `sound`: quatro camadas da mesma receita (carga, disparo, impacto com eco, sustentação). `camera`: tremor, campo de visão e pausa de impacto,
  menores com a distância.
- `forms[]`: `scale`, `tint`, `hair`, `eyes`, `glow`, `outfit {style, primary, secondary}`, `auraId` e `parts[]` (medidas como em
  `Objects[].shape`, na escala do boneco de 1,15 u; `anchor`: `body` = chão entre os pés, `head`, `torso`, `back`, `hips`, `leftHand`…).
- Extras que o cliente lê e o validador do motor ainda não aceita: `hair {color, style, lift, glow}` (estilos `spikes`, `mane`, `flame`, `crest`
  e os cortes do corpo), `glow {color, strength}`, `parts[].rot`, `parts[].glow`, peças `cone`, `blade`, `ring`, `cape`, `horn`.
- Projeção: além do contrato, `altitudeM` (sobe o desenho e pousa com impacto) e `mode` (`fly`, `hover`, `glide`, `swing`, `dash`), se vierem.

## Teclas (só com poder no corpo; trocáveis em Opções > Controles)

**X** segurada + **1–8** usa o poder; X sozinha repete o último; X+9 vira a página · **H** segurada carrega · **N** segurada abre a roda de
formas (mouse ou 1–9; Esc cancela). O motor decide; a recusa aparece no painel. Opções > Vídeo: **Reduzir clarões**.

## Ver e medir sem jogar

- `--steps "fx:<id>[,s]"` toca um efeito ou veste uma forma em quem está mais perto; sem o bloco no servidor, usa o exemplo dos testes.
- `--steps "fxstress:50;perf:10"` mede com 50 efeitos vivos; `fxstress:0` limpa.
- Galeria sem servidor: `godot --path client/godot res://tools/power_fx.tscn -- out=<pasta> [only=<id>] [light=day|dusk|night]
  [cam=near|iso] [forms=1] [poses=1] [data=<json>]`; painel: `res://tools/power_hud.tscn`.

## Orçamento

64 efeitos, 200 desenhos, 8 luzes, 10 vozes de som e 5 sustentações. 50 efeitos do exemplo: 184 desenhos (`tests/test_power_fx.gd` barra o teto).
