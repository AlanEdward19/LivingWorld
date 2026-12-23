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
- **Cama:** a pessoa se muda, com a parte dela da despensa, e paga por mês. Atrasou mais que `GraceMonths`: volta aos pais ou fica sem
  teto. Quem viaja também dorme nela por noite (`GuestLodging`).
- **Despensa:** a casa compra a mais o que vendeu no mês anterior. Nenhuma comida ou moeda nasce aqui.

## Mudar, crescer, fechar

- O verbo que mais rendeu em um ano (`OpenHouse.Dominant`) manda no nome e na descrição; quando muda, o nome muda.
- Mais gente voltou do que foi atendida: a casa paga outra obra, de lugares ou, sem piso, de mais um andar (`Building.Reshaped`).
- Fecha com `CloseMonths` sem ninguém (`sem-gente`), ou quando a família sai ou acaba (`sem-dono`).

## Ofício em prédio que já existe

`SpareRoom.For` roda antes de levantar oficina nova: a frente da própria casa (sem foro), um prédio que ninguém usa (foro ao dono ou
à cidade), e a oficina de outro com piso de sobra (foro ao dono). A obra é menor (`InsideHoursPm`). Daí vêm a casa com ofício, o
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

## Decisão (texto sugerido para o ADR; número a reservar)

**Contexto:** o que um prédio é vinha de tipos escritos no cenário. **Decisão:** a função é derivada do que rende no prédio, com três
verbos do motor (mesa, venda, cama) e os ofícios já existentes; abrir, crescer e fechar são decisões pagas de quem mora nele.
**Alternativas recusadas:** lista de estabelecimentos com requisitos (é a lista que a #186 quer tirar); prédio novo por função (a cidade
antiga não mudaria). **Consequências:** estado novo no prédio (`Open`, no hash), quatro eventos novos, API aditiva.
