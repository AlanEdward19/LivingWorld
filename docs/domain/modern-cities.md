# Metrópoles prontas (#1367)

Duas cidades grandes de hoje abrem no menu já com gente morando e trabalhando: **Porto Aurora** (`porto-aurora`) e **Serra Clara**
(`serra-clara`). São só dado de cenário, em `scenarios/periods/`: o motor não conhece nenhuma.

## O que há em cada uma

- Mais de 150 moradores com nome, cara, idade, família e jeito próprios, em 62 famílias: casal, mãe sozinha, avó com filho, irmãos, gente só.
- Moradia de quatro tipos: prédios de três andares pela cidade, a **área rica** (o prédio caro e uma casa grande vaga), o **subúrbio** (casas
  vagas) e a **periferia** (cortiços e uma casa vaga). O aluguel ocupado vai de 120 a 720 por período; a casa vaga mais cara pede 900. Os melhores
  cargos do começo ficam mais com quem mora bem. As casas próprias são iguais e o motor escolhe o lote delas: não formam bairro.
- Os crimes contra a pessoa vêm ligados, como nos outros mundos. A violência sexual (`SexualViolence`) e o sequestro de quem quer alguém que não o
  quer (`Kidnapping.PossessionMinVictimAgeYears`) são só entre maiores de 18 anos. Nada é descrito: o motor guarda só o fato e as consequências.
- Cada pessoa tem a sua cama, e só o casal divide a dele, também no prédio com várias famílias (`FamilyBeds`).
- Dois mercados, supermercado, lanchonete, restaurante, feira, dois escritórios, escola, hospital, delegacia, loja de móveis, salão de beleza, cinco lojas de roupa ([moda](fashion.md)) e um bar,
  todos com prédio, mobília, vagas e gente na folha, menos a feira, que é só a banca na praça.
- Parque, lago ou mar, ruas calçadas, moradia vaga para alugar pelo celular ([celular e aluguel](phone-and-renting.md)).
- Crime, furto, incêndio, doença, casamento, separação e nascimento ligados.

## Peças novas de dado (valem em qualquer mundo ou pacote)

- **`AuthoredHouseholds[].Rental`**: o nome de uma moradia de `Rentals`. A família começa morando ali, com contrato e conta de aluguel; várias
  cabem no mesmo prédio, até as vagas dele (`BuildingRecipes[].HousingCapacityProvided`). Nome errado ou prédio cheio é erro ao carregar.
- **`Cells` pintado**: em vez de uma célula por linha, `{ Terrain, Biome, Altitude?, Patches: [{ X, Y, Width, Depth, Round?, Terrain?, Water? }] }`.
  O chão de base cobre o mapa e cada mancha pinta por cima, na ordem.
- **`Rooms.shapes`** agora vale também para local de trabalho e prédio de aluguel: o hospital nasce do tamanho que a mobília dele pede.
- **`scenarios/catalog/city.json`**: balcão, gôndola, mesa de trabalho, arquivo, carteira, quadro, cama de hospital, cama de solteiro e
  cadeira de salão.
- **`Home.build.essentials[].elsewhere`**: os cômodos aonde a peça vai se não couber no dela (a pia, na cozinha). Sem cômodo de reserva, uma
  peça que não faz falta cede o lugar. Vale na casa térrea; na de mais andares a peça sobe (#1234).

## Fazer outra cidade

`python3 scripts/metropole.py` gera os dois arquivos a partir da lista `CITIES` (nome, semente, clima, manchas do chão, bairros e lugares).
Acrescente uma entrada e rode de novo, ou copie um arquivo pronto e edite à mão. O sorteio é semeado: mesma lista, mesmo arquivo.

## Dinheiro

A moeda só muda de dono. O caixa da cidade paga a escola, a polícia, a parte pública do hospital e as horas vendidas a quem vem de fora
(ADR-0090); imposto, IPTU e aluguel do cortiço voltam para ele. Os moradores guardam mais do que gastam, então os caixas descem devagar.

## O que falta

Transporte público, bairros de casas próprias no mapa; preço e crime por bairro como regra própria (hoje a diferença sai do aluguel, do cargo e da casa).
