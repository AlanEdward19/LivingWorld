# Celular, aluguel e quarto de pensão (#1366, #941)

O celular reúne o que já existia no motor (emprego, contas, visitas, moeda) e o que faltava para começar do nada: mensagem, envio de dinheiro
e moradia de aluguel. Ele não tem regra própria de trabalho nem de conta. Código em `src/LivingWorld.Simulation/Phones/`.

## Dado

- **`Phone`** (bloco de catálogo, `scenarios/catalog/phone.json`; vale em pacote): `name`, `minAgeYears`, `keepMessages`, `maxTransfer`,
  `messages[]` e `habit`. Cada mensagem tem `text`, `accept` (o mesmo peso das interações sociais), `effects`, `refused`, `yes[]`, `no[]`,
  `cooldownMin` e, se quiser, `affectionMin` e `visit` (quem aceita vem de verdade à casa).
- **`habit`**: na hora `hour`, quem ninguém conduz e está com a necessidade `need` abaixo de `below` escreve a quem mais gosta fora de casa e
  não vê há `quietHours`.
- **`Rentals`** (bloco do cenário): `[{ Name, X, Y, Rent, Orientation?, BuildingTypeId?, Width?, Depth?, Floors?, Landlord? }]`. O motor ergue o
  prédio perto da posição. Sem `Landlord`, o dono é a cidade. Uma família autorada com `Rental: "<nome>"` já começa morando lá (#1367).
- **`Careers`**: 14 carreiras; o cargo sobe por `promoteAt`/`promoteAfter`. Só há vaga onde existe o `employerType` da carreira.

Sem o bloco, o mundo não tem celular nem moradia de aluguel, e nada é gravado.

## Regras

- **Contatos**: quem mora junto e quem se conhece, a partir da idade do dado. Não há lista de todo mundo.
- **Resposta**: quem está acordado e livre responde na hora. Quem dorme ou trabalha responde depois, na passada da hora. O sorteio é do mundo.
  Mensagem para outra pessoa que joga espera a resposta dela.
- **Dinheiro**: só muda de mão, até `maxTransfer` por envio, e não compra afeto.
- **Alugar**: quem chefia a casa, o cônjuge ou quem mora só assina. Paga o primeiro período agora; o anterior precisa estar sem conta em aberto.
  A família muda junta. O aluguel volta a cada período (`Bills`, `tenantsOnly`) pelo preço combinado.
- **Entregar as chaves**: com o aluguel em dia, o contrato acaba e a família fica sem teto até achar outro lugar.
- **Morador sem jogador**: uma família sem teto, com dinheiro para dois períodos, assina o contrato mais barato, pela mesma função.
- Prédio para alugar não é casa vazia: ninguém o ocupa sem contrato (`BuildWorks.VacantHouses`).

## Quarto de pensão (#941)

Na porta ou dentro de uma hospedagem com vaga, a roda «Sua vida» oferece «Alugar quarto (N por mês)». Vale a regra do morador
(`LodgingSystem.Lodge`): vaga, carteira, aluguel e carência. «Sair do quarto da pensão» encerra o aluguel. A pensão não acolhe mais sozinha
quem um jogador conduz e vive só; a meta «sem teto» aponta para a pensão com vaga mais perto que ele pode pagar. Quem tem um filho pequeno
continua acolhido no mês (#923).

## Contrato

- `GET /players/{id}/phone`: contatos, conversa, banco, vagas, carreiras e imóveis. 404 no mundo sem celular ou abaixo da idade.
- `POST /players/{id}/interact` com `kind: "phone"` e `verb`: `message:<pessoa>:<mensagem>`, `answer:<nota>:yes|no`,
  `send:<pessoa>:<moedas>`, `pay:<conta>`, `search`, `quit`, `rent:<prédio>`, `leave`. A candidatura segue em `kind: "job"`.

## O que falta

Bateria, roubo, câmera, táxi, notícias e entrega; dividir aluguel; morar só saindo da casa dos pais; sinal e desligamento por falta de luz.
