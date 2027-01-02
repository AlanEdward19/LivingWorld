# O dinheiro que volta: o posto reposto e a prefeitura que se ajusta (#1426)

Os mundos de herói (`noite-do-berco` e `campina-do-poente`) perdiam o emprego em dez anos. As peças abaixo são dado opcional de `Careers`:
sem elas, nada muda. A moeda só troca de mão.

## Por que as cidades se desfaziam
1. **O posto único.** O cargo no bairro (`onSite`) valia por uma pessoa no prédio (#285). Quem saía de uma redação de doze só era reposto
   quando a redação ficava vazia. Em dez anos quase toda carreira tinha uma pessoa por prédio, com empresa e hospital cheios de dinheiro.
2. **O dinheiro não voltava.** A bolsa da cidade paga o serviço público, a aposentadoria e as vendas para fora (ADR-0090). Recebia só parte do
   salário e as contas da casa. O resto parava na poupança das famílias e no caixa das empresas.

Consertar só o posto segura o emprego, mas seca a bolsa: no ano 6 em uma cidade e no ano 9 na outra, com a poupança das famílias subindo sem fim.

## As peças
- **`rules.openingStaffIsPost`**: a equipe com que cada prédio abre (`CareerStart`) é o quadro dele, por carreira e turma. Saiu uma pessoa,
  a vaga reabre e aparece para o jogador e para o NPC nos lugares de sempre. Com a mesma nota, vale a turma a que falta mais gente: a noite do
  quartel não some atrás do dia. O caixa que segura a folha (`cashReserveDays`), a habilidade, a idade e a distância continuam valendo.
- **`bills[].surplus`** = `{keepPerPerson, share, salesTax, payTo, gains}`: a casa gasta, a cada vencimento, a fração `share` do que passa de
  `keepPerPerson` por morador. O dinheiro vai aos tipos de local de `payTo` (e aos de `also`, que fazem o mesmo papel em outra cidade) com alguém empregado, primeiro os da
  própria cidade, e
  `salesTax` dele à bolsa. Os moradores ganham `gains` (diversão, companhia). Sem folga ou sem loja aberta, ninguém gasta nem fica devendo.
  A casa com alguém conduzido por um jogador fica de fora: ele gasta como quiser.
- **`publicServices[].keepDays`**: o repasse se divide pelo quadro de cada local. Quem tem menos caixa que esses dias de folha recebe ao menos
  a folha do período; quem tem mais, no máximo a folha. Se a bolsa não cobre tudo, cada serviço leva a mesma parte, a cidade avisa, e quem não
  recebe o salário sai (`unpaidShiftsToLeave`): o serviço encolhe, e nenhuma moeda nasce.
- **`cityBudget`**: a cada `everyDays`, a cidade compara a bolsa com a reserva (`reserveDays` dias do gasto médio dos três últimos meses). O
  aperto anda de 0 a 1000, no máximo `stepPm` por vez, e volta a cair quando a bolsa se refaz. Com aperto:
  - a empresa paga até `companyPerYear` ao ano sobre o caixa que passa de `companyKeepDays` dias de folha (e de `companyKeep`);
  - a casa paga até `housePerYear` ao ano, na conta `houseBill`, sobre a poupança que passa de `houseKeepPerPerson` por morador;
  - a cidade contrata menos fora: as notas de `outsideSales` encolhem até `contractCut`.
- A aposentadoria que um povoado sem bolsa não paga vem da cidade vizinha de mercado mais perto que pode: até um milésimo da bolsa dela por pessoa.
- Perto da reserva há uma folga de um passo, para o imposto não subir e descer todo mês.
- O jogador fica sabendo: a notícia `CityTaxChanged` sai quando o imposto começa, a cada quarto do teto, quando acaba, e quando a bolsa corta o
  serviço público ou volta a pagar. A conta da casa diz quanto dela é imposto sobre a poupança.

A reserva de `noite-do-berco` é de seis anos de gasto, perto do cofre com que a cidade grande abre: o imposto começa cedo e fica baixo. Com dois
anos, a bolsa caía sem parar até a metade antes de alguém pagar. Em `campina-do-poente` são quatro anos, com teto de 12% e passo de 100: as
cidades gêmeas têm serviço público maior, e o imposto de 6% não o cobria.

O quadro do serviço público também é dado: `MaxVacancies` é o teto, e quem procura emprego o enche. O hospital que atende sessenta moradores
abria com três pessoas, chegava a vinte no primeiro ano e custava mais que tudo o que a cidade recebia. Hoje são dez; a delegacia de Pedra-Chave, sete; a polícia de Centrolândia, oito em vez de dezesseis (quatro guardas de ronda já na abertura). O hospital de
Centrolândia abre com cinco anos de folha no caixa: a nota de fora paga metade das horas dele (`markup` 0,5), e o resto sai desse caixa.

## A empresa rica
A corporação tem seis milhões e vende pouco para fora: paga dez ou seis salários, o imposto e a maior parte do próprio prejuízo. É esteio, e não
ralo: se fecha, a cidade perde os salários e o imposto dela. A regra olha o caixa, não o nome: serve a qualquer empregador.

## Os valores destes mundos
| Dado | Antes | Agora | Por quê |
|---|---|---|---|
| Nota de fora: redação | 1,0 | 0,45 | o resto vem do leitor (`surplus`) |
| Nota de fora: corporação | 0,8 | 0,1 | tem caixa para bancar |
| Nota de fora: cozinha e lanchonete | 1,0 | 0,7 e 0,65 | o resto vem do freguês da cidade |
| Repasse da escola, por aluno e semana | 40 | 100 | 40 pagava um terço da folha |
| Repasse dos bombeiros, por morador e semana | 26 | 36 | um dos quartéis quebrava |

## Medido
Dez anos de `noite-do-berco`, bolsa das cidades em milhões (abre com 4,04) e empregos (abre com 71):

| Semente | Bolsa antes: anos 1, 5, 10 | Agora | Empregos antes, ano 10 | Agora | Casas pobres, ano 10 |
|---|---|---|---|---|---|
| 6944 | 3,41 · 1,35 · 0,61 | 3,86 · 3,65 · 3,67 | 21 | 71 | 56% → 18% |
| 301 | 3,37 · 1,61 · 1,15 | 3,87 · 3,60 · 3,34 | 17 | 71 | 69% → 24% |

Mortes de fome e sede em dez anos: 7 → 0 na 6944 e 0 → 0 na 301. A soma de toda a moeda é a mesma no primeiro e no último dia.

Cinco anos de `campina-do-poente`, bolsa em milhões no fim de cada ano (sementes 6944 e 301):

| Cidade | abre | ano 1 | ano 2 | ano 3 | ano 4 | ano 5 |
|---|---|---|---|---|---|---|
| Megalópolis | 4,00 | 3,85 e 3,85 | 3,73 e 3,70 | 3,63 e 3,62 | 3,53 e 3,53 | 3,46 e 3,45 |
| Centrolândia | 4,00 | 3,49 e 3,49 | 3,18 e 3,18 | 2,99 e 3,10 | 2,80 e 2,97 | 2,81 e 2,87 |
| Pedra-Chave | 4,00 | 3,43 e 3,43 | 2,99 e 3,00 | 2,76 e 2,78 | 2,56 e 2,67 | 2,39 e 2,48 |

Empregos: 164 no ano 1, 160 no ano 5. Casas pobres: de 28% e 30% para 6% e 10%. A queda freia porque o aperto cresce com a distância até a reserva. A ajuda a quem passa fome não chega à casa que
ainda tem um pão por boca (regra antiga, de todos os mundos).

## Limites
- A delegacia, o hospital e a corporação só empregam: fechar uma delas tira salário e imposto, mas não muda o crime nem a saúde do bairro.
- Na semente 301 a bolsa de `noite-do-berco` ainda cai devagar: 3,70 no ano 3, 3,34 no ano 10.
- Os outros mundos modernos ainda têm o posto único: o dado ainda não foi ligado neles.
- O teste longo é `HeroCityPurseTests` (um ano por noite; dez com `LW_PURSE_MONTHS=120`).
