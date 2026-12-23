extends MultiMeshInstance3D
## #912: a cidade do outro mundo pendurada no céu: torres de verdade (um desenho só) no lado do planeta virado para nós, nos mesmos lugares em
## que `rift_sky.gd` pinta cidade, e só por dentro dos cacos já abertos. Só existe quando o outro mundo está perto; na vista de cima, nunca.

const Rift := preload("res://Scenes/render/rift_sky.gd")
const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")

const TOWERS := 1100
const NEAR := 390.0 ## daqui para lá a câmera não desenha (o plano longe dela é 400)
const CAP := 0.42 ## rad: até onde, em volta do ponto mais próximo, há torres

const SHADER := """
shader_type spatial;
render_mode unshaded, cull_back, shadows_disabled, fog_disabled, ambient_light_disabled;
uniform vec4 rift : source_color = vec4(0.6, 0.35, 1.0, 1.0);
uniform vec3 ground_light = vec3(1.0);
uniform vec3 star_dir = vec3(0.0, 1.0, 0.0);
uniform float dark = 0.0;
uniform float burst = 0.0;
varying vec3 at;
varying vec3 up;
varying vec3 spot;
varying float tower_luck;
""" + Rift.TORN + """
void vertex() {
	at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz - CAMERA_POSITION_WORLD;
	up = normalize(mat3(MODEL_MATRIX) * (NORMAL / max(INSTANCE_CUSTOM.xyz * INSTANCE_CUSTOM.xyz, vec3(0.01))));
	spot = VERTEX * INSTANCE_CUSTOM.xyz;
	tower_luck = INSTANCE_CUSTOM.w;
}
void fragment() {
	vec4 k = torn(normalize(at));
	if (k.x < 0.5 || burst > k.z * 0.6 + 0.1) {
		discard;
	}
	float away = length(at);
	vec3 wall = mix(vec3(0.36, 0.35, 0.37), vec3(0.5, 0.42, 0.34), tower_luck) * (0.65 + 0.5 * fract(tower_luck * 7.3));
	vec2 g = vec2(spot.x + spot.y, spot.z) / vec2(2.4, 3.0);
	vec2 pane = abs(fract(g) - 0.5);
	float window = step(max(pane.x, pane.y), 0.3) * step(0.02, 1.0 - abs(dot(up, toward)));
	float on = step(0.45, shard_hash(floor(g) + tower_luck * 50.0).x) * window;
	vec3 col = wall * mix(1.0, 0.55, window) * (ground_light * clamp(dot(up, star_dir) * 0.45 + 0.6, 0.2, 1.0) + rift.rgb * 0.08);
	col += vec3(1.0, 0.6, 0.25) * on * dark * 1.7;
	vec3 air = mix(rift.rgb, vec3(0.55, 0.72, 0.95), 0.5) * (0.12 + 0.55 * dot(ground_light, vec3(0.33)));
	ALBEDO = mix(col, air, clamp(smoothstep(150.0, 390.0, away) * 0.85, 0.0, 1.0));
	ALPHA_HASH_SCALE = 1.0;
	ALPHA = 1.0 - smoothstep(330.0, 388.0, away);
}
"""

static var _shader: Shader


func _init() -> void:
	name = "RiftCity"
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER
	var material := ShaderMaterial.new()
	material.shader = _shader
	material_override = material
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	visible = false


var _task := -1
var _plan := {}


## As torres nos pontos em que o céu pinta cidade (`uv`, `field` e as faixas são os do shader), escolhidas fora do quadro: elas só se
## veem no fim da aproximação. `luck_seed`: o outro universo.
func build(luck_seed: int) -> void:
	var noise: Image = Backdrop.noise_texture().get_image()
	var plan := _plan
	_task = WorkerThreadPool.add_task(func() -> void: plan.merge(towers(noise, luck_seed)))


func _exit_tree() -> void:
	if _task >= 0:
		WorkerThreadPool.wait_for_task_completion(_task)
		_task = -1


## Verdadeiro com as torres na placa.
func ready_to_draw() -> bool:
	if _task >= 0 and WorkerThreadPool.is_task_completed(_task):
		WorkerThreadPool.wait_for_task_completion(_task)
		_task = -1
		_fill()
	return multimesh != null


func _fill() -> void:
	var many := MultiMesh.new()
	many.transform_format = MultiMesh.TRANSFORM_3D
	many.use_custom_data = true
	many.mesh = BoxMesh.new()
	many.instance_count = _plan.places.size()
	for i in _plan.places.size():
		many.set_instance_transform(i, _plan.places[i])
		many.set_instance_custom_data(i, _plan.looks[i])
	multimesh = many


## Onde fica cada torre (eixos do nó: lado, cima, para lá) e o tamanho e o acaso dela. Pura.
static func towers(noise: Image, luck_seed: int) -> Dictionary:
	var rng := RandomNumberGenerator.new() # só desenho; a mesma semente dá a mesma cidade
	rng.seed = luck_seed
	var places: Array[Transform3D] = []
	var looks: Array[Color] = []
	for _try in TOWERS * 12:
		if places.size() >= TOWERS or noise == null:
			break
		var turn := rng.randf() * TAU
		var away := sqrt(rng.randf()) * CAP
		var n := Vector3(cos(turn) * sin(away), sin(turn) * sin(away), -cos(away))
		if town(noise, Vector2(n.x, n.y) * 4.0) < 0.35:
			continue
		var tall := 10.0 + 42.0 * pow(rng.randf(), 3.0)
		var size := Vector3(rng.randf_range(4.0, 9.0), rng.randf_range(4.0, 9.0), tall)
		var x := Vector3.UP.cross(n).normalized()
		places.append(Transform3D(Basis(x * size.x, n.cross(x) * size.y, n * size.z), n * (Rift.PLANET_R + tall * 0.5)))
		looks.append(Color(size.x, size.y, size.z, rng.randf()))
	return {"places": places, "looks": looks}


## Quanto de cidade há no ponto `uv` do outro mundo (0..1): a mesma conta de `rift_sky.gd`. Pura.
static func town(noise: Image, uv: Vector2) -> float:
	var h := _field(noise, uv * 0.11) * 0.55 + _field(noise, uv * 0.43 + Vector2(0.3, 0.3)) * 0.31 + _field(noise, uv * 1.7) * 0.1 \
		+ _field(noise, uv * 5.3 + Vector2(0.13, 0.13)) * 0.04
	return smoothstep(0.55, 0.63, _field(noise, uv * 0.31 + Vector2(0.7, 0.7))) * smoothstep(0.475, 0.49, h)


static func _field(noise: Image, p: Vector2) -> float:
	var w := noise.get_width()
	var h := noise.get_height()
	return noise.get_pixel(posmod(floori(p.x * w), w), posmod(floori(p.y * h), h)).r
