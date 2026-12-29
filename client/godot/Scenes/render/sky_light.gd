extends RefCounted
## #1320: o céu que ILUMINA. O céu visível é o de `sky_backdrop.gd`; aqui a mesma cor (horizonte, zênite, clarão do sol, chão) vira um céu HDR
## pequeno que o renderizador usa como luz ambiente e como reflexo do que brilha: por cima vem azul, dos lados a cor do horizonte, por baixo o
## calor do chão. Sai de `day_cycle.sky_look`, logo da hora, da estação e do tempo do motor. O mapa de luz só é refeito quando a cor
## anda um passo visível (`STEP`): com o relógio parado, custo zero. À noite a ambiente segue a cor única de sempre (a claridade mínima é #225).
## Também a gradação: uma curva de cor (sombra mais fria, luz mais quente) que anda aos poucos para a da hora, do tempo e do lugar.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const STEP := 0.03 ## diferença de cor (0..1) abaixo da qual o céu de luz fica como está
const SHARE := 0.45 ## quanto da luz ambiente do dia vem do céu; o resto segue a cor única
const EASE_SECONDS := 1.6 ## a troca de paleta
const EASE_STEP := 0.1 ## de quanto em quanto a curva se refaz na troca: a conta dela por quadro pesava na rua ao fim da tarde
const WIDTH := 128 ## pontos da curva; com 16 a borda da textura apagava o que tinha menos de 8/255
const BOUNCE := 3.0 ## o chão ao sol devolve luz para o que está de pé na sombra (rosto, parede)…
const BOUNCE_MOST := 1.2 ## …sem passar disto da luz do céu: a neve não acende o mundo por baixo
const OPEN_SHADE := 3.0 ## de dia, quanto a curva abre o quase preto; o preto continua preto e o meio-tom quase não anda
const CONTRAST := 1.03 ## #452; com a gradação ligada mora na curva: aplicado antes dela, tirava ~4/255 de todo tom escuro
const OPEN_REACH := 0.052 ## onde a abertura é maior (tom 0..1)
const HIGH := 42.0 ## daqui para cima a vista é alta

const SHADER := """
shader_type sky;
uniform vec3 horizon = vec3(0.5);
uniform vec3 zenith = vec3(0.3);
uniform vec3 below = vec3(0.3);
uniform vec3 glow = vec3(0.0);
uniform vec3 star_dir = vec3(0.0, 1.0, 0.0);
uniform vec3 gain = vec3(1.0);
void sky() {
	float up = EYEDIR.y;
	vec3 col = mix(horizon, zenith, pow(clamp(up, 0.0, 1.0), 0.55));
	float toward = max(dot(EYEDIR, star_dir), 0.0);
	col += glow * (pow(toward, 6.0) * 0.35 + pow(toward, 40.0) * 2.5);
	COLOR = mix(below, col * gain, smoothstep(-0.12, 0.06, up));
}
"""
static var _shader: Shader

var environment: Environment
var material: ShaderMaterial
var bakes := 0 ## testável: quantas vezes a curva foi refeita
var rebuilds := 0 ## testável: quantas vezes o céu de luz foi refeito
var place := "" ## "" ao ar livre, "indoors" dentro de casa, "cave" debaixo da terra
var wet := false ## chão molhado: só ele (e a água, que tem o espelho dela) mostra o reflexo do céu; seco, a leitura não muda um tom
var from_high := false ## vista alta (a cidade inteira): a sombra de contato ali não tem um pixel e custava 10% do quadro
var _shown := {}
var _curve: ImageTexture
var _from: Array[Vector3] = []
var _now: Array[Vector3] = [Vector3.ZERO, Vector3.ONE * 0.5, Vector3.ONE, Vector3.ZERO]
var _want: Array[Vector3] = []
var _age := EASE_SECONDS


func _init(p_environment: Environment) -> void:
	environment = p_environment
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER
	material = ShaderMaterial.new()
	material.shader = _shader
	var sky := Sky.new()
	sky.sky_material = material
	sky.radiance_size = Sky.RADIANCE_SIZE_64
	sky.process_mode = Sky.PROCESS_MODE_INCREMENTAL # um pedaço por quadro: a hora que anda não vira tranco
	environment.sky = sky
	refresh()
	Levels.watch(_on_level)


func _on_level(key: String) -> void:
	if key in ["sky_light", "bloom", "grade", "ssao"]:
		refresh()


