# A travessia em etapas

> Issues #1166 e #1167 · ADR-0084 · parte de [timelines.md](timelines.md). O conteúdo é de `Multiverse.Passages`. Sem declaração para o meio, quem ninguém
> conduz atravessa na hora, e quem joga usa a passagem comum do motor (5 s, 3 s, 1,5 s e 4 s; soltar no preparo devolve o que custou).

Quem volta no tempo ou muda de universo se prepara, abre o caminho, passa e chega. Cada etapa dura, cobra e se percebe de longe conforme o dado, e
pode ser interrompida. Vale igual para quem o jogador conduz e para os outros.

## O dado

```json
"Multiverse": { "Passages": [ {
  "Id": "fio",
  "Powers": ["fio-das-horas"],
  "Prepare": { "Ms": 8000, "LightM": 12, "Costs": ["carrier.sleep:5"],
    "Breaks": { "Injury": {}, "Held": {}, "Energy": { "Refund": true }, "GiveUp": { "Refund": true } } },
  "Open": { "Ms": 4000, "LightM": 30, "SoundM": 60, "TremorM": 15,
    "Breaks": { "Injury": { "Injury": 5 }, "Held": { "Injury": 5 }, "Energy": { "Injury": 10 }, "GiveUp": { "Injury": 5 } } },
  "Pass": { "Ms": 1500, "LightM": 30, "Breaks": { "Injury": { "Injury": 5, "Swept": true } } },
  "Arrive": { "Ms": 6000, "LightM": 20, "SoundM": 40 },
  "Portal": { "StaysMs": 30000, "MasteryMs": 30000, "AfterMs": 8000 },
  "HurtFrom": 5, "GiveUpFear": 0.9,
  "Reactions": { "Flee": 1, "Stop": 1, "Follow": 0.6, "HoldMs": 4000, "MaxFollowers": 1 },
  "Mark": { "RadiusM": 2, "Days": 30, "Ease": 3 },
  "Drag": { "RadiusM": 2, "MaxUnits": 5 }
} ] }
```

`Powers` e `Resources` dizem de que meio é a passagem; sem nenhum dos dois, vale para qualquer meio. Um meio tem uma passagem só.
Campo fora da faixa, custo que não existe ou poder que o cenário não tem são recusados com o caminho do campo.

## As etapas

| Etapa | O que acontece | No fim |
|---|---|---|
| `Prepare` | a pessoa se concentra, parada | começa a abrir |
| `Open` | o caminho se forma | a história cede ou não (`CrossingRoll`); o objeto que se gasta se gasta aqui |
| `Pass` | está aberto, ou ela cruzou o portal ([timelines-portals.md](timelines-portals.md)) | ela vai, com quem estiver ao lado e quis ir (até `MaxFollowers`, por ordem de chegada) |
| `Arrive` | já do outro lado, tonta | anda de novo |

`Costs` é cobrado no começo da etapa, na mesma linguagem dos custos de um poder, além do que o próprio poder cobra ao ser usado.

Com o bloco `Toll` do poder ([power-toll.md](power-toll.md)), a travessia é **um uso só**: o cansaço e os danos saem uma vez, ao abrir. Cada etapa
cobra só os custos dela, com o cansaço daquele uso, e a saúde cobre o que faltar. Morrer pagando encerra a travessia ali, sem pedido pendente. A
ferida do preço não conta como `Injury`. O preço lido e o risco de morrer somam todas as etapas. `Refund` devolve os custos, não a saúde que cobriu a falta.

## O que interrompe

| Causa | Quando |
|---|---|
| `Injury` | perdeu `HurtFrom` de saúde ou mais dentro da etapa |
| `Held` | alguém a segurou, por poder ou com as mãos |
| `Energy` | o custo não coube, dormiu, desmaiou, ou ficou sem o poder ou o objeto que abre |
| `GiveUp` | saiu do lugar, largou a tecla ou, sem ninguém a conduzi-la, teve medo a partir de `GiveUpFear` |

