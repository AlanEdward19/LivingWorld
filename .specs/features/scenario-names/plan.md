# Nomes que o cenário soma chegam às telas (issue #732) [Estado: Implementado]

## Problema

Um pacote ou um cenário editado pode criar um ofício, uma habilidade, um tipo de local ou um recurso. O motor usa, mas a tela não sabe o
nome: ela lê os nomes do período no banco, não os do mundo aberto.

## Fluxo

1. `ScenarioLoaderV2.LoadWorld` lê o cenário já com os pacotes e pergunta quais nomes diferem dos do período (`DeclaredNames.Of`).
2. `WorldState.DeclaredNames` (novo) guarda só a diferença. O mundo salvo a leva; sem diferença, o campo não existe.
3. `PresentationNameResolver.For(world)` põe esses nomes por cima dos do período. Toda rota que mostrava nome passa por ele.
4. `GET /world/info` ganha `names` (nulo sem diferença), e o cliente os aplica na ficha, na linha do tempo, na economia e no criador.
5. `GET /periods/{id}/catalog?packs=a,b` mostra os nomes do período com os pacotes marcados: a tela Novo mundo pede de novo ao marcar um.

## Decisões

| Porta | Escolha | Alternativa recusada |
|---|---|---|
| Onde guardar | no mundo, só o que difere | ler o pacote na hora: o mundo dependeria de um arquivo que pode sumir |
| Hash | fora do hash canônico: nenhum sistema decide por nome | dentro: renomear mudaria o "mesmo mundo" |
| Renomear um ofício | troca o par, masculino e feminino | só o masculino: ficaria "Hortelão" com "Lavradora" |
| Contrato | campo e parâmetro opcionais | rota nova de nomes: mais um pedido na abertura |

## Critérios

1. Ofício, habilidade, tipo de local e recurso somados por pacote aparecem com o nome declarado na ficha, no criador e na linha do tempo.
2. O mesmo com o fato escrito direto no cenário, com ou sem período.
3. Mundo que diz o mesmo que o período: snapshot sem campo novo, hash igual e o mesmo objeto de nomes (custo zero).
4. O mundo reaberto mantém os nomes sem o pacote e sem o período; mundo salvo antes desta mudança abre como era.
5. O nome trocado vale sobre o do período, e o feminino acompanha.
6. Pacote desconhecido no catálogo dá 400; sem `packs`, a resposta é a de hoje.
7. O universo próprio (`POST /multiverse/universes`) nasce com os mesmos nomes que o mundo da tela Novo mundo.
8. Nome com mais de 60 caracteres, quebra de linha ou caractere de controle é recusado com o motivo (`CatalogName`).
9. Pacote recusado, ao trocar de lugar ou ao marcar, deixa os nomes do lugar sem ele; a tela nunca fica em "Carregando…".

## Dado guardado e desempenho

Entra no mundo salvo só `DeclaredNames`, opcional. Nada no tick: os nomes são montados na primeira leitura de cada mundo e reusados.

## Fora de escopo

Nome dado por cada povo às coisas (#61). Nome do ofício inventado em jogo (PR 826).
