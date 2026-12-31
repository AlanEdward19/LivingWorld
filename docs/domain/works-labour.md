# Trabalho de obra: ferramenta, prática, favor e a vez na fila (#205)

As regras são dados em `StreetRules` (`Felling`, `Queue`, `Favors`, `PavingNeed`, `WorkSkill*`). Regra nula = como era antes.
Nos testes e relatórios, `LW_205=off` desliga todas, e `nofelling|noqueue|nofavors|nopaving|noskill`, uma só.

## Cortar na mata (`Cities/Works/Felling.cs`)

- **Qual ferramenta**: a do catálogo da economia (a mesma do campo). Mundo cuja economia não tem ferramenta corta como antes: não há o que ter,
  emprestar nem comprar.
- **De quem**: a da casa de quem corta; a de quem encomenda; a de um colega da obra; a do lugar onde trabalha; a de um amigo que a empreste
  (afeto do mutirão). Sem nenhuma livre, quem encomenda compra a mais barata da cidade, paga com moeda. Quem não a tem em casa passa para pegá-la.
  A mesma peça não vai com duas pessoas. Na obra paga pela cidade, o tesouro compra e a peça fica na casa de quem corta.
  Colega e amigo não levam a da casa onde mora alguém de um jogador; a obra que essa casa encomendou usa a dela.
- **Qual árvore**: das seis vivas mais perto do lote (até 32 células), a que custa menos horas por unidade posta na obra, contando a ida, o corte e a
  volta. Uma árvore nova dá três vezes mais trabalho por unidade, e quem corta passa por ela.
- **Gasto**: cada hora de corte gasta a parte de uma hora do desgaste anual da ferramenta (`WearPerWorkerYear` ÷ horas do ano de trabalho). A gasta
  de vez sai do mundo; se era emprestada, quem encomenda paga outra. Quem não acha nenhuma entra no livro de encomendas do ferreiro.
- **Tempo** de uma carga = as horas de `HouseGatherHours` × ferramenta × prática × madeira ÷ corpo:

| Fator | Valor | De onde |
|---|---|---|
| Sem ferramenta | 5,1 × | menor razão pedra:aço de Saraydar e Shimada (1971): 5,1 a 6,4 |
| Prática | até −40% | escolha; cresce 0,01 por hora (10 mil horas = mestre) |
| Dureza | metade do tempo, pela Janka | carvalho 1120 lbf = 1; pinho 540, faia 1300 |
| Porte | 40% do tempo é derrubar | seção ∝ d², madeira ∝ d²·altura: por unidade cai com a altura |
| Corpo | capacidade de trabalho | massa muscular, saúde e força já do motor |

- **Luz**: ninguém sai se não chega com luz e corta uma hora antes de voltar; quem corta larga a tempo da volta e a jornada dele começa mais cedo
  pela ida, nunca antes do nascer do sol. O tronco pela metade fica na pilha e quem vem depois continua dele, no próprio ritmo
  (guarda-se a parte cortada, não as horas);
  quem passa uma semana sem voltar à mata cede a viagem a outro.
- **Jogador**: na turma, só recebe viagem se está no lote com ordem de trabalhar e não há outro; a ferramenta só fica com ele na árvore. `PlayerTasks` usa a mesma conta de tempo e de gasto; a luz não o impede, ele decide se corta no escuro. A peça que ele leva (`BodyTask.ToolHome`) conta como em uso, e a que outro levou não serve a ele. Só essa
  se gasta; se ela acaba na mão, o corte para. A oferta da mata diz o tempo e, sem ferramenta, o motivo e o tempo com uma (`cut`: `ms`, `tooledMs`,
  `noTool` = `none` ou `in-use`); a tarefa em curso diz `busy.untooled`.

Bronze corta quase como aço (Mathieu e Meyer, 1997), por isso só há "com" e "sem". Aproximações: o pinho usa o valor genérico de pinho, o amieiro o do
amieiro-vermelho, o bordo o do bordo-vermelho e o freixo o do freixo-branco. Não achamos horas publicadas por peça de madeira lavrada: a base continua
a da AD-184.

## Levantar parede (#169)

- Quem trabalha em obra ganha prática (`WorkSkillId`, com o nome de tela em `WorkSkillName`) e rende até +50%; é chamado primeiro.
- Onde a obra virou ofício (#96), a habilidade do ofício e a prática são a mesma coisa: vale a maior das duas, uma vez, e é ela que faz o jornal subir.
- A obra da vez na fila da cidade é a de maior nota: falta de moradia × 3, gente sem vaga × 2 (só quem poderia ser contratado: fora aposentado,
  dependente, acamado e preso), obra de todos 0,5, parte já paga × 1. A que está em
  andamento só cede a vez a outra que passe dela por 0,5. A escolha é diária; a que perde a vez solta a turma, e o que vinha a caminho volta ao largo.
  Só há fila onde o cenário tem `BuildingRecipes`: hoje nenhum mundo do menu tem, e a regra não age neles.

## O favor (#206, `WorkFavors.cs`)

- Hora de ajuda na obra de outra casa vira favor entre as casas e dívida na relação (0,5 por hora). A dívida já pesa no empréstimo e na ajuda.
- Quem deve favor quer ajudar mais a casa que o ajudou, e as horas dele pagam. A obra pronta deixa a lembrança dos dois lados (`AidGiven|work`, em horas).
- Sem volta em 360 dias, cada mês tira 2 de afeto e confiança de quem ajudou, e o assunto aparece na conversa. No dobro do prazo, ninguém cobra mais.
- Quem recebe dá uma refeição a cada 6 h, da despensa, se sobra. A mesa pesa para quem decide ir.
- O dia de mutirão é a folga do calendário social (#149); sem ela, o dia em que os ofícios da cultura param; sem os dois, o dia de cada um.

## Calçar por lama e tráfego (#244)

O tempo que o calçamento poupa conta também a lama medida no ano da cidade (a que alonga a viagem) e o trilho das passagens do mês (0,05 a cada 200, até
0,3). As horas de assentar são por área (a célula tem 1,5 m de lado): cascalho 0,83 h/m², pedra 2,5 h/m²; antes eram 40 e 120 h por célula, número de
uma célula muito maior, e nenhuma rua se pagava. Sem braço, o jornal do calçamento sobe por semana até o que o tempo poupado paga (`WorthPm`); a obra
de teste da técnica, de uma célula, sobe até o teto. Antes não subia, ninguém ia, e nenhuma cidade aprendia a calçar. As passagens com carga não são contadas à parte: o motor não registra o peso de cada passagem.

## Fontes

- Razão pedra:aço: Saraydar e Shimada (1971), citados em <https://www.scribd.com/document/655151820/Axe-Heads-of-stones>
- Bronze × aço: <https://www.penn.museum/sites/expedition/a-tree-falls-in-philadelphia/>
- Tempo com machado de pedra: <https://archeologie.culture.gouv.fr/palafittes/en/felling-trees>
- Cascalho à mão: normas da OIT para obra com mão de obra intensiva (escavar 3,5 m³ e compactar 9 m³ por trabalhador-dia),
  <https://www.academia.edu/7463085/PRODUCTIVITY_NORMS>. Pedra: não achamos norma histórica; fica a razão 3:1 da AD-176.
- Dureza Janka: <https://www.engineeringtoolbox.com/wood-hardness-d_559.html>, <https://advantagelumber.com/janka.htm>
