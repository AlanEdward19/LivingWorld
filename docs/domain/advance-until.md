# «Avançar até» (#1466)

Pedir um período, uma data ou um acontecimento e receber o mundo lá na frente, com o resumo do que se passou. **O mundo é o mesmo do
pulo**: o avanço põe o ritmo «Máximo» ([long-time](long-time.md)), ouve os acontecimentos e diz quando parar. Não anda um tick por conta própria.

## O pedido (`POST /simulation/advance`)
Um só destino: `years` (1 a 100), `untilMs` (data, no máximo a 100 anos) ou `happening`. O que se oferece vem de
`GET /simulation/advance/options` e da seção `Advance` da configuração do servidor.

| Acontecimento | De quem | Para em |
|---|---|---|
| Nascer um filho, casar | do personagem ou da pessoa selecionada | o nascimento ou o casamento dela |
| Haver guerra | do mundo | a colisão com outro universo. As cidades ainda não guerreiam entre si ([#121](https://github.com/AlanEdward19/LivingWorld/issues/121)); sem multiverso a escolha fica apagada e diz por quê |
| Inventarem algo, epidemia, nascer uma cidade | do mundo | o primeiro |

Paradas ligáveis: morrer alguém que importa (ligada de fábrica), alguém morrer de fome, desastre. **Quem importa**: o personagem, a pessoa
escolhida, quem se acompanha e a família deles (cônjuge, pais, filhos, quem mora na casa). O fim do mundo sempre para.
O tick em que a coisa acontece termina: a parada é na hora dela. Se não acontece em 100 anos, para e diz.

## Quem pode
- O administrador, sempre. Quem joga sozinho num corpo, também.
- Com outros num corpo, o pedido espera: cada um concorda ou recusa na tela. Um não encerra; sem resposta em 10 minutos, vence.
- Quem não pediu vê a mesma tela: `GET /simulation/status` traz a fase em `advance`.

## O personagem
O jogador larga o corpo (`PlayerService.LetLive`, registrado como todo comando): a pessoa segue no mundo, envelhece e vive por
livre-arbítrio, e pode morrer. Não é o mesmo que sair do jogo, que tira o personagem próprio do mundo. A tela avisa antes, e se escolhe:
- `live`: no fim o jogador volta ao corpo, se a pessoa vive e o aceita;
- `watch`: segue só observando.

## Voltar
Antes de começar, o mundo é salvo com o jogador ainda no corpo. A poda dos instantes não apaga os 5 últimos desses
(`SavedWorldInfo.Kept`). «Voltar para antes» é o pulo do multiverso até lá: o que se passou fica guardado em outra linha. Mundo sem
multiverso é salvo, mas não tem volta, e a tela diz isso antes.

## Pausar, parar, sumir
Pausar e desistir valem a qualquer hora; quem desiste recebe o resumo até ali. Com o avanço em pausa ou o resumo aberto o mundo espera, no
máximo 10 minutos sem sinal de ninguém. No fim voltam o ritmo e a pausa de antes. Abrir outro mundo larga o avanço.

## O resumo (`AdvanceTally`)
Contado enquanto o motor fala, porque o registro sai da memória a cada gravação: quem nasceu e morreu, famílias, obras, invenções, cidades
e grupos, crises. A contagem é inteira; cada parte guarda as 40 últimas linhas de quem importa e as 40 dos outros, com a pessoa, a cidade
ou a célula para ir ver. O gráfico tem um ponto por mês até 120; passou, os vizinhos se juntam sem perder ninguém.

## Limite
O tempo que falta é medido nos últimos 10 s; para um acontecimento não há previsão, e a tela diz só quanto já passou. Um século de cidade
grande leva dezenas de minutos: os números estão em [long-time](long-time.md#o-limite-real).
