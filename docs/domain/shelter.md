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

**Quem não tem para onde fugir não foge.** Perto de alguém à beira da morte, a pessoa larga o que faz e vai embora. Sem casa, já no
posto ou na banca, a "viagem" não tinha destino e se refazia a cada despertar, até ela morrer de sede com água consigo; a fraqueza
dela prendia a seguinte. Agora ela segue com o que tinha escolhido (`BehaviorDecisionSystem`).

## Medido
Vila de cerca de 100 pessoas, todas as casas derrubadas de uma vez, vivos um ano depois, 11 sementes (1 a 10 e 13):

| Quando | Antes | Agora |
|---|---|---|
| Dia 300 (outono) | 5 a 12 em nove sementes, 28 e 68 nas outras | 89 a 103 |
| Dia 90 | 86 a 98 | 93 a 101 |

Um ano depois ninguém está sem casa em nenhuma das sementes. Sem perda de casa, o mundo é idêntico ao de antes (mesmo hash em
1 ano, 3 sementes de 2 mundos).

## Fonte e confiança
- Abrigo de neve ocupado: cerca de 7 °C acima do ar de fora (medição de estudantes, Colby-Sawyer College), baixa. **Escolhidos**: 5 °C para o de
  galhos, que deixa passar ar, e 6 h de trabalho.

## Não entregue
- Acolhida por parente ou vizinho: vem com o incêndio (PR #718, `FireHomes`) e deve valer para qualquer causa.
- A família partir quando não há como reconstruir: só muda se existe outra cidade (`MigrationSystem`).
- Quem perde também toda a comida da vila morre, com ou sem casa.
- O abrigo não aparece no cliente nem no registro de eventos.
