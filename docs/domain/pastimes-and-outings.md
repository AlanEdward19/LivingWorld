# Passatempos pelo caráter e saídas de casa (#297, AD-326)

Parte de [day-plan](day-plan.md) (os passatempos de `DayPlan.pastimes`). A auditoria do sandbox: sofá e TV somavam
7–9,5 h por dia, a aposentada (Dona Lúcia) passava o dia na TV e ninguém saía de casa por vontade fora as visitas.

## O que entrou (tudo dado, mesmo ranking)

Os passatempos novos concorrem no **mesmo sorteio** da TV e do sofá (`HomePlan.Pastime`), com as mesmas guardas:
em casa, à toa, sem turno nas próximas `leaveSlackMin`, sem a cama pedindo, a refeição da casa antes.

- **Em casa** (`kind: use`, usos novos do catálogo): `tidy` (arrumar a casa, na cama), `bake` (cozinhar com
  capricho no fogão: gasta comida crua, rende a próxima refeição, só sem refeição pronta e com cru na despensa,
  cláusula `stock`), `garden` (cuidar das plantas, só com planta em casa).
- **Saídas** (`kind: outing`, bloco `outing`): `walk` (caminhar pelo bairro, fora do mapa), `window-shop`
  (olhar a loja de móveis, fora do mapa, só se abre na chegada) e `square` (o largo, **no mapa**).
- Todos `oncePerDay` e `afterSession` (esperam o fim do programa da TV, como a louça: ninguém larga o filme no meio
  para arrumar a casa): quem trabalha tem pouco tempo livre e não vira atleta.

## O gosto (`taste`): caráter, aspiração e prática

Soma ao peso do item, nunca é portão: `traits` (peso × (traço − 50)/50, como a afinidade da aspiração),
`aspirations` (pontos a mais para quem tem aquela aspiração do catálogo de humor, `MoodMechanic.AspirationOf`)
e `skill`/`perSkill` (os pontos da habilidade × `perSkill`: quem ficou bom numa coisa a escolhe mais; o hábito
se firma com o tempo). A pessoa organizada arruma; a criativa cozinha com capricho; a extrovertida vai à praça.

## Custo e consequência

- **Humor**: o momento do catálogo cujo gatilho é o uso (`tidied`, `baked`, `gardened`) ou o id da saída
  (`walked`, `people-watched`, `browsed`).
- **Habilidade**: `practice` nos usos e nas saídas (Condicionamento 8, Jardinagem 9, Culinária 10, fora dos ids dos ofícios, que o loader recusa; o nome vem de
  `pastimes.skills`, lido pela API das habilidades).
- **Cansaço e fome**: os efeitos por hora (o sono cai na caminhada e ao arrumar; a fome na caminhada).
- **Gasto**: cozinhar gasta a comida da despensa; a loja olhada deixa o momento `browsed`, que vira o desejo
  `seen-at-shop` (a planta para a sala, pelo caminho de compra de sempre) — e a planta abre o `garden`.

## As saídas (`PastimeOuting`)

- **Fora do mapa** (`walk`, `shop`): o caminho da ida às lojas (`ShopTrip`: as guardas, a porta, os eventos
  `oa`/`ob` no `BodyTaskSystem`, a volta para dentro de casa). Fora, a pessoa está `CareerWork.IsAway` (a rotina
  e o cuidado esperam; o HUD mostra `walk`/`shop`). Na volta, os efeitos pelo tempo fora.
- **No mapa** (`square`): o passatempo guarda a saída (`go`) e o decisor troca o cuidado deste despertar pela
  viagem da folga (#242): o destino da folga (`LeisureDestinationOf`) é o largo na ida e na estada sorteada, a
  casa depois. Lá vale o que já existe: a conversa com quem está ao alcance e a **desistência** de quem não vê
  ninguém (#378). O fim da estada acorda a pessoa (`NpcWakeScheduler`).
  A ida que no caminho virou outra (chegou e voltou para deitar) desfaz a saída (#493; antes cada volta era de novo a
  saída e o Seu Tomás ia e voltava ao largo a cada 10 min; o resto do vaivém é a #495).
- **Um lugar do tipo `store`** (`venue`, no mapa como o largo; #1371): a taverna, ou o que o cenário tiver. O longe puxa menos; quem não conhece a rua escondida, não tem com que pagar
  ou tem aula logo mais não vai; o último adulto não deixa criança pequena só; lugar queimado não recebe ninguém. Lá, de mãos livres, a pessoa pede o uso que mais lhe falta e cabe no que passa da reserva da casa (`PlacePantry.Order`).
  **O bar** dos mundos de hoje (#1281, `scenarios/catalog/nightlife.json`) é isso mais três dados: `minAge` na ida (menor de idade não vai) e no uso
  (`place.minAge`: não é servido), o horário de `Careers.places` (ninguém sai para um lugar que estará fechado, e fechado ele não serve) e o uso que só
  se paga, sem gastar estoque (a sinuca, a caixa de música). Com vários do mesmo tipo, a pessoa vai ao mais perto.
  `staffed: true` no lugar: só atende com alguém dele no turno; sem funcionário, ninguém sai para lá nem é servido.
- **Pela crença**: o peso do largo é multiplicado pelo costume que ela lembra (`SocialOuting.Belief`: o largo que
  achou vazio a essa hora pesa menos); a luz do dia e a chuva são o que ela vê da janela (`daylight`, `dry`).
- Só quem o motor decide (como a visita e o mercado): o corpo do jogador anda aonde ele mandar.
- Estado canônico: `CareerLedger.Outings` (fora do hash enquanto vazio); a ida ao largo que não sai de casa em
  30 min se desfaz.

## Solidão e o que a entrega expôs (AD-327)

- O escuro pesa na visita pela hora e pela distância (`visits.custom.duskHours`/`nearM`): a visita perto, de
  quem está só (`lonely`), vai de 1 no pôr do sol ao `darkFactor` (`DuskVisit297Tests`, `LonelyCompany357Tests`).
- A acomodação é da noite (`pastimes.settleDark`): de dia, o fim do programa não puxa mais um episódio; o passatempo
  que esperava o fim dele concorre de igual para igual (o controle `WithoutPastimes297` volta à acomodação de antes).
- `visits.custom.afterMeal`: com a refeição da casa para começar, a visita decidida espera e sai depois de comer (`Visits272Tests`).
- #415: no passo fino, a bexiga antecipada do turno vale até a pessoa sair pela porta (`Playtest15Tests`, 278).
- #416: pijama ao deitar de fato, cochilo de roupa; o último pijama de quem é do turno da noite fica fora
  da lavagem (`BedClothes384Tests`).

## Medida (`Pastimes297Tests`, 14 dias, sementes 275/11/280, controle `WithoutPastimes297`)

| | controle | agora |
|---|---|---|
| tipos de passatempo além de sofá/TV por adulto | 0–3 | 4–6 |
| Dona Lúcia: TV + sofá (h/dia) | 11,9–12,3 | 10,2–10,5 |
| Dona Lúcia: à toa (h/dia) | 0,6–0,7 | 0,6–0,9 |
| saídas por vontade (h/dia, Lúcia) | 0 | 0,5–1,0 |
| saídas de quem trabalha (h/dia) | 0 | 0,1–1,1 |

O à toa da aposentada já estava abaixo de 2 h antes desta entrega (a #295 e a #357 o tiraram); o que faltava era
variedade e sair de casa.
