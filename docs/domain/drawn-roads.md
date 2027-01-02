# Rodovias, avenidas e plantações por dado (#1369)

A estrada entre duas cidades e as lavouras em volta delas são **só dado do mundo**: quem cria um mundo pelo criador escreve as mesmas linhas.
O exemplo inteiro é `scenarios/periods/campina-do-poente.json`: vila, parada no meio do caminho e metrópole.

## A rua que o motor conhece
`Settlements[].Streets[]` aceita duas formas, e o piso:

| Forma | O que é |
|---|---|
| `{"X", "Y", "Width", "Depth"}` | um retângulo de rua |
| `{"Path": [[x, y], …], "Width": n}` | uma rua de curvas: a linha dada, com `n` células de largura (2 a 400 pontos, largura até 24) |
| `"Surface": "Dirt"` em qualquer das duas | rua de terra, sem calçamento nem calçada: a estradinha até a fazenda |
| `"Surface": "Stone"` | rua de pedestre, de pedra: carro não entra |
| `"Kind": "Avenue"` (ou `"Street"`) | a medida do tipo: avenida, 8 células de pista (12 m: vaga e faixa por sentido) e 2 de calçada de cada lado; rua, 4 e 1. `Width` escrito vale mais. Semáforo, faixa, vaga e seta seguem a largura (#214) |

É nela que se anda, dirige e escolhe caminho. Onde uma avenida reta passa entre dois trechos de rio, o cliente ergue a ponte sozinho.

## O desenho da estrada: `Presentation.highways[]`
Só imagem: asfalto liso na curva, faixas, acostamento, defensa e placas em cima da rua de mesmo `path`.

| Campo | O que faz |
|---|---|
| `name`, `style` | `highway` (rodovia) ou `boulevard` (avenida com canteiro e calçada) |
| `width`, `from`, `to` | largura no meio e nas pontas, em células: a pista abre e fecha aos poucos |
| `speed` | o número da placa de velocidade |
| `path` | os pontos da linha, os mesmos da rua |
| `signs[]` | até 120 placas |

Uma placa: `at` (células andadas desde o começo), `toward` (`end` ou `start`: para quem vai ou para quem volta), `kind`, `text` (até 4 linhas de 40
letras) e `arrow` (`none`, `ahead`, `left`, `right`, `curve-left`, `curve-right`).

`kind`: `guide` (verde, na beira), `gantry` (pórtico sobre a pista), `service` (azul), `warning` (losango amarelo), `speed`, `welcome` (portal da cidade)
e `billboard` (anúncio).

`style` aceita ainda `runway` e `taxiway` (aeroporto) e `track` (pista de corrida).

## Os terrenos sem prédio: `Presentation.plots[]`
`kind`, `x`, `y`, `width`, `depth` e `name` (opcional): `plaza`, `garden`, `parking`, `court`, `playground`, `allotment`, `yard` (pátio de carga), `works` (obra) ou `sundial` (relógio de sol). Só imagem, até 900.

## As plantações: `Presentation.fields[]`
`crop` (`corn`, `grain`, `soy`, `sunflower`, `hay`), `x`, `y`, `width`, `depth`, `along` (o sentido das linhas) e `soil` (o terreno em que a planta pode nascer: fora dele nada é desenhado). A lavoura da oficina continua sendo a do motor.

## Limites e recusas
- Ponto fora do mapa, linha de um ponto só, texto comprido ou placa de tipo desconhecido: o mundo não abre, e o erro diz o campo.
- Sem o bloco, o mundo é desenhado como antes. Nada disto entra no save.

## Onde mora
- Motor: `Geography/RoadPath.cs` (linha → células), `Packs/Presentation/PresentationLoader.Highways.cs` e `.Fields.cs`.
- Cliente: `Scenes/render/avenue_layer.gd` (avenida), `highway_layer.gd` (rodovia, pistas), `plot_layer.gd` (terrenos), `bridges.gd` (pontes), `field_layer.gd` (plantações).
