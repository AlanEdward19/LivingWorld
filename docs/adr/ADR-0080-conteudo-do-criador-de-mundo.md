# ADR-0080: Conteúdo do criador de mundo: planta desenhada, tipo de prédio próprio e modelos

- **Status**: aceito em 2026-12-24 pela orquestração, por delegação do dono (reversível: ele pode rever)
- **Data**: 2026-12-23
- **Decisores**: Alan Edward (dono), agente da #46

## Contexto
A #46 pede que o jogador monte prédio, poder, tipo de prédio e família no Novo mundo e guarde o que montou. O motor só conhecia a planta gerada
pelo tipo do prédio; o tipo não tinha nome próprio; e nada do que se montava sobrevivia à tela. A regra que não se negocia: o cliente propõe, o
servidor valida, o motor é a fonte da verdade, e mundo sem conteúdo novo continua byte a byte o de antes.

## Decisão
**Tudo é dado opcional de cenário, lido e recusado na borda.** Formato, rotas e recusas em [creator-content.md](../domain/creator-content.md).

- **Planta** (`Plan`, em `Workplaces[]` e `AuthoredHouseholds[]`): um desenho por células. Onde existe, substitui a planta gerada daquele prédio;
  leitos, vagas e pontos de uso são contados do desenho. Fica no mundo salvo, junto da forma do prédio, e entra no hash.
- **Quem desenhou escolheu o lugar**: o que não cabe (água, outro prédio, o largo da praça, porta sem saída) é recusado com o motivo, nunca
  mudado de lugar. O local sem planta segue indo para o lote vizinho, como antes. Os desenhados sobem primeiro.
- **Tipo de prédio próprio**: um número novo nos blocos que já existiam: `Furnishings`, `Rooms.plans`, `Recipes` e, para o nome,
  `Descriptors.LocationType`. Nenhum bloco novo.
- **Poder**: um item de `Extraordinary.Descriptors`, sem formato novo. O criador só oferece o que o motor executa: nada no mundo dispara um poder
  `Triggered`, então a conferência do criador o recusa. O cenário escrito à mão continua aceitando a palavra, para não quebrar arquivo existente.
- **Modelo**: o texto do bloco, guardado fora do mundo (um arquivo por modelo em `<pasta dos mundos>/templates`) e devolvido sem mudar um byte.
  Passa pelos leitores do próprio cenário ao guardar e ao abrir; arquivo estragado aparece com o motivo e só dá para apagar.
- **Quem grava**: na própria máquina, qualquer um; num servidor que outra máquina alcança, só com o token de admin (401 sem ele, 403 com o
  errado). Ler e conferir não gravam nada e seguem abertos.

## Quem decidiu o quê
- **Decidido pela orquestração, por delegação do dono (2026-12-24, reversível)**: o formato `Plan`, as rotas `/creator/*` e a pasta dos modelos, como recomendado.
- **Pedido pelo orquestrador na revisão do PR, que declara agir por delegação**: aceitar o formato por só acrescentar, exigir admin fora do
  loopback, a regra do largo e a recusa de `Triggered`.

## Alternativas consideradas
| Opção | O que muda | Por que não |
|---|---|---|
| **A. Dado de cenário, validado na borda** (escolhida) | o motor recebe um mundo comum; sem os blocos, nada muda | a tela depende do servidor para dizer se serve |
| B. Validar no cliente | resposta sem rede | duas regras que se afastam; o servidor teria de repetir tudo |
| C. Mover o desenho para o lote livre mais perto | nunca recusa por lugar | a pessoa escolhe um lugar e o prédio nasce em outro |
| D. Modelos numa tabela do banco | consulta e busca | migração e dependência para um punhado de textos que somem junto com os mundos |
| E. Modelo guardado como objeto, reescrito ao salvar | validação mais simples | número e ordem mudariam; "usar" deixaria de ser igual a "montar à mão" |

## Consequências
- **Positivas**: mundo sem conteúdo novo tem o mesmo hash; mundo salvo não depende do modelo; família, poder e pacote ([ADR-0070](ADR-0070-pacotes-de-dado.md))
  passam pelas mesmas regras; mecânica nova do motor aparece no editor sozinha.
- **Negativas / trade-offs**: o desenho é por células de 1,5 m, até 16 × 16 e 3 andares; a conferência do modelo sem mundo aceita ofício, móvel e
  poder que só o mundo de destino sabe se existem, e a recusa vem ao criar.
- **Follow-ups** (#976): receita de produção nova e formas de poder ainda não têm tela.
