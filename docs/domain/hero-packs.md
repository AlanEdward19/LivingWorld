# Mundos de poder em pacote

Quatro mundos prontos para jogar, feitos só com dado (#694), e como escrever o quinto. O formato do arquivo está em [packs.md](packs.md); os
tokens de poder, em [powers-realtime.md](powers-realtime.md); as teclas, em [poderes.md](../../client/godot/docs/poderes.md).

| Período (o mundo) | Pacote (as regras) | Quem joga | Conflito |
|---|---|---|---|
| `vale-da-brasa` | `brasa-interior` | Caio carrega energia, voa, dispara e sobe quatro formas (treino, raiva ou luto) | a linhagem da cinza tem fogo próprio |
| `bairro-das-horas` | `doze-vidas` | Nuno tem um relógio com dez corpos de três minutos e um a ler de outra pessoa | caçadores, furto do relógio, gente assustada |
| `altos-do-varal` | `fio-e-telhado` | Lívia: corpo leve, fio, salto e um arrepio que avisa do ataque | soro no chão muda quem trabalha perto; prender gente dá má fama |
| `campina-do-poente` | `filho-do-poente` | Elias: força de outra gravidade, sol como energia, calor nos olhos, voo | cacos que o enfraquecem e mudam os vizinhos |
| `campina-do-poente` | `noite-do-raio` | Beto: corre a 340 m/s, lança raio, atravessa parede; o rival, o aprendiz, o veterano e oito ferramentas do bando | o frio o trava; ferramenta tomada, poder perdido |
| `campina-do-poente` | `noite-de-goteira` | Breno: nenhum poder; cinto, capa, garra e fumaça, que são objetos; a parceira, o aprendiz e as ferramentas dos vilões | sem o objeto, sem a técnica; do chão não plana, na luz não some |
| `noite-do-berco` | `filho-do-poente` + `noite-do-berco` | Alzira ou Firmino, sem filhos: na primeira noite cai um bebê do céu | quem o acha o cria; a força acorda dos 4 aos 16 anos |

O pacote não leva mapa nem gente; o período leva: 64 × 64 células de 1,5 m, 67 ou 68 moradores em 21 ou 22 famílias, um largo de 11 × 11
células no centro com mercado, trabalho, escola e loja nas quinas, e quatro lojas sem prédio, como no [sandbox](sandbox.md).

## Jogar

1. Modo carreira → escolha quem ser: o período já traz o pacote ligado (`"Packs"`, [packs.md](packs.md)). Você já entra na pessoa que o cartão apresenta: a primeira da
   **primeira família**, que recebe o objeto, ou a vida escolhida entre as do cartão ([campaigns.md](campaigns.md)). Num Mundo livre, dê o poder a quem quiser ([power-catalog.md](power-catalog.md)).
2. O poder chega na primeira hora do mundo; no Modo carreira ela já passou quando você entra (`WorldCreation`, #1435).
3. Os poderes já estão na barra: **1** a **9** escolhem e o **clique** usa; **R** abre a roda de poderes e formas; **F** segurado concentra energia, em quem sabe (Caio); dois toques em **Shift**, segurando o
   segundo, correm por poder. Nos corpos do relógio, os poderes mudam com a forma.

## Como cada peça vira regra

| Quero | Campo |
|---|---|
| dar o poder a um morador | `Origins.Artifacts[]` sem `At`; `Keeps: true` se fica com a pessoa mesmo sem o objeto |
| rival de sangue | `Genetics` no descritor, com `AlleleFrequency` baixa |
| vizinho mudado por um lugar | `Origins.Emitters[]` com `DosePerHour` e `Origins.Exposures[]` |
| ponto fraco | `IntrinsicVulnerabilities` com o tipo de um emissor |
| forma que se conquista | `Forms[].Learn`: `training`, `emotion` ou `contact` |
| aprender usando | `Energy: { "Max": 1, "MasteryPerUse": n }` em cada poder **ativo** que gaste energia: usar é que ensina, e o passivo parado não sobe |
| forma por tempo | `Forms[].DurationMs` e `CooldownMs` |
| a cidade reagir | `Manifestations` no descritor e `CulturalResponses[]` com `Reaction` |
| o balanço ter onde prender | no período, `Rooms.shapes` com `floors` 2 ou 3 (o fio pede 5 m de altura) |
| três fraquezas, cada uma a seu modo | tipo sem regra cala tudo de perto; com `Origins.Weaknesses[]`, corta uma parte (`CutPercent`) ou só muda o gênio (`Trait`, `Emotion`) |
| força que vem do sol | `Energy.Sun`: a cor da estrela (`Stars`), a altura, o tempo, o eclipse e a reserva (`Store`) |
| ver através da parede | `perception.see-through:<m>`: parado um instante, o jogador vê o contorno de quem está dentro das casas |
| chegar do céu em criança | `Cosmos.Events.Ends.Declared[]` com `Sends: 1` e `AtDay` antes do primeiro dia (a viagem leva anos), e `Exodus` com a idade e o casco |
| poder que acorda com a idade | `Origins.Biology[]`: `Powers`, `GravityRatio` e `FromAgeYears`; só em quem veio de fora |
| fraqueza de uma forma só | `combat.weak:<tipo>:<%>` nos `Effects` da forma: soco, queda e atropelo são `impact` |
| aparência | `Presentation.forms[]` com o **mesmo id e a mesma escala** da forma; `Cast.EffectId` e `Forms[].EffectId` apontam `Presentation.effects[]` |

A ordem das teclas é a ordem alfabética dos ids. Uma pessoa tem uma reserva só: a do poder de maior `Energy.Max`.

## O quinto mundo, completo

Salve em `scenarios/packs/guarda-da-mare/pack.json` (ou na pasta `packs` dos seus mundos). Um teste carrega este texto e usa o poder.

```json
{
  "format": 1, "id": "guarda-da-mare", "version": 1, "name": "Guarda da Maré",
  "description": "Uma concha escolheu alguém: a água obedece, e a maré alta muda o corpo.",
  "blocks": {
    "Invention": { "Enabled": true },
    "Extraordinary": {
      "Enabled": true,
      "Descriptors": [
        { "Id": "corpo-de-mare", "Source": "concha", "Mode": "Passive", "Reliability": "Guaranteed",
          "Effects": ["attribute.strength:1.5"], "Manifestations": ["água que obedece"],
          "Energy": { "Max": 80, "Regen": ["base:60"], "ChargePerSecond": 3 },
          "Forms": [
            { "Id": "mare-alta", "EffectId": "mare-sobe", "Effects": ["combat.resist:all:30"], "Costs": ["energy.spend:20"],
              "Learn": ["training:10"], "Loss": ["asleep"], "Scale": 1.2, "DurationMs": 300000, "CooldownMs": 30000 }] },
        { "Id": "lanca-de-agua", "Source": "concha", "Mode": "Active", "Reliability": "Guaranteed",
          "Effects": ["combat.projectile:agua:28:35:12"], "Costs": ["energy.spend:6"], "Manifestations": ["água que obedece"],
          "Energy": { "Max": 1, "MasteryPerUse": 2 },
          "Cast": { "EffectId": "agua-voa", "WindupMs": 200, "DurationMs": 500, "CooldownMs": 800 } }],
      "CulturalResponses": [
        { "CultureId": 1, "Manifestation": "água que obedece", "Response": "pedem chuva a quem a tem", "Reaction": "awe:40" }],
      "Origins": { "Artifacts": [
        { "Id": "concha", "Parts": [{ "Shape": "Sphere", "LengthMm": 80, "WidthMm": 60, "HeightMm": 40, "WallMm": 4, "Material": 5 }],
          "Powers": ["corpo-de-mare", "lanca-de-agua"], "Bond": "touch", "LifeHours": 876000, "Value": 500 }] }
    },
    "Presentation": {
      "effects": [
        { "id": "agua-voa", "kind": "projectile", "colors": ["5fd0ff", "1a6fa8", "ffffff"], "width": 0.3, "light": 3 },
        { "id": "mare-sobe", "kind": "transform", "colors": ["5fd0ff", "1a6fa8"], "scale": 1.6, "light": 5, "durationMs": 1200 }],
      "forms": [{ "id": "mare-alta", "name": "Maré alta", "scale": 1.2, "tint": "8fd6f0", "glow": 0.4 }]
    }
  }
}
```

## Conferir

- Carrega e roda sem abrir o jogo: `dotnet run --project src/LivingWorld.Workers -- pack-hash scenarios/default.json 24 <pack.json>`.
- Os quatro: `bash scripts/test.sh --filter HeroPacksTests`; dois processos e cinco anos: `LW_HERO_PACKS_MONTHS=60 bash scripts/test.sh --project longrunning --heavy --filter HeroPackWorldsTests` (sem a variável, um mês; outra semente, `LW_HERO_PACKS_SEED`). Reprova morte por fome ou sede, fome a zero de quem tem comida ou moeda, mais de 1 em 4 casas pobres (do 3º mês em diante) e caixa vazio; o de cinco anos ainda reprova, ver [service-income](service-income.md).
- Uma cena de 10 a 15 s: `godot --path client/godot -- --steps "$(bash scripts/hero-packs-steps.sh vale-da-brasa)"`.
