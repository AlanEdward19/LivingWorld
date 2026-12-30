# Casa aquecida: lenha, roupa de inverno e luz (#189)

O frio do lugar (`climate.md`) vira conta da casa: ela compra ou cata lenha, veste quem mora nela e acende a candeia. O que falta
pesa no corpo. Código em `Simulation/Hearth/`, dado em `Domain/Hearth/HearthRules.cs`. Um passe por casa e por dia, nada por hora.

## Liga e desliga
Bloco opcional `Hearth` do cenário JSON: `{"Enabled": true}`; todo outro campo que faltar vale o de `HearthRules.Default`. Ausente = o
mundo de antes, byte a byte. Exige `EconomyEnabled`. Campo desconhecido, tipo errado, faixa ou id já usado por outra coisa é erro com o
nome do campo. A vila de código e os mundos do menu ligam. Com o bloco, a cidade sem lenheiro declarado ganha o dela.

## Lenha
- **Quanto**: (conforto − o que a casa guarda sem fogo − média do dia lá fora) × lenha por grau-dia × tamanho da casa × moradores.
  1 unidade é um feixe de ~50 kg. Dia ameno não pede nada.
- **Comprar**: comida ou lenha é escolha, moeda a moeda. O peso de mais um dia de cada uma cai com os dias que a casa já tem; a lenha
  pesa pelos graus que faltam e por quem mora ali (bebê e velho contam `FrailWeight`); o preço diz quanto de um dia a moeda compra.
  O chefe prudente olha mais longe. Paga quem tem mais; a moeda vai ao caixa do lenheiro.
- **Catar**: com lenha para menos de `GatherBelowDays`, alguém passa o dia na mata: primeiro quem não tem emprego; quem trabalha, só
  sem lenha nenhuma. Custa o dia e fome. Temporal e neve funda impedem.
- **Mata**: hectares pela gente que fundou a cidade; rebrota por ano até o teto. Acabou, ninguém corta nem cata.
- **Lenheiro**: corta por encomenda (o que falta às casas menos o que tem pronto), como o ferreiro. Quantos trabalham ali segue
  a encomenda média do mês: contrata no frio e esvazia no verão, sem trocar de gente a cada geada. O pátio já abre com turma.
  O preço segue a procura do dia contra o estoque. A mata é comum: o que o caixa junta acima da reserva é dividido entre a turma do
  mês, não vai ao tesouro da cidade.
  O lenheiro segue contando como gente da terra: o pátio não dá casa nova a ninguém (a vila crescia 25% a mais quando dava).
- **Folga e festa** (#149): na folga quem trabalha também vai à mata, e até anoitecer a festa não o chama ([social-calendar.md](social-calendar.md)).
- **Frio na rua** (#149): na folga fria demais para a roupa que tem, a pessoa não vai ao largo nem à feira, no mesmo sorteio do trabalho ao ar livre; a conversa do fim de um dia de serviço segue. O acamado não cata nem caça.
- **Segurança** (#147): o frio sentido em casa e o abrigo gastam a segurança ([inner-needs.md](inner-needs.md)); quem está sem ela fica mais em casa e guarda mais.
- **Quem o jogador comanda** não é mandado à mata nem paga a lenha; ele mesmo pode catá-la junto da árvore, no mesmo ritmo ([player-goals.md](player-goals.md)).
- **Render**: com lenha para menos de `RationBelowDays`, a casa queima só parte do que o frio pede.

## Quem sente a casa fria
| Onde | Efeito |
|---|---|
| Morte (`MortalitySystem`) | risco do mês × (1 + graus sentidos no mês anterior × 5% até 1 ano e desde 60; 1,7% nos outros) |
| Contágio (`OutbreakSystem`) | em casa, +4% por grau, só na doença com `ColdSensitivityPerC` |
| Fome | +0,8% da fome do dia por grau sentido |
| Trabalho ao ar livre | abaixo de 3 °C de sensação, 8% de chance de faltar por grau que a roupa não cobre |
| Sono (`PersonalRhythm`) | sem candeia deita-se antes: 3 h depois do pôr do sol à luz do fogo, 1,5 h no escuro; de visita noutra cidade (#204) não vale a luz de casa |

A roupa segura metade do que vale dentro de casa e tudo lá fora e ao relento. A casa com lenha dá multiplicador 1: a tábua já é a de
gente abrigada.

**A falta tira horas, não pão.** Medido em `cidade-media`, 5 sementes, 1 ano, com e sem a falta: a roça perde 9% das horas (22 a 35% de
janeiro a março) e a colheita não muda (+0,1%). A produção do dia conta quem está no posto, mas a roça só usa braços em duas épocas: a
semeadura (outubro e novembro; −0,5% de semente, com 6% mais dias) e a ceifa (julho, quando ninguém falta). O tanto semeado segue as bocas e
a terra, e a lavra já para com a terra gelada. Onde o serviço é do inverno, a falta pesa: o pátio perde 16% das horas e corta 6% menos
lenha. A folha é do mês e não desconta a falta. Dia mais curto e serviço coberto no frio: #1415.

## Roupa de inverno
Uma peça por pessoa a partir de 1 ano: material, quem fez, dia e conservação. Gasta nos dias frios e dura ~4 invernos. A casa com
comida garantida compra fibra da fazenda e faz a peça nos serões (75 h; metade do rendimento à luz do fogo, nada no escuro). A de quem
morre fica com quem é da casa e tem pior. No mundo com guarda-roupa (`clothes.md`) as duas somam ao relento.

## Luz
Sebo da fazenda, 1 unidade = 1 kg, 7 g por hora do pôr do sol às 21 h. Só se compra depois da comida. Sem candeia nem fogo a janela
fica escura para o cliente, mesmo com gente acordada.

## Cliente
`buildingStates[]` ganha `heated`, `firewoodUnits` e `lampUnits`, ausentes no prédio sem família e no mundo sem a regra. A chaminé só
fuma com `heated`; trocar refaz a fumaça do quadrado, nenhuma malha. O mundo que abre de manhã já nasce com o fogo aceso. `pantryUnits` não conta lenha, fibra nem sebo.

## Fontes e confiança
- Risco do bebê ~5% por °C: Dalla-Zuanna & Rosina 2011 (Vêneto, séc. XIX), citado em doi 10.1007/s11111-022-00405-0; média. É por °C da
  mínima lá fora; aqui vale por grau dentro de casa. O mesmo número para o velho é escolhido.
- Fome no frio: Johnson & Kark 1947 (3.100 kcal a 33 °C, 4.900 a −34 °C) dá 0,7 a 0,9% por °C; média, dado antigo de soldados.
- Candeia: vela padrão inglesa, 120 grãos/h ≈ 7,8 g/h; alta para a vela, média para o sebo.
- **Escolhidos**: lenha por grau-dia (dá ~3 t por casa e ano), conforto 14 °C e 4 °C de guarda, pesos da compra, rendimento da mata e do
  lenheiro, preços, contágio, falta ao trabalho, calor, duração e horas da roupa, fibra e sebo por dia, horas de deitar.

## Não entregue
Lenha para cozinhar (#815; só o aquecimento queima); carvão e outros combustíveis (#187).
