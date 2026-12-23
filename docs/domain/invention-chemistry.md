# Química inventável: remédio e contracepção (ADR-0045, #177)

Remédio e contraceptivo só existem se alguém inventar. O cenário declara o que as substâncias fazem ao corpo; o motor
mede a mistura; quem vive o problema prova. São efeitos abstratos do motor: nomes genéricos, nenhuma planta nem receita real.

## Ligar
Bloco opcional `Invention.Chemistry` do cenário. Ausente = sem química: snapshot e hash iguais aos de antes. `{}` = a química
padrão (`ChemistryRules`); cada campo presente troca o do padrão. Validado na borda (`ChemistryScenarioBlock`): campo
desconhecido, fora da faixa ou doença que não existe no cenário vira erro com o nome do campo.

## Peças
- **`SubstanceSpec`**: efeito por eixo (‰ por dose; negativo piora), toxicidade (‰ por dose), minutos de colheita, se só há
  à beira d'água. Eixos padrão: fertilidade, febre, fluxo, peito, dor.
- **`ChemistryTarget`**: peso de cada eixo no problema e o teto da época. Id 0 = não engravidar; > 0 = a doença com esse id.
  Doença sem alvo não tem remédio possível (a peste, no padrão).
- **`Preparation`**: até 3 substâncias com até 3 doses. Id = FNV-1a do problema e da mistura; guarda quem, quando e de qual partiu.
- **`ChemistryLedger`** (canônico, `InventionLedger.Chemistry`; nulo até o primeiro problema vivido): preparados, quem sabe
  (fidelidade), quem busca (pessoa × problema), quem usa e os que se perderam.

## Avaliador (`ChemistryEvaluator`, só inteiros)
Efeito = Σ doses × (eixos · pesos), menos 8% por substância além da primeira, até o teto. Serve se passar de 150 ‰ e a
toxicidade não passar de 600 ‰. Mal de um tratamento (ou mês de uso) com `x` ‰ acima de 300: `x` × 0,02 pontos de saúde e
`x²`/1000 × 20 por milhão de risco de morte (`Death` com a causa `intoxicacao`).

## O problema (evento, nunca varredura)
- **Morte por doença**: a casa, os pais, o cônjuge e os amigos ganham frustração na força da lembrança do morto (AD-138).
- **De cama sem remédio**: o doente e quem cuida, pouco por caso.
- **Parto** com os filhos desejados já em casa (4), ou com a mãe fraca: a mãe, e o pai pela metade; pobreza e saúde ruim
  somam 50% cada. A frustração cai 5% por mês.

## Inventar, ensinar, vender
Quem passa do limiar e não tem em casa quem saiba tenta com chance de abertura, tempo livre e habilidade (na contracepção,
também da norma). Pensa em 6 misturas a partir da que falhou e do que sabe, julga com a própria crença (erra a medida e vê
efeito onde não há: `JudgmentNoisePm`, `IllusionPm`) e prova a melhor. A maioria falha e algumas envenenam quem prova. Quem
sabe ensina casa e amigos com perda (`PickLearner`); quem não tem quem lhe dê compra de quem sabe na cidade, pelo tempo de
preparo ao salário do ofício. Sem moeda, fica sem. Quem morre leva o saber; o último leva o preparado (lápide). O que matou
um doente a casa deixa de fazer.

## Usar
- **Remédio** (`OutbreakSystem.ProcessOnsets`): o cuidado do doente é o maior entre `DiseaseRules.CareLevel` e efeito ×
  fidelidade, sobre as reduções de letalidade e duração que o perfil da doença declara. `Infection.RemedyId` guarda qual.
- **Contraceptivo** (`NatalitySystem.ContraceptiveProtection`): multiplica a chance do ciclo por 1 − efeito × fidelidade; o
  resto é a taxa de falha. Começa por mês quem quer parar e tem de quem receber: chance × norma (`AcceptancePm`, por cultura em
  `AcceptanceByCulturePm`) × abertura × amigas que usam. Larga ao engravidar, sem quem faça ou sem moeda, ao sentir que
  faz mal, por si (1%/mês) ou aos 50 anos.
- Com química no mundo, a categoria de tecnologia `fertility-control` (AD-139) não conta; sem química, o gancho antigo fica
  como estava, para não mudar o hash.

## Ver e medir
`GET /designs` lista os preparados (`function` "remedy" ou "contraceptive") e `GET /designs/{id}` traz `preparation` (o que
trata, mistura, efeito, toxicidade, quem usa). Eventos: os da invenção (`DesignPrototyped`, `PrototypeFailed`,
`DesignLearned`, `DesignSold`). `LW_CHEMISTRY=on` (ou um número: a aceitação em ‰) liga nos relatórios; o
`demography-report` soma as linhas `quimica`.

## A conferir
Todos os números são escolhidos na ordem de grandeza, sem fonte: potência e toxicidade das substâncias, tetos por doença,
eficácia de 80% no uso perfeito, filhos desejados, aceitação de 40%, risco de intoxicação.
