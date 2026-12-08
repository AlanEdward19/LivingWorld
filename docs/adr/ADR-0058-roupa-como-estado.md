# ADR-0058: roupa como estado do corpo e posse da pessoa

- **Status**: Proposto (2026-12-07, issue #316, épico #246)
- **Data**: 2026-12-07
- **Decisores**: dono do projeto (regra: "uma pessoa realista tomaria essa decisão?"); implementação por agente

## Contexto
No sandbox ninguém trocava de roupa: a pessoa ia ao turno, dormia e saía do banho com a mesma roupa,
nada sujava nem gastava, e a loja do bairro só vendia comida e móveis. A aparência (`Appearance`) é
fixa e desenhada pelo cliente; não havia estado de roupa que a higiene, a conversa ou a entrevista lessem.

## Decisão
1. **Estado novo na pessoa**: `Npc.Wardrobe` (`WardrobeState`: peças com tipo, conservação, tempo vestida,
   lugar — guarda-roupa, vestida, cesto, varal). Canônico e no snapshot; nulo sem o bloco `Clothes`
   (o mundo de hora cheia e os cenários sem o catálogo seguem byte a byte).
2. **Tudo em dado** (`Clothes` em `scenarios/catalog/clothes.json`): tipos, motivos da troca, lavagem,
   loja, efeitos, substitutos e textos; o loader valida com o caminho do campo.
3. **Preguiçoso**: sujeira = tempo vestida ÷ `cleanHours`, lida na hora; conservação só muda na lavagem.
   Nada por tick; o único trabalho de hora em hora é refazer a taxa da higiene (`Sweat`).
4. **Trocar e lavar são usos de objeto** (`dress`, `laundry`, `handwash`) pelo mesmo `ObjectUsage` do
   jogador e do NPC; o motivo da troca sai do estado (sono, compromisso, clima do motor, banho).
5. **Comprar só move moeda e estoque** (carteira → caixa da loja, um item do estoque), como a loja de
   móveis; o uniforme é dado pelo empregador (`issued`). Dois jeitos, sorteados por dia: a **ida à loja a
   pé** (o corpo sai pela porta para fora do mapa, como a ida ao remédio da #321, com a compra e a volta por
   evento marcado) ou a **encomenda pela internet** (paga o frete, a peça chega depois).
6. **O corpo lê a roupa**: a roupa de sair na visita e na loja, o agasalho (`warmthC`) no frio do corpo
   (humor `chilly`, noite ao relento), a roupa molhada de quem chega na chuva.

## Alternativas consideradas
- Roupa como parte de `Appearance` — mistura o corpo (fixo) com a posse (muda várias vezes ao dia).
- Sujeira como necessidade nova que decai por tick — custo por NPC-tick e uma barra que ninguém "sente".
- Trocar de roupa instantâneo — sem o tempo (minutos) a troca não aparece no cliente nem pesa na rotina.
- Lavar por evento automático — sem uso, ninguém vê a casa lavando; o passatempo dá a hora livre.

## Consequências
- **Positivas**: 3–5 trocas por adulto por dia com motivo, a casa lava (~3 lavagens/dia na vila) e
  compra roupa quando gasta; higiene, laço, entrevista e humor passam a ler a roupa.
- **Negativas / trade-offs**: ~19 min/dia trocando e ~7 min lavando por adulto (o sono médio caiu até
  8 min em duas sementes); a ida à loja tira a pessoa de casa por ~40 min; o tipo `issued` só serve ao cargo.
- **Cliente**: o contrato é aditivo (`outfit`, `usingUse: "dress"`, `model.kind` `wardrobe`/`washer`); a
  pose e a cor da roupa no Godot são do trabalho do cliente, fora desta entrega do motor.
