# Incursões: quando dois universos colidem

Dois universos podem encostar um no outro. Tem sempre uma causa, tem prazo, e o que se faz até lá decide o fim.
A decisão está em [ADR-0069](../adr/ADR-0069-incursoes-entre-universos.md); as linhas do tempo, em [timelines.md](timelines.md).

## O que causa

| Tipo | Exemplo padrão | Como dispara |
|---|---|---|
| `Wear` | travessias demais | cada linha aberta e cada travessia gastam a fronteira; ela cede no limiar |
| `Anchor` | a morte de quem ligava dois universos | o viajante morre longe de casa |
| `Being` | quem rasga a fronteira | uma pessoa com o poder `multiverse.tear:<%>`, NPC (conforme ambição e impulso) ou jogador |
| `Artifact` | (o cenário declara) | um objeto na mão de alguém: gasta por dia e pode ser usado |
| `Machine` | (o cenário declara) | um prédio de pé: gasta por dia e pode disparar |
| `Order` | uma ordem de fora | o admin |

O tempo cura a fronteira (`RecoverPerYear`). Cada universo tem no máximo uma incursão por vez.

## As etapas

| Etapa padrão | Dias | O que o povo vive |
|---|---|---|
| Aproximação | 10 | o outro mundo aparece no céu: medo, lembrança, conversa |
| Contato | 10 | uma região se sobrepõe: casas caem, alguém acorda do outro lado |
| Sobreposição | 10 | a região cresce, há incêndio; soltar agora deixa cicatriz |

- O medroso sai da região na folga e não volta; o curioso vai olhar, e o que ele aprende tira um pouco da força. A criança não vai sozinha, e quem cuida de um doente, de um idoso ou, sozinho, de uma criança fica com ele. De luto ninguém passeia para ver a fenda, mas foge dela.
- Casa que cai usa a mesma regra do impacto e do terremoto do céu: ferido, morto e sem-teto são de verdade.
- Quem está no contato e consegue andar pode passar a pé para o outro universo, sem poder e sem rolagem. Isso vem antes de qualquer [passagem em etapas](timelines-passages.md): em cima da
  fenda não se prepara nem se paga. A fenda também leva gente, uma de cada vez: quem entra nela andando, nunca quem alguém conduz, o preso, o cativo, o caído ou o acamado.
- Os mundos se tocam em chão firme perto do centro: nunca na água, numa encosta ou numa mina.

![O céu da rua em cada etapa, de dia, à tarde e à noite, e os três fins](../media/incursion-sky.webp)

## Como parar

- **Remover a causa**: sem quem abriu, sem o artefato ou sem a máquina, a força dela some.
- **Remendar**: o poder `multiverse.mend:<%>` ou um objeto de `Relief.Remedies`, gasto na fenda. NPC altruísta também faz.
- **Estudar**: até `StudyMax`, sozinho não basta contra uma causa forte.

## O universo parado

Ele vive o que deve antes do fim, um de cada vez, em fatias durante as etapas e ao lado do mundo aberto (andamento e cancelar em `jobs`). O tamanho
da fatia é dado: `Debt.SlicePersonDays` dividido pela população mais `Debt.WorldPeople`, até `CatchUpMaxDays`. Na véspera vive o que falta até o prazo, até `Debt.WaitDays` (4) dias a mais; se
não couber, a colisão espera (`waiting`, com `daysLeft` até ela e `owing` enquanto o que ele vive por dia não basta): o céu e o raio ficam, sem queda, fogo nem gente levada.
Nos últimos `Debt.LeadDays` (4) dias, a reta final, ele é montado antes de ter o que viver, sem que a virada espere, e fica montado (até 2 mundos); em que dia vive cada fatia não muda. É também o prazo de um fim pedido.
O aberto anda mais devagar enquanto a fatia vive ao lado (40 ms por hora; da metade do dia em diante, até 120 se ela ainda corre; numa máquina em que ela não cabe no dia, até 200 em todas) e só a última hora do dia espera por ela. A virada do dia é gravada uma vez, no save do dia: o
registro aprende quem atravessou, e a fatia começa, quando esse save entra no banco.
Pedir o começo, o remendo ou o fim de uma colisão espera o save em curso sem parar o relógio. Se o banco recusar um save, o mundo se grava de novo em dois segundos: o que se pediu não se perde. O parado
que não se gravou revive o dia: cada ato sobre a fronteira tem número (`Acts`), e o registro guarda os que já contou e nenhum save traz (`Unsaved`): conta-os uma vez só, também se o universo for aberto pelo menu. Um save anterior aberto de propósito conta de novo.
Quem deve mais que `Debt.MaxDays` só colide se não houver outro par.

