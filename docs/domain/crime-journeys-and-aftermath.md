# O caminho do crime e o que ele deixa (#164)

Continuação de [crime-and-justice.md](crime-and-justice.md) e [crime-against-persons.md](crime-against-persons.md). Quem furta e quem
procura andam de verdade; a violência de casa faz fugir e marca quem cresce nela; o resgate se negocia; a bebida é um bem do mundo. Só
estado e consequência, do RNG semeado; nada é descrito. Cada bloco de `CrimeRules` é uma chave própria: nulo ou `Enabled: false` = o
mundo de antes, com o mesmo hash. Padrões, limites e o que cada número quer dizer: `ConductRules.cs`.

## O caminho (`Journey`)
- **Furto**: quem escolheu um alvo longe sai a pé (`TheftTrip`, até 3 h de ida). O corpo anda no mapa, fora da rotina, e chega por um
  evento; lá olha o que há: pode não achar nada, ou desistir por haver gente. `TheftCommitted` leva o tempo de caminho (ms) e quantos o viram.
- **Visto no caminho**: quem está acordado a até 6 células da rota pode notar (0,35). Sem testemunha do ato, cada um deles pode ligar a
  passagem ao furto (0,5) e apontar o ladrão: vira suspeito e caso, com a prova fraca de quem não viu o ato.
- **Busca** (`SearchTrip`): cada parente de 14 anos ou mais sai 2 h por dia, da casa mais provável (a de quem se desconfia, depois a mais perto) à
  seguinte, 20 minutos em cada; na casa certa, pode dar com o cativo (0,35). Preso perto de casa é achado antes.
- **O corpo a caminho**: quem é agarrado, cai, desmaia ou é preso no trecho não chega. A pequena que ficaria só vai no colo ou fica, pela regra
  da #201; à taverna ninguém vai deixando uma só. Quem está de visita noutra cidade, em travessia ou no colo de alguém não sai.
- **Espólio sabido** (`KnownLeavings`): quem viu onde ficou o que um morto levava conta a um conhecido (0,2 por dia), e isso vira alvo.
- **Peça inventada** de outra casa é alvo do furto de oportunidade; muda de dono e o uso segue com a casa do ladrão. À venda, na mão de
  alguém ou no chão, não.
- **Animal do rebanho** (#179) no curral de outra casa: só o adulto, domado e que ninguém está levando. Na escolha pesa 0,1 do preço
  (`LivestockLure`: é vivo e todos sabem de quem é); na justiça, o preço inteiro. Passa ao curral do ladrão.

## Depois da violência (`Aftermath`)
- **Fuga de casa** (`HomeFlight`, evento `FledHome`): o filho a partir de 7 anos, o velho ou outro morador agredido pode sair (0,15 no
  medo médio, teto 0,6; mais quando é grave ou repetida). Vai para parente, depois para quem estima (≥ 40), e a partir dos 16 anos
  para outro povoado. O cônjuge tem a separação, e quem serve na casa de outro (#192) larga o serviço e volta para a dele. Em casa sem agressão ninguém foge. Quem está preso ou foi levado não abriga
  ninguém, e na casa de quem joga receber alguém é decisão dele.
- **Agressividade aprendida** (`Violence.Nurture`): cada agressão sofrida (20) ou vista (10) na infância deixa uma marca de 0 a 100 que
  só pesa no adulto: até dobra a propensão. Não decai, ao contrário da lembrança.
- **Gravidez que veio de violência** (eventos `UnwantedPregnancy`, `UnwantedChild`): a norma (`ShameNorm`) pesa na vergonha da mãe e na
  mágoa do marido, que aceita ou não; dias depois do parto ela aceita a criança ou a entrega a uma casa que a acolha. Sem quem
  acolha, fica: nenhuma criança é abandonada sem casa. Só entre adultos de 18 anos ou mais. Gestação que
  acaba sem criança viva encerra a pendência; dos gêmeos, a decisão vale para os dois.
- **União imposta**: só com a norma do cenário (`OffenderMustMarry`, `BrideAbduction`), **desligada no padrão**, e só entre adultos livres:
  menos de 18 anos é erro de validação. A família cede ou não, recebe a indenização, e a união começa com mágoa.
- **Aborto e infanticídio** são outro bloco, desligado no padrão (#1436): [refused-births.md](refused-births.md).

## Resgate negociado (`RansomTalks`)
O pedido cai 6% por dia de conversa até 40%, em até 12 dias. A família oferece o que tem; alguém em quem a família confia (≥ 40)
e que o sequestrador conhece pode levar a conversa: o pedido cai o dobro e ele fica com 5% do que foi pago. A moeda só muda de mão.

## De quem se foge (`Danger`)
Com a regra, a vizinhança se afasta de quem acabou de agredir (2 h) e está à vista: na rua ou no mesmo prédio. O que a
parede esconde não tira ninguém da cama. Do agressor foge até quem come ou trabalha; diante de quem está à beira da morte
vale a regra da #1214 (só se afasta quem não tem o que fazer ali). Quem mora com o agressor não foge por aqui (tem a fuga de casa).

## Bebida (`Drink`)
O cenário declara o recurso e os locais que o servem; a economia comum o produz (receita, insumo, salário) e o vende. À noite, quem tem
folga anda até lá, paga, bebe e convive. Embriagado por 6 h, a propensão à violência dobra, e a mesa pode acabar em briga
(motivo `bebida`). Sem o bloco não há bebida: os mundos do menu não têm taverna. Exemplo inteiro só com dado: `TavernTownTests`.

## Medidas e custo
Contadores em `CrimeTally` (linha `conduta_por_seed_ano`). Custo: um evento por trecho andado; as listas (idas, embriagados, agressores)
são nulas quando vazias e a decisão as pula com uma checagem.

## Homicídio contra a história
Referência: Eisner (2003), tabelas 1 e 2, homicídios por 100 mil pessoas-ano. A média da Europa é 32 nos séculos XIII–XIV, 41 no XV,
19 no XVI e 11 no XVII. Por região, de 23 (Inglaterra) a 47 (Países Baixos) nos séculos XIII–XIV. Entre lugares da mesma época a conta
varia umas dez vezes. Medido aqui em 20 sementes × 100 anos (dez primeiros anos fora da conta): 36,2 (116 em
320 mil pessoas-ano), 0 extinções (menor população 81, final média 206), nenhuma morte de fome.

Fonte: M. Eisner, *Long-Term Historical Trends in Violent Crime*, Crime and Justice 30, p. 99 —
https://www.vrc.crim.cam.ac.uk/system/files/documents/manuel-eisner-historical-trends-in-violence.pdf (confiança alta na ordem de grandeza).
