# ADR-0088: A moeda do começo do mundo é repartida entre casas, oficinas e cidade

- **Status**: aceito
- **Data**: 2026-12-25
- **Decisores**: sessão de orquestração (comentários na PR #770 e na #168, por delegação do dono, reversível); agente da #168

## Contexto
O cenário de código declara 1.005.000 moedas e as punha quase todas em dois caixas, o da fazenda e o da ferraria, metade em cada um.
O primeiro dono da ferraria retirava o dele como lucro, e uma pessoa ficava com perto de metade da moeda da vila. Daí vinha o pico de
desigualdade do ano 10 (#168). Uma vila que já existe tem famílias com alguma reserva, não dois cofres cheios.

## Decisão
- **A soma é dado do cenário e não muda.** O que muda é em que mãos ela começa: `EconomyRules.InitialCoin`, uma regra com três números.
- **Oficinas:** 12 meses da folha de cada uma. **Cidade:** 15% do que sobra. **Casas:** o resto, por morador, com um peso desigual por
  casa (lognormal, sorteado do gerador semeado do mundo).
- **Só age na criação do mundo.** Um mundo salvo não a aplica de novo.
- **Ligada na vila padrão.** Nula, a moeda fica nos caixas declarados e o hash é o de antes.

## Alternativas consideradas
- Baixar o caixa à reserva da oficina e tirar o resto do mundo: menos moeda na vila, e a fome piorou (AD-144).
- Trocar os caixas declarados no cenário: muda o contrato e some com a soma auditável num lugar só.
- Deixar como estava: o pico do ano 10 continua.

## Consequências
- **Positivas**: a soma do começo é auditável, e a riqueza inicial é de muitas casas. Em 20 vilas, o Gini do ano 10 cai 0,125 ± 0,074
  contra a `main` e o do ano 20 empata.
- **Não resolve** o ano 30: lá o Gini segue 0,089 ± 0,059 acima da `main`. A sobra fica na #168.
- **Negativas / trade-offs**: o mundo padrão muda (hashes regravados na PR #770). Os três números são estimativa, com fonte a conferir.
- **Follow-ups**: os cenários JSON ligam a regra na #162. Regra em `docs/domain/coin-circulation.md`.
