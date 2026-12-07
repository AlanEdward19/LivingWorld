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
   móveis; o uniforme é dado pelo empregador (`issued`).

## Alternativas consideradas
- Roupa como parte de `Appearance` — mistura o corpo (fixo) com a posse (muda várias vezes ao dia).
- Sujeira como necessidade nova que decai por tick — custo por NPC-tick e uma barra que ninguém "sente".
- Trocar de roupa instantâneo — sem o tempo (minutos) a troca não aparece no cliente nem pesa na rotina.
- Lavar por evento automático — sem uso, ninguém vê a casa lavando; o passatempo dá a hora livre.

## Consequências
- **Positivas**: 3–5 trocas por adulto por dia com motivo, a casa lava (~3 lavagens/dia na vila) e
  compra roupa quando gasta; higiene, laço, entrevista e humor passam a ler a roupa.
- **Negativas / trade-offs**: ~19 min/dia trocando e ~7 min lavando por adulto (o sono médio caiu até
  8 min em duas sementes); a compra é feita de casa (sem a ida à loja); o tipo `issued` só serve ao cargo.
- **Follow-ups**: ir à loja a pé; roupa de sair na visita; o frio do corpo (#189) ler o agasalho; ferro de
  passar e roupa molhada na chuva; pose de trocar de roupa e cor da roupa no cliente Godot.
