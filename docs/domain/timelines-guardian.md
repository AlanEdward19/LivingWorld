# O guardião do jogo (#1174)

Quem altera uma história que não é a sua deixa rastro ([timelines-alteration.md](timelines-alteration.md)). Alguém zela por ela, e quem é
muda de jogo para jogo.

## Quem é
- O bloco `Multiverse.Guardian` traz os modelos (`Models`): forma (organização, equipe, entidade, deus, solitário), nomes, objetivos,
  rigor, sentido, quantos agentes, se leem assinatura, o que nunca fazem, fraquezas, acordos aceitos e o que dizem.
- O jogo sorteia um modelo e os traços pela semente de origem. O registro do multiverso o guarda: um universo criado à parte tem o mesmo.
- `"Guardian": { "Enabled": false }` desliga. Mundo salvo antes dele não tem guardião. Sem `Alteration`, ele não age.

## Os degraus
Observar, avisar, seguir, interceptar, cobrar, capturar, desfazer, apagar. O objetivo diz até onde ele vai:

| Objetivo | Último degrau |
|---|---|
| Convencer | cobra os objetos trazidos e parte do dinheiro |
| Ordem | leva a pessoa para o universo dela |
| Consertar | além disso, tira o que ela deixou e zera o rastro |
| Limpar | além disso, ninguém dali se lembra dela |

- Todo caso começa por um aviso. Quem nunca fala (`Never` com `Warn`) dá um pressentimento, com a frase de `Says`, e não espera resposta.
- Só sobe um degrau quando a pessoa mexe de novo, recusa ou quebra o acordo. Quem para, por maior que tenha sido a mudança, vê o caso esfriar.
- Desce fora: dias de calma, rastro apagado ou pessoa perdida de vista encerram o caso.
- Quem já deu trabalho é avisado, mas não é mais seguido: se mexer de novo, o agente vai direto a ele.

## Os agentes
- São pessoas: chegam por `Crossing.Arrive`, andam até o lugar, podem ser feridos e mortos, e vão embora no fim.
- Só sabem o que o rastro diz (primeiro a cidade, depois o lugar e a pessoa) e só agem sobre quem **veem**. Sem ver, procuram em volta.
- Os que leem assinatura seguem o primeiro estranho que encontram, que pode ser o errado, até o rastro se definir.
- Escapa-se pela fraqueza: a conversa, a assinatura escondida ou a demora.

## O acordo
Devolver, consertar (não mexer mais), servir (ficar à vista dos agentes), ir embora ou recusar. Quem é do mundo responde pela personalidade;
quem joga, por `POST /multiverse/guardian/answer` (`playerId`, `answer`: `return`, `mend`, `serve`, `leave`, `refuse`). Acordo quebrado sobe.

## O que a API mostra
`GET /multiverse/crossing` traz `guardian` só depois que um agente fala com ele neste caso (que o seguem, ele não sabe): degrau, nome, a fala, o agente à vista e as respostas possíveis.

## Custo
Nada roda sem um caso aberto. Com um: uma conferência por dia, ou por hora enquanto há agente no mundo.

## Ramificação
A linha nova herda o rastro e o caso aberto do instante em que nasceu: aquela história aconteceu nas duas.

## Falta
A forma "organização" ainda não usa a filiação e a sucessão da #116: os agentes não são membros de uma organização do mundo.

Código: `GuardianRules` (domínio), `Guardians` (motor). Testes: `GuardianTests`, `GuardianHostTests`.