## Os níveis das Opções no Environment. SSAO: raio curto (o contato, não um halo cinza em volta de tudo) e pouca luz direta comida.
func refresh() -> void:
	var lit := Levels.on("sky_light")
	environment.ambient_light_source = Environment.AMBIENT_SOURCE_SKY if lit else Environment.AMBIENT_SOURCE_COLOR
	environment.reflected_light_source = Environment.REFLECTION_SOURCE_SKY if lit and wet else Environment.REFLECTION_SOURCE_BG
	environment.glow_enabled = Levels.on("bloom")
	environment.adjustment_color_correction = _texture() # sem a gradação a curva fica sem cor, mas abre a sombra: um rosto escuro não some por uma opção
	environment.adjustment_contrast = 1.0
	RenderingServer.environment_glow_set_use_bicubic_upscale(false) # o halo largo não mostra a diferença, a placa sim
	var ao := Levels.of("ssao")
	environment.ssao_enabled = ao > 0 and not from_high
	environment.ssao_radius = 0.7
	environment.ssao_intensity = 1.7
	environment.ssao_power = 1.4
	environment.ssao_detail = 0.0 if ao < 2 else 0.5
	RenderingServer.environment_set_ssao_quality(RenderingServer.ENV_SSAO_QUALITY_VERY_LOW if ao < 2 else RenderingServer.ENV_SSAO_QUALITY_HIGH, true, 0.5, 1 if ao < 2 else 2, 50.0, 300.0)


## O chão que o tempo do motor molhou (`Detail.wetness`).
func soak(amount: float) -> void:
	if (amount > 0.0) != wet:
		wet = amount > 0.0
		refresh()


## A altura da vista (`zoom` da câmera); a folga entre os dois limites evita liga e desliga na beira.
func look_from(zoom: float) -> void:
	var high := zoom > (HIGH - 4.0 if from_high else HIGH)
	if high != from_high:
		from_high = high
		refresh()


## O céu de agora (`day_cycle.sky_look`), a luz do dia (0..1), a cor média do chão e a luz ambiente (linear, já com a energia).
func apply(look: Dictionary, light: float, ground: Vector3, ambient := Vector3.ZERO) -> void:
	if not Levels.on("sky_light"): # desligado: nem a conta se faz; religado, o céu nasce de novo
		_shown = {}
		return
	environment.ambient_light_sky_contribution = SHARE * smoothstep(0.0, 0.35, light)
	var dawn := _linear(look.glow) * (1.0 - float(look.moon)) * (1.0 - smoothstep(0.55, 0.95, float(look.cover)))
	var lit: Vector3 = look.ground_light
	var next := {"horizon": _linear(look.horizon), "zenith": _linear(look.zenith), "glow": dawn, "below": bounce(ground, lit, ambient), "star_dir": look.star_dir}
	next["ambient"] = ambient
	var moved := _shown.is_empty()
	for key: String in next:
		if not moved:
			moved = (_shown[key] as Vector3).distance_to(next[key]) > STEP
	if not moved:
		return
	_shown = next.duplicate()
	next.erase("ambient")
	next["gain"] = level_gain(next, ambient) # só quando algo andou: são dezenas de amostras do céu
	rebuilds += 1
	for key: String in next:
		material.set_shader_parameter(key, next[key])


## A luz que o chão devolve por baixo e pelos lados, quase sem a cor dele. Pura.
static func bounce(ground: Vector3, lit: Vector3, ambient: Vector3) -> Vector3:
	var back := ground.lerp(Vector3.ONE * ground.dot(Vector3.ONE / 3.0), 0.85) * lit * 0.9
	return back if ambient == Vector3.ZERO else (back * BOUNCE).min(ambient * BOUNCE_MOST).max(back.min(ambient * BOUNCE_MOST))


## O céu nunca clareia nem tinge o chão plano: o que ele manda de cima é igualado, por canal, à cor única da ambiente (`ambient`), a
## mesma que ilumina o horizonte de `sky_backdrop.gd` (sem isso a borda do mapa vira uma linha). O que muda é de que LADO vem a luz. Pura.
static func level_gain(sky: Dictionary, ambient: Vector3) -> Vector3:
	if ambient == Vector3.ZERO:
		return Vector3.ONE
	var horizon: Vector3 = sky.horizon
	var sum := Vector3.ZERO
	for i in 6: # média pelo cosseno: faixas de mesma área no disco do chão
		var up := sqrt((i + 0.5) / 6.0)
		for k in 8:
			var around := TAU * k / 8.0
			var side := sqrt(1.0 - up * up)
			var toward := maxf(Vector3(cos(around) * side, up, sin(around) * side).dot(sky.star_dir), 0.0)
			sum += horizon.lerp(sky.zenith, pow(up, 0.55)) + (sky.glow as Vector3) * (pow(toward, 6.0) * 0.35 + pow(toward, 40.0) * 2.5)
	sum /= 48.0
	return Vector3(clampf(ambient.x / maxf(sum.x, 0.01), 0.05, 4.0), clampf(ambient.y / maxf(sum.y, 0.01), 0.05, 4.0), clampf(ambient.z / maxf(sum.z, 0.01), 0.05, 4.0))


