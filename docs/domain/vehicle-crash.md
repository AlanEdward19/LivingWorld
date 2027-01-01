# A batida do veículo (#1433)

O veículo da casa bate, amassa, fere, custa e vira história. A regra é uma só (`CarCrash`) para quem o motor decide e
para o corpo do jogador, e os números moram no dado (`Home.haul.crash`). Sem o bloco, nada bate. O mundo salvo quando
só havia um carro ganha a frota e a batida ao abrir (`Vehicles.Modern`); o que traz a frota dele fica como está.

## Quando bate

A sorte sai uma vez, na partida, com o sorteio do mundo. A chance é `perMillion` por milhão de saídas, multiplicada
pelas causas reais de quem dirige: sono (`tired`, abaixo de `sleepBelow`), imperícia (`novice`), noite (`night`), chuva
(`rain`) e pressa (`hasty`, pela impulsividade). A mais forte fica como causa no evento.

## No que bate

O trânsito que evita a maior parte das batidas está em [car-traffic.md](car-traffic.md). No ponto sorteado da rota, o que estiver ao lado da rua, nesta ordem: gente, veículo parado, árvore, prédio. Sem nada
ali, o veículo sai da pista sozinho.

- **Veículo**: a energia (massa e velocidade) contra a soma do `strengthJ` das peças dele. Amassado, anda mais devagar
  (`slowShare`); com `brokenPm` milésimos ou mais, para onde bateu.
- **Prédio**: um ponto de dano a cada `wallJ`, na conta de dano que já existe, com o conserto de sempre. O poste da porta
  e a **cerca** do quintal são da casa: a cerca pesa um quarto disso nela.
- **Árvore**: perde uma unidade de madeira a cada `treeJ`; sem nenhuma, vira toco. Volta a crescer como a cortada.
- **Quem dirigia o outro veículo** também se fere, pelo tranco que o dele leva.
- **Gente**: a regra do impacto (`Impacts.Rammed`): cai, se fere e pode morrer. Quem está dentro de um veículo não conta como pedestre.
- **Quem dirige**: perde `harmPerMps` de saúde por m/s acima de `safeMps`, mais em veículo aberto (`openFactor`), e não
  quer dirigir por `shyDays`.

## Depois

- Quem bateu paga o prejuízo com o dinheiro da casa. O que falta vira mágoa de quem perdeu. Quem é pouco consciencioso e
  pouco altruísta foge, e aí o dano à parede é crime para quem viu.
- Quem mata alguém com o veículo, a pé ou no outro volante, responde por homicídio com o motivo `volante`: quem viu aponta,
  os parentes guardam mágoa, a casa de quem bateu paga à família, e a pena é cadeia (ou multa, sem corte), nunca a forca.
- O conserto custa `costShare` do preço pelo tamanho do estrago, pago à loja do bairro, e leva `fullHours` por perda
  total. Sem dinheiro, a casa remenda em `patchHours` só o bastante para andar.
  Outra batida durante o conserto não perde o que foi pago: só o amassado novo fica para depois.
- A casa do jogador espera a ordem dele: `drive:repair`, na roda do Transporte, com o preço ou o remendo de graça.
- Eventos: `VehicleCrashed` e `VehicleMended`.

## O que ainda não faz

Bicho e objeto solto na rua não são atingidos; bebida não existe no motor; o poder que
arremessa um veículo não passa por aqui; quem bate segue a ida a pé na mesma hora marcada.
