# Cliente Godot: poderes (efeitos, formas, som e painel)

> Parte do [README](../README.md). Decisão: [ADR-0075](../../../docs/adr/ADR-0075-efeitos-de-poder-interpretados-do-dado.md). Issue #692, épico #687.

## Quem faz o quê (`Scenes/power/`)

| Arquivo | Papel |
| --- | --- |
| `presentation.gd` | lê o bloco `Presentation` com tolerância; erro cita o campo |
| `power_layer.gd` · `power_fx.gd` · `kinds/*.gd` | camada única com orçamento e reaproveitamento; um efeito vivo; um desenho por `kind` |
| `power_body.gd` · `power_poses.gd` · `form_mesh.gd` | forma vestida no corpo; poses com IK; cabelos e peças gerados |
| `power_director.gd` | traduz `NpcVisual.power` em efeito, forma e pose; um por mundo |
| `power_landing.gd` | o anel no chão, ou deitado na água do telhado, de onde o corpo do jogador vai pousar (`air.toCell`), só durante o arco |
| `flight_feel.gd` | #1369: voar na tela de quem joga: pó na arrancada, vento, riscos das mãos, câmera que abre, deita e fecha, anel no pouso forte |
| `sense_view.gd` | #1369: ver através da parede: parado 0,9 s, o contorno de quem está nas casas até a distância do dado (um desenho só) |
| `power_room.gd` | paredes, telhados, cercas e postes em volta: corpo e fio não entram neles |
| `structure_damage.gd` | o prédio ferido (`damagePm`): trincas, reboco caído, rombos e entulho |
| `power_synth.gd` · `power_sound.gd` | gera as camadas de som do dado; toca no lugar do efeito |
| `power_hud.gd` · `power_play.gd` · `power_icons.gd` | painel e roda; teclas e pedidos ao motor; ícones por tipo |
| `power_wire.gd` | única ligação com o app; sem o bloco só ergue quem o motor põe no ar |

Rotas lidas: `GET /extraordinary/presentation` (o bloco), `GET /players/{id}/powers` e `POST …/powers/{use,charge,form}` (ADR-0073).

## Como cada campo aparece

- `colors`: principal, borda e detalhe (as que faltam saem da principal). `width` em metros; `scale` multiplica o tamanho.
- `noise` 0 a 1: raios na aura, chicote no feixe, rasgo no portal. `light`: luz lançada na rua. `intensity` e `light` saturam.
- `durationMs` 0: a duração natural do tipo. Uso sem prazo no motor (aura, escudo, feixe…) dura até ele o tirar.
- Nome na tela: o `name` que o motor manda em `powers[]` e `forms[]`; sem ele, o `name` da forma no bloco; por último, o id.
- `sound`: quatro camadas da mesma receita (carga, disparo, impacto com eco, sustentação). `camera`: tremor, campo de visão e pausa de impacto,
  menores com a distância.
