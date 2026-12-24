# O preço no corpo

O que usar, ou só portar, um poder faz com o corpo (#1158). É o bloco opcional `Toll` do descritor ([powers-realtime.md](powers-realtime.md)); poder sem ele
cobra só os `Costs`. Vale para jogador e NPC. Campo errado recusa o cenário citando o campo.

| Campo | O que diz | Ausente |
|---|---|---|
| `StrainPerUse` | esforço que cada uso (ou troca de forma) soma | 1 |
| `RestPerHour` | esforço que passa por hora | 0 |
| `CostPercentPerStrain` | quanto cada ponto de esforço encarece os custos (%) | 0 |
| `HealthPerMissing` | saúde que cobre cada ponto que falta para pagar | 0: sem ter com que pagar, não sai |
| `WearPerDay` | saúde máxima que portar o poder tira por dia, com ou sem uso | 0 |
| `Harms[]` | o que um uso pode fazer ao corpo (no máximo 12) | nada |

## `Harms[]`

`Harm` é `wound:<n>` (saúde, sara como qualquer ferida), `health:<n>` (saúde máxima), `sight:<%>`, `hearing:<%>` ou `age:<anos>`. `Chance` é por uso (0 a 1,
padrão 1). `AboveStrain` pede ao menos esse esforço antes do uso. `Overdrawn: true` só vale quando a saúde cobriu o que faltava. `CareDays` diz em quantos
dias de cuidado sara; sem ele, nunca. Exemplo:

```json
"Toll": { "StrainPerUse": 10, "RestPerHour": 5, "CostPercentPerStrain": 2, "HealthPerMissing": 0.5,
  "Harms": [{ "Harm": "sight:15", "Chance": 0.05, "AboveStrain": 40, "CareDays": 20 }, { "Harm": "wound:60", "Chance": 0.3, "Overdrawn": true }] }
```

## O que acontece

- **O uso sai, depois cobra.** Quem morre do uso morre depois do efeito. O poder que falhou também cansa e pode ferir.
- **Esforço** é de cada poder. Os custos de agora, já com ele, valem na recusa, no pagamento, no painel e na passagem entre mundos.
- **O que falta** só a saúde cobre em `energy.spend` e nas necessidades do corpo. O que sai de um objeto ou recurso continua recusado.
- **Saúde máxima** perdida segura a saúde embaixo. **Visão** encurta de quão longe se vê um poder, se mira e se testemunha um fato. **Audição** faz perder
  o que contam na conversa. **Idade** aproxima a morte de velhice.
- **Cuidado:** o dano com `CareDays` melhora uma vez por dia em quem tem em casa quem cuide dele (a mesma escolha da doença), mais depressa onde a medicina
  ajuda. Vale também num mundo sem poderes, para quem foi embora ferido.
- **A travessia que o hospedeiro cancela** devolve os `Costs`. O cansaço, a saúde que cobriu o que faltava e os danos ficam: a passagem se abriu, e abri-la foi o
  esforço. Quem o preço mata não atravessa.
- **Quem volta da morte** com mais saúde do que os danos deixam os tem encolhidos até caber, e cada um segue sarando no ritmo dele.

## Morte

O uso mata com a causa `uso-de-poder` e o desgaste com `desgaste-de-poder`. Quem enluta guarda a causa como relato (`HeardFact.About`): na hora, se estava
junto; senão, quando a notícia chega. Daí ela corre nas conversas. Pede história e conversa ligadas no cenário.

## O NPC pesa o risco

O tamanho do risco vai de 0 a 1: a chance de morrer conta inteira, o dano conta pelo que tira.

A chance de morrer soma os danos que podem sair no mesmo uso, em todas as combinações.

- **No dia a dia** ele soma ao risco da oportunidade, mais para quem é medroso, e o custo sobe com o cansaço. O que não dá para pagar não é oferecido.
- **Na briga** o limite do que aceita é o quanto se importa com quem defende. Por si mesmo, é o quanto já está ferido. O medroso aceita menos. Entre dois
  poderes que servem, prefere o que cobra menos. O mesmo vale para trocar de forma e para fugir.

## O que o jogador vê

`GET /players/{id}/powers` traz `price` em cada poder e forma com o bloco (custos de agora, esforço, saúde, chance de morrer, danos com a chance e os dias de
cuidado, desgaste por dia) e `harms`, o que já ficou no corpo. Com `price.dangerous`, o painel mostra o preço e o risco no primeiro toque e só usa no segundo.
Por alguns segundos depois de cada uso não pergunta de novo, a não ser que a chance de morrer suba. O pedido leva o que o jogador leu
(`seenDeathPercent`, em `use` e `form`): se o risco já é maior, o motor recusa com 409 e o painel mostra o de agora. Quem já voa ou escala pelo poder não paga de novo, e
o preço vem zerado.

## Como roda

O esforço e o que passou dele são contas a partir do último uso. O desgaste e a cura rodam uma vez por dia. O sorteio é o do mundo. Estado novo, só quando há o
que guardar: `Runtime.Strain`, `Npc.Harms`, `Combat.Defends` e o fato da morte na notícia por chegar. Sem `Toll`, o mundo é idêntico ao de antes.
