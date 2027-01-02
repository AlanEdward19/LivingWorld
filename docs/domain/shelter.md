# Quem perde a casa (#831)

Vale para qualquer causa: fogo, impacto, despejo. Os números são do cenário (`CityLayout.Streets.Shelter`, com `Enabled` para desligar). O motor não pergunta por quê; olha só se a família foi posta para fora e
ainda não tem casa (`Household.LostHome`).

## O que acontece
| Passo | Regra | Onde |
|---|---|---|
| Acolhida | Só quem quer: parentesco 40 + altruísmo × 0,4 + afeto por alguém dela ≥ 60, com o que comer e sem acolher outra família. Nem quem vendeu a casa, abandonou a família ou o cenário manda à rua (`OnItsOwn`). Dividem mesa e água até a casa nova | `TakingIn`, `BuildWorks` |
| Abrigo | Sem quem acolha: à meia-noite, antes da geada (6 h de trabalho no mínimo), alguém de pé da família levanta um. Se são só crianças ou doentes, um adulto da cidade que queira (a mesma conta) | `ShelterSystem` |
| Lugar | O próprio lote; se um prédio de outro está em cima, a obra que a família já abriu; senão o prédio de trabalho mais perto cujo dono queira, ou sem dono | `ShelterSystem.PlaceFor` |
| Rua | Ninguém quis e não há lugar nem braço: a família dorme fora, com vento, chuva e geada | — |
| Jogador | Nada muda sem ele: recebe a proposta de ir ("oferece a casa") ou de receber ("pede para ficar na sua") e pede o abrigo no menu de si mesmo | `LifeOfferActs`, `LifeRequests` |
| Vida nele | É o lugar para onde a família volta: dorme no chão, guarda água e comida, come, busca água na fonte | `Household.IsHomeless` falso no abrigo |
| Frio | Sem vento nem chuva, e 5 °C mais quente que fora; ainda adoece e mata em noite de geada | `WeatherSystem`, `ShelterRules.WarmthC` |
| Fim | Some quando a família volta a ter casa ou muda de cidade | `Household.MoveIn`, `JoinCity` |

A casa nova sai pelo caminho de sempre: vaga na cidade ou obra (`BuildWorks`, `LodgingSystem`). A família no abrigo continua
"sem casa" para quem decide moradia, mudança de cidade, bairro e metas do jogador (`LostHome`).

**Quem perdeu a casa não foge de quem está fraco ao lado.** Perto de alguém à beira da morte, a pessoa larga o que faz e vai embora.
Numa vila arrasada há sempre alguém assim: a "viagem" se refazia a cada despertar, sem destino (morria de sede com água consigo)
ou entre a venda e o abrigo, dia e noite, sem comprar a comida que havia; a fraqueza dela assustava a seguinte. Agora ela segue
com o que tinha escolhido (`BehaviorDecisionSystem`).

**Quem sai de casa sem despejo (#1426)**: quem se separa, muda de cidade, ou a criança que sobra, com domicílio próprio e sem moradia. Onde se
compra a partir de casa (`Shopping.groceries`), o lar conta como sem casa desde que nasce e segue a tabela; compra, come e bebe a pé enquanto isso.
Quem ficou assim por outro caminho (ou num mundo salvo antes) é achado à meia-noite, com o tempo de levantar o abrigo já contado: não passa
a geada daquela noite sem chance. Antes a vontade de comprar virava cama, e morria de sede em quatro dias com dinheiro no bolso. Ninguém volta
de favor à casa do ex. Em qualquer lar, quem já descansou não fica na cama por ter fome.

**Quem muda de cidade deixa a casa vazia (#1426)**, em qualquer época: o dono vende ou aluga, e a família procura outra onde chegou. O aluguel em
aberto se paga com o que há na carteira; o que faltar o locador perde, avisado (`rent-lost`), e todas as contas da casa saem do nome dela
(`CareerWork.CloseHouse`). Com o mapa cheio, quem está sem casa não volta só porque a antiga ficou vazia se algum adulto da família tem trabalho onde
está, ou enquanto a vaga do chefe segue aberta ali, por até `MigrationOpeningWaitDays` dias desde a chegada (60, duas voltas do mês de quem contrata).

**Quem constrói sem ter teto (#1426)** segue procurando casa: se uma vaga na cidade, entra nela e larga a obra, que sozinho e sem dinheiro leva meses.
Quem muda de cidade larga a obra da antiga. A que um jogador encomendou fica até ele decidir.

**Quem chega de fora sem casa** entra na mesma regra quando tem domicílio próprio e sem teto, o que o PR #925 faz na primeira
necessidade urgente. Até lá, a pessoa sem domicílio nenhum não é coberta.

## Medido
Vila de cerca de 100 pessoas, todas as casas derrubadas de uma vez, vivos um ano depois. "Antes" é sem a regra (11 sementes, 1 a 10 e 13);
"agora" são as sementes 1 a 12, com a acolhida só de quem quer:

| Quando | Antes | Agora |
|---|---|---|
| Dia 300 (outono) | 6 a 29 em dez sementes, 76 na outra (média 17) | 88 a 106 (média 97) |
| Dia 90 | 85 a 97 | 92 a 104 (média 98) |

Com a vila toda no chão quase ninguém tem casa para oferecer: 4 famílias acolhidas em 24 vilas na primeira semana, as outras em abrigo.
Com um terço das casas derrubado no dia 300 (12 sementes), 132 das 142 famílias acham quem as acolha em 30 dias, 6 erguem abrigo, nenhuma
dorme fora, e 92 a 106 pessoas vivem um ano depois. Sem perda de casa, o mundo é idêntico ao de antes (mesmo hash em 1 ano, 3 sementes de 2 mundos).

### Num grande incêndio (#210)
28 casas acesas de uma vez numa vila de 100, sementes 1 a 6, vivos um ano depois. "Antes" é o incêndio sem o abrigo:

| Incêndio no | Antes | Agora | Do que morriam | Do que morrem agora |
|---|---|---|---|---|
| dia 1 | 5 a 43 (média 18) | 79 a 88 (média 85) | sede 290, fome 71, frio 45 | fogo 78, frio 4, doença 3 |
| dia 300 | 2 a 51 (média 16) | 76 a 97 (média 86) | sede 423, fome 31, frio 30 | fogo 85, frio 2, doença 4 |

De 32 a 42 prédios viram ruína em cada vila. Quem morre agora morre queimado (as regras de queimadura da #1299 valem para o incêndio), não
de sede nem de fome depois dele.

## Fonte e confiança
- Abrigo de neve ocupado: cerca de 7 °C acima do ar de fora (medição de estudantes, Colby-Sawyer College), baixa. **Escolhidos**: 5 °C para o de
  galhos, que deixa passar ar, e 6 h de trabalho.

## Não entregue
- #891: partida quando não há como reconstruir e abrigo à vista no jogo.
- #892: a vila que perde também toda a comida; nestas medidas não aconteceu.