## Como acaba

| Desfecho padrão | Quando |
|---|---|
| `evitada` | a força acaba antes da sobreposição |
| `cicatriz` | acaba na sobreposição, ou sobra pouca no prazo: a marca assusta por anos e a fronteira fica gasta |
| `fusao` | mesma origem: o povo todo do menos estável passa para o outro |
| `destruicao` | origens diferentes: um acaba, parte das famílias escapa |
| `aniquilacao` | força muito alta: acabam os dois; quem joga acorda numa linha de antes |

Quem tinha alguém na região de contato tem duas chances. As famílias que escapam ficam na casa vazia, se houver; senão, de favor com quem as aceita (o altruísmo decide, e a gratidão fica); sem ninguém, na rua. Fome e sede são as que traziam.

O fim não para o mundo aberto. Na virada do dia do prazo o desfecho é decidido; quem acaba acaba ao lado, e quem escapa chega em levas a partir da virada seguinte:
`Flight.WavePeople` (40) pessoas a cada `Flight.WaveHours` (1) hora, primeiro quem estava mais perto da fenda. A família nunca se divide; preso, acamado e criança vão na leva da casa
deles. Cada leva é um fato na história de quem recebe (`RefugeesArrived`), causado pela colisão. Se quem acaba é o aberto, quem joga passa com a casa dele na própria virada, antes das levas.

## Rotas

| `/multiverse/` | O que faz |
|---|---|
| `GET incursions` | causa, etapa, progresso, contato, prazo, desfechos (o provável marcado) e força que sobra |
| `POST incursions` | admin: começa (`universeId`, `causeId`, `force`); jogador (`playerId`): rasga com o que tem |
| `POST incursions/{id}/mend` | admin tira força; jogador remenda com poder ou remédio |
| `POST incursions/{id}/end` | admin encerra com o desfecho pedido, `Debt.LeadDays` dias depois da próxima virada (a resposta traz `deadlineMs` e `daysLeft`) |

Ninguém mais entra num universo que acabou nem volta ao passado dele. Quem abria passagem para lá quando o prazo venceu fica onde está, com o preço de volta.
Quem termina uma passagem em etapas no meio de um dia de colisão some daqui na hora, como em qualquer dia. Se ninguém o conduz, o registro só o conhece na virada seguinte, para a ordem da história
ser a mesma em qualquer máquina: é na virada que ele chegaria. A ordem do registro é a ordem em que passaram. Até lá, para quem fica ele é quem partiu por uma passagem em qualquer outro dia: a
casa o conta, o emprego vaga, os seus o procuram, e ninguém o dá por morto.
- **O destino some, ou não cabe linha nova:** ele volta a si na virada, com o que tinha. O diário dele e o do multiverso (`crossing.refused`) dizem por quê, como em qualquer dia e em qualquer multiverso; o preço volta se foi o destino que sumiu.
- **O mundo de onde saiu acaba nessa virada:** o registro o conhece antes de o fim começar. Quem ia para um terceiro universo chega a ele; quem ia para o outro lado da colisão chega antes do fim e
  vive ou acaba com quem está lá.

As datas são as do universo aberto. A colisão só é decidida na virada do dia dele: o prazo que a rota mostra já é essa virada. `universes[].ended` traz a ficha de um universo que acabou.

## No cenário

`"Multiverse": {}` liga com o padrão. Exemplo com artefato, máquina, remédio e um ser com nome:
`scenarios/multiverse/incursoes.json`. Campo desconhecido ou fora da faixa é recusado com o nome dele.
Um pacote também pode trazer o bloco. Lista declarada (`Causes`, `Stages`, `Outcomes`) substitui a padrão: repita nela o que quiser manter.
