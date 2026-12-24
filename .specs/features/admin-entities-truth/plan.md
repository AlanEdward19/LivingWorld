# Console de admin: entidades, eventos marcantes e Verdade (issue #62, fatias A, B e C) [Estado: Implementado]

## Problema

O console só acha pessoas. Não dá para achar uma técnica que emergiu, ver o que mais marcou o mundo, nem comparar o que aconteceu com o
que se conta. A Verdade só abre com o token de motor e ninguém registra quem a leu.

## Fluxo

1. `AdminEntityIndex` (novo): registro aberto de tipos; cada um diz em que coleção do mundo a entidade entra ao nascer.
2. `AdminHistory` (novo): eventos por significância, um evento com todos os documentos e a Verdade. Exige `AdminAccess`.
3. `AdminReadEndpoints` (novo): as quatro rotas, todas por um só caminho (`Read`) que exige o token, lê entre dois ticks e audita.
4. `EngineScope.For(AdminAccess)`: o admin lê a Verdade pela própria credencial.
5. `ChronicleGenerationSystem.About(mundo, fato)`: as crônicas daquele mundo que citam um fato. Mundo novo ou carregado começa sem nenhuma.
   O relógio do mundo criado pelo jogador publica na mesma instância que o console lê (`HostedSystems`).
6. Quem lê a história por HTTP (`/history/*`, `/narratives/*` e o console) espera o tick acabar, na mesma trava dele.

| Rota | Resposta |
|---|---|
| `GET /admin/entities?q=&kind=&take=&after=` | `{ total, items: [{ kind, id, label, bornAtMs }], next }` |
| `GET /admin/events?minSignificance=&fromMs=&take=&after=` | `{ total, items, next }`: fatos, do mais marcante para o menos |
| `GET /admin/events/{factId}` | `{ fact, divergent, documents }` |
| `GET /admin/history/truth?fromMs=&take=&after=` | `{ total, items, next }`: fatos em ordem de id |

`next` é o que se manda em `after` para continuar, e falta na última página. Leva a seed do mundo e o último item visto (`AdminCursor`). `kind=technology` vale o mesmo que `kind=technique`.

O tempo entra e sai em `…Ms`, como em toda a API v2 (a issue dizia `fromTick`).

## Decisões

| Porta | Escolha | Alternativa recusada |
|---|---|---|
| Índice | lê as coleções do mundo na hora da busca | cópia mantida a cada nascimento: custa em todo tick e pode divergir do mundo |
| Tipo novo | uma linha no registro | lista fixa: #115, #116 e #117 teriam de mudar a busca |
| Técnica registrada de novo | a primeira descoberta: cultura e vetor são a identidade (ADR-0013) | uma linha por registro: o mesmo id repetido e o cursor em laço |
| Nome de técnica, poder e doença | sem rótulo, só o id | buscar no cenário: o índice passaria a depender do catálogo |
| Divergência | muda data, tamanho, participantes ou lição; cada documento traz o número da versão | só um sim ou não: não diz quem concorda com quem |
| Corte | `take` com teto, `total` e o cursor do último item visto | número de página: com o mundo andando, pularia ou repetiria itens |

## Critérios

1. A técnica que emerge numa corrida sem LLM é achada pelo id estrutural.
2. Poder e doença só escritos no cenário não aparecem; os que nasceram fora dele aparecem (par de mutação do catálogo).
3. Tipo desconhecido, `take` fora do limite e busca vazia dão 400; fato inexistente dá 404.
4. Duas cidades com versões incompatíveis: vêm os dois documentos e a divergência; versões iguais não divergem.
5. Livro, crônica e relato que já saiu do cânone vêm atrelados, com comunidade, meio e data.
6. Toda rota `/admin` achada por reflexão dá 403 sem token; com o token, a mesma varredura acusa todas (par de mutação).
7. O token de admin não abre a rota do motor, nem o de motor a de admin; a rota de crença segue sem o fato que ninguém conta.
8. As três listas dizem o total, e seguir `next` traz, uma vez só, tudo o que havia no começo da busca, mesmo com o mundo andando. O que nasce
   no meio dela pode só vir na próxima busca, e o total já o conta. `after` de outro mundo dá 400.
9. A crônica do mundo criado pelo jogador aparece no evento, a de outro mundo não, e nenhuma leitura da história acontece no meio de um tick.
10. Cada uma das quatro leituras deixa uma linha na auditoria, e ler tudo não muda o hash canônico.

## Dado guardado e desempenho

Nenhum campo novo no mundo salvo e nada no tick. Melhor de 30, com 500 pessoas, 20 mil fatos e 10 mil relatos, na máquina ocupada:
entidades 0,16 ms, marcantes 1,2 ms, um evento 0,12 ms, a Verdade 2,9 ms por página de 5 mil fatos. `/history/truth` levava 298 ms nesse
mundo, porque procurava cada fato na lista inteira; passou a ler numa passada só, junto com a rota nova. Achar
um fato pelo id passou a ser busca binária: as leituras que agora esperam o tick não podem segurá-lo por muito tempo.

## Fora de escopo

Fatias D e E (dependem da #690). Busca por nome dado por cultura (#61 B). Telas: o console consome as rotas em outra entrega.
