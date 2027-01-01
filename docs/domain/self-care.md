# Cuidar de si e de quem depende (`SelfCare`)

Bloco opcional do cenário. Ausente = ligado no padrão; `"Enabled": false` = desligado; campo ausente = o do padrão; campo
desconhecido ou fora da faixa é recusado com o nome. Mundo salvo antes abre com ele nulo e segue como era.
Regras: `SelfCareRules` (domínio) e `SelfCare` (motor). Nada aqui sorteia: tudo sai do estado da pessoa.

| Campo | Padrão | O que muda |
|---|---|---|
| `MealMinutes`, `DrinkMinutes` | 0, 0 (desligada) | Com 30 e 10, comer e beber duram isto no tempo fino, e não duas horas; quem senta sem apetite só bebe, e o balão e a ficha dizem isso e que a fome só passa ao terminar (#1390, #1392) |
| `SupperLeadHours` | 0 (desligada) | Com 3, quem está à toa em casa e deitaria com fome ou sede ceia antes da cama (#999) |
| `WakesForDependentDeficit` | 90 | A criança ou o doente de cama nesta falta de água ou comida acorda um adulto da casa que possa buscar, um só; quem está acordado sem poder buscar não impede (#1292). Não vale para quem tem as necessidades do catálogo (a caixa de areia) |
| `LeavesFoodForChildFrom`, `OwnHungerFirstHours` | 30, 72 | Com pouca comida, deixa a dele para a criança que está em casa quem tem laço ou responsabilidade; passadas estas horas de barriga vazia, come (#1358). Para quem cede, a despensa conta como vazia: não fica à mesa, vai comprar ou trabalhar |
| `BuysAloneFromAgeYears` | 10 | Quem mora sem ninguém que saiba comprar compra para si (#1229) |
| `EldersSeekHouse` | sim | O idoso sem teto ocupa casa vazia ou é acolhido por quem o quer; não abre obra sozinho (#1068) |
| `DeathEndsTheDecision` | sim | Quem morreu no meio da decisão não começa outra ação (#1232) |
| `TooYoungToSeekCompany` | sim | A solidão não mantém o bebê acordado: a companhia dele é quem está em casa (#978) |
| `ChildSleep` | 13, 12, 10, 9 h | Sono por faixa: até 1, 4, 12 e 16 anos, com o mínimo de cada uma (#978) |
| `Texts` | seis frases | O motivo da rotina na ficha: `work`, `sleep`, `sick`, `meal`, `drink`, `rest` (#1198). Só leitura |

## O que mais mudou junto
- **Carestia**: a criança (ou o doente) que foi junto ao celeiro come da panela antes de quem a levou, e a ração do trabalho vai
  para a criança faminta que está ali (#1358). Só com o bloco ligado.
- **Conversa e móvel** (#830): quem ninguém conduz também começa a conversa no fim do passo; a privacidade se confere na chegada.
- **Enjoo** (`floor` do sintoma, em `scenarios/catalog/home-life.json`): abaixo de 20 de fome a pessoa come mesmo enjoada
  (#837, #971). Sem o campo, recusa como antes.
- **Feira**: quem chega antes de a barraca abrir espera por quem vende e compra dele; ninguém fica diante de banca vazia (#1201).
  Com `fair.sellers.greets`, quem chega cumprimenta um freguês que já está lá; o jogador conversa com quem está na barraca (#868).
- **Comer fora**: a oferta ao jogador diz o custo de todos e avisa se o que sobra não paga a comida até a renda (#836).

## De onde vêm os números
O sono das crianças segue as faixas de 24 horas (com as sonecas) recomendadas pela medicina do sono: bebê 12 a 16 h, 1 a 2
anos 11 a 14 h, 3 a 5 anos 10 a 13 h, 6 a 12 anos 9 a 12 h, adolescente 8 a 10 h. Os outros valores são escolhas do projeto.

## Por que a refeição curta e a ceia vêm desligadas
As duas juntas acabam com as noites que a fome quebrava, e a vila padrão fica repetida: a diferença entre um dia e o
seguinte cai de 0,35 para 0,18, e o ócio sem motivo sobe de 11% para 14%. Só a refeição curta já a leva a 0,26; só a ceia,
a 0,28 ([índice de vivacidade](npc-liveliness.md)). Para ligar, falta dar à pessoa o que fazer com o tempo que sobra.

## Provas
`SelfCareTests`, `FairMorningTests`, `LastHunger1147Tests`, `MealsOut349Tests`.
