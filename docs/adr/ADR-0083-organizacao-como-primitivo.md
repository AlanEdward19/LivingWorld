# ADR-0083: Organização como primitivo único (o tipo é dado; a guilda é o primeiro uso)

- **Status**: aceito
- **Data**: 2026-12-24
- **Decisores**: sessão de orquestração (registro na PR #769, "por delegação do dono"); agente da #116

## Contexto
Guilda, governo, escola e facção precisam das mesmas coisas: membros, líder, caixa e continuidade sem o fundador. Fazer cada um à parte
repetiria sucessão, moeda e snapshot quatro vezes.

## Decisão
- **Um primitivo só**: sede, fundadores, membros, linha de líderes, caixa e lápide.
- **O tipo é uma linha do cenário** (bloco `Organizations`): regra de fundação, admissão, sucessão, cota, benefício e peso na contratação. O
  motor conhece as regras, nunca o nome do tipo.
- **O mês roda por sistema; a morte age na hora, por índice.** A sucessão guarda como causa a saída de quem liderava.
- **A reputação é gravada no mundo salvo.** Ela pesa na contratação e na admissão.
- **A guilda não fixa preço nem salário.** Ela socorre o membro em aperto, depois da família e dos vizinhos e antes da esmola.
- **Aval e ensino vêm ligados no tipo guilda do preset** (#786). Quando a organização acaba, o credor do que ela avaliza vem antes dos
  membros. Decisão da orquestração, reversível: são dois campos do tipo.
- **Desligado no `default.json`** até a prova de 20 sementes por 100 anos com a guilda (#785). Sem o bloco, o mundo e o hash são os de antes.

## Alternativas consideradas
- Uma classe por tipo: repete o ciclo de vida e prende o motor a uma época.
- `enum` de tipos: cada época nova pediria código.
- Organização como prédio ou oficina: não sobrevive ao dono e confunde caixa de negócio com caixa comum.

## Consequências
- **Positivas**: governo e escola entram como tipo mais o próprio efeito.
- **Negativas / trade-offs**: a caixa das organizações passa a fazer parte da soma de moeda do mundo, e o mundo salvo cresce com elas.
- **Follow-ups**: prova de um século com a guilda (#785). Regras e números em `docs/domain/organizations.md`.
