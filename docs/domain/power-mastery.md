# Domínio do poder (#1444)

Quem tem um poder está num de quatro níveis: **Descobriu, Controla, Domina, Mestre**. O nível sai dos pontos de domínio
(`MasteryMilli`, 0 a 100, que já existiam) **e** do que a pessoa viveu com o poder (os marcos). Vale igual para o corpo do
jogador e para qualquer morador. O domínio é **um só por pessoa**, não por poder.

## Chegar já sabendo (#1435)
Na criação do personagem e ao dar um poder, escolhe-se o nível de cada um (`mastery`, junto de `id` e `origin`). Os marcos continuam por viver. Sem dizer
nada, quem nasceu com o poder já o controla e os outros acabam de descobri-lo. Enquanto o domínio for um só por corpo, vale o maior dos escolhidos.
Num servidor que outras máquinas alcançam, só o administrador dá poderes. `PLAYER_POWERS_MAX=<nível>` (por exemplo `controla`) deixa um personagem novo chegar com
eles até esse nível; sem isso, ninguém de fora chega com poder. O catálogo diz a cada um `mayArrive` e `masteryMax`.

## O dado: um lugar só
`scenarios/catalog/power-mastery.json` define os níveis, os marcos e como se treina. A tela, a criação do personagem e o motor leem
daqui. O cenário pode trazer o seu em `Extraordinary.Mastery` (`PowerMasteryLoader`, estrito: o erro cita o campo).

| Campo | O que é |
|---|---|
| `Levels[]` | `Id`, `Name`, `Text`, `From` (pontos), `Marks` (marcos diferentes), `CostPercent`, `CooldownPercent`, `SlipPercent` |
| `Marks[]` | `real`, `train`, `lesson`, `scare`: nome, como se faz e quantas vezes (`Times`) |
| `Lesson` | pontos por lição, horas de descanso, carinho mínimo de quem ensina (0 a 100) |
| `Seasoned` | o nível mínimo de quem já convivia com o poder |
| `PerUse`, `RealFactor` | quanto ensina um uso quando o poder não diz, e quantas vezes mais numa situação de verdade |
| `SlipFactor`, `SlipFear` | que parte de um uso ensina a vez em que ele escapou, e o medo que deixa |

Nenhum nível pode depender da lição: sem professor por perto ainda se chega a Mestre (o carregador recusa o contrário).

## Quem usa o bloco
- **Mundo novo** com poderes: entra no carregamento do cenário (`ForNewWorld`). Mundo sem poderes: chega no recorte do primeiro poder dado.
- **Mundo salvo antes** e cenário montado em código sem o bloco: `Mastery` nulo, nada muda; a tela mostra só o nome do nível, pelos pontos.

## O que muda com o nível (`PowerMastery`)
- **Gasto** da reserva (`energy.spend`) e **recarga**: 85% em Domina, 70% em Mestre. A tela lê o custo já com o desconto.
- **Escapar**: quem ganhou o primeiro poder dentro do mundo (`PowerPath.New`) e ainda não controla pode vê-lo escapar: 30% com zero ponto,
  caindo em linha até zero em Controla. Escapou = paga energia e recarga, nada sai, a pessoa se assusta, quem olhava viu, e ela aprende um
  pouco. O sorteio é do RNG do mundo, pela invocação. Poder passivo e o que não gasta reserva não escapam.
- O que já existia segue: reserva maior (`MasteryScale`), formas por treino.
- **Fora**: alcance e força por nível (cada efeito tem o seu número; não há um ponto só), e treino de poder passivo ou da corrida.

## Marcos
- `real`: usar com alguém em cima dele há pouco, acudindo quem foi atacado, ou ajudando alguém ferido (saúde < 50).
- `train`: todo outro uso que ensina, e a carga de energia de 10 s ou mais.
- `lesson`: aprender com quem sabe mais. `scare`: a vez em que escapou.
Subir de nível vira fato (`PowerMastered`), uma vez por nível, e entra no diário.

## Aprender com quem sabe (`PowerLessons`)
Ensina quem está num nível acima, tem um poder do mesmo tipo e gosta de quem aprende (`CareFor` ≥ `MinCare`). Só pede quem **sabe** que o
outro tem poder: viu-o usar ou mora com ele. Uma lição por dia (`PowerTaught`).
- Moradores: na varredura horária, à toa ou conversando no mesmo lugar.
- Jogador: só quando pede ("Pedir que ensine…") ou se oferece, na roda da pessoa. O outro pode recusar.

## Começar sabendo (criação do personagem, #1435)
`PowerMastery.Begin(world, npcId, levelId)` põe os pontos do nível e marca `PowerPath.Known`: **sem** os marcos, sem fato de ter subido, e a
tela diz "Você já convivia com ele antes desta história". Precisa ser chamado de dentro de um comando registrado, para o replay repetir.
Sem escolha: nascença e quem já tinha no começo do mundo = Controla; quem ganha depois = Descobriu.

## API
- `GET /powers/catalog` → `mastery[]`: os níveis, do mais baixo ao mais alto (para a criação).
- `GET /players/{id}/goals` → `power` e `GET /players/{id}/powers` → `domain` (`PowerMasteryView`): nível, `points`, `fraction`, `knew`,
  `slipPercent`, `gains[]`, `next` (`pointsLeft`, `marksLeft`, `gains[]`), `marks[]`, `training[]` (com quanto ensina cada uso, quem ele sabe que
  ensina e se há gente olhando), `levels[]` e `at` (os nomes em ordem e a posição). Ausentes sem poder.
- Na tela (`power_card.gd`): a trilha dos níveis, "Faça isto agora", os marcos em anéis e o que o próximo nível traz. O susto só aparece enquanto pode acontecer.

## O que é salvo
`PowerRuntime.Path` e, para quem perdeu o poder, `PowerPractice.Path` (retomado com o próximo). Os dois nulos e omitidos em mundo antigo.
