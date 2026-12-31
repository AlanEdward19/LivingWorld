extends Control
## #1374: o filme da introdução, desenhado por código (nenhuma imagem nem modelo): do espaço ao planeta, à cidade que atravessa as épocas,
## à porta acesa de uma casa e a quem mora nela; o recuo mostra que a porta é o centro da logo. `at` é o instante (s); quem anda o relógio
## é `intro.gd`. Medidas numa tela de 900 de altura, com o centro em (0, 0).

const Skyline := preload("res://Scenes/intro/intro_skyline.gd")
const Pen := preload("res://Scenes/intro/intro_pen.gd")
const INK := Color("17153a") ## o fundo do espaço, também o da partida do motor (application/boot_splash/bg_color)

const SPACE_END := 5.2
const CITY_START := 4.6
const DIVE := 11.4 ## a câmera larga a cidade e vai para a porta
const DOOR := 14.6 ## a porta toma a tela: daqui em diante é a logo
const LOGO_SECONDS := 2.2 ## do recuo até a logo parada
const LENGTH := 18.6 ## o fim, com a logo já lida
const DOOR_SCALE := 0.30 ## a casa na cidade, em relação à logo (1024 de lado)
const CLOSE := 4.6 ## o tamanho da logo quando só a porta e a parede em volta cabem na tela
const REST := 0.40 ## o tamanho da logo parada
const CAPTIONS := [[1.0, 4.4, "Qualquer universo."], [5.3, 8.2, "Qualquer época."], [8.5, 11.3, "Qualquer poder."], [11.7, 13.3, "Qualquer vida."]]

var at := 0.0:
	set(value):
		at = value
		queue_redraw()
		if planet != null:
			_place_planet()
var planet: ColorRect
var _stars: Array[Vector4] = [] ## x, y, distância e tamanho
var _arms: Array[Vector3] = [] ## a galáxia: raio, ângulo, brilho
var _city := Skyline.new()
var _name: Texture2D = preload("res://icon/logo.svg")


func _init() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var rng := RandomNumberGenerator.new()
	rng.seed = 1374 # só enfeite da tela: a mesma abertura sempre
	for i in 220:
		_stars.append(Vector4(rng.randf_range(-1100, 1100), rng.randf_range(-520, 520), rng.randf_range(0.15, 1.0), rng.randf_range(0.8, 2.2)))
	for i in 520:
		var r := pow(rng.randf(), 0.7)
		_arms.append(Vector3(r, (i % 2) * PI + r * 5.4 + rng.randfn(0.0, 0.3), rng.randf_range(0.3, 1.0)))
	planet = ColorRect.new()
	planet.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var material_of := ShaderMaterial.new()
	material_of.shader = preload("res://shaders/intro/planet.gdshader")
	planet.material = material_of
	add_child(planet)


func _notification(what: int) -> void:
	if what == NOTIFICATION_RESIZED and planet != null:
		_place_planet()


static func ease_in_out(from: float, to: float, value: float) -> float:
	return smoothstep(from, to, value)


func _unit() -> float:
	return size.y / 900.0


## Cresce sempre na mesma proporção, para o mergulho parecer um só: de um ponto até tomar a tela.
func _place_planet() -> void:
	planet.visible = at > 0.9 and at < SPACE_END
	if not planet.visible:
		return
	var grow := ease(clampf(inverse_lerp(0.9, SPACE_END, at), 0.0, 1.0), 1.1)
	var side := 8.0 * pow(560.0, grow) * _unit()
	planet.size = Vector2.ONE * side
	planet.position = size * 0.5 - planet.size * 0.5 + Vector2(lerpf(190.0, 0.0, grow), lerpf(-70.0, 0.0, grow)) * _unit()
	planet.material.set_shader_parameter("spin", at * 0.16)
	planet.material.set_shader_parameter("show", ease_in_out(0.9, 1.5, at) * (1.0 - ease_in_out(CITY_START, SPACE_END, at)))


func _draw() -> void:
	var unit := _unit()
	draw_rect(Rect2(Vector2.ZERO, size), INK)
	if at < SPACE_END:
		_space(unit)
	if at >= CITY_START and at < DOOR:
		_town(unit)
	if at >= DOOR:
		_logo(unit)
	_caption(unit)


