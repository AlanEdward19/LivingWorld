# ADR-0076: Origem fora do comum como cadeia de causas do próprio mundo

- **Status**: proposto
- **Data**: 2026-12-23
- **Decisores**: dono (épico #687, issue #697), agente

## Contexto
O dono quer que o mundo normal, sem pacote de herói, possa gerar histórias como a de quem nasce num planeta condenado e é criado
aqui. O cosmos (ADR-0067) já tem civilizações, fins de mundo e viagens; a adoção (ADR-0031) já decide quem cria um órfão. Faltava a
ligação, sem roteiro, sem nome de personagem e sem custo para quem não a vive.

## Decisão
1. **Cadeia de elos, cada um regra que lê o anterior**: causa, transporte, chegada, descoberta, vínculo, consequência. Nenhum elo é
   garantido: sem fim de mundo não há fuga, sem quem vá não há achado, e o achado pode chegar tarde.
2. **Causa e transporte são função pura** da semente (`Exodus`, `CosmosEvents.Castaways`): só foge quem já viaja entre estrelas, depois do aviso
   e antes do fim, e chega no tempo que a distância e a relatividade pedem. O fim pode ser de séculos antes do mundo começar.
3. **A queda tem lugar e achar é uma decisão** (`Landings`, o mesmo para quem foge e para a pedra): mira gente, cai em chão livre, e quem viu ou
   repara decide pela vontade, pelo medo e pelo que está fazendo. Vai a pé, é a mesma pessoa até o fim, e quem caiu espera ali com fome e frio.
   O jogador vai se quiser. O casco fica no mundo.
4. **Vínculo é o acolhimento que já existe**: quem achou ganha afeto com a criança, e isso pesa na escolha de `OrphanCareSystem`, sem a decidir.
5. **O corpo guarda de onde veio** (`Stranger`: gravidade e luz de lá). Músculo e estatura herdados saem da gravidade; filho de dois mundos fica
   no meio. Este registro é o ponto em que os poderes (#701) leem o ambiente nativo.
6. **Poder por origem é a mesma cadeia** (`PowerArrivals`): corpo de outro planeta, objeto que vem junto, pedra que cai na taxa de impactos do cosmo,
   contato, objeto feito de outro e esforço. Tudo é dado de `Extraordinary.Origins`; o motor não conhece nenhum poder.
7. **Raridade em um número** (`Events.Exodus.PerEnd`). Bloco ausente = ninguém vem: mundo salvo segue como era; os do menu o declaram. Cada elo grava um evento com a causa anterior e vira fato.

## Alternativas consideradas
- Sortear "chega uma criança" por século: mais simples, mas mudar a causa não mudaria a história.
- Cair em qualquer ponto do planeta: quase tudo cairia longe da vila simulada e nada se veria. Quem foge procura gente.
- Guardar a pessoa e a viagem no estado desde a partida: custo e snapshot por algo que a semente refaz.

## Consequências
- **Positivas**: mundo sem `Cosmos` idêntico; com ele, uma conta por ano; jogador e NPC no mesmo caminho (a pessoa é um NPC comum).
- **Negativas / trade-offs**: a biologia é a humana com o corpo ajustado; a frequência é escolha de ficção; a conta dos séculos
  anteriores leva de 10 a 37 ms e aloca até 0,5 MB, uma vez por mundo aberto; depois disso, nada.
- **Follow-ups**: viagem entre universos (#690). Detalhe: [cosmos-strangers.md](../domain/cosmos-strangers.md) e
  [power-arrivals.md](../domain/power-arrivals.md).
