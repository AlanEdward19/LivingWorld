# Longe do próprio universo (#1172)

Cada pessoa carrega a **assinatura** do universo em que nasceu. Vivendo em outro, ela pode não sentir nada por meses, ou adoecer aos poucos.
A regra é do cenário (`Multiverse.Signature`, `SignatureRules`) e vale igual para o jogador e para os outros. Mundo novo com o bloco
`Multiverse` a tem; `"Signature": { "Enabled": false }` desliga. Mundo salvo antes dela continua sem ela.

## O quanto difere

- De casa: 0. Universo de outra semente: `Foreign` (1).
- Linha irmã: `SisterPerYear` por ano desde a separação, até `SisterMax`. Uma linha aberta ontem quase não pesa.
- Quem nasce de pais de lugares diferentes tem metade de cada um. O filho de alguém de fora com alguém daqui sofre metade aqui, e metade lá.

## O que o tempo faz

Por `StartDays` não se sente nada. Depois o nível sobe até 1 em `FullDays`, no ritmo da diferença e no de cada um: `ImmuneShare` das pessoas
nunca sente nada, e o resto varia por `Spread`. O ritmo é da pessoa, o mesmo em qualquer mundo. Em casa o nível cai a zero em `HealDays`.

| Efeito (`Effects`) | A partir de | No nível 1, por dia |
|---|---|---|
| `Sleep` | 0,15 | 20 de sono |
| `Objects` | 0,3 | 24 horas de vida a mais gastas em cada objeto de poder trazido de fora |
| `Lapse` | 0,4 | 5% de chance de o corpo apagar |
| `Strain` | 0,5 | 0,0005 de desgaste do universo em que está ([incursions.md](incursions.md)) |
| `Health` | 0,6 | 3 de saúde, sem passar de `HealthFloor`: sozinha, a distância não mata |

Os números são escolha do modelo; não há medida real para eles.

## O que esconde e quem lê

`Suppressors`: um poder ou um objeto (na mão ou na carga) que tira parte do efeito (`Effect`) e do rastro (`Trace`). Pode proteger quem está
perto (`RadiusM`), gastar uma unidade a cada `UnitDays` e cobrar por dia de quem tem o poder (`Costs`). Quem não pode pagar fica sem ele naquele
dia. Enquanto protege por inteiro, o nível fica parado; sem ele, segue de onde estava.

`Readers`: quem tem um dos `Powers`, leva um dos `Resources` ou sabe atravessar (`Crossers`) lê a assinatura de quem vê. Ao conversar, conta à
pessoa por que ela se sente assim. Os dois lembram disso.

## Como roda

Uma conta por dia para cada pessoa que tem algo a contar, no mesmo sistema das passagens. Sem viajante, nada roda e nada é gravado: o campo
`Signatures` não aparece no mundo salvo. A assinatura vai com o viajante e não fica no mundo que ele deixou.

## Para a tela

`GET /multiverse/crossing?playerId=` traz `signature` (`level` de 1 a 3, `feeling` com a frase, `why` só quando o personagem sabe) e `strangers`
(quem ele vê e não é daqui, com `far` de 1 a 3, só para quem sabe ler). Os dois faltam quando não há o que dizer.

## Ver também
- [timelines.md](timelines.md) — linhas, viagem e desgaste · [powers.md](powers.md) — custo e portador
