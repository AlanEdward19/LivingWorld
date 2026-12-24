extends MeshInstance3D
## #926: a névoa baixa do amanhecer e do anoitecer: dois lençóis finos rente ao chão numa malha só (um desenho), que recebem a sombra
## das casas. Com o sol baixo, a luz que passa entre elas acende a névoa em faixas: são os raios, sem luz a mais nem volume calculado.
## A força vem do tempo do motor (`strength`); sem névoa o nó nem é desenhado. Não entra na casa aberta e some rente ao olho.

const Look := preload("res://Scenes/render/weather_look.gd")
const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")
const Weather := preload("res://Scenes/render/weather_renderer.gd")
const Sheets := preload("res://Scenes/render/mist_sheets.gd")

const BEFORE_DAWN := 2.0 ## horas antes do nascer do sol em que ela se junta
const AFTER_DAWN := 1.8 ## e depois dele em que o sol a desfaz
const DUSK := 0.55 ## a do anoitecer é mais fraca: o chão ainda está morno
const CALM := Vector2(2.0, 7.0) ## m/s: até o primeiro valor o vento não a mexe; no segundo não há névoa
const SHEET := 0.26 ## o quanto um lençol cobre, no máximo, visto de cima
const PRIORITY := -8 ## depois da água (`water_renderer.gd` PRIORITY), antes da fumaça, dos rótulos e do resto que é transparente
const CLOSED := Vector2(0.45, 0.7) ## cobertura do céu (`weather_look.cloud_cover`): até o primeiro valor há raios; do segundo em diante, nenhum
## Cada lençol paga a leitura da sombra em cada ponto do chão: com `true` pinta-se um só, à altura do joelho (metade dos pontos), e na vista de
## cima ele leva também a névoa do outro. `false` = os dois. O passo `mist:1|2` troca na hora, para medir.
const ONE_SHEET := true
const STREET_HEIGHT := 0.4
## O lençol é plano: sem isto, cortava parede, tronco e gente numa linha reta. A névoa rala à medida que o que está atrás dela sobe até a
## altura do lençol; fica inteira a partir desta parte da altura dele acima do que se vê (o chão está a 1,0).
const MEET := 0.75
const FAINT := 0.012 ## cobertura abaixo da qual a névoa não se vê
const LAYER_DRIFT := 0.4 ## o lençol de cima anda isto a mais que o de baixo
const DRIFT_LAP := 5.0 ## a deriva volta a zero aqui: tem de dar um número inteiro de voltas do ruído nos dois lençóis (5 e 5 × 1,4 = 7), senão o de cima salta

const SHADER := """
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, specular_disabled;
uniform sampler2D noise : filter_linear_mipmap, repeat_enable;
uniform float amount = 0.0;
uniform float sheet = 0.13;
uniform vec2 drift = vec2(0.0);
uniform vec4 map_rect = vec4(0.0);
uniform vec3 room_min = vec3(0.0);
uniform vec3 room_max = vec3(0.0);
uniform float rays = 1.0; // 0 com o céu fechado: a névoa fica por igual, sem faixa de sol nem sombra
uniform bool one_sheet = true;
uniform sampler2D depth : hint_depth_texture, filter_nearest, repeat_disable;
varying float rise; // a altura do lençol sobre o chão
varying vec3 up; // a normal do chão embaixo dele: na encosta ele é inclinado
varying float pool; // quanto a névoa junta ali: tudo no fundo do vale, nada na encosta alta
varying vec3 wpos;
varying float layer;
ROOM_RAY
float density(vec2 at, float of) { // rala para cima: sem degrau no tronco e na parede
	return smoothstep(0.25 + of * 0.2, 0.75, texture(noise, at * 0.021 + drift * (1.0 + of * LAYER_DRIFT) + of * 0.37).r) * mix(1.0, 0.3, of);
}
void vertex() {
	rise = UV2.x;
	if (one_sheet) {
		rise = STREET_HEIGHT;
		VERTEX = UV.x > 0.5 ? vec3(0.0) : VERTEX + vec3(0.0, STREET_HEIGHT - UV2.x, 0.0); // o de cima vira um ponto: nada a pintar
	}
	up = NORMAL;
	pool = UV.y;
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	layer = UV.x;
}
void fragment() {
	float off = length(max(max(map_rect.xy - wpos.xz, wpos.xz - map_rect.xy - map_rect.zw), vec2(0.0))); // por ponto: o lençol só tem os quatro cantos
	bool flat_view = PROJECTION_MATRIX[3][3] > 0.5;
	vec3 ray = flat_view ? -INV_VIEW_MATRIX[2].xyz : normalize(wpos - INV_VIEW_MATRIX[3].xyz);
	float body = density(wpos.xz, layer);
	if (one_sheet && flat_view) {
		body += density(wpos.xz, 1.0);
	}
	body *= amount * pool * (1.0 - smoothstep(0.0, REACH, off));
	if (sheet * body < FAINT * 0.3) {
		discard; // nem de lado se veria: sai antes de ler o que está atrás
	}
	float seen = flat_view ? 1.0 : smoothstep(1.0, 5.0, -VERTEX.z);
	if (room_max.y > room_min.y && enters_room(wpos, ray, room_min, room_max)) {
		seen = 0.0;
	}
	vec4 behind = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, textureLod(depth, SCREEN_UV, 0.0).r, 1.0);
	vec3 ground = normalize(up);
	float gap = abs(dot(wpos - (INV_VIEW_MATRIX * vec4(behind.xyz / behind.w, 1.0)).xyz, ground)); // só cresce para trás do lençol
	seen *= smoothstep(0.0, rise * MEET, gap); // encosta em parede, tronco ou gente: some aos poucos
	NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
	ALBEDO = vec3(0.9, 0.93, 0.97);
	ROUGHNESS = 1.0;
	ALPHA = min(sheet * body / max(abs(dot(ray, ground)), 0.3), 0.3) * seen; // de lado atravessa mais névoa
	if (ALPHA < FAINT) {
		discard; // onde não se vê, não paga a luz nem a sombra
	}
}
void light() {
	// a gota espalha a luz para a frente: contra o sol a névoa acende, na sombra da casa não
	if (LIGHT_IS_DIRECTIONAL) {
		float ahead = max(dot(-VIEW, LIGHT), 0.0);
		DIFFUSE_LIGHT += LIGHT_COLOR * mix(0.6, ATTENUATION, rays) * (0.32 + 0.9 * ahead * ahead * ahead * rays);
	}
}
"""
static var _shader: Shader ## compilado uma vez por execução

