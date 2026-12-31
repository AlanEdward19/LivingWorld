# Poço e chafariz (#194)

O poço não nasce por regra nem por cenário: nasce quando alguém do lugar sabe cavar e as horas de buscar água passam do que a obra custa.
Regra: `StreetRules.Wells` (`WellRules`); nula (`LW_194=off`) ou mundo sem emergência = só a água da natureza, mundo igual ao de antes.
Código: `src/LivingWorld.Simulation/Cities/Wells/`.

## Do começo ao fim
1. **Técnica** (`WellTechnique`): categoria `well` da emergência. Uma vez por ano, a cidade que gasta horas com água pode chegar a ela; a
   primeira obra custa mais (`TrialExtraPm`: tentativa e erro) e é dela que sai o saber. Técnica melhor (`FountainSkillAxis`) leva água por
   cano: o chafariz.
2. **Decisão** (`WellDecision`), uma vez por mês por cidade, uma obra por vez: a de maior valor líquido.
   - quintal: horas poupadas da casa em `PaybackYears` + o que a água limpa em casa vale para ela − custo;
   - cidade: horas poupadas de todas as casas para quem o lugar novo fica mais perto (com a fila) − custo; o tesouro tem de poder pagar.
   A casa longe de toda água entra na conta com a ida que teria de fazer: é a que mais precisa (#1141).
   Só abre a obra que alguém faria hoje (`HasHands`): a família, parente ou vizinho que ajude, ou diarista que aceite o jornal.
3. **Obra** (`WellWorks`): entra na mesma lista da casa e da oficina (`BuildWork`), com material, diarista pago, dia de tempo ruim e obra
   parada. Na da cidade, quem vai tirar água dali ajuda nas horas livres, com vontade proporcional à parte da ida que deixa de andar.
   Quem mora sem fonte ao alcance cava mesmo com o pote seco; com fonte, a ida à água vem antes da obra.
   Largada por falta de mão, o evento diz por quê e quem encomendou espera `RetryMonths` por vez seguida (`WellTry`); a cova aberta poupa as
   horas dela a quem a retomar. A família que se muda larga a obra do quintal.
4. **Uso** (`WaterFetch` + `WellSources`): cada casa busca na fonte que menos custa entre a natureza e os poços que a deixam tirar. Quem tem
   poço no quintal não faz viagem.
5. **Vida** (`WellSystem`, diário): mina água, gasta-se, seca, é consertado se vale, ou some (`WellAbandoned`).

## Na serra (#308)
Com relevo contínuo, o poço lê o chão (`relief-and-subsoil.md`):
- profundidade = lençol daquela célula + `BaseDepthM` de água guardada; passou de `MaxDepthM`, ninguém cava ali;
- as horas crescem com a dureza da rocha, metro por metro, contra a da terra;
- na seca só contam os metros abaixo do lençol;
- encosta íngreme, gruta, mina e a volta dela não recebem poço, e a mina não abre em cima de um;
- o cano do chafariz não sobe morro.

## Quem pode tirar água
O da cidade é de todos. O do quintal segue o chefe da casa: generosidade ≥ `FreeAltruism` libera, abaixo de `PrivateAltruism` nega, no meio
cobra `PricePmOfDayWage` do jornal por cântaro (a moeda vai da casa que busca para a casa dona). Com pouca água, só a casa tira. Casa vazia
não tem quem negue.

## Água, sujeira e desgaste
- Vazão do dia = vazão cheia × condição × água da região. O poço raso para antes do fundo na estiagem (`DryAtSurface`, `DryPerMeter`).
- Seca com menos de um cântaro; volta com dois (sem vaivém de evento).
- A sujeira em volta passa para a água; a borda gasta deixa entrar mais (`FoulWhenWorn`). Beber dela pesa na saúde como a sujeira do bairro
  (ver [dense-quarter](dense-quarter.md)).
- A condição cai todo ano; abaixo de `RepairBelowPm` o dono compara o conserto com o que o poço ainda poupa.
- Casa que sai do mundo (queimou vazia, a obra foi largada) deixa o poço para a cidade, junto com o lote: todos tiram água, e o tesouro o conserta se vale.

## De onde vêm os números
Nenhum deles foi tirado de uma medição citável: são ordem de grandeza e **precisam de conferência** antes de virar argumento histórico.

| Dado | Valor | Raciocínio |
|---|---|---|
| Profundidade | 4 a 12 m | poço raso cavado à mão; mais fundo quanto mais alto que a nascente |
| Trabalho | 20 h-homem por metro | cavar, içar a terra e escorar |
| Vazão do poço | 500 unidades/dia | cobre a vila pequena; a metrópole precisa de vários |
| Chafariz | 5000 unidades/dia | água corrente de nascente |
| Desgaste | 7% (poço) e 10% (cano) ao ano | conserto a cada ~5 e ~3,5 anos |

O horizonte (`PaybackYears`), o jornal e o custo do material são os mesmos do calçamento e da casa.

## O que o jogador vê
`livingState.wells` e `wellUpserts`/`wellRemoved`: dono, acesso, água, estado, fundura. Ficha em `GET /entities/well/{id}` com nível exato,
vazão, quanto já deu e quanto rendeu. A obra aparece em `works` com `kind` `poco` ou `chafariz` e sem prédio. O cliente desenha a cova, o
poço, o chafariz, a água baixando e a borda gasta (`Scenes/render/well_renderer.gd`).

## Provas
`WellTests` (regra, moeda, seca, abandono, snapshot e o par de mesma semente em 10 sementes) e `client/godot/tests/test_wells.gd`.
