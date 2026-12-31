# Ofícios que nascem e ofícios próprios

> Issue #96, [ADR-0078](../adr/ADR-0078-oficios-que-nascem.md), ADR-0013. Código: `src/LivingWorld.Domain/Population/Trades/`, `src/LivingWorld.Simulation/Population/Trades/`,
> `src/LivingWorld.Domain/Naming/`. Sem os blocos abaixo o mundo é byte a byte o de antes.

## Ofício próprio (declarado no cenário)
Um ofício novo é um id em `ProfessionIds`, com lugar (`LocationTypeByProfession`) e salário (`WageByProfession`), mais a regra em `Dynamics`:

| Campo | O que faz |
|---|---|
| `ProfessionBiases[].SkillId` | a habilidade que o ofício pratica (precisa existir em `SkillBiases`) |
| `ProfessionBiases[].Profile` | que temperamento combina com ele (traço → peso de -2 a 2, `Muscle` para o corpo) |
| `SkillBiases[].Physical` | cai com a velhice, como a força |
| `SkillBiases[].LearnRate` | quão depressa se aprende (0,1 a 3; 1 = como as outras) |

O motor usa a regra em prática, ensino, produção, lavoura, contratação, negócio próprio, vocação e herança da oficina. `Name` e
`NameFemale` do que é próprio seguem com o mundo para a tela. Erro de dado é recusado na carga com o caminho do campo.

## Ofício que nasce (`EmergentTrades`)
Uma vez por mês, só com o bloco no cenário:

1. **Prática.** Conta um mês para quem trabalha num lugar que paga e domina, além da habilidade do ofício, outra (as duas acima de
   `MinSkillPercent`); e para quem viveu de um trabalho sem ofício (obra, pesca, caça) por `MinActivityHours` no mês. Mês parado desconta.
2. **Reconhecimento.** `MinPractitioners` pessoas da mesma cidade com `MinMonths` de prática: a cada mês, `RecognitionChancePm` de chance de a
   cidade passar a tratá-la por ofício. Id do ofício e da habilidade saem do RNG do mundo.
3. **Consequência.** O salário sobe tanto quanto a junção rende (`SynergyPm` da segunda habilidade, sem passar do teto); a obra, a pesca e a caça
   de quem tem a habilidade nova rendem até `ActivityOutputPm` a mais; quem ainda o pratica, e não se aposentou, passa a exercê-lo; os outros aprendem deles; o jovem só o
   escolhe onde alguém o exerce; gente de fora não chega com ele.
4. **Esquecimento.** `ForgetAfterMonths` sem ninguém vivo que o exerça ou saiba: sai do que se pode escolher, do lugar e da tabela de salários, e
   deixa de contar em `MaxTrades`. Se a prática volta, volta o mesmo, com o mesmo id e salário.

**De quem ele nasce.** A junção num lugar nasce do ofício da maioria de quem a praticou (no empate, o de menor id): dali vêm o salário, o perfil de
vocação e a habilidade que o dia de trabalho continua a ensinar. Ninguém troca de ofício para ganhar menos, a não ser que o novo combine tanto mais com ele
que valha a pena (a conta com que se escolhe um emprego). Preso não troca de ofício: solto, se ainda o pratica, sim. A quem um jogador conduz, a vida
[propõe](player-choices.md); a recusa vale pelos dias de silêncio mesmo que o jogador largue o corpo.

**Quem o exerce ainda é do ofício de origem.** O ferreiro que juntou a lavoura à forja segue ferreiro onde o mundo pergunta por ferreiros: guilda e
sucessão, guarda, oficina própria, objeto reservado, ofício leve do idoso, jornada, conhecidos, ensino e as buscas por ofício. Quem o vê trabalhar aprende o mesmo que aprenderia com ele como mestre. A pergunta é uma só (`TradeWork.Practises`). Se a época
funde ou divide o ofício de origem, o nascido passa a ser do que ficou. Quem o exerce em cada cidade é contado uma vez por mês (`TradeBook.Holders`).

