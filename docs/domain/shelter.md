# Quem perde a casa (#831)

Vale para qualquer causa: fogo, impacto, despejo. O motor não pergunta por quê; olha só se a família foi posta para fora e
ainda não tem casa (`Household.LostHome`).

## O que acontece
| Passo | Regra | Onde |
|---|---|---|
| Abrigo | No dia seguinte (6 h de trabalho no mínimo), alguém de pé, da família ou da cidade, levanta um abrigo | `ShelterSystem` |
| Lugar | O próprio lote; se um prédio de outro está em cima, a obra que a família já abriu; senão o prédio de trabalho mais perto | `ShelterSystem.PlaceFor` |
| Vida nele | É o lugar para onde a família volta: dorme no chão, guarda água e comida, come, busca água na fonte | `Household.IsHomeless` falso no abrigo |
| Frio | Sem vento nem chuva, e 5 °C mais quente que fora; ainda adoece e mata em noite de geada | `WeatherSystem`, `WeatherRules.ShelterWarmthC` |
| Fim | Some quando a família volta a ter casa ou muda de cidade | `Household.MoveIn`, `JoinCity` |

A casa nova sai pelo caminho de sempre: vaga na cidade ou obra (`BuildWorks`, `LodgingSystem`). A família no abrigo continua
"sem casa" para quem decide moradia, mudança de cidade, bairro e metas do jogador (`LostHome`).

**Quem perdeu a casa não foge de quem está fraco ao lado.** Perto de alguém à beira da morte, a pessoa larga o que faz e vai embora.
Numa vila arrasada há sempre alguém assim: a "viagem" se refazia a cada despertar, sem destino (morria de sede com água consigo)
ou entre a venda e o abrigo, dia e noite, sem comprar a comida que havia; a fraqueza dela assustava a seguinte. Agora ela segue
com o que tinha escolhido (`BehaviorDecisionSystem`).

## Medido
Vila de cerca de 100 pessoas, todas as casas derrubadas de uma vez, vivos um ano depois, 11 sementes (1 a 10 e 13):

| Quando | Antes | Agora |
|---|---|---|
| Dia 300 (outono) | 6 a 29 em dez sementes, 76 na outra (média 17) | 89 a 103 (média 94) |
| Dia 90 | 85 a 97 | 93 a 101 |

Um ano depois ninguém está sem casa em nenhuma das sementes. Sem perda de casa, o mundo é idêntico ao de antes (mesmo hash em
1 ano, 3 sementes de 2 mundos).

## Fonte e confiança
- Abrigo de neve ocupado: cerca de 7 °C acima do ar de fora (medição de estudantes, Colby-Sawyer College), baixa. **Escolhidos**: 5 °C para o de
  galhos, que deixa passar ar, e 6 h de trabalho.

## Não entregue
- #891: acolhida por parente ou vizinho (hoje só no incêndio, PR #718), partida quando não há como reconstruir e abrigo à vista no jogo.
- #892: quem perde também toda a comida da vila morre, com ou sem casa.