var material: ShaderMaterial
var level := 0.0 ## testável: a força de agora (0 = nem se desenha)
var sun_rays := 1.0 ## testável: o que o céu aberto deixa passar em faixas
var in_city := false: ## no mapa-múndi a névoa é a do horizonte
	set(value):
		in_city = value
		visible = in_city and level > 0.0
var room := AABB()
var _push := Vector2.ZERO
var _drift := Vector2.ZERO


func _init() -> void:
	name = "DawnMist"
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER.replace("ROOM_RAY", Weather.ROOM_RAY).replace("REACH", str(Sheets.REACH)).replace("LAYER_DRIFT", str(LAYER_DRIFT)).replace("STREET_HEIGHT", str(STREET_HEIGHT)).replace("MEET", str(MEET)).replace("FAINT", str(FAINT))
	material = ShaderMaterial.new()
	material.shader = _shader
	material.render_priority = PRIORITY
	material.set_shader_parameter("one_sheet", ONE_SHEET)
	material.set_shader_parameter("noise", Backdrop.noise_texture())
	material.set_shader_parameter("sheet", SHEET)
	material_override = material
	visible = false


## A força da névoa (0..1) na hora `hour` com o tempo `weather` do motor (já lido por `observable_parse.gd`). Chão molhado dá mais; vento,
## seca, onda de calor, tempestade e chuva (ou neve) forte não deixam; a chuva fraca só a afina. Sem tempo do motor, nenhuma.
static func strength(weather: Dictionary, hour: float, sunrise: float, sunset: float) -> float:
	if weather.is_empty() or bool(weather.get("drought", false)) or bool(weather.get("heat_wave", false)) or bool(weather.get("storm", false)):
		return 0.0
	var dawn := smoothstep(sunrise - BEFORE_DAWN, sunrise - BEFORE_DAWN * 0.25, hour) * (1.0 - smoothstep(sunrise + AFTER_DAWN * 0.4, sunrise + AFTER_DAWN, hour))
	var dusk := smoothstep(sunset - 0.5, sunset + 0.5, hour) * (1.0 - smoothstep(sunset + 1.0, sunset + 3.0, hour)) * DUSK
	var wet := clampf(float(weather.get("wet_pm", 0)) / 500.0, 0.0, 1.0)
	var calm := 1.0 - smoothstep(CALM.x, CALM.y, float(weather.get("wind", 0.0)))
	var falling := 1.0 - float(Look.falling(weather).ratio)
	return maxf(dawn, dusk) * lerpf(0.4, 1.0, wet) * calm * falling


## Quanto do sol chega em faixas (0..1): céu fechado, nenhuma.
static func rays(weather: Dictionary) -> float:
	return 1.0 - smoothstep(CLOSED.x, CLOSED.y, Look.cloud_cover(weather))


func apply(weather: Dictionary, hour: float, sunrise: float, sunset: float) -> void:
	_push = Look.wind_push(weather)
	var open := snappedf(rays(weather), 0.01)
	if open != sun_rays:
		sun_rays = open
		material.set_shader_parameter("rays", open)
	var now := snappedf(strength(weather, hour, sunrise, sunset), 0.01)
	if now == level:
		return
	level = now
	visible = in_city and level > 0.0
	material.set_shader_parameter("amount", level)


## A deriva, para onde o vento do motor sopra.
func step(delta: float) -> void:
	if not visible:
		return
	_drift = (_drift - (_push * 0.02 + Vector2(0.0006, 0.0003)) * delta).posmod(DRIFT_LAP)
	material.set_shader_parameter("drift", _drift)


## A casa aberta: a névoa nunca fica entre a câmera e ela.
func shelter(box: AABB) -> void:
	if box != room:
		room = box
		material.set_shader_parameter("room_min", box.position)
		material.set_shader_parameter("room_max", box.end)


## O mapa novo (`terrain_renderer.land_drawn`): os lençóis cobrem o terreno e a faixa além da borda. Com relevo, a malha já vem pronta do fio
## do terreno (`land.mist`).
func set_land(land: Dictionary, rect: Rect2) -> void:
	mesh = land.mist if land.get("mist") != null else Sheets.build(rect)
	material.set_shader_parameter("map_rect", Vector4(rect.position.x, rect.position.y, rect.size.x, rect.size.y))
