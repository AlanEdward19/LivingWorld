extends RefCounted
## #452: PONTO ÚNICO da paleta base do mundo desenhado (terra, grama, madeira, pedra, telhado, roupa) e do estilo dos rótulos.
## Cores de pigmento de verdade (terra, cal, madeira, lã tingida) são pouco saturadas: nenhuma cor base passa de MAX_SATURATION
## (HSV `s`), e o contraste vem do valor (claro/escuro), não da saturação. O que precisa saltar aos olhos de propósito (o anel do
## jogador, alerta, emissivo) fica fora daqui. Só apresentação: nenhuma cor muda o motor.

const MAX_SATURATION := 0.55
const GROUND_MAX_VALUE := 0.7 ## chão seco reflete pouco (albedo de terra e capim ~0,2–0,3): ao meio-dia ele não vira branco; neve fica fora

# Chão e natureza (o terreno do servidor passa por `muted` em `season_palette.ground`).
const EARTH := Color("8a6f4e")
const GRASS := Color("6f8a4a")
const TRUNK := Color("5b4030")
const ROCK := Color("8d9199")

# Prédio: parede de pedra/madeira e as quatro cores de telhado (barro, ardósia, palha, barro escuro).
const WALL_STONE := Color("a9a399")
const WALL_WOOD := Color("b88f62")
const ROOFS: Array[Color] = [Color("9a5a4a"), Color("6b5f73"), Color("7d6a48"), Color("8a5540")]

# Roupa: lã, linho e algodão tingidos com pigmento de época (ofício, calça, sapato, roupa por ocasião).
const CLOTH: Array[Color] = [Color("8f6e45"), Color("6a8f4a"), Color("985446"), Color("5a5a66"), Color("4a6a9a"),
	Color("8a5a8a"), Color("4a8a98"), Color("9e8f4c"), Color("7a553a"), Color("4f7a6a")]
const JEANS: Array[Color] = [Color("3d5a80"), Color("2f4468"), Color("4a4a52"), Color("6b5b3e"), Color("22262e")]
const HOSE: Array[Color] = [Color("5a4a3a"), Color("4a4a44"), Color("6a5a42"), Color("3f3a33")]
const SNEAKERS: Array[Color] = [Color("e8e8e8"), Color("2a2a30"), Color("a0524a"), Color("4c70a6")]
const BOOT := Color("4a3524")
const WEAR := {"home": Color("7fa7c9"), "work": Color("3d4f6b"), "uniform": Color("2f4a3a"), "out": Color("a65c4c"),
	"sleep": Color("c9b8e0"), "cold": Color("8a6a43")}

# Rótulos do mundo (cidade, prédio, placa, nome): miolo claro e contorno escuro opaco, legível sobre chão claro e escuro.
const LABEL_FILL := Color(1.0, 0.97, 0.88)
const LABEL_OUTLINE := Color(0.04, 0.04, 0.07, 1.0)
const LABEL_OUTLINE_RATIO := 0.28 ## contorno em fração do tamanho da fonte (o mínimo legível de dia sobre neve)
const LABEL_MIN_CONTRAST := 7.0 ## WCAG AAA entre miolo e contorno, depois da exposição do meio-dia

const PLAYER_MARK := Color("ffd84a") ## anel do jogador (#254): de propósito acima do teto, é o que separa o jogador dos NPCs


## A cor com a saturação no teto (mesmo matiz e valor); alfa intacto.
static func muted(color: Color, cap: float = MAX_SATURATION) -> Color:
	if color.s <= cap:
		return color
	return Color.from_hsv(color.h, cap, color.v, color.a)


## Cor de chão: saturação no teto e valor no teto do chão (a neve do tempo entra depois, por cima, e continua clara).
static func earthy(color: Color) -> Color:
	var muted_color := muted(color)
	if muted_color.v <= GROUND_MAX_VALUE:
		return muted_color
	return Color.from_hsv(muted_color.h, muted_color.s, GROUND_MAX_VALUE, muted_color.a)


## A mesma cor (matiz e saturação), clara o bastante para ter `least` de luminância.
static func at_least(color: Color, least: float) -> Color:
	var now := luminance(color)
	if now >= least:
		return color
	var linear := color.srgb_to_linear() * (least / maxf(now, 0.001))
	return Color(linear.r, linear.g, linear.b, color.a).clamp().linear_to_srgb()


## Luminância relativa (WCAG) de uma cor sRGB.
static func luminance(color: Color) -> float:
	var linear := color.srgb_to_linear()
	return 0.2126 * linear.r + 0.7152 * linear.g + 0.0722 * linear.b


## Razão de contraste WCAG (1 a 21) entre duas cores.
static func contrast(a: Color, b: Color) -> float:
	var la := luminance(a)
	var lb := luminance(b)
	return (maxf(la, lb) + 0.05) / (minf(la, lb) + 0.05)


## O rótulo com o estilo legível: miolo claro (ou `fill`), contorno escuro opaco proporcional à fonte (refeito quando a fonte muda).
static func legible(label: Label3D, fill: Color = LABEL_FILL) -> void:
	label.modulate = fill
	label.outline_modulate = LABEL_OUTLINE
	label.outline_size = maxi(label.outline_size, roundi(float(label.font_size) * LABEL_OUTLINE_RATIO))
