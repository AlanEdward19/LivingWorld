# Técnica de construção: a cidade muda com o que inventa (#218)

Nenhuma casa tem época. Ela é feita com o que a cidade sabia no dia da obra, e muda quando alguém paga para refazer uma parte dela.
Regra: `StreetRules.Crafts` (`BuildingCraftRules`). Nula, ou com o bloco `Paving` desligado (#175), as casas ficam como sempre foram.
Código: `src/LivingWorld.Simulation/Cities/Crafts/`.

## Do começo ao fim
1. **Partes** são dado do cenário (`Parts`): parede, telhado, janela, fogo e escoamento no padrão. Cada nível diz quanto abriga do frio e do
   calor, quanto limpa o ar, quantos andares aguenta e quanto custa. Outro mundo declara outras partes; o motor não conhece nenhuma pelo nome.
2. **Ideia** (`BuildingCraftSystem`, uma vez por ano por cidade): a chance cresce com o número de pessoas hábeis e com o que a parte vale para
   a casa que mais precisa, e cai com o quadrado do nível. Só se inventa o nível seguinte ao que a cidade já tem.
3. **Tentativa**: a ideia abre uma obra numa casa de verdade, com o dobro das horas. A tecnologia (`building:<parte>`) nasce quando a obra
   fica pronta; obra abandonada não ensina nada.
4. **Espalha-se** entre cidades da mesma cultura pelo caminho das outras técnicas (`PavingTechniqueSystem`), por quem se conhece. **Perde-se:**
   sem ninguém vivo com mão para o nível, as casas prontas ficam e nenhuma nova é feita assim. Saber guardado por pessoa é a #818. Preso,
   ausente ou dependente de cuidado não conta. A técnica nova é da cultura de quem tem mais mão na cidade.
5. **Casa nova**: a família escolhe, do que mais rende ao que menos rende, as partes que cabem na moeda dela.
6. **Reforma**: cada mês a família dona compara o que a parte melhor vale em `PaybackYears` com horas e material. Quem vê vantagem encomenda
   com chance pequena (menor se avessa a risco). Casa de outro pede a licença do dono (`tenure.md`). A obra é a da reforma de #186: material, diarista, dia perdido, abandono.
7. **Desgaste**: a parte rende menos com os anos (`LifeYears` por nível) e só é refeita abaixo de `RepairBelowPm`.
8. **Fogo** (#210): a casa perdida leva a técnica com ela; a que se ergue no lugar é feita como casa nova, com o que a cidade sabe e quem paga pode.

A parede melhor também deixa subir um andar, só na casa apertada. A **rua** segue a mesma lógica: a cidade que calça com cascalho pode chegar à
pedra, e o trecho gasto é refeito com ela se as horas poupadas pagam.

## Quem usa
| O que a parte dá | Quem lê |
|---|---|
| Abrigo | risco de morte pelo frio e pelo calor do mês (`MortalitySystem`) |
| Abrigo | a lenha que a casa pede e o frio dentro dela sem fogo (`HearthSystem.Leaks`, #189): a parte que a parede segura não entra |
| Ar | sujeira da casa (`Quarter.HomeSqualor`): surtos, aversão ao bairro, escolha de onde morar |
| Andar | vagas da casa (`DwellingCapacity`) |
| Tudo | a escolha entre casas vazias (`BuildWorks.TakeVacant`) |

O valor do abrigo sai do clima do lugar: onde o ano é ameno, parede e telhado melhores não pagam a obra, e ninguém os inventa.

## De onde vêm os números
- **Mais gente, mais invenção**: Kremer (1993) mostra que, entre sociedades sem contato, as que começaram maiores tiveram mudança técnica mais
  rápida ([resumo](https://ideas.repec.org/a/oup/qjecon/v108y1993i3p681-716..html)). A taxa (`IdeaPerMasterYear`) **não** vem dele: foi
  escolhida para uma vila de cem pessoas achar poucas técnicas por século.
- **Casa velha refeita por dentro**: Hoskins (1953) datou de 1570 a 1640 a onda inglesa de andar de cima, janela com vidro e chaminé em
  casas medievais; a data e a unidade da onda são contestadas ([resumo](https://en.wikipedia.org/wiki/Great_Rebuilding)).
- Horas, material, vida e pesos de abrigo e ar são ordem de grandeza **a conferir**: nenhum saiu de medição citável.

## O que o jogador vê
`buildingStates[].fabric`: parte, o que desenhar (`look`), nível, tecnologia e quando ficou pronta. O cliente muda cor e inclinação do telhado,
cor da parede, tamanho da janela, chaminé e calha pelo `look`, nunca por época. Evento `BuildingImproved`, com a obra como causa.

## O que fica de fora
Ponte, muralha, praça construída, água encanada e luz de rua não existem no motor como estrutura; ver a issue citada no PR.

## Provas
`BuildingCraftTests` (invenção pela obra, regra desligada, desgaste, reforma, clima ameno, retrato e API) e `test_building_craft_218.gd`.
