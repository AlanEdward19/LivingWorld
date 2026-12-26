# Fé, reza e o dom de benzer no sandbox (#305)

> Para humanos. Código: `Faith`, `SocialGift` (Domain/Objects); `FaithMechanic`, `FaithLoader`, `FaithLedger`, `SocialGifts`
> (Simulation/Objects); `IllnessEaseMechanic` (Extraordinary/Mechanics). Dado: `scenarios/catalog/faith.json`, ligado pelo
> período em `CatalogExtends`. Sem o catálogo nada roda: o mundo segue byte a byte. O código não conhece religião nenhuma.
> O mundo grande tem os sistemas dele: [poderes](powers.md), [genética](powers-genetics.md), [divindade e crença](divinity-and-belief.md).

## A fé de cada um (`Faith`, 0 a 100)
`base` + o caráter (`traits`: peso × (traço − 50)/50) + a idade (`perYear` acima de `fromAge`) + um sorteio fixo da
pessoa (`jitter`) + o que ela viveu. O vivido (`practices`: uso, passatempo ou interação → pontos; `witness`: ver um dom;
`relief`: ser aliviada por um) volta `driftPerDay` pontos por dia ao que o caráter pede, e cada prática rende menos quanto mais a
pessoa já se deslocou no mesmo sentido, até nada em `shiftMax` (15): rezar todo dia mantém a fé, não leva todos ao teto. `levels` dá o nome de cada faixa
na tela. O salvo guarda só o deslocamento (`Faith.Shifts`) e a conta das práticas (`Faith.Tally`); a volta é lida, sem custo por tick. Quem morre sai dos deslocamentos.
Quem troca de universo leva o que resta do seu (#691); onde não há o bloco, ele se perde.

## O que a fé muda (consumidores)
| Onde | Como |
|---|---|
| Tarde livre | `pray` (rezar na cadeira, fé ≥ 45, uma vez por dia); a fé pesa no gosto (`taste.faith`) contra os outros passatempos |
| Domingo, 7h–11h | `service`: a roda de oração no largo (fé ≥ 50). Quem crê pouco fica em casa |
| Conversa | `pray-together`: só chama quem tem fé ≥ 55 (`initiative.faithMin`), uma vez por dia (`oncePerDay`); aceita-se pela fé e pelo afeto |
| Doença | quem crê procura quem benze; quem não crê recusa |
| Ver um dom | a admiração (`awe`) pesa de 0,5× (sem fé) a 1,5× (devoto) |
| Humor | momentos "Paz da oração", "Roda de oração", "Bênção de …", "Aliviou …" |

Condições novas do plano do dia, para qualquer dado: `faith` (`above`/`below`), `weekday` (`min`/`max`, 0 = o primeiro dia
da semana) e `hour` (`above` até antes de `below`).

## O dom (`benzer`)
É um poder do bloco `Extraordinary`, usado pelo motor de poderes: o efeito `illness.ease:35` tira 35% do que falta da doença
pelo mesmo caminho do posto de saúde (uma vez por doença), pede o corpo do outro ao alcance do braço, custa sono e fome de
quem benze e descansa 12 h. Não substitui o médico nem o remédio. Usado em quem está são, falha sem cobrar.
- **Raro e herdado**: alelo dominante, 1% na população. Quem o cenário dota (`AuthoredHouseholds[].Members[].Powers`: Marina e
  Dona Lúcia) recebe o genótipo que o explica e o passa a cerca de metade dos filhos. O poder que vem de um objeto não muda os genes.
- **`gift`** numa interação social: `power`, `by` (`actor` oferece, `target` é procurado), `will` (a vontade de quem começa, nos
  termos da aceitação, sorteada uma vez por doença e par), `feltAbove` (o peso do sintoma), `visitM` e `texts` (os motivos).
- **Oferecer** (`bless`): quem tem o dom e vê um doente ao alcance. **Pedir** (`ask-blessing`): o doente em casa que quer sai
  para a casa de quem o tem, a até `visitM` metros, como visita com motivo; quem atende é quem ele procura. Recebida a bênção (ou sem ela),
  o doente vai embora: não faz sala nem fica para a conversa de visita.

## O jogador
A mesma regra e o mesmo menu: "Benzer" e "Pedir a bênção" só aparecem quando um dos dois tem o dom, com o motivo quando não
vale ("não está doente", "ainda se recupera", "está sem forças"). Vale também o painel de poderes, mirando a pessoa. "Rezar"
está no menu da cadeira. A ficha do NPC e o painel de metas mostram a fé e o dom com a recarga (`faith` nas duas respostas).
O corpo conduzido só benze por ordem do jogador: a campainha diz a que a visita veio, e é ele quem escolhe (a visita espera
`ringWaitMin`). No corpo possuído com o livre-arbítrio ligado, o motor o faz benzer como a qualquer NPC; o personagem próprio, nunca.

A mesma conta (`FaithMechanic.AweOf`, de 0,5 a 1,5) pesa na admiração por um dom e na crença em possessão (`PossessionWitness.Belief`, #208).

## Catálogo que acrescenta
- `ObjectUses` (objeto → usos): soma usos a um móvel que o mundo já tem, sem redeclará-lo; sem o móvel, nada.
- `Extraordinary` num catálogo de `CatalogExtends`: sem bloco no cenário vale o do catálogo; com ele, entram só os poderes e as
  respostas de cultura que faltam. Ligar, prevalência e genética geral são sempre do cenário.

## Medido (64 sementes, 30 dias, sem → com o catálogo)
Fome média 82,59 → 82,55; sono 71,19 → 71,15; diversão 92,75 → 92,76; mortes 1 e 1; horas de doença por mundo 180,6 → 177,1
(diferença −3,5 ± 7,2, ruído); pares que se gostam 39,2 → 41,2. Por mundo, cerca de 110 rezas, 10 idas à roda, e o dom usado em 1 de cada 5.

## De fora
Capela, oferendas, sacerdote e a divindade do mundo grande no sandbox: #948.
