# Erguer a peça pesada: o ajudante (#503, AD-362)

Continuação de [buy-and-build](buy-and-build.md) (#265 o transporte, #422 a casa do motor busca o móvel).

## A regra (dado)
`Home.haul.hands.liftKg`: o que uma pessoa ergue sozinha para pôr no porta-malas e tirar dele (sandbox 25 kg;
0 ou ausente = sem limite, o mundo de antes). Duas pessoas erguem `helperFactor` vezes (sandbox 2: 50 kg).
Vale igual para o jogador e para a casa que o motor conduz: os dois usam os mesmos verbos.

| Peça (sandbox) | kg | Como vem de carro |
|---|---|---|
| poltrona, TV, computador | até 25 | sozinho |
| sofá, mesa, estante, freezer, banheira | 26 a 50 | a dois |
| cama, geladeira, fogão (e as versões melhores) | acima de 50 | só pela entrega |

## Os verbos
- `load:seq` / `unload:seq` acima de `liftKg`: recusam dizendo o peso, o limite e o que fazer
  ("carregue com ajuda (alguém da casa ou o vendedor) ou peça a entrega").
- `loadhelp:seq` (na loja, com o carro lá): chama quem da casa está na loja (primeiro quem veio junto no carro)
  ou, sem ninguém da casa, um empregado da loja que está ali (o vendedor).
- `unloadhelp:seq` (em casa, com o carro lá): só quem da casa está em casa (dentro ou à porta).
  **O vendedor não descarrega**: ele trabalha na loja e não vai até a casa do freguês tirar o sofá do carro
  (quem vende ajuda no balcão e na calçada da loja; descarregar em casa é da família ou da entrega).
- Quem ajuda: vivo, 16 anos ou mais, acordado, sem outro dono no corpo, de mãos livres, sem tarefa que não
  seja por vontade. A recusa por peso vem antes da de ajudante; o porta-malas cheio vem antes das duas.
- O peso que nem dois erguem recusa também `loadhelp` ("nem duas pessoas erguem mais de 50 kg").

## A escolha da casa do motor (`HomeHaulTrip.Choose`)
A peça acima de `liftKg` só vai de carro com **alguém da casa junto** (o vendedor ajudaria a pôr, mas
ninguém tiraria em casa). O ajudante é quem da casa, com idade e não poupado pela gestação, pode sair agora
(em casa, sem ida, visita, necessidade crítica, com a volta antes do próximo compromisso dele); senão o primeiro
adulto, e a ida espera ele poder (até `waitHours`, depois a entrega). O tempo dele também custa: a ida vale
`minutos × (salário de quem dirige + salário do ajudante)` e só vence se custa menos que a taxa.
Sem ninguém (casa de um morador) ou acima de 50 kg: a entrega.

## O ajudante vai de verdade
`haul-ride` (`BodyTask` com `Partner` = quem dirige; quem dirige guarda o ajudante em `Partner`): sai pela
porta (roupa de sair, barulho da porta), anda na mesma célula do carro a cada passo, fica fora da rotina
(`HomeHaulTrip.Holds` na decisão), ergue na loja (`loadhelp`) e em casa (`unloadhelp`) e desce em casa
(entra pela porta). A carona cuja ida acabou sem ela (quem dirigia morreu ou foi assumido) é solta na próxima
decisão. A peça que ficou no porta-malas em casa (o ajudante se perdeu) é descarregada por quem olha os
pedidos quando alguém da casa está lá para ajudar (`HomeHaulTrip.UnloadAtHome`).

## Cliente
Botões "Carregar com ajuda" e "Descarregar com ajuda" com o motivo do motor; o cartão diz "precisa de carro
com duas pessoas ou entrega" (`carry: vehicle-helper`) ou "pesado demais: só pela entrega" (`carry: delivery`).
A roda do E oferece os dois verbos quando valem.

## Testes
`LiftHelper503Tests` (escolha, ida a dois, morador só pela entrega, determinismo) e
`HomeFreightTests.Lifting_a_heavy_piece_needs_a_helper...` (verbos do jogador); cliente: `test_buy_mode.gd`.
