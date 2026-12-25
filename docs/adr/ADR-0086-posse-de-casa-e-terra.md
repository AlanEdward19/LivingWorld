# ADR-0086: Posse de casa e terra é um livro do mundo, com um dono por item a cada tick

- **Status**: aceito
- **Data**: 2026-12-24
- **Decisores**: sessão de orquestração (comentário na PR #770, por delegação do dono, reversível); agente da #171

## Contexto
Casa e terra não tinham dono. Sem dono não há aluguel, herança de casa, garantia para o empréstimo nem o que o credor cobrar. A moeda parada
não tinha em que virar patrimônio (#168), e quem perdia a casa não tinha regra de prazo.

## Decisão
- **Um livro canônico** (`WorldState.Titles`): cada casa e cada parcela têm um dono, uma pessoa ou a comuna, a cada tick. Toda troca é um
  evento com motivo e preço.
- **A regra é dado do cenário** (`EconomyRules.Tenure`). Nula, o mundo e o hash são os de antes. **Ligada na vila padrão.**
- **A parcela é um pedaço de chão, não um prédio.** Obra, poço e rua tomam células; a parcela é demarcada ao lado com os mesmos hectares.
- **Mora-se por trato:** própria, de parente, comprada, alugada ou abrigo da comuna. Quem perde a casa tem prazo e nunca fica sem teto no fim.
- **Só negocia quem está livre e não é conduzido por um jogador.** Preso, sequestrado e jogador continuam donos.
- **A dívida vai à corte, que parcela.** Servidão por dívida fica fora.

## Alternativas consideradas
- Dono como campo do prédio: não cobre a terra e espalha a herança por dois lugares.
- Parcela como prédio: ocuparia o lote e bloquearia a cidade que cresce.
- Servidão por dívida: recusada na mesma decisão; pode voltar como opção de época, em outro registro.

## Consequências
- **Positivas**: a moeda tem destino, a família herda o que mora, o fundador pobre tem garantia.
- **Negativas / trade-offs**: estado novo no mundo salvo, e o mundo padrão muda (hashes regravados na PR #770).
- **Follow-ups**: o dono da parcela no mapa (#1269). Regras e números em `docs/domain/tenure.md`.