- `forms[]`: `name`, `scale`, `tint`, `hair` (cor, ou `{color, style, lift, glow}`; estilos `spikes`, `mane`, `flame`, `crest` e os cortes do corpo),
  `eyes`, `glow` (força, cor, ou `{color, strength}`), `outfit` (cor, ou `{color, glow}`), `auraId` e `parts[]` `{shape, anchor, size, at, rot,
  color, glow, mirror}` na escala do boneco de 1,15 u: peças `box`, `cylinder`, `sphere`, `capsule`, `cone`, `blade`, `ring`, `cape`; âncoras
  `head`, `torso`, `back`, `waist`, `handL`, `handR`, `footL`, `footR`. Faixas e nomes são os do validador do motor (#106).
- `power.air` (ADR-0073): `flight` sobe à altura do motor e paira ou voa pela velocidade; `leap` e `tether` seguem o arco dele pelo relógio do
  mundo (o fio prende na borda do prédio, no ponto mais perto de `anchor` de onde não corta parede em todo o balanço; sem linha livre, se solta; a teia se abre na parede em que ele bateu, só até a beira dela); NPC que viaja voando segue `route` com `routeHeights`; ao sair do ar o corpo bate no chão. Quem corre além de 6,75 m/s de tela usa a pose de corrida.

- `casts[]`: preparo até `releaseMs`; o golpe chega em `hitMs` no ponto `hitAt {x, y, h}`, pelo relógio do mundo. Sem esses campos, tudo o que
  bate (projétil, explosão, marca no chão, feixe) chega no fim do uso, no alvo. Som, tremor e queda por distância saem do ponto do estouro.
- Junto de parede o corpo se afasta só no desenho e dobra braço e cotovelo; sem espaço para o corpo deitado, paira.

## Dentro de casa (#722, `power_indoors.gd`)

O ocupante traz o mesmo `power` de quem está na rua, e a casa aberta o entrega ao diretor quando muda, nunca por quadro. O efeito fica no
cômodo: as peças usam a variante do programa presa à caixa dele (a da rua não muda), e o que vai de um ponto a outro ocupa os cômodos das
duas pontas (só da mesma casa). O golpe e a luz param na parede, do lado de quem golpeou. A luz não tem sombra (uma só
custava 5% do quadro): alcança até a parede mais próxima e, perto de uma, recua até 1 m para o meio do cômodo. O som
perde volume e agudo a cada parede ou laje até o corpo do jogador; pelo vão da porta passa inteiro. Na casa fechada nada aparece na rua, nenhuma luz sai e o som chega abafado. O rastro não é cortado.
No relevo (#308), andar, piso e paredes contam do patamar do lote, e o boneco da casa aberta entra na conta pela posição no mundo.

## Teclas (só com poder no corpo; trocáveis em Opções > Controles)

O **clique** usa o que está na mão, na direção da mira (#1452). O jeito vem do dado (`manner`): `hold` age enquanto se segura, `charge` carrega e sai ao
soltar, o resto é um por clique; a forma um clique veste e outro tira. A mira ganha a cor do poder e o alcance. **R**, com um toque, abre a roda única com os
poderes e as formas daquele corpo (mouse ou 1–8; a roda do mouse ou o 9 passa a página; Esc cancela): escolher põe na mão, não dispara · **F** segurada concentra energia, só em quem sabe
(`charges`); nos outros não faz nada nem aparece · **Shift** duas vezes: supervelocidade, mesmo parado, a 40% do topo (duas de novo apagam), com o mundo sempre no mais devagar que o corpo consegue; a roda do mouse
muda só o esforço, a velocidade dele · quem voa decola com **dois toques em Espaço** (#1308); no ar, **Espaço** segurado sobe, **Ctrl** desce, soltar fica na altura; descer até o chão pousa; dois toques no ar o soltam, e dois na queda o seguram. Quem corre tem a barra de **fôlego** (`breath`). Painel aberto, texto, janela sem
foco ou corpo largado soltam tudo. A mira segue `aim`, `rangeM` e `needsTarget` do poder: além do alcance, vai até ele; o que não precisa de
alvo (explosão) sai em volta de si. O motor decide; a recusa aparece na barra de atalhos. Opções > Vídeo: **Reduzir clarões** vale na hora, também
no que já está aceso, na troca de forma e no pouso. Quem tinha posto outra ação numa destas teclas fica com ela; a ação nova vai para uma livre, e quem já jogava é avisado uma vez.

## Ver e medir sem jogar

- `--steps "fx:<id>[,s]"` toca um efeito ou veste uma forma em quem está mais perto; sem o bloco no servidor, usa o exemplo dos testes.
- `--steps "power:<id>[,s]"` e `"form:<id>[,s]"` (vazio = o corpo de sempre): o corpo conduzido usa o poder ou troca de forma pelo jogo, como
  a tecla. Os três dão `push_error` quando nada acontece: ninguém à vista, corpo sem poder, id que não há, recusa do motor.
- `--steps "fxstress:50;perf:10"` mede com 50 efeitos vivos; `fxstress:0` limpa.
- Galeria sem servidor: `godot --path client/godot res://tools/power_fx.tscn -- out=<pasta> [only=<id>] [light=day|dusk|night]
  [cam=near|iso] [forms=1] [poses=1] [damage=1] [data=<json>]` (os três somam); painel: `res://tools/power_hud.tscn`.

## O relógio das formas (`form_feel.gd`, #1370)

Vale para quem joga e porta um poder com `Forms`. Com a roda aberta, um mostrador acende no pulso esquerdo e a figura da forma apontada se ergue ao lado,
no tamanho e com o corpo de `Presentation.forms` (criatura inteira: [criaturas.md](criaturas.md)). A troca bate duas vezes. A 12 s do fim (tempo de quem joga) o pulso bate e a borda da tela avisa; a 4 s,
bate mais depressa. «Reduzir clarões» deixa a borda firme. Os sons são feitos no cliente.

## Orçamento

64 efeitos, 200 desenhos, 8 luzes, 10 vozes de som e 5 sustentações. 50 efeitos do exemplo com a câmera perto: 185 desenhos e 193 nós;
além de 34 u, onde ficam só as peças principais: 100 e 108. ~0,4 a 0,5 ms de script por quadro em CPU de nuvem (`tests/test_power_fx.gd` barra o teto).
Lotado, sai o mais longe da câmera e todo efeito vivo mantém ao menos 1 desenho; o do jogador entra sempre, inteiro. As sustentações são as
mais próximas, com a do jogador garantida. Sem efeito vivo nem ninguém com poder à vista,
nenhum `_process` corre e o quadro não consulta nada (contado nos testes); o painel dorme até chegar um observável. Prédio ferido: até 3 desenhos, nada por quadro; as peças
ficam no prédio e só a malha troca, seguindo o telhado e a parede que ele desenhou.
