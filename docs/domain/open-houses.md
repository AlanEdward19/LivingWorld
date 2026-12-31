# Prédio que ganha função pelo uso (#186)

> Como uma casa vira mesa, venda, pouso ou lugar de ofício sem que ninguém declare um tipo de estabelecimento. Código:
> `src/LivingWorld.Simulation/Cities/Houses/`, regra em `StreetRules.OpenHouses` (nulo = nenhuma casa abre).

## A cadeia

1. **Falta.** Uma vez por mês, `OpenHouseDecision.Read` lê das pessoas de agora: adulto que se sente só e tem moeda para voltar à
   mesa; quem dorme na rua, sozinho de favor, ou solteiro empregado em casa apertada (mais de `CrowdPerFloor` por andar).
2. **Meios.** Cada família vê só a falta até `ReachCells` da casa dela, desconta o que as casas abertas já atendem e conta o piso que
   sobra dos moradores (`CellsPerMember`). Desse piso saem os lugares e as camas que cabem.
3. **Conta e vontade.** Ganho = visitas que essa gente faria × (refeição − comida) + aluguéis. A chance do mês sai do ganho contra um mês
   de jornal, da ambição e do convívio de quem atenderia, menos o medo do risco. Decide no máximo uma casa por cidade e mês.
4. **Obra.** `BuildKind.Refit` é uma obra como as outras: horas, material e jornal pagos pela casa, feita por família, vizinhos e
   diaristas. Corre debaixo de telhado (o tempo não para) e o prédio segue em uso.
5. **Uso.** Pronta, sai `HouseOpened`, com causa no fim da obra e a falta no payload (`companhia:5`, `cama:1`).

## O dia a dia

- **Mesa:** quem sai a passeio tem a casa aberta como mais um destino. Quem chega com fome come da despensa da casa; sem fome, bebe.
  Paga a quem atende. Sem lugar na hora, sem ninguém da casa ou sem comida, não é atendido, e a casa conta isso.
- **Venda:** quem tem menos de dois dias de comida em casa leva da porta o que sobra.
- **Carestia:** com a cozinha do celeiro aberta (#191), a casa só serve e vende o que passa de `DearthKeepDays` (8) dias de comida da família.
- **Cama:** a pessoa se muda, com a parte dela da despensa, e paga por mês. Atrasou mais que `GraceMonths`: volta aos pais ou fica sem
  teto. Quem viaja também dorme nela por noite (`GuestLodging`). O criado dorme onde serve. O único adulto de uma casa com crianças pode
  sair: sorteio por mês (`LeaveChildrenChance`), que o cuidado, a generosidade e o afeto dele por elas baixam até zero. Se sai, elas são
  crianças sós e alguém as acolhe (`OrphanCareSystem`).
- **Quem um jogador conduz:** nada disso acontece sem ordem. A cama, a refeição e a comida para levar chegam como proposta (`bed`, `meal`,
  `goods`), e à porta ele também pode pedir (mesa, comida, cama por uma noite: um pedido paga uma noite, pelo preço dito; quem levanta no meio dela volta à cama sem pagar de novo). A casa de uma família em que ele decide só serve e aluga
  com o sim dele (`host`, vale `HostMonths`). Sem resposta, é recusa.
- **Despensa:** a casa compra a mais o que vendeu no mês anterior. Nenhuma comida ou moeda nasce aqui.

## Mudar, crescer, fechar

- O verbo que mais rendeu em um ano (`OpenHouse.Dominant`) manda no nome e na descrição; quando muda, o nome muda.
- A família que paga a obra se mudou: a obra para. Se foi no dia em que acabou, o andar fica, e quem mora ali abre a casa, se pode e quer.
- Mais gente voltou do que foi atendida: a casa paga outra obra, de lugares ou, sem piso, de mais um andar (`Building.Reshaped`).
- Quem atendia e morreu, saiu, foi preso, passou a depender de cuidado ou se aposentou passa a casa a outro adulto dela. O aposentado sem
  substituto segue; o preso e o dependente, não.
- Fecha com `CloseMonths` sem ninguém (`sem-gente`), ou quando não resta na casa quem possa atender (`sem-dono`). Em chamas
  não recebe ninguém; o fogo que a leva (#210) a fecha na hora (`fogo`), e quem alugava cama nela procura outra.

## Ofício em prédio que já existe

`SpareRoom.For` roda antes de levantar oficina nova: a frente da própria casa (sem foro), um prédio que ninguém usa (foro ao dono ou
à cidade; de casa vazia com título, ao dono dela), e a oficina de outro com piso de sobra (foro ao dono). A obra é menor (`InsideHoursPm`). Dono preso ou
conduzido: o prédio espera. Daí vêm a casa com ofício, o
prédio reocupado e o prédio de vários ofícios.

## Nome

`HouseNaming.NameOf`: palavra da língua da cultura de quem atende para o verbo dominante + nome da pessoa ("Torislorast de Morer").
`Describe` compõe o que o prédio faz, do que mais rende ao que menos rende ("casa de mesa e venda", "casa de pouso", "casa de ofício").

## Para o cliente

`buildingStates[].use` (ausente sem uso): descrição, nome, lugares, camas, ofícios, quem atende, hóspedes, preços, renda do ano e a
causa. O cliente desenha pelo que há (banco e lanterna na fachada, placa com o nome), nunca pelo nome. A obra dentro do prédio vem em
`works` com `insideBuildingId`, sem canteiro.

## O que segue valendo

Tipos declarados no cenário (hospedagem, oficina, prédios da fila da cidade) funcionam como antes; a casa aberta soma-se a eles. No
mundo de campainha (visita marcada) a regra não vale: ninguém entra na casa dos outros.

Por que a função vem do uso, e não de um tipo: `docs/adr/ADR-0087-funcao-do-predio-derivada-do-uso.md`.