A consequência é a declarada em `Breaks`: `Injury` (saúde, nunca mata), `Refund` (devolve o que a travessia cobrou), `DazeMs` (fica tonta) e
`Swept`, só em `Pass`: a passagem a leva assim mesmo, e ela chega longe do lugar. **Causa que não está em `Breaks` não interrompe aquela etapa.**
Quem sai do jogo no meio deixa a etapa parada; ela segue quando o personagem volta.

## Aberta de dentro da cela

`Held` é estar seguro **por alguém**; estar preso pela cidade ([court-and-prison.md](court-and-prison.md)) não impede abrir a passagem. Quem
parte da cadeia ou do asilo **fugiu**: a cela se esvazia (`Released` com `fuga` ou `fuga_asilo`), o caso se fecha, a fiança se perde e ele vira
fora da lei. Enquanto está em outro tempo ou universo a corte não o alcança nem o esquece; se volta e anda solto, pode ser reconhecido a cada dia
(`OutlawSpottedPerDay`) e a corte o perdoa ou bane. Para o banido escondido, nada muda: já era fora da lei. O sequestrado que some escapou
(`KidnappingEnded` com `fuga`). Quem está preso e vê a passagem de outro não corre nem vai junto.
Preso que ninguém conduz segue a rotina da cela e não decide usar o poder para fugir.

## Quem percebe

A luz se vê acordado e sem parede no caminho; o som atravessa parede; o tremor acorda quem dorme. Cada pessoa percebe uma vez, guarda a lembrança
e leva o susto. Quem viu ainda pode fugir, correr para impedir ou correr para ir junto: pesa a coragem, o medo, a abertura e o laço com quem
atravessa, vezes o peso do cenário. Correr leva o tempo das pernas: quem não chega antes do fim de `Pass` não impede nem vai. Quem chega ao lado
segura conforme a força dos dois. Quem o jogador conduz só percebe: o que faz é com ele.
A primeira vez que alguém vê isso marca para sempre; depois fica só a memória emocional, e mais uma lembrança de perigo se fugiu de um lugar que ainda não temia.
No passo de uma hora (o mundo vivido às pressas) quem foge leva o susto e a lembrança, sem percorrer a rua.

## O que fica

Quem abriu marca o chão dos dois lados (`Mark`): enquanto a marca dura, atravessar dali tira `Ease` da dificuldade. O que estava caído em volta
(`Drag`) vai junto e cai onde ela chega, na conta dos dois mundos; o que lá não existe se perde e entra no que ficou para trás. Ela chega à rua
livre mais perto do mesmo ponto, se os dois universos têm o mesmo mapa; senão, onde quem chega costuma aparecer.

Quem cai a um dia ou mais do seu tempo não sabe que dia é (`LostInTime`): descobre conversando, lendo as vagas no jornal ou depois de um dia inteiro ali.

## Para a tela

- `POST /multiverse/jump` e `/enter` respondem `preparing` quando o meio leva tempo: ainda não foi.
- `GET /multiverse/crossing?playerId=` diz a etapa, quando ela começou e acaba, a chance de ceder agora, o que cada interrupção faria neste momento,
  quem ele vê reagir (olha, foge ou se aproxima, sem dizer se é para impedir; o nome, só de quem conhece), as passagens dos outros que ele percebe
  e as marcas do chão à vista dele. Diz também se ele já está sendo levado, se sabe que dia é e como acabou a última que abriu.
- `powerId` em `jump`, `enter` e `preview` escolhe o meio: o id do poder ou `object:<recurso>` para o objeto nas mãos, que aparece nas ofertas do corpo
  (`crossing`). `GET /multiverse/known?playerId=` dá as linhas que ele conhece e o que lembra delas; a outra, `/enter` recusa.
- `DELETE /multiverse/crossing?playerId=` desiste. O admin não passa por nada disso: a ordem dele é na hora.
