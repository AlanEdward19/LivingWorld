# Ofícios que nascem e ofícios próprios

> Issue #96, ADR-0013. Código: `src/LivingWorld.Domain/Population/Trades/`, `src/LivingWorld.Simulation/Population/Trades/`,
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
   `MinSkillPercent`); e para quem viveu de um trabalho sem ofício (obra, pesca) por `MinActivityHours` no mês. Mês parado desconta.
2. **Reconhecimento.** `MinPractitioners` pessoas da mesma cidade com `MinMonths` de prática: a cada mês, `RecognitionChancePm` de chance de a
   cidade passar a tratá-la por ofício. Id do ofício e da habilidade saem do RNG do mundo.
3. **Consequência.** O salário sobe tanto quanto a junção rende (`SynergyPm` da segunda habilidade, sem passar do teto); a obra e a pesca
   de quem tem a habilidade nova rendem até `ActivityOutputPm` a mais; quem o pratica passa a exercê-lo; os outros aprendem deles; o jovem só o
   escolhe onde alguém o exerce; gente de fora não chega com ele.
4. **Esquecimento.** `ForgetAfterMonths` sem ninguém vivo que o exerça ou saiba: sai do que se pode escolher. Se a prática volta, volta o mesmo.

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
