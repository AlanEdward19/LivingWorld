# Jornal do mundo (#1566)

O que acontece de relevante vira matéria em qualquer mundo com imprensa. O motor decide o fato, o que se sabe e a manchete; a IA não escreve nada. Sem o bloco
`Press` no cenário nada roda, nada é sorteado e o hash não muda.

## O caminho de uma matéria
1. **Fato.** `PressIntake` ouve o registro de eventos (crime, sentença, incêndio, casamento, posse…), o fim das emergências (#1369), o poder à mostra e a corrida.
2. **Quem percebeu o quê.** Cada pessoa que estava olhando (`PowerWitness.Watching`) dá um de cinco níveis: nada, **vulto** (rápido demais para o olho), **traje** (mascarado), **rosto**
   (não o conhece) ou **nome**. O que ela **conta** é outra coisa (abaixo). Sem testemunha e sem fonte oficial (polícia, hospital, prefeitura) não há pista.
3. **A redação fica sabendo.** Na virada do dia, um sorteio por pista e jornal: mais testemunhas e caso mais grave chegam antes. Pista velha caduca (`LeadDays`).
4. **Repórter vai.** Quem está no posto sai a pé, entrevista e volta (`BodyTask` «press»; conta como turno). Longe demais ou noutra cidade, apura de longe. Quem um jogador conduz
   recebe a pauta como aviso e apura indo ao lugar.
5. **Editor escolhe.** Peso do assunto + mortos e feridos + fama + estreia − repetição − dias passados; noutra cidade vale menos. Entram `PerStaff` por pessoa da redação, até `Slots`.
   Sem gente, não sai edição. Dia fraco publica casamento e posse; dia cheio os deixa de fora. A estreia de alguém com poderes pesa muito, mas
   **disputa** a capa: vale menos se o relato é fraco, se já houve muitas, se foi longe ou se o jornal é sóbrio; uma tragédia a tira de lá. Quem perde sai por dentro e pode subir amanhã.
6. **Quem lê passa a saber.** Uma passada por edição nos moradores: quem lê guarda o relato (`Psyche.Heard`) e sente; quem não leu só sabe se lhe contarem, pela conversa de sempre (`Gossip`).

## Continuação
Cada jornal tem uma **história** por pessoa (`PressStory`): o nível mais alto já publicado, a fama e a última matéria. Ver de novo só é notícia se acrescenta: vulto → traje → nome. A
continuação cita a matéria anterior.

## O que cada um conta
`PressTalk`: lealdade, afeto, honestidade e disciplina **seguram**; mágoa, inveja, medo, falta de dinheiro (o jornal pode pagar: `TipPay`) e vontade de aparecer **soltam**. Do sorteio
sai: só o traje, silêncio, pista falsa, deslize, venda ou o nome. Testemunha comum também exagera, mente ou recusa. Os pesos são `Voices`. Quem foi exposto pode descobrir quem
falou, e fica a mágoa.

## Identidade secreta
- Duas fontes, ou um repórter que junta as pistas, levam ao nome. O repórter então escolhe (`PressSecrets`), pelo temperamento, pela falta de dinheiro, pelo afeto e pelo medo:
  **publicar**, **guardar** (os dois comuns), **chantagear** ou **vender**.
- **Chantagem:** só dinheiro, que muda de mão. A vítima paga (e pode ser cobrada de novo depois de `BlackmailAgainDays`), recusa, denuncia, confronta ou conta à família. Recusado, ele
  publica, vende ou desiste. É crime (`Extortion`) e corre pela justiça de sempre.
- **Venda:** só a quem ele conhece ou ouviu falar, que ganha com isso e tem o dinheiro: inimigo, gente do crime, jornal rival. O comprador passa a saber e age pelas regras dele.
- Cada passagem guarda de quem veio (`SecretKnower.From`): é por aí que se acha quem vazou. Publicada, quem leu passa a saber e a família em casa leva o susto.

## Quem troca de roupa
Onde há jornal, o mascarado que o motor conduz procura um canto para se trocar: quem é cuidadoso quase nunca é flagrado. Visto depois de cara limpa, é notícia como qualquer pessoa, e o
jornal não liga o rosto à máscara. Quem um jogador conduz escolhe o próprio canto.

## O que nunca sai
Nada sexual. O crime sexual não vira pauta; só a sentença aparece, como «agressão», sem a vítima. Vítima criança sai sem nome. O fato verdadeiro por trás do vulto fica no motor e não vai à tela.

## Dado (`Press`)
| Campo | O quê |
|---|---|
| `Outlets[]` | `Id`, `Name`, `Style` (`newspaper`, `crier`, `folk`), `City` (nome; vazio = a da redação, ou a primeira), `Career` (quem trabalha nele) ou `Voice: true` (um morador escolhido pelo jeito, pago pela cidade) |
| | `Channels` (`paper`, `tv`, `computer`, `phone`, `crier`, `board`), `Hour`, `Slots`, `PerStaff`, `Price`, `Readers` e `AwayReaders` (chance por dia, na cidade e fora), `Folk` (só o povo escondido lê) |
| `Voices` | Quanto pesa cada motivo de falar e de trair |
| `Keep`, `LeadDays` | Quantas edições cada jornal guarda e quantos dias uma pista vale |
| `Weights` | Peso por assunto, por cima do catálogo |

Os assuntos, os pesos e os modelos de texto (pt e en) moram em `scenarios/catalog/press.json`; `also` dá outros jeitos de contar o mesmo assunto, e `styles.*.lines`, a fala própria do
arauto. No jornal do povo escondido (`Folk`) feitiço não é notícia, e a foto de quem a matéria cita se mexe (`power-hidden-life.md`). Mundo novo com redação: só `Outlets`.

```json
"Press": {"Outlets": [{"Id": "diario", "Name": "Diário do Porto", "Style": "newspaper", "Career": "redacao", "Channels": ["paper", "tv", "phone"], "Hour": 6}]}
```

## Quem lê este sistema
Conversa e decisão (relato com perigo no lugar), emoção, fama (`Honor`, `Justice`), segredo (`DoubleLife`), carreira e caixa da redação, e o jornal do povo (`StudyCommons.News`).

## Jogador
`GET /players/{id}/press` traz as edições que aquela pessoa alcança agora e por onde (jornal e televisão em casa, computador, celular, mural e arauto perto da praça). Ler é
`interact {kind:"press"}`: o corpo passa a saber. A tela não pergunta nada fechada.

## Custo
Um passo por dia por jornal; sem edição, O(pistas). Limites: 200 pistas, 150 histórias por jornal, `Keep` edições. Ver a PR para as medidas.