static func _linear(color: Color) -> Vector3:
	var c := color.srgb_to_linear()
	return Vector3(c.r, c.g, c.b)


## A paleta (preto, meio, branco da curva e a abertura da sombra, por canal) da hora dourada, da noite, da chuva, da neve e do lugar. Pura.
static func palette(golden: float, night: bool, dim: float, snow: float, season: String, where: String) -> Array[Vector3]:
	var low := Vector3(0.004, 0.006, 0.014)
	var mid := Vector3(0.505, 0.5, 0.49)
	var high := Vector3(1.0, 0.99, 0.965)
	var open := Vector3.ONE * OPEN_SHADE * (0.45 if where == "indoors" else 1.0) # a curva é por canal: aberta inteira num cômodo, o sofá azul-escuro virava cinza
	if not Levels.on("grade"):
		return [Vector3.ZERO, Vector3.ONE * 0.5, Vector3.ONE, Vector3.ZERO if night or where == "cave" else open]
	match season:
		"autumn":
			mid += Vector3(0.008, 0.0, -0.01)
		"winter":
			mid += Vector3(-0.008, 0.0, 0.01)
		"spring":
			mid += Vector3(0.0, 0.005, 0.0)
	if night:
		low = Vector3(0.0, 0.004, 0.02)
		mid = Vector3(0.485, 0.497, 0.52)
		high = Vector3(1.0, 0.98, 0.95)
		open = Vector3.ZERO # noite escura continua noite
	else:
		mid += Vector3(0.022, 0.0, -0.026) * golden
		low += Vector3(0.004, 0.0, 0.012) * golden
	var wet := clampf(dim / 0.45, 0.0, 1.0)
	mid += Vector3(-0.012, 0.0, 0.01) * wet
	low += Vector3(0.006, 0.008, 0.01) * wet
	mid += Vector3(-0.004, 0.002, 0.008) * snow
	match where:
		"indoors":
			if night: # de luz apagada o cômodo fica no escuro que sempre teve
				low = Vector3(0.0, 0.0, 0.006)
				mid = Vector3(0.472, 0.475, 0.486)
			else:
				mid = mid.lerp(Vector3(0.512, 0.5, 0.482), 0.7)
		"cave":
			low = Vector3(0.0, 0.004, 0.01)
			mid = Vector3(0.485, 0.497, 0.505)
			open = Vector3.ZERO
	return [low, mid, high, open]


## A paleta para onde a imagem vai; a primeira vale na hora.
func aim(next: Array[Vector3]) -> void:
	if next == _want:
		return
	var first := _want.is_empty()
	_want = next
	_from = _now.duplicate()
	_age = EASE_SECONDS if first else 0.0
	if first:
		_now = next.duplicate()
		_draw()


## Anda a troca de paleta; assentada, não faz nada.
func step(delta: float) -> void:
	if _age >= EASE_SECONDS:
		return
	var was := floori(_age / EASE_STEP)
	_age += delta
	if floori(_age / EASE_STEP) == was and _age < EASE_SECONDS:
		return
	var t := smoothstep(0.0, 1.0, minf(_age / EASE_SECONDS, 1.0))
	for i in _now.size():
		_now[i] = _from[i].lerp(_want[i], t)
	_draw()


func settled() -> bool:
	return _age >= EASE_SECONDS


func _texture() -> ImageTexture:
	if _curve == null:
		_draw()
	return _curve


## O tom que a curva devolve para `t` (0..1): uma parábola por preto, meio e branco, mais a abertura da sombra. Pura.
## O contraste não morde o quase preto quando a sombra está aberta (de dia); à noite é a conta de sempre.
static func tone(p: Array[Vector3], shown: float) -> Vector3:
	var t := clampf(shown + (CONTRAST - 1.0) * (shown - 0.5) * lerpf(1.0, smoothstep(0.0, 0.3, shown), p[3].x / OPEN_SHADE), 0.0, 1.0)
	return (p[0] * (1.0 - t) * (1.0 - 2.0 * t) + p[1] * 4.0 * t * (1.0 - t) + p[2] * t * (2.0 * t - 1.0) + p[3] * t * exp(-t / OPEN_REACH)).max(Vector3.ZERO)


## A curva na textura. A placa lê o tom `t` em `t * WIDTH - 0.5`: cada ponto guarda o tom do MEIO dele, senão a sombra inteira escurece.
static func bake(p: Array[Vector3]) -> Image:
	var image := Image.create(WIDTH, 1, false, Image.FORMAT_RGBF)
	for x in WIDTH:
		var c := tone(p, (x + 0.5) / WIDTH)
		image.set_pixel(x, 0, Color(c.x, c.y, c.z))
	return image


func _draw() -> void:
	bakes += 1
	var image := bake(_now)
	if _curve == null:
		_curve = ImageTexture.create_from_image(image)
	else:
		_curve.update(image)
