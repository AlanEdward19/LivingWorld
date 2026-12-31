# Água funda, vau e ponte (#184)

O rio deixa de ser só chão mais lento. Onde o cenário pede, a água funda não se cruza a pé: a pessoa vai pelo vau, dá a volta ou não
chega. Quando a volta custa caro a muita gente, a cidade ergue uma ponte, e ela é obra como o calçamento. Tudo é opcional: sem o bloco
`CityLayout.Streets.Crossing`, o mundo é o de antes, byte a byte.

## Água funda e vau (`Streets/DeepWater`)
- A profundidade **não é campo do mapa**: sai da distância à margem. Água a mais de `DeepFromShoreCells` passos da margem é funda; a
  outra é vau. O mapa salvo não muda de formato.
- Nenhuma rota pisa em água funda sem ponte: nem a reta, nem a trilha do morro, nem a chegada à rede de caminhos. A volta é a mais
  barata célula a célula (`DeepWater.Around`).
- Sem volta possível, o lugar **não se alcança** (`StreetRoutes.Reachable`): trabalho, descanso, passeio, compra e lote do outro lado
  deixam de ser opção.
- Quem voa por poder passa por cima (`PowerMobility.Reaches`). A embarcação e a peça que voa ainda valem só para o vau: na água funda, a
  rota é a mesma para todos (#1348).
- Se a ponte cai com alguém no caminho, a ida acaba na margem de onde a pessoa saiu e nada é cobrado.
- O vau custa `FordExtraCellsPm` a mais por célula; no mundo com invenção vale o vau dela, para não cobrar duas vezes.

## Ponte (`Streets/BridgeDecision`)
- **Decisão** (mensal): soma as viagens do mês que deram a volta, acha o melhor lugar para a mais andada e abre a obra se o tempo
  poupado em `PaybackYears` paga a mão de obra e a madeira. É a mesma conta do calçamento.
- **Técnica**: a ponte nova e o conserto pedem alguém hábil na cidade (`Paving.MinSkill`); quem nunca fez gasta `FirstTrialPm` das horas.
  Pronta, nasce a tecnologia `bridge`, que se espalha por vínculo entre cidades. A época pode já sabê-la (`Known`).
- **Material**: madeira da banca que a vende, ou cortada na mata (`GatherHoursPerCell`).
- **Quem paga e quem faz**: as casas de frente ou o tesouro; diaristas presentes na cabeceira. A moeda só muda de mão.
- **Manutenção**: o tabuleiro gasta como o cascalho. Abaixo de `RepairBelowPm` pede conserto; a zero, cai e o rio volta a barrar.
- **Mundo no meio da história**: a vila que já nasce com lavoura do outro lado de um rio sem vau começa com a ponte de quem a ergueu.

## Uma régua de custo (`Streets.LineByCell`)
A reta fora do caminho pesava o terreno só pelas duas pontas; a rede, célula a célula. Com `LineByCell`, as duas somam terreno ×
superfície das células que tocam, mais a subida: sobre as mesmas células, o mesmo tempo. O peso de cada célula é tabelado quando a rede
muda, não a cada viagem.

## Números
| Campo | Padrão | Faixa plausível | Origem | Confiança |
|---|---|---|---|---|
| `DeepFromShoreCells` | 1 (1,5 m) | 1–3 | até o joelho se cruza a pé; na coxa é o limite [1][2]; o perfil da margem é escolha | média |
| `FordExtraCellsPm` | 1000 | 500–2000 | escolha de modelo: a água dobra o passo da célula | baixa |
| `BridgeHoursPerCell` | 40 | 13–120 | ponte de trilha de tábua serrada: ~32 h-pessoa em 3,7 m, uns 13 h por célula [3]; falquejar à mão e fincar cavaletes triplica (escolha) | baixa |
| `MaterialUnitsPerCell` | 6 | 3–12 | escolha de modelo | baixa |
| `GatherHoursPerCell` | 24 | 8–48 | escolha de modelo | baixa |
| `MaxCells` | 20 (30 m) | 10–60 | escolha: ponte de cavaletes de vila | baixa |
| `FirstTrialPm` | 1500 | 1200–2000 | escolha: aprender fazendo | baixa |

[1] National Park Service, *Safe River Crossings*: https://home.nps.gov/articles/safe-river-crossings.htm
[2] Department of Conservation (NZ): https://blog.doc.govt.nz/2025/10/23/if-in-doubt-stay-out-lessons-from-a-river-safety-course/
[3] US Forest Service, pontes de trilha: resumo lido em busca, não o documento inteiro; conferir antes de usar como calibragem.

## Medido
- **Tempo de viagem** (vila de teste cortada por um rio, 20 sementes, par com e sem a regra): 1,26–1,31 min antes; com a ponte pronta,
  0,49–0,72 min; sem ela, 1,26–1,30 min. Cai nas **20 de 20**, com 6 células de tabuleiro.
- **Moeda**: 1.303.000 antes e depois da obra; o tesouro paga 220 aos diaristas e o total não muda.

- **Quinze anos na vila cortada pelo rio** (lavoura do outro lado, vau longe; 40 sementes, par com e sem a água funda): a ponte fica de
  pé em 40 de 40; vivos 53,0 e 52,8 (diferença −0,2 ± 1,2); nascimentos 23,9 por mil nos dois (+0,1 ± 0,9); fome 0,17 e 0,03 morte por
  vila; casa → trabalho 0,59 e 0,63 min (+0,04 ± 0,02).
- **Na vila padrão** não há água funda, e o par de 40 sementes × 15 anos mede só a régua por célula: vivos 113,9 e 114,3; natalidade 48,6
  e 48,4 por mil; casa → trabalho 0,84 e 0,90 min, porque a reta passou a contar o chão inteiro, e não as duas pontas.

- **Custo com a regra ligada:** tempo +6% na vila padrão, +12% a +25% na cortada pelo rio, alocação +3,7%. Passa do teto; por isso segue
  desligada (#1350).

## Aceite
`RiverYears184Tests` (suíte pesada), `RiverCrossing184Tests` (vau, ponte, obra, conserto, régua, mundo salvo, recusa do carregador) e `LotWidths184Tests`.
