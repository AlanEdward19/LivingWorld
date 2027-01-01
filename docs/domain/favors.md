# Pedidos entre moradores e "Minha história" (#1444)

Um morador que precisa de algo de verdade procura quem lhe é próximo. **Nenhum pedido é inventado**: sem a necessidade no estado do
motor não há pedido, e quando ela acaba (por qualquer mão) o pedido acaba junto. A mesma regra vale para todos; quem o jogador conduz
responde por si, e só pede se o jogador mandar. Sem LLM, sem sorteio fora do RNG do mundo, sem pontos: a recompensa é o que a pessoa dá.

## De onde nasce (`FavorNeeds`, dado em `scenarios/catalog/favors.json`)
| Tipo | A necessidade | O que resolve |
|---|---|---|
| `food` | a despensa não dá para dois dias e as moedas não compram | comida da despensa de quem ajuda, ou moedas |
| `debt` | parcela vencida (#172) que a carteira não cobre | pagar a parcela a quem emprestou |
| `sick` | de cama e sem ninguém da casa que cuide | cuidar: some a parte do risco de estar só (`UncaredLethalityMultiplier`) |
| `loss`, `fear` | luto ou medo acima do limiar, com alguém como causa | companhia: a emoção baixa uma parte; a lembrança fica |
| `company` | solidão que ficou, ou convívio quase no fim | uma visita: os dois conversam e a solidão baixa |
| `news` | alguém sabe de uma morte e a família não (#144) | contar a quem espera |
| `repair` | casa própria quebrada e a obra não cabe no bolso | moedas para a obra |
| `revenge` | mágoa forte de motivo `vinganca` (#165); quem pede, quem ajuda e o alvo têm 18 anos ou mais | o golpe, pela luta de sempre |

`Days` é o prazo, `Line` o limiar na medida da necessidade, `Relief` quanto a ajuda repõe, `MinCare` o afeto mínimo para pedir (0: na
falta de alguém querido, pede ao vizinho mais perto), `CanClaim` se dá para mentir que fez, `Pays` se há moedas em troca, `Low` o convívio baixo que já conta como solidão. O carregador (`FavorLoader`) é estrito: tipo desconhecido ou campo a mais reprova.
No luto a visita alivia só 5% da tristeza: a companhia ajuda, mas não encurta a perda. Com 35%, repetida a cada poucos dias, ela apagava em meses a diferença entre quem
se recupera cedo e quem demora (`WidowhoodTests`).

## O dia (`FavorSystem`, uma vez por dia na hora `AskHour`)
1. **Confere** os pedidos de pé: a necessidade acabou → fim, promessas liberadas; prazo da promessa vencido → quebrada.
2. **Nasce** o pedido de cada necessidade nova. O mesmo pedido não volta antes de `RetryDays`.
3. **Pede** a uma pessoa por dia, até `MaxAsked`: crescida, de outra casa, na mesma cidade, perto, a mais querida primeiro.

O morador decide por altruísmo, afeto, gratidão, fama de quem pede e recompensa, e se cansa (`Weary`) de quem recebe ajuda e nada devolve:
sem isso sempre alguém pagava a parcela e quem não segura dinheiro nunca dava calote (`RecklessSpendersTests`). Pode prometer, pedir mais, recusar ou dar uma desculpa
falsa. Quem prometeu cumpre conforme é responsável, está perto e tem com quê: guarda comida e moeda para os seus antes de dar.

## No que dá
- **Cumprir**: o fato de sempre (`AidGiven`) traz a lembrança dos dois, a gratidão e a boa fama; a recompensa sai da carteira de quem pediu.
  Companhia (visita, luto, medo) só aproxima os dois: não é caridade, não dá fama nem muda o caráter de ninguém (`PersonalityDriftTests`).
- **Dar só uma parte**, por não ter mais, também cumpre; o resto se pede a outra pessoa. Quem cuida de um doente se expõe à doença.
- **Falhar ou ser pego mentindo**: traição no laço, mágoa `promessa` e má fama (`BrokenGrudge`, `BrokenInfamy`). O que a mentira rendeu volta.
- **Avisar que não vai fazer**: não é traição; a pessoa procura outra.

## O jogador
- `GET /players/{id}/goals` traz `favors`: `cards[]` (o que lhe pediram e o que ele pediu), `needs[]` (o que lhe falta) e `hint`. Só o que o
  personagem sabe: a desculpa e a mentira dos outros aparecem como eles as contaram.
- Responder: `interact` com `kind: favor`, o número do pedido e `accept`, `haggle`, `refuse`, `excuse`, `quit` ou `claim`.
- Cumprir e pedir é em pessoa: a oferta `life` da pessoa ao lado ganha `favor:<número>` e `ask-favor:<tipo>`
  (`ask-favor:pay-<tipo>` oferece moedas: sem isso, ele não paga nada).
- A promessa vira a meta `favor.<número>`: o passo leva à pessoa se ela está à vista, senão à casa dela. Dá para fixar na tela.

## Minha história (`LifeStory`, palavras em `life-story.json`)
`GET /players/{id}/diary` traz `story[]`, os capítulos que o passado já tem: família, perda, segredo (caso entre adultos, crime que ninguém
ligou a ele), rival (as mágoas mais fortes, com o motivo) e a origem de cada poder. Sem o fato, o capítulo não existe. Violência sexual
nunca aparece ali.

## O mundo salvo
`WorldState.Favors` é nulo enquanto ninguém pediu nada: mundo antigo abre igual. Encerrado, o pedido sai do livro depois de `QuietDays`.
Eventos: `FavorAsked`, `FavorAnswered`, `FavorEnded`. Testes: `Favors1444Tests`.
