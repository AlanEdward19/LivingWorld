# Além da morte — não envelhecer, voltar, renascer, assombrar

Como um poder alcança a morte e como o mundo reage (#217, [ADR-0079](../adr/ADR-0079-alem-da-morte.md)). Tudo é
composição de tokens em `Extraordinary.Descriptors[].Effects`, com o modo, o custo e a confiabilidade de qualquer poder
([powers.md](powers.md)). Nenhuma regra lê o nome do poder.

## Tokens

| Token | O que faz |
|---|---|
| `soul.hold-age:<horas>:<idade mínima>` | o corpo deixa de envelhecer essas horas a cada uso; abaixo da idade mínima não age e não cobra |
| `soul.restore:<saúde>` | o morto volta com essa saúde (1 a 100) |
| `soul.restore-within:<horas>` | até quando ele ainda pode voltar (obrigatório com o anterior) |
| `soul.keep-memories:<1..100>` | com `npc.reincarnate`: quanto das lembranças passa à criança |
| `soul.keep-bonds:<1..100>` | com `npc.reincarnate`: quanto dos vínculos passa à criança |
| `soul.persist-as-ghost` | quem porta o poder fica como fantasma ao morrer |
| `soul.haunt:<horas>:<força>` | o fantasma aparece onde morava, nesse intervalo e com essa força |
| `soul.depart-after:<horas>` | o fantasma parte sozinho depois desse prazo |
| `soul.see-spirits` | quem o porta vê fantasmas |
| `soul.release` | faz o fantasma alvo partir |

Exemplo de corpo que não envelhece depois dos 25, pago em fome uma vez por dia:

```json
{ "Id": "x", "Source": "s", "Effects": ["soul.hold-age:24:25", "npc.health:1"], "Mode": "Passive",
  "Costs": ["carrier.hunger:5"], "Reliability": "Guaranteed", "ManifestationCondition": "world:tick-cycle:24:12:1" }
```

## O que o mundo faz

- **Não envelhece**: fome, ferida e doença seguem matando. No dia em que o custo não cabe, envelhece.
- **Volta da morte**: vai para a casa do cônjuge que ainda é seu, senão para a própria, senão para a do parente mais próximo da cidade,
  senão fica por conta própria, e conta na cidade dessa casa. A criança só volta para onde há um adulto. Com teto, o pai ou a mãe leva de
  volta os filhos que outros acolheram. Perdeu a vaga. Se o cônjuge casou de novo, fica com o novo. O herdeiro que o ama devolve a parte e a
  oficina que ainda tem (a despensa que levou, não); o que não ama fica com tudo e ganha a mágoa de quem voltou. Quem o ama se alegra e quem não ama tem
  medo e confia menos, mas só quem o vê ou ouve de quem viu.
- **O corpo que o jogador conduzia**: volta para ele, a não ser que ele já conduza outro; aí a pessoa segue a vida dela.
- **Morto em outro universo** ([ADR-0068](../adr/ADR-0068-linhas-e-universos-no-motor.md)): trazido de volta lá, deixa de constar como
  perdido na próxima virada de dia ou gravação, e pode voltar para casa. O diário dos dois universos conta a morte e a volta.
- **Voltar não rejuvenesce**: quem morreu de velho volta com a mesma idade e logo morre outra vez. Quantas vezes, quem limita é o custo e a
  recarga do poder.
- **Renasce**: entre `RecallFromAge` e `RecallToAge`, a criança reconhece o lugar onde morreu e os pais, irmãos e filhos que amava, ao
  vê-los. O primeiro reconhecimento traz o que `RecallTraces` permite. É uma lista fechada, própria para criança: violência, traição,
  casamento, namoro, gravidez, o par do morto, quem lhe fez mal ou o matou e o texto das lembranças
  dele nunca passam. Quem amava o morto acolhe a criança; os outros a estranham.
- **Assombra**: vê o fantasma quem o amava ou porta `soul.see-spirits`; os outros só ouvem. Tira o sono, deixa saudade ou medo. O medo
  junta na casa até a família ir embora, e ninguém se muda para lá. Conversar com ele (`mind.commune`) conta quem ele viu e acalma.
- **O jogador** (#783): se o corpo que conduz vê, o cliente mostra a figura translúcida no lugar da aparição; se só ouve, passos e um
  aviso; se não percebe, a API não manda nada (`push: "ghost"` no canal). Não barra passo nem recebe clique.
- **Quem decide**: a pessoa que porta o poder e ama o morto (ou teme o fantasma) sai da rotina para usá-lo, se nada mais urgente a
  segura. Se não dá certo, tenta de novo no dia seguinte. O jogador escolhe o mesmo poder na mesma lista.

## Reação das pessoas (`Extraordinary.Afterlife`, opcional)

| Campo | Padrão | O que é |
|---|---|---|
| `KeepBond` | 60 | vínculo a partir do qual alguém o quer de volta, o recebe bem e o vê como fantasma |
| `Welcomed`, `Dreaded` | alegria, medo | o que a volta deixa em quem o ama e em quem não |
| `TrustLost` | 20 | confiança perdida de quem teme |
| `EstateReturned`, `EstateGrudge` | 1; 45 | parte da herança devolvida; mágoa contra quem não devolve |
| `GhostMissed`, `GhostFeared` | saudade, medo | o que uma aparição deixa |
| `HeardScale`, `SleepLost` | 0,5; 20 | peso de ouvir sem ver; sono perdido por aparição |
| `DreadPerSighting`, `LeaveAtDread` | 25; 100 | pavor por aparição; a partir de quanto a família vai embora |
| `RecallFromAge`, `RecallToAge` | 3; 10 | idades em que a criança reconhece |
| `RecallWelcomed`, `RecallFeared` | alegria, medo | o que o reconhecimento deixa |
| `RecallTraces` | todos | o que a criança pode lembrar, em ordem: `Mother`, `Place`, `Trade`, `Sibling`, `Sky` |
| `MemoriesKept` | 6 | lembranças e vínculos, no máximo, que passam |

Campo errado ou desconhecido é recusado citando o nome. Sem poder que alcance a morte, nada é escrito e o hash é o mesmo.

## Ver também
- [powers.md](powers.md) — o modelo de poder e os eixos
- [player-life.md](player-life.md) — a volta de quem estava sumido e como a notícia corre
