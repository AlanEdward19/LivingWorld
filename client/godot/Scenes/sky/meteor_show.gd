extends MeshInstance3D
## #904: a chuva de meteoros no céu da noite: os riscos saem do radiante e vêm na taxa do motor. Um desenho só, com lugar para dez ao mesmo tempo.
## Só existe com a chuva em curso, de noite, com céu aberto e a câmera na rua; quem decide é o `sky_watch.gd`.

const S := preload("res://Scenes/sky/sky_math.gd")
const STREAK := preload("res://shaders/sky/streak.gdshader")
const PLACES := 10

var host
var event := {}
var radiant := Vector3.UP ## no céu de agora
var live: Array = [] ## [{n, dir, end, bright, seconds, age}]
var drawn := 0 ## quantos já riscaram
var _from_ms := NAN
var _start := PackedVector4Array()
var _finish := PackedVector4Array()


func setup(p_event: Dictionary, p_host) -> void:
	event = p_event
	host = p_host
	name = "Meteors"
	mesh = _streaks()
	var material := ShaderMaterial.new()
	material.shader = STREAK
	material_override = material
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	custom_aabb = AABB(Vector3.ONE * -1e5, Vector3.ONE * 2e5)
	_start.resize(PLACES)
	_finish.resize(PLACES)
	visible = false


static var _mesh: ArrayMesh


static func _streaks() -> ArrayMesh:
	if _mesh != null:
		return _mesh
	var points := PackedVector3Array()
	var uv := PackedVector2Array()
	var uv2 := PackedVector2Array()
	var indices := PackedInt32Array()
	for i in PLACES:
		for x in 9:
			for y in 2:
				points.append(Vector3(x / 8.0, y, i))
				uv.append(Vector2(x / 8.0, y))
				uv2.append(Vector2(i, 0.0))
			if x < 8:
				var a := points.size() - 2
				indices.append_array([a, a + 1, a + 3, a, a + 3, a + 2])
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = points
	arrays[Mesh.ARRAY_TEX_UV] = uv
	arrays[Mesh.ARRAY_TEX_UV2] = uv2
	arrays[Mesh.ARRAY_INDEX] = indices
	_mesh = ArrayMesh.new()
	_mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return _mesh


const FASTEST := 12.0 ## #1466: horas do mundo por segundo a partir das quais os riscos virariam um pisca-pisca


func _process(delta: float) -> void:
	step(delta)


func step(delta: float) -> void:
	if host.paused or host.rate >= FASTEST:
		return
	var now: float = host.now_ms()
	if not is_nan(_from_ms) and now > _from_ms:
		for streak in S.streaks(event, radiant, _from_ms, now, PLACES):
			if live.size() < PLACES:
				streak["age"] = 0.0
				live.append(streak)
				drawn += 1
	_from_ms = now
	for streak in live:
		streak.age += delta
	live = live.filter(func(s: Dictionary) -> bool: return s.age < s.seconds)
	_draw_all()


## Prende os riscos de agora (captura).
func pose() -> void:
	set_process(false)
	_draw_all()


func _draw_all() -> void:
	visible = not live.is_empty()
	if not visible:
		return
	for i in PLACES:
		if i < live.size():
			var s: Dictionary = live[i]
			_start[i] = Vector4(s.dir.x, s.dir.y, s.dir.z, s.age / s.seconds)
			_finish[i] = Vector4(s.end.x, s.end.y, s.end.z, s.bright)
		else:
			_start[i] = Vector4(0.0, 1.0, 0.0, -1.0)
	var m: ShaderMaterial = material_override
	m.set_shader_parameter("from", _start)
	m.set_shader_parameter("to", _finish)
	m.set_shader_parameter("presence", host.clear_sky())
