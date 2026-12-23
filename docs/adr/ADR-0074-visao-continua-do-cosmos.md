# ADR-0074: a visão contínua do cosmos no cliente

- **Status**: proposto
- **Data**: 2026-12-23
- **Decisores**: frente #689 (épico #687)

## Contexto
O dono quer subir da casa ao multiverso com a roda do mouse e voltar, sem tela de carga, sem tranco e sem pesar na vila. São 25 ordens
de grandeza de distância; `Vector3` do Godot tem 32 bits e, a 1 UA da estrela, erra quilômetros. O mapa é uma cena ortogonal própria,
com luz, sombra e ambiente dela.

## Decisão
1. **Um número só, o nível** (0 mapa, 1 planeta, 2 sistema, 2,5 estrelas, 3 galáxia, 4 multiverso). A altura visível é uma curva
   monótona no logaritmo; foco, inclinação e abertura da lente saem do nível. Voltar é andar a mesma curva ao contrário.
   Com o mapa aproximado o nível começa abaixo de 0, na mesma inclinação: a subida parte da câmera onde ela está.
2. **Origem flutuante em precisão dupla**: posições em `PackedFloat64Array` (m), a câmera sempre na origem da cena e o mundo em volta
   dela na escala do quadro (o foco fica a 10 unidades em toda escala). Só a diferença já pequena vira `Vector3`.
3. **Mundo 3D separado** (`SubViewport` com `own_world_3d`), criado quando a câmera do mapa passa do fim do zoom e destruído na volta.
   Na passagem as duas câmeras têm o mesmo quadro, a mesma luz e a mesma névoa, e se cruzam; depois o 3D do mapa deixa de ser desenhado e processado. Na cidade só
   existe a porta (`cosmos_gate.gd`), que não é nó e não tem quadro.
4. **Tudo por shader em quadrados voltados à câmera** (esferas, atmosfera, disco, lente e galáxia são contas por pixel) e MultiMesh
   (estrelas, pedras, luzes). Nenhuma arte importada: o ruído, o céu e o disco da galáxia são assados uma vez.
5. **A mesma conta de Kepler do motor** no cliente, com precessão; nenhuma mensagem por quadro.
6. **Trocar de foco só onde as duas vistas são iguais**: corpo na escala do sistema, estrela na das vizinhas, universo no topo.
7. **O exemplo do contrato mora no cliente** (`cosmos_sample.gd`): serve aos testes e aos `--steps`. O jogo normal nunca o usa; sem a
   rota `/cosmos/universe` a visão não abre e nada é dito.
8. **Mundo com água líquida e sem `/planet/{id}/surface`** ganha relevo sorteado pela semente do corpo, só no desenho e dito na ficha: a
   alternativa era mostrar o planeta da casa como uma lua cinza. A rota, quando existe, manda sozinha.

## Licenças assumidas (a física é do motor; o desenho precisa ser lido)
- Na escala do sistema as órbitas são comprimidas (distância^0,45) e os corpos têm tamanho mínimo na tela.
- Estrelas de cor mais quente que a real e brilho de tela para o disco do buraco negro, que vai no máximo a 14 horizontes.
- A nuvem do motor é a fração do céu tapada (um terço do planeta em 100%): desenhada ao pé da letra, o planeta seria branco e nenhuma
  tempestade se leria. A cobertura é comprimida e o céu abre em volta das tempestades.
- As bolhas dos universos usam a posição da rota, com a menor distância virando pouco mais que duas bolhas.

## Alternativas consideradas
- Compilar o motor gráfico em precisão dupla: exige binário próprio do Godot em toda máquina.
- Malhas com LOD (esferas com relevo): mais memória e desenhos, e a silhueta de longe é a mesma.
- Usar a cena do mapa: a luz, as sombras e o ambiente da vila mudariam e o custo cairia nela.

## Consequências
- **Positivas**: poucos desenhos em qualquer escala, custo zero na vila, nada para baixar.
- **Negativas**: o custo passa a ser de pixel (o planeta de tela cheia é o quadro mais caro); shader não compila em teste headless,
  então o visual é conferido por captura.
- **Contrato**: os testes leem respostas gravadas do motor (`client/godot/tests/fixtures/`), não exemplos escritos à mão.
