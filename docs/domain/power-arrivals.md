# De onde um poder vem no mundo comum (#697, ADR-0076)

Além da herança e do contato com o que já está no mundo ([powers-realtime.md](powers-realtime.md)), um poder pode chegar por uma cadeia de causas.
Nada aqui conhece um poder: tudo é dado de `Extraordinary.Origins`. Bloco ausente = nada disto existe.

| Origem | Dado | Causa | Eventos |
|---|---|---|---|
| Corpo de outro planeta | `Biology[] {Powers, GravityRatio, LightRatio, FromAgeYears}` | gravidade de lá ÷ daqui, ou luz daqui ÷ de lá, na razão ou acima; quem é daqui tem razão 1 | `PowerAwakened` ← `StrangerFound` |
| Objeto que veio junto | `Artifacts[].Arrival {From: "stranger", Share}` | quem fugiu de outro mundo foi achado ([cosmos-strangers.md](cosmos-strangers.md)) | `RelicFound` ← `StrangerFound` |
| Pedra do céu | `Arrival {From: "fall", PerKm2Year, SeenKm}` | a taxa de impactos deste céu; alguém decide ir, anda até lá e a leva, ou passa e a recolhe | `RelicFell` → `RelicFound` |
| Contato | `Exposures[]` com emissor `artifact:<id>` | morar perto do objeto e ter a genética | `PowerAwakened` ← `RelicFound` |
| Objeto feito | `Arrival {From: "made:<id>", Skill, Level, Hours}` | o objeto de origem está na casa há esse tempo e a cidade tem quem saiba; ele se gasta | `RelicMade` ← `RelicFound` |
| Esforço | `Training[] {Power, Skill, Level}` | a habilidade chegou lá e a genética deixa | `PowerAwakened` |

- **Um evento por elo**, com o anterior como causa, e todos viram fato. O poder em si continua sendo `ExtraordinaryAcquired`, agora com causa.
- **Tirar a causa tira a história**: céu sem pedras, planeta sem fim ou casa longe do objeto, e nada acontece.
- **`body.native:origin`**: o efeito lê a gravidade e a luz de onde a pessoa veio. Para quem é daqui, não faz nada.
- **`Environment` omitido** = a gravidade e a luz do planeta do cosmo. Declarado, vale o número do dado, como nos mundos já salvos.
- **Jogador e NPC** passam pela mesma regra: nenhuma linha pergunta quem conduz a pessoa.
- **Linhagem**: um poder com `Penetrance: 0` e `TriggerRequiresGenotype: true` nunca nasce pronto. O gatilho desperta quem tem o gene, e o filho o herda.

## Nos mundos do menu
`scenarios/extraordinary/menu.json` declara seis poderes sem nome próprio e as origens acima. `"Enabled": false` desliga tudo. Mundo já criado tem a
cópia dele e não muda. Um pacote soma os seus: as listas `Biology`, `Training`, `Exposures`, `Emitters` e `Artifacts` se juntam.

**Medido** em 20 sementes da vila pequena por 100 anos:

| O que aconteceu | Vezes | Mundos |
|---|---|---|
| Alguém de outro mundo achado e criado; o corpo ou o sangue dele despertou depois | 6; 3 | 4; 2 |
| Objeto que veio junto | 4 | 3 |
| Pedra que caiu e foi achada; alguém que mudou por morar perto dela | 6; 8 | 6; 3 |
| Objeto feito da pedra | 6 | 6 |
| Esforço de anos | 29 | 14 |

Em 48 mundos com pedra no primeiro ano (#583): achada em 48, aro em 47, alguém desperta em 12 a 14. Só desperta quem tem 500 de dose e duas
cópias do gene.

As duas primeiras linhas são de antes de a nave poder falhar: com ela ([cosmos-voyages.md](cosmos-voyages.md)) chegam 4 desses 6, em 3 mundos.
A taxa de quedas (`PerKm2Year` 6e-6) é escolha de ficção: dá 0,4 por século no círculo de 15 km em que se vê a queda.

## Limites
- O objeto de origem não tem dono de direito: é da casa que o achou, e o furto comum o leva como a qualquer coisa de valor.
- A taxa é a do círculo de `SeenKm`, mas a pedra cai sempre dentro do mapa: além dele não há chão onde andar.
- A viagem entre universos (`timelines.md`) ainda não é origem aqui: nenhum mundo do menu a liga. Falta na issue #697.
