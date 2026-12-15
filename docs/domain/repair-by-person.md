# Quem conserta é uma pessoa (#427, AD-332)

A peça quebrada da casa (o móvel gasto, #424; a geladeira e o freezer, #298) não se conserta sozinha por prazo: quem conserta é
uma pessoa que está na casa. Ou o morador que sabe, ou o ofício que a casa chama. Sem ninguém que saiba, vale o caminho de antes
(o prazo do dado, pago à loja que vende a peça). A mesma regra para o jogador e o NPC, toda em dado.

## O dado: bloco `Repair` do catálogo da casa (`home-life.json`)
- `use`: o uso de consertar (`repair`, pose `repair` com `poseFallback: work`, o efeito de suar). O motor o põe em cada peça da
  lista, no lugar do primeiro uso dela (`HomeRepair.UseOn`); o servidor serve o catálogo com ele (`HomeRepair.Served`).
- `items[]`: `object` (precisa quebrar: `Wear.breakPerHour`; #428: `resource`, `fail`, `pose` por item), `skill` (a habilidade, 7 =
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
- O ofício chamado traz a peça dele (a parte da peça vai à loja, como antes). #431: também na casa dele: quem é do ofício
  que atende a habilidade conserta a própria casa com a peça que leva, sem a ida (a peça é paga à loja ao começar).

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

## O ofício no sandbox (#431, AD-352)
- Paulo (27, filho do Seu Joaquim, mora com ele) é do `reparos` com o posto na loja de móveis (`MaxVacancies` 3), Reparos 62
  (acima do `minSkill` de toda peça do dado). A renda é só o serviço (`wagePerHour` 0): a casa paga o custo, a peça vai à loja.
- A porta: no turno, com o chamado e ninguém em casa na hora cheia, ele confere de novo a cada 15 min dentro da hora
  (`DoorCheckMs`). Sem isso, a casa do Seu Tomás (9h–17h, na mesma loja, em casa depois das 17h) nunca era atendida (660 h).
- A casa dele: sem chamado de freguês, no turno, ele vai em casa consertar com a peça que leva e volta ao posto (o chamado da
  própria casa: sem cobrar mão de obra, sem quem abra a porta). Ninguém chama a si mesmo.
- O passatempo automático cede ao chamado no turno (`ObjectUsage.YieldAuto`); quem trabalha no balcão (no prédio pela célula,
  sem cômodo) não é companhia de quem está na rua (`SocialInteractions.InReach`).
- Medido, pia quebrada a cada 2 dias em horas espalhadas, 40 dias, sementes 275/11/280: 20/20 pelo ofício em cada uma, espera
  11,8/11,9/12,0 h (máx 38,8 h: a quebra de sábado à noite espera o turno de segunda), contra 24 h do prazo do dado (controle
  sem ele, 0/20). A espera longa é a manhã de dia útil sem ninguém em casa até a volta do turno: a porta de verdade.
- Sandbox de 60 dias, 8 sementes, contra o mesmo mundo sem ele: 9 quebras nos dois; prazo do dado 6 → 1 (a do dia 54, ele já
  demitido); ofício 0 → 3 (13 a 19 h); morador 3 → 5 (o Paulo na casa dele, 3 a 15 h); quebrado por quebra 13,3 → 14,4 h.
  Ele come e dorme (fome mínima 36–46), vivo nas 8; a casa do pai termina com 279–648 moedas (sem ele, 856–991).
- Pendências da época: o emprego caía no dia ~49 (#487, resolvida em AD-353); 5 casas não davam serviço que pagasse a vida
  dele (0 a 9 moedas em 60 dias): #491, resolvida pelos chamados de fora do mapa ([outside-trade](outside-trade.md), AD-357).
- Teste: `Repair431Tests`; os testes de agenda que medem outro morador usam o elenco medido (`SandboxFixtures.WithoutTradesman`).
