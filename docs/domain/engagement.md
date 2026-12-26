# A paciência dos noivos (#1186)

Quando um jogador conduz um dos noivos, o casamento não acontece na data: ele recebe o pedido ([propostas](player-choices.md), #955) e
ninguém casa por ele (#923). O outro espera, cada um o seu
tempo, avisa antes de desistir e diz por quê. Nada é sorteado: a espera é refeita a cada revisão. Motor: `EngagementPatience`, no
evento do namoro (`CourtshipSystem`). Mundo sem jogador nunca passa por aqui, e tem o hash de antes.

## Quanto cada um espera
`espera = WaitMonths × e^(soma dos pesos) ÷ norma da cidade`, entre `MinMonths` (0,75) e `MaxMonths` (120).
- **Alonga:** afeto pelo outro (1,0), lealdade (0,7), estabilidade (0,35), luto (0,5), a noiva grávida de quem espera (0,8), promessa
  sagrada na cultura (`Sacred`, 1,0).
- **Encurta:** impulsividade (0,7), ambição (0,35), idade a partir dos 20 (0,6), a própria gravidez (0,8), casa em aperto (0,4), pais
  morando junto (0,25), mágoa (1,2).
- **Norma da cidade:** o alvo `norm.separation` da cultura viva (#115). Onde se aceita mal que um casal se desfaça, espera-se mais.

`WaitMonths` (6) é o centro da faixa: é quanto espera quem é médio em tudo.

## O que o outro vê chegar
Uma revisão por semana (`ReviewDays`), um degrau de cada vez, pela parte da paciência já gasta:

| Degrau | A partir de | O que acontece |
|---|---:|---|
| pergunta | 25% | quer saber quando |
| cobra | 50% | lembra a promessa |
| magoa-se | 70% | a mágoa sobe 35 (mais em quem é instável), o afeto cai 10, e a paciência encurta |
| ultimato | 85% | no mínimo 14 dias antes do fim |
| desiste | 100% | os dois ficam livres, e tristes |

O pedido na tela dura o mesmo que a paciência: a cada revisão o prazo é refeito, e nunca acaba antes do ultimato. Aceitar casa; sem com
que montar casa, a resposta diz o que falta e o pedido segue de pé enquanto o outro espera. Recusar acaba o noivado na hora, magoa quem
esperava e tem o custo de romper.

Se algo melhora (o afeto volta, a criança nasce, o aperto passa), a espera cresce e a pessoa desce de degrau. Se o jogador solta o
corpo a tempo, os dois casam na revisão seguinte. Com os dois conduzidos ninguém espera: a conta para, e vale o
prazo do primeiro pedido.
- **Conversa:** quem espera, ou desistiu, fala disso a quem o deixou esperando e, em terceira pessoa, aos outros (`Betrothal` no
  estado que vai a quem fala por ela, com ou sem LLM).
- **Tela:** `engagement` em `GET /players/{id}/time`. O cliente diz cada degrau uma vez, e o fim, com o motivo.
- **Registro:** `EngagementStrained` (`quem|por quem|degrau|dias|motivo`) vira fato. `CourtshipRejected` `SemResposta` leva o motivo.

## Depois
- **Mágoa:** passa aos poucos (`HurtFadePerMonth`), e 60% dela vai para o noivado seguinte: quem já foi magoado espera menos.
- **Custo de romper:** quem mora com quem foi deixado perde confiança e respeito por quem rompeu, `BreakCost` (40) × `Sacred`.

## No cenário
`{"Engagement": {"WaitMonths": 6, "LoyaltyWeight": 0.7, "Cultures": [{"Culture": 2, "Sacred": 1, "BreakCost": 60}]}}`. Bloco ausente = o
padrão, que não é gravado no mundo. `"Enabled": false` = `WaitMonths` × (1 + (lealdade − impulsividade) / 200), sem aviso nenhum. Erro cita o campo e recusa a carga.

## O que é escolha do modelo
Os pesos, os degraus e o custo de romper não têm fonte medida: são estimativas de jogo. O centro de 6 meses vem do luto do viúvo.
Medido em 200 noivados simulados (`EngagementPatienceTests`): de semanas a mais de dois anos.

**Fora daqui:** o noivado de dois moradores livres, que espera casa e renda, segue `BetrothalMonths` do
[casamento tardio](late-marriage.md).
