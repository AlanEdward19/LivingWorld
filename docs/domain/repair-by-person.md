# Quem conserta é uma pessoa (#427, AD-332)

A peça quebrada da casa (o móvel gasto, #424; a geladeira e o freezer, #298) não se conserta sozinha por prazo: quem conserta é
uma pessoa que está na casa. Ou o morador que sabe, ou o ofício que a casa chama. Sem ninguém que saiba, vale o caminho de antes
(o prazo do dado, pago à loja que vende a peça). A mesma regra para o jogador e o NPC, toda em dado.

## O dado: bloco `Repair` do catálogo da casa (`home-life.json`)
- `use`: o uso de consertar (`repair`, pose `repair` com `poseFallback: work`, o efeito de suar). O motor o põe em cada peça da
  lista, no lugar do primeiro uso dela (`HomeRepair.UseOn`); o servidor serve o catálogo com ele (`HomeRepair.Served`).
- `items[]`: `object` (precisa quebrar: `Wear.breakPerHour` ou `Spoilage.storage[].breakPerDay`), `skill` (a habilidade, 7 =
  Reparos), `minSkill`, `part` (moedas da peça nova), `workMin` (o tempo do conserto), `name` opcional (o texto do aviso).
- `fail {atMin, atMax}`: a chance de errar no mínimo da habilidade e em 100 (linear entre os dois).
- `hours [de, até)`: a janela em que o morador conserta; `slackMin`: a folga até o próximo compromisso do plano.
- `practicePerHour`: o quanto o conserto treina a habilidade; `texts`: `self`, `pro`, `failed`, `called`.
- `careers[].calls` (`careers.json`): a carreira é um ofício chamado em casa (exige `onSite` e `skillId`). O sandbox traz
  `reparos` (eletricista e encanador autônomo, 10h às 19h, seis dias por semana, pago por serviço: `wagePerHour` 0).

## O morador que sabe
- A cada hora (`CareerSystem` → `HomeRepair.Hourly`), cada peça quebrada sem dono procura na casa o adulto com a habilidade
  ≥ `minSkill` (o maior; empate, o menor id) que ainda não errou essa peça. Ele pega o conserto (`BrokenStorage.By`).
- Começa quando está livre (em casa, acordado, sem plano perto, sem necessidade crítica) e na janela de horas: vai buscar a
  peça na loja (abaixo) e, de volta, faz o uso de consertar na peça, ajoelhado.
- No fim do uso sorteia (`world.Rng.OneShot`) a chance de errar pela habilidade e treina a habilidade. Deu certo: a peça sai da
  lista (o desgaste zera, `FurnitureWear.Fixed`) com o aviso `self`. Errou: aviso `failed`, a peça comprada fica, ele não tenta
  de novo e o prazo do dado conta de agora (a casa chama a loja, que cobra só o resto).

## A ida à loja da peça (#430, AD-351)
- `Repair.shop {resource, walkMin, stayMin}`: a peça de reposição é 1 unidade do recurso `resource` no estoque da loja que o
  tem (o sandbox: 61, "Peça de reposição", na loja de móveis; o fornecedor repõe 6 por semana, `Shopping.supply`). O preço é o
  `part` da peça. Sem o bloco, a compra é na hora (o caminho de #427).
- O morador sai pelo caminho comum das compras (`ShopTrip`, #298): a loja aberta na chegada, a refeição da casa primeiro, a
  volta com tempo para o conserto (`slackMin` + `workMin`) antes do próximo compromisso. Fora do mapa, `CareerWork.IsAway`;
  no HUD, a ida `parts`. No balcão (`ra`) a peça sai do estoque e as moedas vão ao caixa; na volta (`rb`) começa o conserto.
- A loja fechada na chegada (antes das 9h, domingo) ou sem a peça no estoque: o conserto espera com o morador (não vira o
  prazo do dado) e a hora seguinte confere de novo. Sem nenhuma loja que trabalhe com a peça, ninguém da casa pega o conserto.
- O ofício chamado traz a peça dele (a parte da peça vai à loja, como antes).

## O ofício chamado
- Sem morador que saiba, a casa chama quem tem um cargo `calls` com a mesma habilidade na cidade, com o mínimo, se a casa tem
  com que pagar o custo (aviso `called`). O chamado fica com ele (`By`, `Pro`, `CalledMs`), o mais antigo primeiro.
- No turno dele (chegou ao posto, o horário não acabou) e com alguém acordado em casa para abrir a porta, o destino do trabalho
  vira a casa do chamado (`WorkDestinationOf` → `HomeRepair.CallDestinationOf`): ele vai a pé, e o tempo conta como posto
  (`CareerWork.OnPostNow` → `HomeRepair.OnCall`). Na casa começa o conserto; a conferência `rp` do `CareerSystem` o pega na chegada.
- O atraso é o horário dele, não `repair.hours`: chamado de noite, vai no turno seguinte.
- Deu certo: a casa paga o custo; a peça vai à loja e a mão de obra (o resto) vai à carteira dele; aviso `pro`; ele volta ao posto.
  Errou: o chamado continua com ele, tenta de novo.

## O jogador
- Em casa, com uma peça quebrada que o corpo sabe consertar, a oferta `repair` (`PlayerInteractions.RepairKind`) lista
  `repair:<peça>` ("Buscar a peça e consertar", com o preço). Escolher leva à loja pela mesma regra (a loja aberta na chegada,
  o turno; a hora é dele) e, de volta, ao mesmo uso (chance de errar). Peça já comprada: conserta direto. O corpo livre faz
  como o NPC.
- `player_hud.gd` mostra cada verbo pelo texto do motor; a pose `repair` está em `use_motion.gd` (ajoelhado, a esquerda segura,
  a direita gira a ferramenta, a cabeça segue as mãos).

## Medido (60 dias do sandbox, sementes 275/11/280)
- Antes: todo conserto pelo prazo (4 quebras, 4 consertos sem ninguém na casa).
- Moradores (Marcos e Seu Joaquim com Reparos): 1 conserto por quem sabe, dentro da casa; 1 tentativa errada que caiu no prazo.
- Com o ofício (Seu Tomás em `reparos`, ninguém da casa sabe): 2 consertos pelo ofício, que foi até a casa; 8 moedas de mão de
  obra na carteira dele. Controle (ninguém sabe, sem ofício): 4 pelo caminho de antes.
- #430 (8 sementes, antes → depois): Marina sabe e o chuveiro quebra (3 dias): 9 idas à loja, o conserto de 2,58 h para
  2,92 h (a ida, 20 min) em 7 sementes; na 11 o sorteio de errar (outra hora) caiu e foi pelo prazo (20,9 h). Sandbox de
  60 dias: consertos 11 → 10 (a 280 teve uma quebra a menos), média quebrada 17,8 → 19,3 h, receita da loja 6980 → 6977.
  Controle (ninguém sabe): igual nos dois (10 consertos, 23,2 h, 6983). Teste: `Repair430Tests`.
- Teste: `Repair427Tests` (motor) e `test_use_motion::test_who_repairs_kneels_before_the_piece_with_hands_working` (cliente).

## Pendências
- #431: o sandbox padrão não tem ninguém com o ofício `reparos` (o braço do ofício edita o cenário no teste).
