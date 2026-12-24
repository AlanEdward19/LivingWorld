# Trajetória da sociedade, fatias B e C (issue #125) [Estado: Em revisão]

## Problema

O motor já sabe contar a história de uma cidade (fatias A e D), mas nada a mostra. Esta entrega é a rota e a janela do jogo.

## Fluxo

1. `IWorldRepository.LoadEventsWithCauses` (novo): lê do banco só os tipos pedidos e as causas deles, até a profundidade máxima.
2. `SavedWorldLibrary.EventsWithCauses` (novo): junta o que está gravado ao que ainda espera a próxima gravação.
3. `GET /cities/{id}/trajectory?view=belief|truth` (novo). Sem `view`, responde o que os moradores contam. `truth` exige o
   cabeçalho de motor de `/history/truth` e sai em outro formato.
4. Janela "História de <cidade>" (`society_window.gd`), aberta por um botão no painel da cidade: relatos, ou marcos com "Por que
   isso aconteceu?", números antes e depois e o legado de cidade extinta.

## Decisões

| Porta | Escolha | Alternativa recusada |
|---|---|---|
| Ler o log | filtro no banco, por tipo | carregar o log inteiro a cada abertura da janela |
| Verdade no cliente | só com `LW_ENGINE_SCOPE_TOKEN` | mostrar a todos: quem joga saberia o que ninguém contou |
| Duas visões | dois formatos de resposta | um formato com campos vazios: um erro vazaria a verdade |
| Nome do acontecimento | texto pronto do servidor | tabela no cliente: duas listas para manter |

## Critérios

1. A verdade junta o log gravado e o que está em memória, com a causa ligando os dois lados, em qualquer dos dois sentidos.
2. A visão dos moradores não traz fato que a cidade não conta, nem marco.
3. `truth` sem credencial responde 403; visão desconhecida, 400; cidade desconhecida, 404.
4. A leitura do log traz os tipos pedidos e as causas até a profundidade, nada mais. Numa linha derivada, traz os
   dela e, das linhas de cima, só o que veio antes da separação; o dia que ainda está sendo salvo também entra.
5. Ler não muda o hash canônico.
6. A janela abre nos relatos, não pede a verdade sozinha e esconde a escolha de quem não tem credencial.
7. O clique abre a cadeia de causas; cadeia incompleta é avisada; cidade extinta abre com o legado.
8. Vazio, recusa e erro têm texto próprio.
9. A cidade absorvida, que não tem retrato ao vivo, abre o próprio painel e a própria história; as outras citadas aparecem pelo nome.
10. Quem leu a verdade fica na auditoria do console (`city.truth`): o nome de `X-Admin-Actor`, a cidade e quantos marcos recebeu. Relato,
    recusa e cidade desconhecida não entram. Se a auditoria não grava, a verdade não sai.
11. As duas visões esperam a trava do tick já para achar a cidade.
12. A lista longa entra aos poucos, sem travar o quadro, e para se a janela fecha ou troca de visão.

## Dado guardado e desempenho

Nenhum campo novo no mundo salvo e nada no tick. A janela só pede dados ao abrir ou trocar de visão, mas a leitura do log segura o mundo.
Medido com mil pessoas: 73 dias simulados e repetidos até 100 anos dão 1.038.751 eventos (85 MB). Mundo calmo: 0,4 s para carregar e 1 ms
para consultar. Mundo de fome (158 mil eventos lidos, causas incluídas): 1,4 a 2,1 s; com 224 mil lidos, até 3,7 s. Eram 20 s com uma varredura a cada 500 causas.
Ler fora da trava é a #1194.

## Fica para depois

A série de indicadores (`/cities/{id}/indicators/history` e os números antes e depois) é a #1195: até lá os dois lados chegam nulos e a janela
não os mostra. A verdade para quem só assiste é a #1196. As duas esperam a palavra do dono.