func _space(unit: float) -> void:
	var middle := size * 0.5
	var rush := pow(2.4, at * 0.55)
	var gone := 1.0 - ease_in_out(CITY_START, SPACE_END, at)
	for s in _stars:
		var spot := Vector2(s.x, s.y) * (1.0 + (rush - 1.0) * s.z * 0.35)
		var blink := 0.65 + 0.35 * sin(at * 2.0 + s.x)
		draw_circle(middle + spot * unit, s.w * unit * (0.7 + s.z * 0.5), Color(1, 1, 1, blink * gone * (0.35 + s.z * 0.6)))
	var wide := 260.0 * pow(5.0, at * 0.62) # a galáxia passa por nós
	var glow := (1.0 - ease_in_out(1.2, 3.0, at)) * ease_in_out(-0.3, 0.6, at)
	if glow > 0.01:
		var flat := Transform2D(-0.35, Vector2(1.0, 0.42) * unit, 0.0, middle + Vector2(190, -70) * unit)
		draw_set_transform_matrix(flat)
		for ring in 44: # o miolo: muitos discos fracos somam um clarão sem degraus
			draw_circle(Vector2.ZERO, wide * 0.42 * pow(ring / 43.0, 1.6), Color(1.0, 0.86, 0.6, 0.022 * glow))
		draw_set_transform(Vector2.ZERO)
		for a in _arms:
			var spot: Vector2 = flat * (Vector2.from_angle(a.y + at * 0.25) * a.x * wide)
			draw_circle(spot, (0.8 + a.z * 1.3) * (1.0 + at * 0.4) * unit, Color("ffd9a0").lerp(Color("8fb6ff"), a.x) * Color(1, 1, 1, a.z * glow))


## A cidade: a câmera se aproxima devagar enquanto as épocas passam e depois mergulha na porta da casa que ficou o tempo todo.
func _town(unit: float) -> void:
	var dive := ease_in_out(DIVE, DOOR, at)
	var slow := inverse_lerp(CITY_START, DOOR, at)
	var zoom := lerpf(0.86, 1.18, slow) * pow(CLOSE / DOOR_SCALE / 1.18, dive)
	var door := Vector2(0, Skyline.GROUND - 158.0 * DOOR_SCALE)
	var from := Vector2(0, -10.0)
	var focus := door + (from - door) * (1.0 - dive) * minf(1.0, 1.18 / zoom)
	var show := ease_in_out(CITY_START, SPACE_END, at)
	_city.paint(self, at, size, focus, zoom * unit, show)
	draw_set_transform_matrix(_door_place(focus, zoom * unit))
	Pen.home(self, show)
	Pen.person(self, 1.0, show, at)
	_child(show)
	draw_set_transform(Vector2.ZERO)


## Da logo (1024 de lado, soleira em 512, 808) para a tela, com a casa no chão da cidade.
func _door_place(focus: Vector2, zoom: float) -> Transform2D:
	var scale_of := DOOR_SCALE * zoom
	var origin := size * 0.5 + (Vector2(0, Skyline.GROUND) - focus) * zoom - Vector2(512, 808) * scale_of
	return Transform2D(Vector2(scale_of, 0), Vector2(0, scale_of), origin)


## Uma criança atravessa a porta correndo quando a câmera chega.
func _child(show: float) -> void:
	var run := inverse_lerp(12.9, 14.3, at)
	if run <= 0.0 or run >= 1.0:
		return
	var x := lerpf(380.0, 640.0, run)
	if x < 440.0 or x > 584.0: # atrás da parede
		return
	var hop := absf(sin(run * 16.0)) * 7.0
	draw_circle(Vector2(x, 726.0 - hop), 20.0, Color("e8506b") * Color(1, 1, 1, show))
	draw_colored_polygon(Pen.arch(x, 808.0 - hop, 44.0, 60.0), Color("e8506b") * Color(1, 1, 1, show))


## O recuo: a porta encolhe e as outras aparecem em volta, até a logo parada com o nome.
func _logo(unit: float) -> void:
	var pull := ease(clampf((at - DOOR) / LOGO_SECONDS, 0.0, 1.0), -2.2)
	var big := CLOSE * pow(REST / CLOSE, pull) * unit
	var door := size * 0.5 + Vector2(0, lerpf(0.0, -48.0, pull)) * unit
	draw_set_transform(door - Vector2(512, 650) * big, 0.0, Vector2.ONE * big)
	Pen.symbol(self, at)
	Pen.person(self, 1.0, 1.0, at)
	draw_set_transform(Vector2.ZERO)
	var words := ease_in_out(DOOR + LOGO_SECONDS * 0.6, DOOR + LOGO_SECONDS + 0.2, at)
	if words > 0.0:
		var region := Rect2(_name.get_width() * 80.0 / 442.0, 0, _name.get_width() * 362.0 / 442.0, _name.get_height())
		var wide := Vector2(660, 660.0 * 64.0 / 362.0) * unit
		var spot := size * 0.5 + Vector2(-330.0, 122.0 + 16.0 * (1.0 - words)) * unit
		draw_texture_rect_region(_name, Rect2(spot, wide), region, Color(1, 1, 1, words))


func _caption(unit: float) -> void:
	var font := get_theme_default_font()
	for line: Array in CAPTIONS:
		var alpha := ease_in_out(line[0], line[0] + 0.5, at) * (1.0 - ease_in_out(line[1] - 0.4, line[1], at))
		if alpha > 0.0:
			var px := int(46.0 * unit)
			var spot := Vector2(0, size.y - 70.0 * unit)
			draw_string_outline(font, spot, line[2], HORIZONTAL_ALIGNMENT_CENTER, size.x, px, int(18.0 * unit), Color(INK, alpha * 0.85))
			draw_string(font, spot, line[2], HORIZONTAL_ALIGNMENT_CENTER, size.x, px, Color(Color("fff4d6"), alpha))
