# Invenção: a bancada do protótipo (#196)

O protótipo de uma peça nova só anda pelas horas de quem está na bancada. Antes, o prazo corria sozinho
pelas "horas livres", onde quer que a pessoa estivesse. Regra: `InventionRules.PrototypeNeedsPresence`,
ligada nos cenários; desligada (ou num snapshot antigo), vale o prazo de antes.

## Etapas com lugar (`PrototypeBench.Open`)
1. **colher**: cada material onde ele nasce. O da água na margem mais perto, o resto na mata (o mesmo ponto
   da busca de madeira das obras). O que a casa já guarda é gasto antes e poupa a coleta na mesma proporção.
   Acima de `FootCarryKg`, cada carga a mais soma uma ida e volta pelo caminho de verdade.
   Com o [material físico](invention-cargo.md) (#176), só o que veio da natureza pede estas horas, e o gasto é um só.
2. **montar**: na oficina de quem é dono, na margem para o que flutua, senão em casa.

A soma das etapas é o `BuildMinutes` que a física já dava, mais as viagens a mais.

## Estar lá
- A pessoa vai pelo mesmo caminho de quem ajuda numa obra ([site-work](site-work.md)): o trabalho livre
  ganha a célula da etapa como destino e as horas contam quando a sessão começa **e** termina ali.
- Só em hora livre da rotina, com luz; na bancada com teto, até `BenchIndoorEndHour`
  (21h, escolha sem fonte; dado das regras).
- Param o trabalho (`BlockedBy`): fome e sede abaixo do piso de quem ajuda em obra, casa sem água, cama,
  mau tempo na etapa ao relento e obra em que a pessoa já trabalha.
- O turno do emprego na mesma célula não conta (`SessionTick` marca a sessão da bancada).
- Ritmo: força × capacidade de trabalho do corpo, como na encomenda da oficina.

## Parar, voltar, largar
| Evento | Quando |
|---|---|
| `PrototypeStarted` | abriu; a célula é a da montagem |
| `PrototypeStalled` | `StallDays` dias sem ninguém, com o motivo daquele dia |
| `PrototypeResumed` | a pessoa voltou à peça parada |
| `PrototypeEnded` | funcionou, falhou, morte, mudou ou largou (`SiteStaleMonths` meses) |

Payload: `npcId|cidadeId|etapa|x|y|...`. O Observatório põe o evento na célula. A causa é o começo.

Quem muda de casa leva a peça: no dia seguinte a montagem passa à casa nova, com o trabalho já feito. A oficina que
ainda é da pessoa e a margem não mudam (`Follow`).

## Quem passa vê
Quem está ao lado durante uma sessão, é de outra casa e tem o mesmo problema entra em `Watchers`. Se a peça
funcionar, guarda o design (`SeenDesignId`) e pode copiá-lo na próxima tentativa.

## A técnica de locomoção da cidade
Com a invenção ligada, o protótipo do `TechDiscoverySystem` é feito pelo adulto com mais habilidade × horas livres
(as da rotina menos a ida e volta do emprego): busca o material
no largo da cidade e monta na bancada dele, pelas horas que daria em `PrototypeTicks`.

## Estado e medida
`InventionLedger.Prototypes` é canônico (snapshot e hash) e nulo quando não há peça aberta.
A invenção cai: sem a pessoa na bancada, a peça não anda. Em 24 sementes × 6 anos sobra 0,64 da taxa do prazo
(95%: 0,57 a 0,72), e `PrototypeBenchRateTests` prende essa parte.
As linhas `invencao bancada` do relatório (`InventionReport`) somam as horas, as peças largadas e quem viu.
