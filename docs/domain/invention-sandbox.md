# Invenção no sandbox (#304)

> Irmã de [invention.md](invention.md) (barcos, carga e recados no mundo de regiões). Aqui o mundo é o da casa: móveis, loja, salário e
> desejos. O bloco `Making` é opcional (`scenarios/catalog/making.json`, ligado no `sandbox-casal` por `"CatalogExtends": [..., "making"]`): ausente,
> ninguém inventa e o mundo é o mesmo, byte a byte.

## De onde vem a ideia

Só de uma falta que o mundo mediu, nunca de sorteio solto:

| Falta | Como se mede |
|---|---|
| Não coube | a casa quis uma peça (`DayPlan.goals`), podia pagar e não havia onde pôr; fica lembrado por `rememberDays` |
| Andar demais | as horas que a casa andou na semana, ao trabalho e às lojas (`ride.walkedHours`) |

A falta da própria casa pesa inteira; a da freguesia, `tradeShare`, e só enquanto não houver peça nova para ela. Uma vez por dia, quem
trabalha numa oficina (`workshop` da carreira) e tem `minSkill` numa das `skills` decide se tenta: chance do dia × força da falta ×
abertura × aspiração.

## O que se imagina

- **Uma peça que leva a outra.** A mais pesada leva a mais leve, e o conjunto cabe no lugar da que a casa já tinha. Usos, beleza, peso,
  horas e material somam; a que não é de bancada (planta, computador) entra pronta. Até três peças de origem.
- **Um veículo de força humana.** Rodas, diâmetro, espessura, vão e trave são números. A física diz se a trave aguenta quem senta e a que
  velocidade a força de quem pedala empata com o rolamento e o ar. Quem sabe pouco erra o que acha da madeira e do chão.

## O protótipo

Quem inventa paga o material do próprio bolso (acima da reserva da casa) e gasta as horas dele na bancada, no meio do turno. Pode dar errado: a trave
quebra, anda devagar, as partes não encaixam. Aí a madeira e as horas se foram, e a pessoa espera `gapDays`. Fazer ensina a habilidade.

O que dá certo entra no catálogo do mundo (`WorldState.AddKind`): objeto, preço, material, peso e desejo. Nenhum id é redefinido.

## Os outros

| Quem | O que faz, pelos caminhos de sempre |
|---|---|
| Loja | a bancada faz a peça para a prateleira; o preço paga as horas e o material |
| Casa | compra se sente a mesma falta, tem dinheiro e lugar; a peça velha é vendida à loja |
| Quem sai | vai ao trabalho e à loja no veículo que está em casa; quem o leva deixa os outros a pé |
| Outro oficial | a primeira cópia demora `copyHoursFactor` vezes mais; depois ele sabe. Se morre ou deixa a oficina no meio, outro a termina |

Eventos: `PieceInvented`, `PieceTrialFailed`, `PieceCopied`, com aviso no diário. Estado: `WorldState.Makings` (quem, quando, por qual
falta, a partir de quê, quem sabe, idas no veículo).

## Medida

90 dias, sementes 275, 7 e 11: um veículo entre os dias 7 e 10 (2,5 a 3,0 m/s; a pé, 1,4), com 96 a 241 idas de quem não o inventou, e de 4 a 5
peças a partir do dia 26. `LW_304_MEASURE=90` em `Making304Tests` refaz a medida.

**A conferir**: potência de quem pedala (75 W), rolamento no chão batido, horas por quilo e a chance diária.

## O que fica de fora

- O carro da casa no dia a dia é da #296; o veículo daqui não leva carga nem aparece na rua com quem o usa.
- A peça inventada não gasta nem quebra (`Wear`), e só carreiras com oficina inventam.