Obra, pesca e caça não têm lugar de trabalho: não há vaga nem folha delas. A jornada de quem tem o ofício da obra é paga pelo que rende a mais, a pesca se
paga em peixe e a caça, em carne. Quem vive delas não emigra nem conta como parado (#172) por falta de emprego, e segue podendo ser contratado pelo ofício que tinha antes, ao qual volta. Quem se muda por uma vaga no lugar do
seu ofício nascido o leva consigo, pelo que a oficina paga hoje (#170); na folha, a habilidade nascida conta como as outras.
Quem junta um ofício a outro continua praticando a habilidade do lugar, então a peça que ele faz segue melhorando.
Com a vontade de vida (#148), quem quer dominar um ofício continua querendo quando ele se junta a outro, e o nascido também pode ser dominado. Quem quer
partir vai mesmo vivendo da obra. O dia mais longo do ritmo pessoal ensina as duas habilidades na mesma proporção.

O que nasce depende do mundo. Na vila padrão quase sempre é lavoura com artesanato. A obra nasceu em 8 de 20 mundos com uma
obra grande paga por anos. A pesca, em 12 de 12 em dez anos, na vila ribeirinha com canoas, água farta, poucas vagas na fazenda e nenhuma fazenda nova, água em casa e o passo
real (se a cidade abre fazenda, ela absorve quem pescaria: 5 de 12); no mapa padrão, com a beira a horas de caminhada, em 2 de 20. Sem a causa, nenhuma das duas em nenhum (`ActivityTradesTests`). Na pescaria (#176) contam na jornada
as horas à beira d'água, mesmo no dia em que nada mordeu, e a caminhada do dia, mas só as primeiras ensinam; na casa, entre dois com o mesmo tempo livre, vai quem já pesca.

| Campo | Padrão | | Campo | Padrão |
|---|---|---|---|---|
| `Enabled` | `true` | | `SynergyPm` | 350 |
| `MinMonths` | 60 | | `ActivityOutputPm` | 500 |
| `MinPractitioners` | 4 | | `LearnRatePm` | 900 |
| `MinSkillPercent` | 25 | | `ForgetAfterMonths` | 60 |
| `MinActivityHours` | 40 | | `MaxTrades` | 12 |
| `RecognitionChancePm` | 40 | | | |

`TradeEmerged` e `TradeForgotten` entram na linha do tempo.

## Nome
O fato de uma cultura ter dado nome ao ofício (`Denominations`: cultura, coisa, token) é canônico. O texto não:

1. **Composto** no servidor a partir da prática ("Artesão-lavrador", "Pescador"): sempre existe, igual para o mesmo mundo.
2. **Proposto pela LLM** (`EmergentNamingService`, só com `LLM_PROVIDER` `claude` ou `ollama`): pergunta a quem deu o nome, fora do tick, no máximo três
   vezes. O motor aceita com `ProposedNameRules` (3 a 32 letras, até 3 palavras, alfabeto do período, único) e guarda em `NameLabels`, fora do hash
   canônico e sem leitor no motor. Recusado, sem resposta ou sem LLM: vale o composto.

## Leitura e criação
- `GET /world/catalog`: ofícios e habilidades do mundo aberto, com origem (`period`, `authored`, `emergent`), quem fundou, quando e que culturas
  lhe deram nome. `GET /periods/{id}/catalog` continua sendo o do período.
- Novo mundo → Personalizar: "Seus ofícios" cria, muda e tira ofícios e habilidades; uma chave liga o nascimento.
- Medir: `dotnet LivingWorld.Workers.dll trade-probe <seed> <seeds> <anos> [off]`.

Um pacote ([packs](packs.md)) também traz ofício e habilidade próprios (`Dynamics`) e liga o nascimento (`EmergentTrades`).

Ver também: [period-authoring-dynamics](period-authoring-dynamics.md) · [emergent-names](emergent-names.md) · [names](names.md) · [llm-contract](llm-contract.md) · [fase 24](../roadmap/phase-24-emergence.md)
