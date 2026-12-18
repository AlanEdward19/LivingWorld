# Cliente Godot: troca de vista e painéis sem quadro parado (#536, AD-379)

> Parte do [README](../README.md). Medições anteriores: [desempenho-por-pr-2.md](desempenho-por-pr-2.md). Método: [desempenho.md](desempenho.md).

**O que era** (auditoria AAA, Windows, RTX 3050): entrar no mundo da metrópole 1.043 ms num quadro, entrar na cidade 751 ms, Vila
454/292 ms; no Sandbox, abrir painéis 170–336 ms e o modo comprar com um salto de câmera de 109 m. A #548 tirou do quadro o download,
a leitura do JSON e a conferência do contrato; sobrava aplicar e desenhar o retrato (~1 s no mundo da metrópole, 0,35–0,7 s na cidade).

**O que mudou** (só cliente; o motor não muda: custo por NPC-tick igual).
- Retrato: `CursorStream.prepare` lê o envelope num rascunho do `WorldStore` numa tarefa (com a conferência do contrato) e o Store
  o adota trocando referências (`store.adopt` ~4 ms); o JSON e os dicionários velhos são soltos fora do fio principal (`LateFree`).
- Terreno montado numa tarefa (`terrain_renderer`); o mapa velho fica até o novo entrar inteiro.
- Troca de escopo camada a camada (`world_view.staging`): terreno, cidades, prédios, pessoas, camadas e clima, chão, rótulos, um
  quadro cada; sem o hash fundo de ruas e prédios (30–40 ms) quando o escopo mudou; as cidades não são refeitas duas vezes.
- Chão: ruas com memória por célula (o mesmo retrato não refaz nada) e montagem em fatias de 8 ms, quintais idem; a malha velha
  fica à vista até a nova estar completa.
- Prédios: os da cidade que sai somem em fatias de 4 ms; o lote do quadrado (#527) é montado numa tarefa e entra num quadro
  seguinte (o resultado velho é descartado se alguém saiu do lote); fila e nascimento de pessoas e prédios por distância com
  ordenação nativa e uma fatia por quadro.
- Minimapa repintado só quando o terreno muda (`terrain_rev`), numa tarefa.
- Entrada: a tela de entrada nasce primeiro (camada própria) e o jogo nasce em vários quadros atrás dela, com o pré-aquecimento
  dos shaders de fumaça, lote e figura; a barra mostra as etapas de verdade (recebendo, desenhando o mapa, abrindo) e só sai com o
  mapa desenhado. Fumaça com material único (antes, um `ParticleProcessMaterial` por quadrado: 15–20 ms cada).
- Modo comprar: a câmera sobe em perspectiva até `build_reach()` (0,4 s) e só então vira ortogonal (antes: ortogonal a 80, o salto
  de 109 m); cartões do catálogo em fatias de 6 ms e miniaturas 2 por quadro.
- `meter` (diagnóstico): `pior_a_vista` ignora quadros inteiros atrás da tela de entrada ou da cortina; `onde` diz as etapas do
  `FrameCost` que pesaram em cada quadro lento.

**Medida** (2026-12-18, mesma máquina dividida com outros agentes a ~100% de CPU, 1600×900, vsync, mundo rodando; base =
`origin/main` antes desta entrega). Pior quadro (ms) no trecho; entre parênteses o pior quadro à vista (fora da tela de entrada):

RESULTS_TABLE

Tests: `test_view_switch_hitches.gd` (7 testes, todos falham sem a mudança): retrato lido fora do quadro igual ao lido na hora,
células de rua reaproveitadas, troca de escopo por camadas com a cidade velha saindo, soltura fora do fio principal, modo comprar
sem salto, miniaturas por quadro, lote montado em segundo plano com o velho descartado.
