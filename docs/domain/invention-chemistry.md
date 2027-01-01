# Química inventável: remédio e contracepção (ADR-0045, #177)

Remédio e contraceptivo só existem se alguém inventar. O cenário declara o que as substâncias fazem ao corpo; o motor
mede a mistura; quem vive o problema prova. São efeitos abstratos do motor: nomes genéricos, nenhuma planta nem receita real.

## Ligar
Bloco opcional `Invention.Chemistry` do cenário. Ausente = sem química: snapshot e hash iguais aos de antes. `{}` = a química
padrão (`ChemistryRules`); cada campo presente troca o do padrão. Validado na borda (`ChemistryScenarioBlock`): campo
desconhecido, fora da faixa ou doença que não existe no cenário vira erro com o nome do campo. Sem `Targets` escrito, o cenário cujo
número de doença é outra doença é recusado: o remédio trataria a errada.

## Peças
- **`SubstanceSpec`**: efeito por eixo (‰ por dose; negativo piora), toxicidade (‰ por dose), minutos de colheita, se só há
  à beira d'água. Eixos padrão: fertilidade, febre, fluxo, peito, dor.
- **`ChemistryTarget`**: peso de cada eixo no problema e o teto da época. Id 0 = não engravidar; > 0 = a doença com esse id.
  Doença sem alvo não tem remédio possível (a peste, no padrão).
- **`Preparation`**: até 3 substâncias com até 3 doses. Id = FNV-1a do problema e da mistura; guarda quem, quando e de qual partiu.
- **`ChemistryLedger`** (canônico, `InventionLedger.Chemistry`; nulo até o primeiro problema vivido): preparados, quem sabe
  (fidelidade, o que acha que faz e o mal que viu), quem busca (pessoa × problema), quem usa e os que se perderam.

## Avaliador (`ChemistryEvaluator`, só inteiros)
Efeito = Σ doses × (eixos · pesos), menos 8% por substância além da primeira, até o teto. Serve se passar de 150 ‰ e a
toxicidade não passar de 600 ‰. É a verdade do mundo: **ninguém a lê**, só o corpo a sente. Mal de um tratamento (ou mês de uso) com `x` ‰ acima de 300: `x` × 0,02 pontos de saúde e
`x²`/1000 × 20 por milhão de risco de morte (`Death` com a causa `intoxicacao`). Na gestação (#937), cada ‰ acima do seguro soma 400 por milhão
de risco de perdê-la e tira 0,06 ponto de saúde de quem vai nascer; a perda pesa contra o preparado como 20 pontos.

## O problema (evento, nunca varredura)
- **Morte por doença**: a casa, os pais, o cônjuge e os amigos ganham frustração na força da lembrança do morto (AD-138).
- **De cama sem remédio**: o doente e quem cuida, pouco por caso.
- **Parto** com os filhos desejados já em casa (4, sem contar quem acaba de nascer), ou com a mãe fraca: a mãe, e o pai pela metade; pobreza e saúde ruim
  somam 50% cada. A frustração cai 5% por mês.

## Inventar, ensinar, vender
Quem passa do limiar e não tem em casa quem saiba tenta com chance de abertura, tempo livre e habilidade (na contracepção,
também da norma). Pensa em 6 misturas a partir da que falhou e do que sabe, julga com a própria crença (erra a medida e vê
efeito onde não há: `JudgmentNoisePm`, `IllusionPm`) e prova a melhor. Passou mal: larga. Senão nasce uma **suspeita**, com a
esperança de quem a imaginou.

## Acreditar
Cada caso tratado conta para a casa e para quem deu: morreu, não serviu; sarou, o preparado leva o crédito com 50% de chance, mais
o dobro da parte do tempo que encurtou. No uso contra gravidez, 4 meses sem engravidar contam a favor e engravidar conta
contra. O efeito percebido é a esperança (peso de dois casos) com os casos vistos. Com 3 casos, acima de 500 ‰ confirma; abaixo,
larga (e segue contando depois). Assim **se acredita às vezes no que não serve** e se larga às vezes o que serve.

A prova usa a bancada (#936): colhe na margem ou na mata e prepara em casa, nas horas em que está lá (`PrototypeBench.OpenMixture`).

A suspeita só se usa em casa. O confirmado se ensina a casa e amigos com perda (`PickLearner`), e quem não tem quem lhe dê compra
de quem a casa conhece ou um amigo indica, pelo tempo de preparo ao salário do ofício. **Preparar custa** a quem faz: 20 min e a colheita do
que não tem guardado, das horas livres de sete dias; de cama, sem horas ou sem a substância por perto, não há preparado (`Preparer`). Entre vários, vale o maior efeito percebido × fidelidade − mal percebido
(50 ‰ por ponto de saúde que se viu perder). Sem moeda, fica sem. Quem morre leva o saber; o último leva o preparado (lápide, se foi confirmado). O que matou
um doente a casa deixa de fazer.

## Usar
- **Remédio** (`OutbreakSystem.ProcessOnsets`): o cuidado do doente é o maior entre `DiseaseRules.CareLevel` e efeito ×
  fidelidade, sobre as reduções de letalidade e duração que o perfil da doença declara. `Infection.RemedyId` guarda qual.
- **Contraceptivo** (`NatalitySystem.ContraceptiveProtection`): multiplica a chance do ciclo por 1 − efeito × fidelidade; o
  resto é a taxa de falha. **Só adultos** (`AdultAgeYears`, 18; menos que isso é erro do cenário): vale para o parto que pesa,
  provar, aprender, ensinar, fornecer e usar. Começa por mês quem quer parar e tem de quem receber: chance × norma (`AcceptancePm`, por cultura em
  `AcceptanceByCulturePm`) × abertura × amigas que usam. Larga ao engravidar, sem quem faça ou sem moeda, ao sentir que
  faz mal, por si (1%/mês) ou aos 50 anos.
- O corpo que um jogador conduz não prova, não toma e não usa nada sozinho; quem já usava para ao ser conduzido.
- Com química no mundo, a categoria de tecnologia `fertility-control` (AD-139) não conta; sem química, vale o gancho
  antigo, também só para adultas (`Contraception.AdultAgeYears`, 18; #992).

## Ver e medir
`GET /designs` lista os preparados (`function` "remedy" ou "contraceptive") e `GET /designs/{id}` traz `preparation` (o que
trata, mistura, efeito, toxicidade, quem usa, se já foi confirmado). Eventos: os da invenção (`DesignPrototyped`, `PrototypeFailed`,
`DesignLearned`, `DesignSold`). `LW_CHEMISTRY=on` (ou um número: a aceitação em ‰) liga nos relatórios; o
`demography-report` soma as linhas `quimica`.

## A conferir
Todos os números são escolhidos na ordem de grandeza, sem fonte: potência e toxicidade das substâncias, tetos por doença,
eficácia de 80% no uso perfeito, filhos desejados, aceitação de 40%, risco de intoxicação, casos para confirmar e crédito de quem sarou.
