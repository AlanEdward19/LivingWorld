# Jornal do mundo (#1566)

O que acontece de relevante vira matéria em qualquer mundo com imprensa. O motor decide o fato, o que se sabe e a manchete; a IA não escreve nada. Sem o bloco
`Press` no cenário nada roda, nada é sorteado e o hash não muda.

## O caminho de uma matéria
1. **Fato.** `PressIntake` ouve o registro de eventos (crime, sentença, incêndio, casamento, posse…), o fim das emergências (#1369), o poder à mostra e a corrida.
   Todo dia, `PressAgenda` acrescenta o que não depende de crime: tempo, vagas, contas da cidade, preço da comida e festa do calendário. A cidade da matéria é a do **lugar do fato**.
2. **Quem percebeu o quê.** Cada pessoa que estava olhando (`PowerWitness.Watching`) dá um de cinco níveis: nada, **vulto** (rápido demais para o olho), **traje** (mascarado), **rosto**
   (não o conhece) ou **nome** (conhece, leu ou ouviu falar). O furto só tem autor se alguém o aponta; a vítima ausente só sabe o que sumiu. Levado sem ninguém ver é «desaparecido», horas depois, se alguém da casa dá falta; o cativeiro o jornal não sabe. O que ela **conta** é outra coisa (abaixo). Sem testemunha e sem fonte oficial (polícia, hospital, prefeitura) não há pista.
3. **A redação fica sabendo.** Na virada do dia, um sorteio por pista e jornal: mais testemunhas e caso mais grave chegam antes. Pista velha caduca (`LeadDays`).
4. **Repórter vai.** Quem está no posto sai a pé, entrevista e volta (`BodyTask` «press»; conta como turno). Longe demais ou noutra cidade, apura de longe. Quem um jogador conduz
   recebe a pauta como aviso e apura indo ao lugar.
5. **Editor escolhe.** Peso do assunto + mortos e feridos + fama + estreia − repetição − dias passados; noutra cidade vale menos. Entram `PerStaff` por pessoa da redação, até `Slots`.
   Sem gente, não sai edição. Dia fraco publica casamento e posse; dia cheio os deixa de fora. A estreia de alguém com poderes pesa muito, mas
   **disputa** a capa: vale menos se o relato é fraco, se já houve muitas, se foi longe ou se o jornal é sóbrio; uma tragédia a tira de lá. Quem perde sai por dentro e pode subir amanhã.
   Não há mais de duas matérias do mesmo assunto por edição, e o jeito de contar não repete o da última vez.
   Depois de três publicados em 30 dias (ou três que o mesmo mascarado impediu), ele para de contar um a um e, a cada três, faz uma matéria só: a **onda**. Sai sozinho o caso com morte, com assaltante mascarado, ou que envolve um jogador.
6. **Quem lê passa a saber.** Horas depois de sair, acordado, solto e com o que ler (papel comprado, aparelho em casa, telefone). Uma passada por edição nos moradores: quem lê guarda o relato (`Psyche.Heard`) e sente; quem não leu só sabe se lhe contarem, pela conversa de sempre (`Gossip`).

## Continuação
Cada jornal tem uma **história** por pessoa (`PressStory`): o nível mais alto já publicado, a fama e a última matéria. Ver de novo só é notícia se acrescenta: vulto → traje → nome. A
continuação cita a matéria anterior.

## O que cada um conta
`PressTalk`: lealdade, afeto, honestidade e disciplina **seguram**; mágoa, inveja, medo, falta de dinheiro (o jornal pode pagar: `TipPay`) e vontade de aparecer **soltam**. Do sorteio
sai: só o traje, silêncio, pista falsa, deslize, venda ou o nome. Testemunha comum também exagera, mente ou recusa. Os pesos são `Voices`. Quem foi exposto pode descobrir quem
falou, e fica a mágoa.

## Identidade secreta
- É rara. O nome só se prova com **duas fontes independentes** que viram e sabem quem é (casas diferentes), ou com **semanas de apuração** (`ProbeDays`; cada deslize encurta). Depois que um nome sai, por cerca de um ano as
  fontes das cidades a que a notícia chegou se calam mais e a apuração rende menos (`Scandals`, `Voices.Scandal`). A
  quem já se perguntou não se pergunta nem se paga de novo (`PressProbe`). Poder de cara limpa por quem tem vida dupla dá no máximo «um rosto». Herói mirim corre o mesmo risco de um adulto; para quem tem bom coração, pesa que é um garoto. O repórter então escolhe (`PressSecrets`), pelo temperamento, pela falta de dinheiro, pelo afeto e pelo medo:
  **publicar**, **guardar** (os dois comuns), **chantagear** ou **vender**.
- **Chantagem:** só dinheiro, que muda de mão. A vítima paga (e pode ser cobrada de novo depois de `BlackmailAgainDays`), recusa, denuncia, confronta ou conta à família. Recusado, ele
  publica, vende ou desiste. É crime (`Extortion`) e corre pela justiça de sempre.
- **Venda:** só a quem ele conhece ou ouviu falar, que ganha com isso e tem o dinheiro: inimigo, gente do crime, jornal rival. O comprador passa a saber e age pelas regras dele.
- Cada passagem guarda de quem veio (`SecretKnower.From`): é por aí que se acha quem vazou. Publicada, vira marca por cidade (`HiddenLife.Public`): sabe quem mora onde saiu, e, de fora,
  quem leu ou ouviu.

## Quem troca de roupa
Onde há jornal, o mascarado que o motor conduz procura um canto para se trocar: quem é cuidadoso quase nunca é flagrado. Visto depois de cara limpa, é notícia como qualquer pessoa, e o
jornal não liga o rosto à máscara. Quem um jogador conduz escolhe o próprio canto.

## O que nunca sai
Nada sexual. O crime sexual não vira pauta; só a sentença aparece, como «agressão», sem a vítima. Gestação interrompida e infanticídio (#1436) correm em segredo: nem a condenação nem o banimento saem. Menor de 18 sem vida dupla (vítima, testemunha, acusado) sai sem nome; o mascarado menor só tem nome depois que se publica quem é. Vítima criança sai sem nome, e a adulta só com nome se quis falar (assalto, furto) ou se o
caso é público (morte, desaparecimento); levada por posse, nunca. Casamento com menor não é notícia. O fato verdadeiro por trás do vulto fica no motor e não vai à tela.

## Dado (`Press`)
| Campo | O quê |
|---|---|
| `Outlets[]` | `Id`, `Name`, `Style` (`newspaper`, `somber` = seco e sombrio, `crier`, `folk`), `City` (nome; vazio = a da redação, ou a primeira), `Career` (quem trabalha nele) ou `Voice: true` (um morador escolhido pelo jeito, pago pela cidade) |
| | `Channels` (`paper`, `tv`, `computer`, `phone`, `crier`, `board`), `Hour`, `Slots`, `PerStaff`, `Price`, `Readers` e `AwayReaders` (chance por dia, na cidade e fora), `Folk` (só o povo escondido lê) |
| | `Look` (opcional): cores de `Paper` e `Screen` (`Back`, `Ink`, `Name`; contraste conferido ao carregar), `Serif`, `Heavy`, `Rule` (`thin`, `thick`, `double`), `Motto` e `MottoEn` |
| `Voices` | Quanto pesa cada motivo de falar e de trair |
| `Keep`, `LeadDays` | Quantas edições cada jornal guarda e quantos dias uma pista vale |
| `Weights` | Peso por assunto, por cima do catálogo |

Os assuntos, os pesos e os modelos de texto (pt e en) moram em `scenarios/catalog/press.json`; `also` dá outros jeitos de contar o mesmo assunto, e `styles.*.lines` e `styles.*.voice`, a fala
própria de um jeito de contar. No jornal do povo escondido (`Folk`) feitiço não é notícia, e a foto de quem a matéria cita se mexe (`power-hidden-life.md`). Mundo novo com redação: só `Outlets`.

```json
"Press": {"Outlets": [{"Id": "diario", "Name": "Diário do Porto", "Style": "newspaper", "Career": "redacao", "Channels": ["paper", "tv", "phone"], "Hour": 6}]}
```

## Quem lê este sistema
Conversa e decisão (relato com perigo no lugar), emoção, fama (`Honor`, `Justice`), segredo (`DoubleLife`), carreira e caixa da redação, e o jornal do povo (`StudyCommons.News`).

## Jogador
`GET /players/{id}/press` traz as edições que aquela pessoa alcança agora e por onde (jornal e televisão em casa, computador, celular, mural e arauto perto da praça). Ler é
`interact {kind:"press"}`: o corpo passa a saber. Quem viu uma cena ou sabe um segredo (o próprio, inclusive) pode contar ou vender à redação (`PressTips`), e ninguém conta por ele. Repórter
conduzido decide sempre: o segredo espera, e o que não dá volta com o motivo. A tela não pergunta nada fechada.

## Custo
Um passo por dia por jornal; sem edição, O(pistas). Limites: 200 pistas, 150 histórias por jornal, `Keep` edições. Ver a PR para as medidas.
