# ADR-0082: Cultura como estado (valores por pessoa e por cidade, com deriva e cisão)

- **Status**: aceito
- **Data**: 2026-12-24
- **Decisores**: sessão de orquestração (registro na PR #731, "por delegação do dono"); agente da #115

## Contexto
Os 11 eixos de `docs/domain/society.md` só existiam no documento, e o que varia por povo (pressão na vocação, separação, herança) era
constante do cenário. Governo, comércio, revolta e guerra (#117 a #124) precisam de um povo com identidade que mude com o que ele vive.

## Decisão
- **Cultura é estado**: um vetor de inteiros por eixo na pessoa e na cidade, e um livro de culturas com referência e origem.
- **Cada pessoa tem os próprios valores**, que vêm de quem a criou, do temperamento, da cidade e de quem ela gosta.
- **Eixos, pesos e experiências são dado do cenário** (bloco `CultureValues`). O motor não conhece o nome de nenhum eixo.
- **Muda uma vez por ano, por cidade.** Nada roda por tick. Quem consome lê um fator que vale 1 na norma da época.
- **Cultura nova nasce por cisão** (`CultureEmerged`): uma cidade anos seguidos longe da referência do próprio povo. O idioma não muda.
- **Desligado no `default.json`** até a prova de 20 sementes por 100 anos (#785). Sem o bloco, o mundo e o hash são os de antes.

## Alternativas consideradas
- Derivar o valor da personalidade: mais barato, mas quem cria não transmite nada.
- Eixos em `enum`: prende o motor a uma época.
- Perfil só na cidade: sem divergente não há dissonância nem cisão.

## Consequências
- **Positivas**: povo, dissonância e distância entre povos ficam prontos para governo, comércio, revolta e guerra lerem.
- **Negativas / trade-offs**: com o bloco, o mundo salvo cresce 11 inteiros por pessoa. As magnitudes do preset são suposição.
- **Follow-ups**: calibrar com mundos de um século (#785). Números e fórmulas em `docs/domain/culture.md`.
