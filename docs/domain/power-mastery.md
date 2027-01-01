# Domínio do poder (#1444)

Cada poder de uma pessoa está num de quatro níveis: **Descobriu, Controla, Domina, Mestre**. O nível sai dos pontos daquele poder
(0 a 100) **e** do que ela viveu com ele (os marcos). Quem domina o fogo e ganha o voo descobre o voo do zero. Vale igual para o
corpo do jogador e para qualquer morador.

**Do corpo inteiro**, qualquer que seja o poder treinado: a reserva de energia e as formas (`MasteryMilli`, que já existia). Carregar a
energia parado treina só isto. **Poder que age sozinho** (passivo, ou que não gasta a reserva) não tem nível: aparece só pelo nome.

## Chegar já sabendo (#1435)
Na criação do personagem e ao dar um poder, escolhe-se o nível de cada um (`mastery`, junto de `id` e `origin`). Os marcos continuam por viver. Sem dizer
nada, quem nasceu com o poder já o controla e os outros acabam de descobri-lo; a tela começa nesse nível (`mastery` de cada origem no catálogo) até o jogador escolher. O poder que age sozinho não oferece nível (`trains: false` no catálogo).
Num servidor que outras máquinas alcançam, só o administrador dá poderes. `PLAYER_POWERS_MAX=<nível>` (por exemplo `controla`) deixa um personagem novo chegar com
eles até esse nível; sem isso, ou com um nível que não existe (o log avisa ao ligar), ninguém de fora chega com poder. Vale igual pela rota e pelo canal `/players/ws`. O catálogo diz a cada um `mayArrive` e `masteryMax`.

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

Nenhum nível pode depender da lição nem do susto: treinar e usar quando valeu bastam para chegar a Mestre (o carregador recusa o contrário).

## Quem usa o bloco
- **Mundo novo** com poderes: entra no carregamento do cenário (`ForNewWorld`). Mundo sem poderes: chega no recorte do primeiro poder dado.
- **Mundo salvo antes** e cenário montado em código sem o bloco: `Mastery` nulo, nada muda; a tela mostra só o nome do nível, pelos pontos.

## O que muda com o nível (`PowerMastery`)
- **Gasto** da reserva (`energy.spend` e o que o voo e a escalada cobram por segundo) e **recarga**: 85% em Domina, 70% em Mestre. A tela lê o custo já com o desconto.
- **Escapar**: quem ganhou o poder dentro do mundo (`PowerPath.New`) e ainda não o controla pode vê-lo escapar: 30% com zero ponto,
  caindo em linha até zero em Controla. Escapou = paga o que o uso cobra e a recarga (o voo só cobra no ar: nada), nada sai, a pessoa se assusta, quem olhava viu, e ela aprende um
  pouco. O sorteio é do RNG do mundo, pela invocação. **Nunca escapa** de quem está no
  ar, pendurado ou em supervelocidade, nem quando a saúde já paga o que falta, e escapar não aplica os danos de falha do poder (`FailureModes`) nem o preço no corpo (`Toll.Harms`, saúde): só cansa.
- O que já existia segue: reserva maior (`MasteryScale`), formas por treino.
- **Fora**: alcance e força por nível (cada efeito tem o seu número; não há um ponto só), e treino de poder passivo ou da corrida.

## Marcos
- `real`: usar com alguém em cima dele há pouco, acudindo quem foi atacado, ou ajudando alguém ferido (saúde < 50).
- `train`: todo outro uso que ensina. Os marcos também são de cada poder.
- `lesson`: aprender com quem sabe mais. `scare`: a vez em que escapou.
Subir de nível vira fato (`PowerMastered`), uma vez por nível, e entra no diário.

## Aprender com quem sabe (`PowerLessons`)
Aprende-se um poder por vez. Ensina quem tem o mesmo poder, ou um que faz a mesma coisa, num nível acima, e gosta de quem aprende (`CareFor` ≥ `MinCare`). Só pede quem **sabe** que o
outro tem poder: viu-o usar ou mora com ele. Uma lição por dia, de que poder for (`PowerTaught`).
- Moradores: na varredura horária, à toa ou conversando no mesmo lugar, e só enquanto a lição leva adiante. Criança que ainda não pode usar o poder não aprende.
- Jogador: só quando pede ("Pedir que ensine: <poder>") ou se oferece, na roda da pessoa. O outro pode recusar.

## Começar sabendo (criação do personagem, #1435)
`PowerMastery.Begin(world, npcId, powerId, levelId)` põe, só naquele poder, os pontos do nível e marca `PowerPath.Known`: **sem** os marcos, sem fato de ter subido, e a
tela diz "Você já convivia com ele antes desta história". Precisa ser chamado de dentro de um comando registrado, para o replay repetir.
Sem escolha: nascença, quem já tinha no começo do mundo e o poder dado pela autoria sem dizer a origem = Controla; quem ganha depois = Descobriu.

## API
- `GET /powers/catalog` → `mastery[]`: os níveis, do mais baixo ao mais alto (para a criação).
- `GET /players/{id}/goals` → `power` (`PowerStoryView`): `powers[]`, `body[]` (reserva e formas, em texto) e `alone[]` (os que agem sozinhos). Cada
  poder (`PowerMasteryView`): `id`, `power` (o nome), nível, `points`, `fraction`, `knew`,
  `slipPercent`, `gains[]`, `next` (`pointsLeft`, `marksLeft`, `gains[]`), `marks[]`, `training[]` (com quanto ensina cada uso, quem ele sabe que
  ensina e se há gente olhando), `levels[]` e `at` (os nomes em ordem e a posição). Ausentes sem poder.
- Na tela (`power_card.gd`): com mais de um poder, todos lado a lado e um aberto; do aberto, a trilha dos níveis, "Faça isto agora", os marcos em anéis e o que o próximo nível traz. O susto só aparece enquanto pode acontecer.

## O que é salvo
`PowerRuntime.Paths` (um `PowerPath` por poder vivido) e, para quem perdeu os poderes, `PowerPractice.Paths` (retomado se o poder voltar). Os dois nulos e omitidos em mundo antigo.
