# Reescrever um fato (issue #62, fatia D) [Estado: Em revisão]

## Problema

O console mostra o fato e o que se conta dele, mas não deixa intervir. A #62 pede que mudar um fato abra uma linha nova, com a gênese gravada, e
que a linha em que ele aconteceu não mude nem um byte.

## Fluxo

1. `POST /admin/events/{factId}/rewrite` (`name`, `enter`, ambos opcionais) acha o fato no universo aberto.
2. `MultiverseService.Rewrite` abre uma linha (#690) no último instante gravado **antes** do fato, com sorte própria.
3. A ficha da linha no registro do multiverso guarda `FactRewrite`: quem mandou, a data do mundo aberto, o fato, o tipo e a hora dele.
4. `GET /admin/rewrites` lista essas linhas. As duas rotas são auditadas.

## Decisões

| Ponto | Escolha | Descartado |
|---|---|---|
| O que é reescrever | a linha nova ainda não viveu o fato e tem outra sorte; ele pode acontecer de novo | apagar o fato e deixar as consequências: o mundo mentiria |
| Onde abrir | no último instante gravado antes do fato | na hora exata: exige guardar todas as horas |
| Onde mora a gênese | na ficha da linha, no registro do multiverso | no mundo: mudaria o hash e o morador poderia saber |
| Quem a vê | só o console; as rotas do jogo não citam o autor | mostrar em `/multiverse/universes` |
| Sorte da linha | a derivação que a #690 já faz | outra conta só para o console |
| Cenário sem multiverso | recusa com 409 | ligar o bloco sozinho |

## Critérios

1. A linha nova começa antes do fato e, vivida até hoje, não o tem na forma em que aconteceu.
2. Abrir e viver a linha nova não muda o mundo aberto, nem os instantes gravados da mãe (hash e bytes).
3. Quem, quando e qual fato sobrevivem a fechar e reabrir o servidor; um salto comum não traz gênese.
4. Fato desconhecido: 404. Sem instante anterior, multiverso desligado ou ocupado: 409, e nenhuma linha é aberta.
   Enquanto o fato é procurado, o menu de mundos salvos não abre outro: a linha nasceria do mundo errado.
5. Sem o token de admin: 403. O pedido aceito e a listagem vão para a auditoria; nenhuma rota do jogo diz quem mandou.

## Estado salvo e desempenho

`Rewrite` é um campo opcional da ficha do universo, omitido quando nulo: registro antigo abre igual, e o hash do mundo não o inclui. Nada roda no
tick. A ordem custa o mesmo que um `jump`.

## Fatia E

`/multiverse/diff` (#690) já compara duas linhas no mesmo instante: números, primeiro fato diferente e quem vive só de um lado. Falta a amostra de
fatos diferentes por significância, que fica para uma entrega própria.

6. A linha nasce fixada: a coleta não a leva, e apagá-la sem `pinned=true` dá 409. Com ele, só a marca deixa de segurar: aberta, com viajante ou
   com outra linha saída dela, continua recusada e a marca fica. Na tela, "Apagar esta linha" vale para a que só a marca segura, e a pergunta avisa.

## Decidido depois

A orquestração, por delegação do dono (24/12, no PR #852; reversível): a linha do console é marco protegido, com botão para o admin apagar.
Escolher o que acontece no lugar do fato é a #1130, que espera a palavra dele.
