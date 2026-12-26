# O costume do casamento em cada época (#192)

Casar tarde e servir em casa alheia é do noroeste europeu pré-industrial, não de todo mundo. Cada cenário declara o bloco
`Marriage` da época dele; quem não declara (o mundo alienígena de teste, um cenário novo) não tem costume nenhum. Como cada
número pesa: [late-marriage.md](late-marriage.md). O mesmo vale para a vila de código: `ScenarioRunner.Create(seed)` não tem o costume, e as corridas
de século o declaram com `LateMarriageFamilyRules`.

**Menu:** `vila-pequena`, `cidade-media`, `grande-metropole` e `vale-da-serra` o declaram, por serem de antes da indústria (decisão da revisão da
PR #1297). Preset que alguém editou e mundo já criado ficam como estão. **`default.json` e `sandbox-casal` não o declaram:** o segundo é moderno, e
no primeiro (20 pessoas) o costume encolhe a vila. Vivos com ele / sem ele, cinco sementes: 2/34, 13/11, 7/24, 32/60, 8/15.

| Cenário | Mulher / homem | Casa própria | Renda, enxoval, dote | Serviço |
|---|---|---|---|---|
| `medieval`, `creatures`, `test-living-village`, `test-civilization` e `ScenarioRunner.LateMarriageFamilyRules` | 25 / 27 | sim | sim | sim |
| `cidade-media`, `grande-metropole`, `vale-da-serra` | 25 / 27 | sim | sim | sim |
| `vila-pequena` (40 pessoas) | 24 / 27, com menos peso | sim | sim | sim |
| `modern`, `futuristic` | 28 / 30 | sim | renda e enxoval, sem dote | não |
| `prehistoric` | 16 / 20 | não | não | não |

A idade é a que a vizinhança acha usual, não uma trava: quem quer muito casa antes, e por isso a mediana medida fica abaixo dela.

## Fontes e confiança
| Época | Número | Fonte | Confiança |
|---|---|---|---|
| Aldeia agrícola | 25 / 27, serviço | ver [late-marriage.md](late-marriage.md) | alta para 1600–1800; estendida à Idade Média por escolha |
| Inglaterra, ~1300 | 24 / 27 (média do 1º casamento); muitos celibatários, sem o número | La Poutré e Paping, *Social Science History* 49(2), 2025, resumo | média: é reconstrução |
| Moderna | mediana do 1º casamento 28,4 / 30,2 (EUA, 2023) | Census Bureau, via NCFMR (Bowling Green) | alta para os EUA |
| Moderna | 25% nunca casados aos 40 (EUA, 2021) | Pew Research Center, 2023 | alta para os EUA; o modelo não foi ajustado a ela |
| Coletores | Hadza: 17 / 20 | capítulo dos Hadza em Ensminger e Henrich, *Experimenting with Social Norms* | média: lida em resumo |
| Coletores | Ache: 15,2 / 20,2 | Hill e Hurtado 1996, citados em artigo de simulação | média: fonte indireta |

**Escolha do modelo, sem fonte medida**
- `vila-pequena`: a idade é a da fonte, mas quem casa antes perde menos (`AgeNormWeight` 0,6) e quase todos querem casar (`SingleLifeWeight` 0,2).
  É calibração contra a fonte dos celibatários: há poucos pares possíveis em 40 pessoas, e com o padrão a vila encolhia no primeiro decênio.
- `prehistoric`: 16 / 20 é o meio entre Hadza e Ache. Sem casa, renda nem enxoval a juntar (`OwnHome`, `Income`, `SetupMonths`), porque
  o abrigo se levanta em pouco tempo e não há salário; todos querem casar (`SingleLifeWeight` 0).
- `futuristic`: não há fonte para o futuro; repete o moderno.
- `creatures`: aldeia de fantasia com os ofícios da medieval; repete a medieval.
- `modern`: sem dote (`DowryShare` 0) e sem serviço; o enxoval é o padrão.

## Medido
Aldeia de código (não o mapa de cada época) com o costume de cada linha, 6 sementes × 50 anos, 20 de aquecimento.

| Costume | 1º casamento, mediana (mulher / homem) | Natalidade | População final (menor semente) | Extinções |
|---|---|---|---|---|
| Moderno | 24,5 / 26,2 | 33,3‰ | 101 (81) | 0 |
| Coletores | 17,0 / 21,9 | 48,2‰ | 184 (145) | 0 |

### Mundos do menu, 20 sementes × 100 anos
| Mundo | Começa com | Vivas no ano 100 | Pessoas no ano 100, média (menor–maior) | Menor população em qualquer ano |
|---|---|---|---|---|
| `vila-pequena` | 40 | 20 de 20 | 102 (70–166) | 36 |
| `vale-da-serra` | 60 | 20 de 20 | 145 (40–189) | 40 |
| `cidade-media` | 150 | 20 de 20 | 310 (265–367) | 137 |
| `grande-metropole` | 400 | 20 de 20 | 912 (646–993) | 379 |

As três primeiras linhas, e 12 sementes da `grande-metropole` (1–4, 7–10 e 13–16), rodaram no commit `5a749115f`; as outras 8, no `4e73299bc`, que devolve ao
celeiro a semente que sobra na carestia. A 15 rodou nos dois: 672 e 646 pessoas no ano 100, iguais até o ano 80. A tabela traz a mais nova.

**Limites.** A mediana moderna fica 4 anos abaixo da fonte e a natalidade é a da mortalidade pré-industrial do motor, não a de um país
moderno: não há contracepção nem medicina de época na regra. "Nunca casou aos 50" não tem gente bastante em 50 anos para medir.
