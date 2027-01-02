title: Crie o seu mundo
nav: Criar um mundo
desc: Uma concha escolhe alguém, e a água passa a obedecer. Isso é um arquivo JSON, e você escreve o seu sem programar.
---
## O que é um pacote

Um pacote é um arquivo que soma conteúdo a um mundo na hora de criá-lo. Ele pode trazer objetos, ofícios, clima, um sistema solar ou poderes, com os efeitos e as formas que os acompanham. Pacote não leva mapa nem moradores. Isso vem do lugar que você escolhe em **Mundo livre**.

Um pacote combina os efeitos que o motor já conhece. Um tipo de efeito totalmente novo ainda pede código.

![Um homem parado a poucos passos de um lutador envolto em chamas, numa rua comum](media:neighbor.webp "Um deles saiu de um arquivo JSON com um dom. O outro tem de morar ao lado.")

## Seu primeiro pacote

Este conta a história de uma concha que escolhe alguém. A água obedece a essa pessoa, e a maré alta muda o corpo dela.

1. Crie `packs/guarda-da-mare/pack.json` na pasta de dados do jogo: `%APPDATA%\LivingWorld` no Windows, `~/Library/Application Support/LivingWorld` no macOS, `~/.local/share/LivingWorld` no Linux.
2. Cole o arquivo completo que está no [guia dos mundos de poder](repo:docs/domain/hero-packs.md).
3. Abra o jogo, escolha **Mundo livre** e marque o pacote no primeiro passo. Ali só aparecem os pacotes que você instalou.
4. Crie o mundo e entre em alguém da família mais antiga. A concha chega na primeira hora cheia, então acelere o tempo.
5. Aperte **R** para pôr um poder na mão e clique para usar.

## Anatomia de um poder

Esta é a lança de água daquele arquivo:

```
{ "Id": "lanca-de-agua", "Source": "concha", "Mode": "Active", "Reliability": "Guaranteed",
  "Effects": ["combat.projectile:agua:28:35:12"],
  "Costs": ["energy.spend:6"],
  "Manifestations": ["água que obedece"],
  "Energy": { "Max": 1, "MasteryPerUse": 2 },
  "Cast": { "EffectId": "agua-voa", "WindupMs": 200, "DurationMs": 500, "CooldownMs": 800 } }
```

| Campo | O que decide |
|---|---|
| `Source` | De onde vem o poder. Qualquer texto que você quiser |
| `Mode` | Sempre ligado, ou usado de propósito |
| `Effects` | O que ele faz, da lista que o motor conhece |
| `Costs` | O que cada uso consome |
| `Manifestations` | O que os outros veem, para a cultura poder reagir |
| `Energy` | A reserva e quanta prática cada uso dá |
| `Cast` | Preparo, duração e descanso, e qual efeito visual aparece |

## Transforme em história

| Você quer | Use |
|---|---|
| Que alguém receba o poder | Um objeto em `Origins.Artifacts` |
| Um rival de sangue | `Genetics` no poder, com frequência baixa |
| Um lugar que muda quem vive perto | `Origins.Emitters` e `Origins.Exposures` |
| Um ponto fraco | `IntrinsicVulnerabilities` |
| Uma forma que se conquista | `Forms` com `Learn`: treino, emoção ou contato |
| Uma cidade que reage | `CulturalResponses` |

## Dê um poder a qualquer pessoa

Não precisa de arquivo para isto, e vale em qualquer mundo, mesmo num que nasceu sem poderes.

1. Abra a ficha de alguém e escolha **Mais ▾**, **Dar poder…**. Quem joga acha o mesmo no menu da pessoa, em **Ganhar ou perder um poder…**.
2. Escolha na lista, agrupada por tipo, ou procure por palavras comuns, como "voar" e "correr". Ela junta os poderes de todos os pacotes e os que você criou, e diz o que cada um faz, custa e o que o enfraquece.
3. Diga de onde ele veio: nascença, acidente, objeto, treino ou outro mundo. A pessoa se lembra disso, e quem estava perto pode ter visto.

**Criar um poder novo…** abre o criador de poderes ali mesmo. Ele começa por **O que ele faz?**, mostra o poder enquanto você muda, e deixa você experimentar com as próprias mãos. Quem cria uma pessoa do zero também pode escolher poderes, numa etapa opcional.

## Confira sem abrir o jogo

Este comando carrega o pacote, roda um dia e mostra o resultado. Pacote com erro é recusado, com o nome do campo errado.

```
dotnet run --project src/LivingWorld.Workers -- pack-hash scenarios/default.json 24 caminho/do/pack.json
```

## Referência completa

- [Formato do pacote](repo:docs/domain/packs.md): todas as regras e limites
- [Mundos de poder](repo:docs/domain/hero-packs.md): os quatro prontos e um quinto, completo
- [Os pacotes que vêm com o jogo](repo:scenarios/packs)
- [Escrever um período inteiro](repo:docs/domain/period-authoring.md)
