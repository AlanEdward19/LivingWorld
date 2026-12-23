extends RefCounted
## #689: o mapa e o cosmos têm exposição e branco próprios. Para uma cor do mapa aparecer igual na visão, ela passa pela curva do mapa e
## volta pela inversa da curva daqui (a ACES do Godot, canal a canal; basta para tons pouco saturados, como a névoa).

const EXPOSURE := 0.95
const WHITE := 6.0
const BIAS := 1.8 ## o Godot multiplica a exposição por isto na ACES


static func curve(x: float) -> float:
	return (x * (x + 0.0245786) - 0.000090537) / (x * (0.983729 * x + 0.4329510) + 0.238081)


static func inverse(y: float) -> float:
	var a := 1.0 - 0.983729 * y
	var b := 0.0245786 - 0.4329510 * y
	var c := -0.000090537 - 0.238081 * y
	return maxf((-b + sqrt(maxf(b * b - 4.0 * a * c, 0.0))) / (2.0 * a), 0.0)


## A cor linear que, na visão, dá na tela o que `linear` dá no ambiente `from`.
static func carried(linear: Color, from: Environment) -> Color:
	var out := Color.BLACK
	for i in 3:
		var shown := curve(linear[i] * BIAS * from.tonemap_exposure) / curve(BIAS * from.tonemap_white)
		out[i] = inverse(minf(shown, 0.98) * curve(BIAS * WHITE)) / (BIAS * EXPOSURE)
	return out


## Ambiente do cosmos: fundo preto, revelação de filme e brilho só no que passa de 1 (estrelas, sol no mar, luzes).
static func environment() -> Environment:
	var e := Environment.new()
	e.background_mode = Environment.BG_COLOR
	e.background_color = Color.BLACK
	e.ambient_light_source = Environment.AMBIENT_SOURCE_DISABLED
	e.tonemap_mode = Environment.TONE_MAPPER_ACES
	e.tonemap_exposure = EXPOSURE
	e.tonemap_white = WHITE
	e.glow_enabled = true
	e.glow_intensity = 0.55
	e.glow_bloom = 0.0
	e.glow_hdr_threshold = 1.0
	e.glow_blend_mode = Environment.GLOW_BLEND_MODE_ADDITIVE
	for i in 7:
		e.set_glow_level(i, [0.0, 0.6, 0.8, 0.7, 0.5, 0.35, 0.2][i])
	return e
