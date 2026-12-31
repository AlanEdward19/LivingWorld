# Gravidez e velhice no dia a dia da casa (#151)

A gestante no fim, a parida e o velho que já não dá conta mudam a rotina da casa. Regras em
`HouseholdCareRules` (`FamilyRules.Care`; nulo desliga e o mundo volta a ser o de antes), estado em
`CareLedger` (`WorldState.HouseholdCare`, nulo enquanto não há ninguém), sistema `HouseholdCareSystem`
(diário). O mundo de carreiras do sandbox tem licença e aposentadoria próprias e não passa por aqui.

## Quem entra e quem sai
Entra-se por evento e só quem está no livro é olhado; nenhuma casa é varrida por tick.
- **Gestante**: na concepção. Sai na perda ou no fim do resguardo (40 dias).
- **Velho**: no acerto mensal do corpo, a partir dos 50 anos, quando a **capacidade** cai abaixo de 0,60.
  Capacidade = músculo ÷ músculo que a mesma pessoa teria aos 30 × saúde. Não há idade fixa: quem tem
  72 anos e corpo segue no turno; quem tem 58 e não tem, para. Volta se passar de 0,65.
- **Dependente**: capacidade abaixo de 0,45 (deixa de ser acima de 0,50).

## O que muda
| Quem | Efeito |
|---|---|
| Gestante, do dia 180 ao parto | 35% dos dias de trabalho viram descanso |
| Parida | 14 dias sem trabalho nem passeio; 60% dos dias até o 40º |
| As duas, sem outro da casa que cubra | × 0,6 (a necessidade manda) |
| Quem cobre | perde 10% dos dias: antes de todos quem não tem emprego (a avó), depois a mãe, o marido |
| Velho que largou o pesado | deixa a vaga, não é contratado; em casa ensina: a criança aprende 1,3× |
| Ofício leve (`LightProfessionIds`) | continua até a dependência |
| Dependente | fica em casa e come da despensa; não busca água se outro puder |
| Quem cuida dele | perde 20% dos dias: filha, nora, cônjuge, outra mulher, quem tiver 14 anos ou mais; por fim o criado da casa (#192) |
| Dependente sem ninguém | risco de morte × 1,6 |

O dia é inteiro e sai de um sorteio por pessoa e dia, como no cuidado do doente.

## O velho sem ninguém
A cada 30 dias procura-se um parente na mesma cidade: filho, neto, irmão, sobrinho ou quem gosta dele.
Laço × meios × casa cheia escolhe quem é chamado; o altruísmo dele decide. Quem aceita recebe a casa do
velho inteira (o cônjuge vai junto) com a despensa (`ElderTakenIn`). Sem parente, ou com recusa, ele fica
só: a ajuda de sempre (`MutualAidSystem`) chega à casa dele, até a esmola do tesouro, e o risco é maior.
Os pesos são dado: `ChildBond` 1, `GrandchildBond` 0,7, `SiblingBond` 0,6, `NephewBond` 0,4, `AffectionBond` 0,5
(× afeto, a partir de `MinimumAffection` 50), `HostMeansHalfMonths`, `HostPoorWeight`, `HostCrowding`, `HostWillingFloor`.

## Quem está preso ou é mãe triste
Na cadeia, no asilo, escondido ou sequestrado (`WorldState.IsHeld`, [court-and-prison.md](court-and-prison.md)), a pessoa não cuida nem
cobre, e em casa ninguém deixa o trabalho por ela: outro da casa assume no dia. Sem outro, o velho procura um parente; a criança que
ele acolhia vai junto e ainda volta para os seus. O velho dependente e o preso também não cobrem as mamadas da mãe triste (#161).

## Personagem de jogador
Vale para o que o jogador criou, presente ou fora do mundo, e para o corpo que alguém conduz agora. O motor
não tira o emprego dele, não o faz faltar ao trabalho e não o muda de casa. A casa em que ele mora não é
desfeita, não perde a despensa e não recebe ninguém por decisão do motor. A dependência do corpo é vista,
para alguém da casa poder cuidar dele; ele só conta como cuidador quando não há outro.

## Cenário
Bloco opcional `HouseholdCare` no cenário ou período; só os campos dados mudam:
`{"HouseholdCare": {"ConfinementDays": 30, "LightProfessionIds": [4]}}`. `{"Enabled": false}` desliga.
Campo desconhecido ou fora de faixa recusa o cenário e diz o nome dele. Mundo salvo sem o bloco reabre sem a regra.

## De onde vêm os números
- Trabalho agrícola e econômico cai sobretudo no 3º trimestre e no começo da lactação (Embu, Quênia,
  169 casas, [PubMed 1496119](https://pubmed.ncbi.nlm.nih.gov/1496119/)). Onde a demanda aperta quase não
  cai (Tamang, Nepal, Panter-Brick): por isso o × 0,6 sem ajuda.
- Resguardo de 40 dias: prazo da purificação medieval
  ([resumo](https://www.medievalists.net/2014/02/oh-baby/)). Não achamos medida do descanso da camponesa.
- Necessidade diária não atendida e morte em um ano: razão de risco 1,96 (1,29–2,87) com uma e 1,37
  (1,07–1,75) com duas (He et al. 2015, [PMC4841172](https://pmc.ncbi.nlm.nih.gov/articles/PMC4841172)); 1,6 fica entre elas.
- Retirada sem idade fixa e contratos de sustento do velho na Inglaterra rural: Clark 1982
  ([resumo](http://hdl.handle.net/2027.42/68108)).
- **Sem fonte medida, calibração nossa**: 0,35, 0,6, 0,10, 0,20, 1,3 e os limiares 0,60 e 0,45. Os limiares
  saem do corpo do próprio motor: mulheres passam por 0,59 perto dos 65 e 0,40 aos 80; homens, 0,53 aos 70.
As fontes foram lidas só no resumo.

Vizinhos: [genetics-and-family.md](genetics-and-family.md), [illness.md](illness.md),
[hormones-and-reproduction.md](hormones-and-reproduction.md).
