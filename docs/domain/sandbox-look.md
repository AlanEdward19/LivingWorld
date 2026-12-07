# Acabamento visual do sandbox (#306)

> Parte de [sandbox.md](sandbox.md). Só apresentação no cliente Godot (arte 100% procedural, sem assets externos), exceto dois campos
> aditivos que o motor passou a servir: `inUse` no interior e `course` no carro. O cliente não inventa estado: todo efeito liga e
> desliga pelo que o motor diz. O corpo em cada uso (sentar, deitar, mãos no móvel) está em [use-animations.md](use-animations.md) (#315).

## Luz e sombra

- **Luminárias do catálogo** (`light` do descritor): a `OmniLight3D` do abajur projeta sombra (dois hemisférios, a mais barata do
  Godot), então a luz da sala não atravessa a parede para o cômodo ao lado. A cúpula troca para um material emissivo só com a luz
  acesa pelo motor (`lights`, #258), e o brilho (glow do `Environment`, limiar HDR 1,0) pega só o que emite acima disso.
- **Janela de dentro**: cada parede de fora ganha vidro, caixilho e peitoril no mesmo lugar da janela da fachada (mesma regra de
  `building_renderer.gd`: célula, andar e lado). O vidro emite a cor do céu pela luz do dia do motor (`day_cycle.daylight`): claro de
  dia, azul fundo à noite. Some com a parede baixa e fica translúcido com ela.
- **Rodapé** de madeira em todo painel de parede (sem sombra, custo de uma caixa por painel).

## Materiais procedurais

`Scenes/render/surface_textures.gd` gera uma vez (semente fixa, cache estático) texturas cinza-claras periódicas com mipmaps:
veio de madeira, trama de tecido, tábuas do piso, azulejo 4×4 com rejunte, reboco. O material multiplica a cor do catálogo pela
textura em projeção triplanar (nenhuma malha precisa de UV); materiais são compartilhados por cor e superfície.

- Móveis: `wood` e `fabric` do modelo ganham veio e trama; metal fica liso (a pintura do carro usa `metal`).
- Piso: o cômodo é **molhado** quando o motor pôs nele uma peça de banho ou cozinha (`shower`, `bathtub`, `toilet`, `sink`,
  `stove`, `fridge`): azulejo; os outros, tábua. O tom vem do tipo do cômodo (`floor_tone`: madeira ou cerâmica, variação pelo
  hash do tipo; o mesmo tipo, o mesmo tom).

## Efeitos ligados ao uso (só o que o motor diz)

O retrato e o delta do interior trazem `inUse`: `[{piece, use}]`, as peças (índice em `objects.furniture`, como `lights`) cujo
uso está na **fase de fazer** agora (`BodyTask` de `ObjectUsage`, `Doing`, antes de `UntilMs`). O delta só manda quando o conjunto
muda (lista vazia = ninguém usa mais nada). `InteriorProjector.InUsePieces` monta a lista; no sandbox de mesmo mundo os moradores
não são ocupantes do interior, por isso o efeito não sai de `occupants`.

| Peça (`model.kind`) | Efeito (`Scenes/render/use_fx.gd`) |
| --- | --- |
| `shower`, `bathtub` | vapor: partículas suaves subindo |
| `stove` | fumaça leve + brilho laranja na boca do fogão |
| `tv` | tela acesa + luz azulada no rosto de quem assiste |

A peça que **sai** da lista solta uma partícula discreta de "terminou" (pool de 2 emissores, 12 partículas). A primeira lista
depois de montar a casa é a base: nada "termina" ao entrar.

## Rumo do carro (pendência da #276)

`HomeCarView.Course` (`{x, y}` em milésimos, opcional) = o `Fine.Heading` do corpo ao volante enquanto o carro anda; nulo parado.
O cliente gira o carro para ele (`VehicleModels.course_from_engine`); sem `course` mantém o giro. Parado vale `heading` (#276).
O giro não sai mais do movimento desenhado.

## Cel shading em avaliação (#327)

`Scenes/render/toon_style.gd`, desligado por padrão (`look:toon=0|1`, contorno `look:outline=post|hull|off`): os mesmos
materiais em modo toon (2 faixas e brilho duro), sombra com a cor da paleta pela luz ambiente do `DayCycle`, contorno por
profundidade e normal na tela, textura chapada e vapor de borda dura. Proposta e custo: [ADR-0059](../adr/ADR-0059-cel-shading-como-estilo-de-arte.md).

## Custo

Sem vsync, 1600×900, RTX 3050, máquina dividida (números no [README do cliente](../../client/godot/README.md#desempenho)). O par
mais limpo é **na mesma sessão** (passo `look:<parte>=0|1` de `dev_steps.gd`, alternado): o acabamento inteiro (glow, texturas,
rodapé, janelas, efeitos) fica dentro do ruído; a única conta que aparece é a **sombra das luzes acesas** (~0,35 ms por quadro com
as duas acesas), barata porque só as paredes a fazem (`LAMP_SHADOW_LAYER`; com tudo fazendo sombra eram ~0,5 ms) e com filtro duro
num atlas de 2048. Texturas: 5 imagens pequenas (64–128 px) geradas uma vez (~40 ms no total, sem chamada por pixel).
Efeitos: só os ligados emitem; a luz do efeito fica apagada sem uso.

## Testes

- .NET: `Sandbox258Tests` (a peça aparece em `InUsePieces` só na fase de fazer e some depois), `HomeFreightTests` (`Course` igual ao
  rumo do corpo ao volante andando, nulo parado).
- Cliente: `test_use_fx.gd` (cada efeito liga com o uso e apaga sem ele; partícula de fim; store do retrato e do delta; cúpula
  acesa; janelas pela luz do dia e com a parede baixa; azulejo no cômodo molhado), `test_vehicle_models.gd` (rumo andando).
