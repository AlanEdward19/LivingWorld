# Cliente Godot: o que cai do céu, visto do chão (#904)

> Parte do [README](../README.md). Os acontecimentos: [cosmos-events.md](../../../docs/domain/cosmos-events.md). A viagem no espaço: [cosmos.md](cosmos.md).

O motor diz o quê, onde, quando, de que rumo e de que tamanho. O cliente só mostra: nada é sorteado na tela, e o que varia sai do `id`.

| O que se vê | De onde vem |
| --- | --- |
| Riscos no céu | `meteorShower`: o radiante e a taxa por hora. Só de noite, com céu aberto e a câmera na rua |
| Bola de fogo, rastro, luz que gira as sombras | `impact`, `fall`, `arrival`: `entryAzimuthDeg`, `entryAltitudeDeg`, `diameterM` e a hora |
| Estouro no ar | `impact` com `type` `airburst`: a bola incha e se apaga no céu; não toca o chão nem deixa cova |
| Estrondo | sai no toque e viaja a 343 m/s até quem olha; de longe, abafado; dentro de casa, mais baixo |
| Cova | `craterKm`, na `cell`; a brasa apaga em horas, a cova se alisa em pouco mais de um ano. Na serra, ela e o casco seguem a encosta e se reassentam se o chão mudar |
| Casco ou pedra | o objeto do mundo (`leavings` com `fellMs`), com as peças e os materiais do projeto (`/designs/{id}`) |

## Quem sabe o quê
- Uma chuva, um impacto ou uma pedra vêm com a antecedência que o motor der, e a cena toca na hora dele.
- Uma **chegada** ninguém espera: sem o token de administrador ela só aparece depois da queda. O pacote do servidor traz a hora inteira já andada, e o
  relógio da tela ainda vai alcançá-la: quase sempre a descida toca na hora do motor. Se já passou, ela corre logo em seguida. A cova e o casco
  esperam o toque.
- Quem segue a nave pelo espaço (#1181) vê a queda ao pousar: ela espera a câmera descer, com a vila já pronta se houver uma à vista. Quem fica passeando no espaço por mais de 40 s acha só a marca.
- Mundo a mais de 4 h por segundo, ou queda antiga: só a marca no chão. Salvar e abrir mantém a cova e o casco, sem repetir a cena.
- Mudar a velocidade no meio da descida não a apaga: ela segue do mesmo ponto, mais devagar ou mais depressa. Se passar a faltar mais de 30 s, sai do céu e volta na hora dela.
- Fora do mapa, só cai aqui o que vem para este planeta, até 700 km; quem nunca abriu o espaço também a vê.
- Pausado, ela para no ar, e o clarão se apaga. O objeto só se aponta e se clica depois do toque.
- Na vista de cima, a copa que taparia a queda ou a cova no meio da tela é recortada, como na cidade (#448).

## Conforto
*Reduzir clarões*: sem clarão na tela e sem tremor (como nos poderes), luz a um quarto e a explosão mais fraca. *Tremor da câmera* e o volume de efeitos
valem para o estrondo. Duas quedas juntas: só uma faz sombra.

## Peças (`Scenes/sky/`)
| Arquivo | Papel |
| --- | --- |
| `sky_watch.gd` | a única peça viva sem nada no céu: sem nó e sem `_process`; olha uma vez por segundo, junto do som ambiente |
| `sky_host.gd` | a cola com o jogo: relógio, câmera, luz, chão, som |
| `sky_math.gd` | as contas: rumo, descida, som, clarão, riscos |
| `fall_show.gd`, `meteor_show.gd` | a queda e a chuva; nascem na hora e morrem no fim |
| `sky_marks.gd` | cova, casco e fumaça; só gasta quadro enquanto fumega |
| `sky_warm.gd` | ruído, malhas, sons e programas prontos antes da primeira queda, um por quadro, quando o mundo tem céu |
| `sky_steps.gd` | os passos de captura |

Shaders em `shaders/sky/`; sons sintetizados por `tools/make_audio.gd`. Fogo e poeira usam os programas dos poderes.

## Custo
Sem nada no céu: nenhum nó, 3 µs a cada olhada (uma por segundo) e 0,3 µs por quadro (medido em 2026-12-24, sem tela). Pareado, desenho por
software, 5 pares: `stress:500` 1,5 → 1,6 FPS e Vila 1,4 → 1,4. Na serra, a malha da cova se faz uma vez, no toque: 5 a 7 ms a de um casco, 25 ms
a de 200 m. Numa RTX 3050 (2026-12-24, 4 pares): céu vazio 222 → 219 FPS; durante a queda, 224 FPS. O pior quadro da primeira queda da sessão é
15,0 ms com o cache de programas vazio e 9,6 ms com ele (antes do `sky_warm.gd`, de 60 a 246 ms, e 3 s na primeira vez da máquina); o da cova nascendo na serra, 6,4 ms.

## Capturas e medida
Passo `skyfall:<cena>[,chave=valor…]` (a lista completa está no topo de `sky_steps.gd`): `nave`, `pedra`, `impacto`, `ar`, `chuva`, `nada`. `rua` põe o
olho no lugar mais aberto; `x=…,y=…` olha para uma célula; `antes` e `depois` prendem o instante; `horas` mostra o que ficou; `espera` aguarda uma de verdade.

```bash
bash scripts/godot-dev.sh --path client/godot --resolution 1600x900 -- --steps "wait:3;city;wait:3;light:22,summer,clear;skyfall:rua,limpo=1,sobe=8;perf:5,antes;skyfall:nave,rumo=-60;perf:9,queda;shot:queda.png;skyfall:nada;perf:5,depois;quit"
```
