# ADR-0067: O universo como função da semente, órbita como dado e evento por janela

- **Status**: proposto
- **Data**: 2026-12-22
- **Decisores**: dono (épico #687, issue #688), agente

## Contexto
O mundo tinha planeta, lua, estação e placas (ADR-0062, ADR-0064), mas nada fora dele. O épico #687 pede galáxia, estrelas, corpos
e eventos com consequência no mundo, sem custar por tick e sem mexer em mundo que não os declara. O cliente (#689) precisa
desenhar o céu a cada quadro sem perguntar ao motor.

## Decisão
1. **Bloco opcional `Cosmos`** (`CosmosRules`), validado na borda com o caminho do campo. Só o dado e a semente entram no snapshot; sem o
   bloco, snapshot, hash e custo são os de antes.
2. **Universo é função pura** (`CosmosWorld`): estrela = f(semente, setor, índice), sistema = f(semente da estrela), nada guardado. O
   endereço `sx.sy.sz.n` é a identidade; sistema declarado tem nome próprio e usa o mesmo caminho de código.
3. **O planeta do mundo continua em `PlanetRules`**: o cosmos o converte em órbita, massa e rotação. O calendário tem dias inteiros e é uma volta
   de estação; a diferença para o ano sideral vira precessão do eixo, e o céu nunca descola da estação que o motor vive.
4. **Órbita é dado, posição é função do tempo** (Kepler com precessão média). Motor e cliente fazem a mesma conta.
5. **Evento por janela**: `CosmosEvents` responde "o que acontece entre A e B" como função pura; o mundo faz uma conta por ano e agenda
   só o que se vê ou se sente do lugar dele. Nenhuma varredura por tick.
6. **Consequência pelos sistemas que já existem** (morte, tempo, safra, memória), nunca por estado paralelo.

## Alternativas consideradas
- Integrar N corpos passo a passo — mais fiel às perturbações, mas custa por tick, acumula erro e obriga a mandar posição por quadro.
- Efemérides publicadas (VSOP, ELP) — precisão de segundos, só para o Sistema Solar; o motor precisa servir qualquer sistema.
- Guardar o catálogo de estrelas — um milhão já passa do limite de memória; bilhões, impossível.
- Declarar o planeta de novo no bloco — duas fontes para o mesmo raio e o mesmo ano.

## Consequências
- **Positivas**: galáxia inteira endereçável com custo de quem olha; Terra, Lua e Marte a até 1% do publicado; o cliente anima sozinho;
  mundo sem o bloco idêntico byte a byte.
- **Negativas / trade-offs**: a lua sem as perturbações do Sol erra até ~2°, então o eclipse cai na data com horas de folga; sem
  estrela binária; a idade da estrela não anda no tempo de jogo, só os fins declarados ou sorteados.
- **Follow-ups**: #689 (cliente), #697 (origem fora do mundo). Detalhe: [cosmos-api.md](../domain/cosmos-api.md),
  [cosmos-physics.md](../domain/cosmos-physics.md).
