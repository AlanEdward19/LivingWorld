# ADR-0070: Pacotes de dado (mods sem script) e a rota do catálogo de poderes

- **Status**: proposto (a aprovação do formato e da rota pública está registrada na #106 e na #64, em 2026-12-22; passa a "aceito" quando o dono
  confirmar no PR #702)
- **Data**: 2026-12-22
- **Decisores**: Alan Edward (dono), agente da #106/#64

## Contexto
Tudo o que o cenário valida (objetos, ofícios, doenças, poderes, clima e planeta) só mudava editando o cenário inteiro à mão. Quem quer somar
um poder ou um móvel precisava copiar um arquivo de centenas de linhas, e dois acréscimos de autores diferentes não se juntavam. O épico #687
precisa somar blocos novos (`Presentation`, `Cosmos`, `Multiverse`) sem um `if` por pacote no motor. E quem escreve um poder não tinha onde ler
quais tokens existem: o `ExtraordinaryPrimitiveCatalog` já é derivado do registro das mecânicas, mas nenhuma rota o mostrava.

## Decisão
**Opção A: o pacote é uma soma ao cenário, feita na borda.** `scenarios/packs/<id>/pack.json` (ou a pasta do jogador) é validado, mesclado ao
cenário do pedido, e o resultado passa pelo mesmo `PeriodDefinitionValidator` de sempre. O motor recebe um cenário comum e não sabe que houve
pacote. Detalhes do formato em [packs.md](../domain/packs.md).

- **Só dado**: nenhum script, expressão, URL ou caminho de arquivo. O pedido escolhe por id numa lista do servidor.
- **Registro extensível**: cada bloco é um `IPackBlock` (id, regras de mescla, validador). Os do cenário reusam os loaders que já existem; um
  bloco novo é uma classe em `LivingWorld.Simulation`, achada sozinha. `Presentation` e `Cosmos` (ADR-0067) já entraram assim; falta `Multiverse`.
- **Mescla**: id novo entra; id que já existe é recusado, a não ser com `replaces` declarado, que troca o item inteiro; móveis só se
  acrescentam; recurso repetido é sempre recusado; a ordem é a do pedido.
- **Campo que o motor não lê é recusado**, sem lista de campos: troca-se o valor e compara-se o que o loader leu. Os loaders do cenário ignoram
  calados um nome errado em 32 blocos; uma lista escrita à mão envelheceria a cada campo novo de outra frente.
- **Tudo ou nada**: qualquer erro recusa a criação, com o pacote e o campo na mensagem.
- **Snapshot com o resultado**: o mundo salvo não depende mais do arquivo do pacote; guarda só id, versão e nome, como rótulo.
- **Nada só em pacote** (#697): o que um pacote declara também pode ser escrito direto no cenário, e dá o mesmo mundo, hash por hash (teste).
- **Rotas de leitura**: `GET /packs`, `GET /extraordinary/presentation` e `GET /authoring/extraordinary/primitives`, esta montada do registro das
  mecânicas e dos campos de `PowerGenetics` por reflexão: mecânica nova aparece sem editar a rota. Nenhuma altera o mundo.

## Quem decidiu o quê
- **Registrado como decisão do dono** (comentários de 2026-12-22 na #106 e na #64): o formato só de dado, cobrindo tudo o que o cenário já valida, e
  a rota pública do catálogo de poderes.
- **Respondido pelo orquestrador, que declara agir por delegação; falta o dono confirmar**: as demais rotas e campos (só acréscimo), a pasta do
  jogador já na primeira versão, e a recusa de colisão com `replaces` explícito.

## Alternativas consideradas
| Opção | O que muda | Por que não |
|---|---|---|
| **A. Mescla na borda** (escolhida) | motor intacto; hash e custo iguais sem pacote; cada bloco reusa o validador que já existe | o pacote só ajusta o que o cenário aceita |
| B. Camadas no motor (cada sistema lê a pilha de pacotes) | daria para ligar e desligar pacote num mundo vivo | todo sistema ganha uma indireção no caminho quente; golden e determinismo ficam mais frágeis |
| C. Scripts (Lua ou C# carregado) | liberdade total, inclusive regra nova | quebra o determinismo, abre execução de código de terceiros e contradiz "a fonte da verdade é o motor" |
| D. Cenário completo por mod | nada a construir | dois mods não se juntam; cada mudança do jogo quebra todos os arquivos |
| Rota do catálogo: arquivo estático gerado | sem rota nova | envelhece no primeiro token novo; a rota lê o registro real |

## Consequências
- **Positivas**: mundo sem pacote é byte a byte o de antes; um pacote é um arquivo pequeno e revisável; as outras frentes do #687 somam blocos
  sem tocar na mescla; editor e LLM podem ler os tokens válidos em vez de adivinhar.
- **Negativas / trade-offs**: regra que o cenário não expõe não é modificável (o caminho é expô-la no cenário, para todos). O pacote vale só na
  criação: mundo já criado não ganha nem perde pacote. Atualizar o pacote não muda mundos salvos.
- **Custo na criação** (uma vez, fora do tick): até 0,3 s com o pacote de exemplo; 1,3 s com o maior cenário do jogo inteiro num pacote; 4,3 s no pior
  arquivo montado para gastar tempo, que é recusado.
- **Trabalho limitado por pedido**: a conferência conta o cenário já somado, tem um teto só para todos os pacotes e para quando o jogador desiste.
- **Limites**: 1 MiB por arquivo, 2000 itens por pacote, 16 pacotes por mundo, 100 subpastas na pasta do jogador, que é entrada não confiável: link é recusado sem ser
  seguido, e arquivo ruim só marca a si mesmo.
- **Follow-ups**: nomes de ofício e habilidade que um pacote soma ainda não chegam às telas (os nomes vêm do modelo do período); materiais de
  invenção, regras de crime e de crédito ainda não são dado do cenário, então nenhum pacote os ajusta.
