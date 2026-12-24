# Verificação independente: rota, leitura do log e tela da trajetória (issue #125, PR 1045)

Commit verificado: `1b49533b8`. O código é o de `d42b991d9`, reprovado só por falta de testes; de lá para cá mudaram dois arquivos de teste e o
critério 10 do plano. A aprovação anterior é de `c7dbdc21`. O PR do motor tem verificador próprio, e a série `/indicators/history` (#1195) está fora
por escolha declarada.

## Veredito: APROVADO

O código se comporta certo nas sondas, e os testes que faltavam entraram e pegam as mutações que sobreviviam:

| Mutação | Antes | Agora morta por |
|---|---|---|
| H2 só olha se a janela está aberta, em `_breathe` | sobrevivia | `test_changing_view_or_city_in_the_middle_of_the_building_shows_only_the_last_one` |
| H8 app não liga o nome do console, em `app_ui.gd:572` | sobrevivia | `test_the_name_given_in_the_console_goes_with_the_reading_of_the_truth` |
| Q12 falha da auditoria engolida | sobrevivia | `When_the_audit_cannot_be_written_the_truth_is_not_told_and_the_tales_still_are` |

Fica pendente o CI: o commit ainda não foi publicado.

## Critérios 10 a 12

| # | Critério | Código | Teste |
|---|---|---|---|
| 10 | Quem leu a verdade fica na auditoria | certo | protegido, também a ligação no app (H8) e a recusa sem registro (Q12) |
| 11 | As duas visões esperam a trava já para achar a cidade | certo | protegido: a M8 morre nas duas visões |
| 12 | Lista longa em fatias; para se fecha ou troca de visão | certo | protegido: fechar (H1) e trocar de visão ou de cidade (H2) |

Os critérios 1 a 9 passaram em `c7dbdc21` e não foram refeitos. `CityTrajectory` e a janela passam neste commit; `LineEventsTests`, em `d42b991d9`.

## Sondas no servidor (em `d42b991d9`)

- **Não entram na auditoria:** sem credencial, credencial errada ou vazia (403); cidade desconhecida (404); relato, também com credencial (200); visão
  desconhecida, `TRUTH` ou vazia (400).
- **Entram:** `ana`; `  bia ` como `bia`; nome vazio, só espaços ou ausente como `engine`. A cidade sem marcos entra com `hits=0`. A linha aparece em
  `/admin/audit` e o hash do mundo não muda.
- **Auditoria falhando** (tabela renomeada): 500 sem nenhum marco na resposta, trava livre, e o relato seguinte responde 200. Ninguém lê sem registro.
- **60 leituras simultâneas** com tick e gravação: 60 respostas 200, 60 linhas, sequência sem furo.

## Sondas no cliente (em `d42b991d9`)

Com 400 linhas por lista e a troca após 1, 2 e 3 quadros, a lista final saiu inteira, em ordem, sem mistura nem repetição em todos os casos: relato para
verdade; verdade para relato; outra cidade; fechar e reabrir no mesmo quadro; fechar e abrir outra; quatro trocas no mesmo quadro; janela fora da
árvore no meio. Liberar a janela no meio não deu erro. No app, o nome digitado no console (` Joana `) chegou como `X-Admin-Actor: Joana`.

Mil marcos, sem tela e com a máquina dividida: 70 quadros, 0,6 s no total, pior quadro de 35 a 40 ms. O FPS é medido pelo coordenador.

## Mutações (Q4, Q12, H2 e H8 repetidas neste commit; as outras em `d42b991d9`)

| Mutação | Resultado |
|---|---|
| Q1 (M8) verdade sem a trava; Q2 relato sem a trava; Q3 cidade achada antes da trava | mortas |
| Q4 sem auditoria; Q5 recusa entra; Q6 404 entra; Q7 relato entra | mortas |
| Q8 nome sem aparar; Q9 sem nome fica vazio; Q11 hora errada | mortas |
| H1 nunca para; H3 sem fatias; H9 para no primeiro quadro | mortas |
| H6 janela não passa o nome; H7 cliente não manda o nome | mortas |
| H2 só olha se está aberta; H8 app não liga o nome do console; Q12 falha da auditoria engolida | mortas |
| Q10 só espaços fica vazio; H4 fatia não recomeça; H5 relatos sem fatias | sobrevivem, observação |

## Observações, não reprovam

- Fechar a janela durante a montagem deixa `society` na ordem do `window_router`: `app.gd` chama `router.opened` depois de `show_city`, mesmo já fechada.
  Não aparece em `open_windows`. O mesmo padrão está em `open_chronicle` e `open_beliefs`.
- Das rodadas anteriores seguem L9, M11 e G15, que não repeti. A M8 está resolvida.

## Gates

| Comando | Saída |
|---|---|
| `build.sh`, com o código limpo | 0 |
| Integração: `CityTrajectory` | 0 (9 testes) |
| `client-test.sh --filter test_society_window` | 0 (11 testes), três vezes seguidas |
| Sondas do servidor e do cliente, em `d42b991d9` | 0 (3 e 4) |
| CI de `1b49533b8` | **pendente**: o commit não foi publicado |

`verify.sh`, integração e cliente inteiros não rodaram aqui, a pedido do coordenador.
