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

**Quem chega de fora sem casa** entra na mesma regra quando tem domicílio próprio e sem teto, o que o PR #925 faz na primeira
necessidade urgente. Até lá, a pessoa sem domicílio nenhum não é coberta.

## Medido
Vila de cerca de 100 pessoas, todas as casas derrubadas de uma vez, vivos um ano depois, 11 sementes (1 a 10 e 13):

| Quando | Antes | Agora |
|---|---|---|
| Dia 300 (outono) | 6 a 29 em dez sementes, 76 na outra (média 17) | 89 a 103 (média 96) |
| Dia 90 | 85 a 97 | 95 a 104 |

Sem perda de casa, o mundo é idêntico ao de antes (mesmo hash em
1 ano, 3 sementes de 2 mundos).

Com um terço das casas derrubado no dia 300 (6 sementes), 67 das 73 famílias são acolhidas na primeira semana e 94 a 106 pessoas vivem
um ano depois. Com a vila toda no chão a acolhida só começa quando as primeiras casas ficam prontas (9 a 14 famílias no dia 90).

### Num grande incêndio (com o PR #718)
Medido antes da acolhida por laço entrar nesta regra.

28 casas acesas de uma vez, sem ninguém apagando; 6 sementes, vivos um ano depois, só com o #718 e com ele mais o abrigo:

| Incêndio no | Só o #718 | Com o abrigo | Do que morriam | Do que morrem agora |
|---|---|---|---|---|
| dia 1 | 5 a 43 (média 18) | 37 a 45 (média 41) | sede 290, fome 71, frio 45 | fome 102, homicídio 119, frio 21, sede 9 |
| dia 300 | 2 a 51 (média 16) | 30 a 103 (média 51) | sede 423, fome 31, frio 30 | homicídio 98, fome 67, frio 29, sede 14 |

Ninguém morre queimado nem emigra; 64 e 53 pessoas são banidas ou fogem da justiça, quase todas por crime da carestia. O que ainda
derruba a vila é o grão: o fogo chega ao celeiro e leva cerca de 90%. Quando ele não chega lá, 95 a 102 vivem (#892).

## Fonte e confiança
- Abrigo de neve ocupado: cerca de 7 °C acima do ar de fora (medição de estudantes, Colby-Sawyer College), baixa. **Escolhidos**: 5 °C para o de
  galhos, que deixa passar ar, e 6 h de trabalho.

## Não entregue
- #891: partida quando não há como reconstruir e abrigo à vista no jogo.
- #892: quem perde também toda a comida da vila morre, com ou sem casa.
