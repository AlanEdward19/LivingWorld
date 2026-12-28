# ADR-0085: O que é ter nome, ser novo, ser de uma linhagem e seguir uma ideologia

- **Status**: aceito pela orquestração em 2026-12-24, por delegação do dono relatada no PR #973; ele pode reverter
- **Data**: 2026-12-24
- **Decisores**: orquestração (por delegação do dono), agente da #61

## Contexto
A [ADR-0013](ADR-0013-emergencia-aberta-motor-estrutura-llm-nome.md) separa estrutura (motor) de nome (LLM) e a [ADR-0014](ADR-0014-canonico-vs-volatil.md)
separa o canônico do volátil. Faltava dizer o que é "ter nome" e quando algo é novo, para invenção, povo e ideia.

## Decisão
- **Nome**: o fato de uma cultura dar nome a uma coisa é canônico (cultura, coisa, token, quando, quem). O texto é derivado, feito das sílabas da cultura, e
  fica fora do hash; a LLM só troca o rótulo.
- **Novidade**: medida contra a invenção mais antiga viva da linhagem do design, por função. Abaixo do limiar é variação, não coisa nova.
- **Linhagem**: resultado de genética, isolamento e clima, nunca um tipo declarado. Entre linhagens nascem menos filhos; proibir é escolha do cenário.
- **Ideologia**: mutação dos valores de uma pessoa, com acontecimento de origem, nunca uma lista. Pesa na decisão, menos quando o corpo está em estado crítico,
  e nunca escolhe pelo jogador.
- **Entre universos**: os genes vão com a pessoa; a linhagem é registro de cada universo, e a que não existe no destino conta como a de todos (0).
- Tudo é bloco opcional, **desligado por padrão**: `EmergentNames`, `Novelty`, `Lineages` e `CultureValues.Ideologies`.

## Alternativas consideradas
- **Lista de raças, ideologias e nomes escrita à mão**: previsível, mas não nasce do que o mundo viveu; contraria a ADR-0013.
- **Guardar o texto do nome no estado**: simples, mas trocar de língua ou de LLM mudaria o mundo.
- **Levar o registro da linhagem na travessia**: a pessoa teria aqui um povo sem passado nem lugar; os genes já dizem de onde veio.
- **Poderes por composição de eixos**: ficou fora; a genética de poderes já atende, e o resto é a issue #1268.

## Consequências
- **Positivas**: tipo novo de coisa emergente entra com uma fonte de nome; trocar a medida de novidade é configuração do mundo.
- **Negativas / trade-offs**: linhagem pede séculos com o padrão; o efeito da ideologia no uso do dia é pequeno (cerca de 0,3 ponto percentual).
- **Follow-ups**: ligar por padrão espera a corrida de 100 anos em 20 sementes (#975).
