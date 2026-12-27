# ADR-0090: O serviço vendido para fora e o serviço público têm de onde receber

- **Status**: aceito
- **Data**: 2026-12-27
- **Decisores**: sessão de orquestração (por delegação do dono, reversível); agente da #694

## Contexto
Nos quatro mundos de herói o escritório e a escola só gastavam. Pagavam cerca de 80 mil moedas por mês de salário com o caixa declarado no
período e, em 48 de 48 rodadas de cinco anos, os dois zeravam. Do outro lado, a cidade guardava o que a compra de fora, o IPTU, a água e a
luz pagam (perto de 22 mil por mês) e quase não gastava: 1,1 milhão parado no mês 60. A moeda andava num sentido só.

## Decisão
- **O escritório vende as horas cumpridas.** `Careers.outsideSales` diz o cargo que vende para fora do mapa. A nota de cada turno é o
  salário das horas feitas vezes a margem. Sem ninguém trabalhando não há nota.
- **A escola é serviço público.** `Careers.publicServices` diz o tipo de local, quanto a cidade paga por pessoa atendida, de quantos em
  quantos dias e a faixa de idade. Sem aluno não há repasse; com a bolsa curta, a escola recebe o que houver e corta gente como outra casa.
- **Quem paga é o tesouro da cidade**, que já era a economia de fora (AD-357). Assim, o que entra de fora nunca passa do que a cidade
  mandou para fora mais o imposto (`WageTaxRate`). Nenhuma moeda é cunhada, nem para o repasse da escola.
- **A ordem é aposentadoria, serviço público, gente de fora.** O que a cidade deve aos dois primeiros não entra em `OutsideFunds`.
- **Uma nota leva só uma fração do caixa de fora** (`fundsShare`), para a oficina e o chamado de fora também receberem.
- **Desligado por padrão**; sem os blocos, o mundo e o hash são os de antes. Ligado nos quatro períodos de herói.

## Alternativas consideradas
- Aumentar o caixa inicial: adia o fim e não cria circulação.
- Receita fixa por mês: seria mesada, e pagaria um escritório vazio.
- Cunhar a receita de fora: a vila encheria de moeda, porque o que ela compra de fora já fica no tesouro.
- `CityPurse` (#168): reparte a sobra por morador e supõe vila sem governo; pagaria sem trabalho em troca.

## Consequências
- **Positivas**: o que a cidade recebe volta como salário no mesmo mês; o escritório não depende mais só do caixa do começo.
- **Negativas / trade-offs**: o imposto de 30% tira do salário de todos, do vigia ao gerente. O caixa declarado de escritório, escola e
  loja de móveis segue virando poupança das casas até acabar; o emprego que a vila sustenta sozinha é menor que o do começo.
- **Números**: margem 1,5, fração 0,02, 40 moedas por aluno por semana e imposto 0,3 são calibração do jogo, não dado medido.
- **Regra completa e medidas**: `docs/domain/service-income.md`.
