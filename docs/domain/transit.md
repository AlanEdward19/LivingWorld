# Ônibus (#1367, #1541)

Uma linha de ônibus corta a cidade de uma ponta à outra do mapa, vai ao centro, que fica fora dele, e volta pelo mesmo caminho. Morador e jogador sobem pela
mesma porta. Tudo é dado: o bloco opcional `Transit` do cenário ou de um pacote. Sem ele, nada muda no mundo nem no hash. Os nove mundos modernos prontos
já têm a linha (`scenarios/catalog/transit.json`); nas épocas sem motor não há ônibus.

## O que precisa existir

- `Transit.Lines[]`: `Id`, `Name`, `Toward` (aonde vai), `EmployerType` (o tipo de lugar da garagem), `Vehicle` (modelo do catálogo de veículos), `Price`,
  `FromHour`/`FromMin`/`EveryMin`/`ToHour` (a tabela), `RideMin` (da borda do mapa ao centro), `AwayMin` (quanto fica fora), `StopEveryCells`, `ReachCells` (num mapa com várias cidades, até onde a linha vai a partir do meio da dela; 0: até a borda do mapa), `DwellSec`,
  `Crowd`/`Rush`/`RushHours` (os lugares que gente de outros bairros já ocupa), `FareShare` e `Breakdown` (a chance de quebrar num dia de serviço: dali até a noite não sai mais).
- Uma garagem na cidade: um `Workplaces[]` do tipo de `EmployerType`. Com `NoBuilding` e `OffMap`, ela fica fora do mapa e mesmo assim emprega (só cargo
  que não é `onSite`). O mesmo par serve para o escritório do centro, aonde se vai de ônibus.
- Motorista com turno (`Careers`). `posts` no cargo limita quantas pessoas cada lugar contrata nele: uma de manhã e uma de tarde.

O trajeto e as paradas não se escrevem: saem das ruas da cidade, pela mesma busca do carro, com o tamanho do ônibus. Cada parada fica na calçada. Entre duas saídas do mapa,
ou, se nenhuma deixa o ônibus passar, entre as bocas das ruas que chegam retas à borda. Uma vez por
dia o motor confere se uma obra fechou o caminho e, se fechou, traça outro. Rua em que o ônibus não cabe: a cidade fica sem linha.

## A viagem

Na hora da tabela, com motorista no trabalho e a rua livre, o ônibus entra no mapa. Com a rua tomada espera até três minutos; depois a viagem não sai. Os
carros das casas o veem como a outro carro e esperam por ele. Os moradores pagam do bolso para a garagem; a parte que fica do que os passageiros de fora pagam
vem do dinheiro de fora que a cidade guarda. A garagem paga o salário.

## Quem vai de ônibus

Cada morador compara o que tem:

- **Sem carro livre**, vai de ônibus se ele chega antes de quem anda a pé e há um de volta depois do turno.
- **Com carro**, compara a vaga no centro (`ParkPrice`, paga ao caixa da cidade) com duas passagens e o tempo a mais, que vale mais para quem ganha mais
  (`TimeWorth`). Gente prudente poupa; a outra paga pelo conforto.
- **No tempo livre**, pode ir passear no centro (passatempo `outing` com `place: "town"`).

Sai de casa a tempo, anda até a parada, espera, sobe, paga e vai sentado. Cheio, sem dinheiro ou se o ônibus não vem em `PatienceMin`, segue a pé e chega
tarde, e o desempenho do dia conta isso. Na volta é igual: sem motorista, quebrado ou com a rua fechada, vem a pé, mais tarde, e não paga. Se quem
dirige morre ou é preso no meio da viagem, todos descem ali. No mundo que anda de hora em hora ninguém vê o meio do caminho: a volta se acerta e se paga no fim do turno.

## Quem joga

Perto da placa (duas células), "Sua vida" oferece cada parada da linha, com a hora e o preço. Espere ali: ao sair de perto, a viagem é desfeita. A bordo o
corpo vai com o ônibus e não anda; desce na parada escolhida. Para ir trabalhar no centro o corpo usa o carro da casa, se há um livre.

No cliente: placa com nome, tabela e preço (`bus_stops.gd`), e quem vai a bordo sentado nos bancos do modelo (`usePoints` de nome `ride`).

## Limites

- Um ônibus por linha e por cidade de cada vez; ele não desvia de gente a pé no motor (no cliente freia, como os carros).
- Passageiro em pé não existe: sem banco livre, espera o próximo.
- Ônibus entre cidades é a issue #1503.
