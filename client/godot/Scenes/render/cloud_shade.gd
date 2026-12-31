extends Node3D
## #1091: a sombra das nuvens, macia. Antes nove nuvens de esferas opacas faziam blocos pretos de borda dura no mapa de sombra. Agora é um
## escurecer leve (até `DARKEST`) por ruído largo, igual para chão, rua, telhado, copa e capim. Anda com o vento do motor e segue a cobertura do
## céu: limpo tem poucas manchas; encoberto não tem mancha solta (o sol já caiu por igual em `day_cycle.gd`).
## #1320: era um passe da tela inteira lendo a profundidade; a mancha tem dezenas de metros, então basta uma leitura por VÉRTICE (`CHUNK`, no
## material de cada superfície). À noite, dentro de casa, no mapa-múndi de longe e com o céu fechado nem essa leitura se faz.

const SkyNoise := preload("res://Scenes/render/sky_noise.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const DARKEST := 0.26
const SCALE := 0.011 ## o ruído dá uma volta a cada ~90 unidades
const TOLD := 0.001 ## a mancha tem dezenas de unidades: andar menos de ~0,1 não se vê, e a placa não precisa saber
const LAP := 1.0 ## a deriva em voltas do ruído
const DRIFT := &"lw_cloud"
const DARK := &"lw_cloud_dark"

const CHUNK := """
uniform sampler2D cloud_noise : filter_linear_mipmap, repeat_enable;
global uniform vec4 lw_cloud; // a deriva (xy) e quanto a sombra anda de lado por unidade de altura (zw)
global uniform vec2 lw_cloud_dark; // quanto escurece no centro da mancha (0 = nem se lê) e a cobertura do céu
vec3 cloud_at(vec3 at) { // chamada no vertex()
	if (lw_cloud_dark.x <= 0.0) return vec3(1.0);
	float n = textureLod(cloud_noise, (at.xz + lw_cloud.zw * at.y) * SCALE + lw_cloud.xy, 1.0).r;
	float mid = lw_cloud_dark.y * 0.45;
	return vec3(1.0) - vec3(1.0, 0.95, 0.86) * (lw_cloud_dark.x * smoothstep(0.72 - mid, 1.06 - mid, n)); // borda larga; a sombra puxa para o azul do céu
}
"""

var level := 0.0 ## testável: o quanto escurece no centro da mancha (0 = nem se desenha)
var slope := Vector2.ZERO ## testável: a mancha do telhado cai longe da do chão embaixo dele
var told := Vector4.ZERO ## testável: a deriva (xy) e a inclinação (zw) que as superfícies recebem
var darkness := 0.0 ## testável: o quanto elas escurecem agora (0 = nem leem a mancha)
var _cover := 0.38
var _drift := Vector2.ZERO


func _init() -> void:
	name = "CloudShade"
	visible = false
	Levels.watch(_on_level)


static func chunk() -> String:
	return CHUNK.replace("SCALE", str(SCALE))


static func use(material: ShaderMaterial) -> void:
	material.set_shader_parameter("cloud_noise", SkyNoise.texture())


## Quanto a mancha escurece com esta luz do dia (0..1) e esta cobertura: nada à noite, o máximo com sol e nuvens soltas, nada com o céu
## fechado (a luz já caiu por igual). Pura.
static func strength(light: float, cover: float) -> float:
	return DARKEST * smoothstep(0.05, 0.5, light) * (1.0 - smoothstep(0.62, 0.9, cover))


func apply(light: float, cover: float, toward_sun: Vector3) -> void:
	level = snappedf(strength(light, cover), 0.005)
	if level > 0.0:
		_cover = cover
		slope = -Vector2(toward_sun.x, toward_sun.z) / maxf(toward_sun.y, 0.35)
	_show()


func _on_level(key: String) -> void:
	if key == "clouds":
		_show()


func _show() -> void:
	visible = level > 0.0 and Levels.on("clouds")
	darkness = level if visible else 0.0
	_tell(darkness, _cover)


static var told_dark := 0.0 ## testável: o que as superfícies leem agora


static func _tell(dark: float, cover: float) -> void:
	told_dark = dark
	RenderingServer.global_shader_parameter_set(DARK, Vector2(dark, cover))


## A mancha é deste mundo: fora dele (o título, outro mundo) nada escurece.
func _exit_tree() -> void:
	_tell(0.0, _cover)


## `wind` em unidades do mundo por segundo.
func step(delta: float, wind: Vector2) -> void:
	_drift = (_drift - wind * delta * SCALE).posmod(LAP * 10.0)
	if not visible:
		return
	var next := Vector4(_drift.x, _drift.y, slope.x, slope.y)
	if next.distance_squared_to(told) > TOLD * TOLD:
		told = next
		RenderingServer.global_shader_parameter_set(DRIFT, told)


func drift() -> Vector2:
	return _drift
