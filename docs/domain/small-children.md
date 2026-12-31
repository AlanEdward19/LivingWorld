# Criança pequena e quem cuida dela (`FamilyRules.SmallChild`)

> Abaixo de 5 anos a criança vai com quem cuida dela ou fica com alguém (#201). Dado em `SmallChildRules`, bloco opcional `SmallChild`
> do cenário; `"Enabled": false` desliga e ela volta a ficar em casa. Medição: `LW_SMALLCHILD=off|nocarry`.

## Levar ou deixar (`ChildCare.OnDeparture`)
- A pergunta só existe ao sair de casa e só quando a pequena ficaria sem ninguém: se alguém da casa com 8 anos ou mais fica, ela fica
  com ele. Quem sai por último decide de novo.
- **Risco de deixar**: horas fora × risco por hora, que cai com a idade; mais a sede e a fome que vão apertar antes da volta; mais o
  leite, quando quem sai é quem amamenta. Vale mais para quem é cuidadoso e avesso a risco.
- **Peso de levar**: a parte da carga a pé que ela ocupa. No colo pesa inteira; a partir dos 3 anos anda de mão dada e pesa 30%.
- Maior o risco, vai junto. A ida de minutos à fonte costuma deixar; o turno inteiro leva.
- **Sair por gosto não pesa risco** (#149): para o largo, a feira, a festa, a visita ou o costume, quem pode levar leva; quem não pode (peso,
  `MaxPerCarrier`, a pequena de cama) fica em casa (`KeepsHome`). E quem sai do posto com ela só em casa volta antes de ir a outro lugar
  (`CallsBack`). Numa vila de 40 com festa todo dia, as horas de criança só com alguém dela na rua caíram de 807 para 0 em 30 dias.

## No colo, de verdade
- O peso dela entra em `Mobility.LoadFactor` (o passo) e em `PersonalCarry.RoomOf` (menos água e compra na volta). A chegada é a do
  adulto: ela só muda de célula quando ele chega. Nada de teleporte.
- Bebe e come do que ele tem: o peito, a água da célula, a carga (o lanche conta a boca dela), a despensa ao alcance, a ração do trabalho.
- Antes de um sono que passaria da hora da refeição ou do copo, come e bebe, no colo ou ao ser posta na cama. Sem isso chegava
  dormindo com fome e só acordava no aperto.
- Em casa (qualquer cômodo), desce. Se quem a leva muda de casa ou decide não sair, ou se a sequestram, o vínculo acaba e o peso
  sai dos braços. Se quem a leva morre, é sequestrado ou some na rua, ela fica só ali.

## Só fora de casa (`StrandedChildren`)
- Até os 3 anos ela não anda para casa: fica na célula onde quem a levava caiu, foi sequestrado ou sumiu (no meio do caminho, se foi no
  caminho). Sede, fome e doença contam como sempre, na rua a noite gelada a atinge como a quem não tem teto (dentro de um prédio, não), e ela pode morrer ali. Não há prazo nem sorteio que a salve. Dos 3 em diante age por conta própria.
- **Quem pode saber**: quem está ou passa a até 60 m dela acordada (o choro) ou 15 m dela dormindo; quem se separou dela no caminho; e
  o parente da casa a quem a notícia da morte já chegou. O bebê não conta como testemunha. Sem notícia, sem a regra dela
  (`GossipRules.DeathNews`), ou se quem a levava foi sequestrado ou sumiu, a casa só sabe ao dar por falta, em 24 h; quem sai a procurar o
  morto (#144) vai até lá. De longe, ninguém sabe.
- **Quem vai**: o choro que puxa, o laço e a generosidade, contra a cautela, os nervos e o medo do momento. Vai quem passa de zero, o
  de mais vontade e mais perto primeiro; quem não quer passa reto. Quem desiste ou não chega em 12 h libera a vaga.
- **Para onde a leva**: a casa dela, se há ali um adulto (quem está preso ou em cativeiro não conta). Se quem achou não conhece a família,
  pergunta antes, 24 h (`StrangerHours`). Sem adulto, a casa que já acolheu os irmãos, ou quem a acolheria hoje; senão, o teto de quem
  achou. Ela só muda de família ao chegar; até lá, a regra dos órfãos não a toca. Quando a mãe volta da cadeia ou
  do cativeiro, vai buscá-la e a traz nos braços (ou alguém por perto a leva).
- **Outro universo (#691).** Quem parte deixa a que levava com alguém da casa; a que ele achou na rua fica ali, à espera de outro. A família que
  foge junta chega com ela nos braços de um dos seus até a casa nova. A fenda não leva quem tem uma criança nos braços, nem o único adulto que
  está de fato em casa. Quem escapa do cativeiro por uma passagem não tira a criança de quem a acolheu.
- **O corpo de quem a levava (#1188)** fica no chão, e ela ao lado dele: levar o corpo não a leva. Quem tem uma criança nos braços, vai buscar
  uma que ficou só ou deixaria a sua sozinha em casa não é chamado para o corpo.
- **O jogador** vê "Criança sozinha" ao alcance da mão e escolhe levá-la, e na casa dela escolhe entregá-la. Enquanto não sabe
  de quem ela é, "Entregar" aparece em qualquer casa alheia e diz por que ainda não pode. Quem ia buscá-la e passa a ser
  conduzido já não vai, e outro pode ir; se já a levava, ela segue nos braços dele.
- Eventos: `ChildStranded` (causa: a morte, o sequestro ou o sumiço) → `ChildFound` → `OrphanTakenIn`, se for o caso. O estado (`Stranded`) só existe
  enquanto há alguém assim.

## Na mudança de cidade
A pequena espera em casa até quem pode levá-la sair com ela; se ele está fora, ou já chegou lá sem ela, passa em casa antes. Quem chega
primeiro vive o dia dele no lugar novo enquanto espera. Vão todas as que estão ali, com o peso
de todas. A mudança só se completa quando não ficou nenhuma para trás que alguém ainda vá buscar. Sem ninguém que leve, ela vai como der.

## Ficar só é risco
- Abaixo de 3 anos ela não se serve da despensa: precisa de alguém da casa ali. O choro de sede acorda quem dorme.
- Sem ninguém, sede e fome sobem até um vizinho ouvir (déficit 80, onde o aperto começa).
- O acidente da idade é 10 vezes mais provável por hora só (sorteio na saída, `Accident`).
- Ninguém dá o peito de longe: na hora de mamar, quem tem leite está ao lado, a mãe antes das outras da casa; quem está presa só amamenta
  o filho que está com ela na cela. Antes o bebê mamava com a mãe na lavoura.
- O lactente que estava no colo da mãe presa vai com ela para a cela, é ela quem o olha lá, e na soltura volta nos braços dela. As outras
  pequenas que ela levava ficam com quem é da casa. Quem está preso não conta como guarda de quem ficou.

## Números
Escolhas sem fonte exata: ouvir a 60 m, ver a 15 m, força do choro 0,5; risco por hora 0,15, necessidade 0,4, peso 0,5, fator do acidente 10, vizinho em 80. Os estudos dos róis de
legistas ingleses ligam as mortes por acidente no campo a crianças deixadas sem ninguém enquanto os pais trabalhavam, com pico aos 2–4
anos nas meninas e 5–7 nos meninos (Hanawalt 1977 e trabalhos seguintes); não dão a razão entre só e acompanhada.

## Fora do escopo
No mundo do sandbox (com o catálogo de necessidades) o bloco inteiro fica desligado, leite incluído. O corpo com uma ordem do jogador não
leva ninguém por esta regra, mas conta como quem está em casa.
