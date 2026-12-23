extends Node3D
## #210: o incêndio que o motor diz (`livingState.fires`: o que queima, onde, a força das chamas) e o que ele deixou no prédio (`burntPm` do estado
## do prédio). Chamas, fumaça e fuligem são três MultiMesh: uma chamada de desenho cada, animadas no shader (nenhum script por quadro), com teto fixo
## (`MAX_FLAMES`, `MAX_SMOKE`, `MAX_SOOT`); a luz é de no máximo `MAX_LIGHTS` focos, sem sombra. Sem fogo e sem estrago nada disso existe: os nós
## nascem no primeiro foco e somem com o último.

const Grid := preload("res://Scenes/grid.gd")
const Dress := preload("res://Scenes/render/building_dress.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const Buildings := preload("res://Scenes/render/building_renderer.gd")
const Look := preload("res://Scenes/render/weather_look.gd")

const MAX_FLAMES := 320
const MAX_SMOKE := 220
const MAX_SOOT := 600
const MAX_LIGHTS := 3
const FLAMES_FULL := 26.0 ## chamas de um foco no auge
const SMOKE_FULL := 14.0
const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]

const FLAME_CODE := """
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled, ambient_light_disabled, fog_disabled;
varying flat vec2 seed;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}
void vertex() {
	seed = INSTANCE_CUSTOM.xy;
	float w = length(MODEL_MATRIX[0].xyz); float h = length(MODEL_MATRIX[1].xyz);
	vec3 base = MODEL_MATRIX[3].xyz;
	vec3 side = normalize(cross(vec3(0, 1, 0), INV_VIEW_MATRIX[2].xyz) + vec3(0.0001, 0, 0)); // vira para a câmera em volta do eixo vertical
	float sway = (noise(vec2(TIME * 1.7 + seed.x * 40.0, seed.x * 9.0)) - 0.5) * 0.5 * UV2.y;
	vec3 world = base + side * (VERTEX.x * w + sway * w) + vec3(0, VERTEX.y * h, 0);
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	NORMAL = vec3(0, 0, 1);
	POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
}
void fragment() {
	float up = 1.0 - UV.y;
	float t = TIME * (1.1 + seed.y * 0.5) + seed.x * 31.0;
	float n = noise(vec2(UV.x * 3.5 + seed.x * 17.0, up * 2.6 - t * 1.9)) * 0.65 + noise(vec2(UV.x * 8.0, up * 6.0 - t * 3.1)) * 0.35;
	float across = abs(UV.x - 0.5) * 2.0;
	float tongue = noise(vec2(UV.x * 5.0 + seed.x * 13.0, t * 0.9)); // várias línguas de alturas que mudam no mesmo quadro
	float top = (0.42 + 0.62 * tongue) * (1.0 - across * across * 0.9);
	float body = (top - up) * 1.5 - (n - 0.4) * (0.35 + up * 0.9) - pow(across, 4.0) * 0.6;
	if (body < 0.02) discard;
	float core = clamp(body * 1.25 - up * 0.25, 0.0, 1.0);
	vec3 color = mix(vec3(0.86, 0.17, 0.03), vec3(1.0, 0.48, 0.07), smoothstep(0.05, 0.4, core));
	color = mix(color, vec3(1.0, 0.86, 0.38), smoothstep(0.45, 0.85, core));
	ALBEDO = color * (1.05 + core * 0.5);
	ALPHA = smoothstep(0.02, 0.2, body) * smoothstep(0.0, 0.16, up - across * across * 0.12) * smoothstep(1.0, 0.86, across) * 0.92;
}
"""

const SMOKE_CODE := """
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled, ambient_light_disabled;
uniform vec2 wind = vec2(0.0);
varying float age;
varying flat float seed;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}
void vertex() {
	seed = INSTANCE_CUSTOM.x;
	float rise = INSTANCE_CUSTOM.z; float size = INSTANCE_CUSTOM.w;
	age = fract(TIME * (0.10 + INSTANCE_CUSTOM.y * 0.05) + seed);
	float grow = size * mix(0.45, 1.9, age);
	vec3 at = MODEL_MATRIX[3].xyz + vec3(0, rise * age, 0);
	at.xz += (wind * rise * 1.1 + vec2(sin(seed * 40.0), cos(seed * 53.0)) * 0.35) * age * (0.35 + age);
	float a = seed * 6.28 + age * 0.9;
	vec2 q = mat2(vec2(cos(a), sin(a)), vec2(-sin(a), cos(a))) * (VERTEX.xy - vec2(0.0, 0.5)) * grow;
	VERTEX = (VIEW_MATRIX * vec4(at, 1.0)).xyz + vec3(q, 0.0);
	NORMAL = vec3(0, 0, 1);
	POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
}
void fragment() {
	vec2 p = UV - 0.5;
	float n = noise(UV * 3.2 + seed * 19.0) * 0.6 + noise(UV * 7.0 + seed * 7.0) * 0.4;
	float puff = smoothstep(0.5, 0.12, length(p) + (n - 0.5) * 0.28);
	ALBEDO = mix(vec3(0.13, 0.12, 0.115), vec3(0.42, 0.41, 0.40), age * 0.8 + n * 0.2);
	ALPHA = puff * smoothstep(0.0, 0.12, age) * (1.0 - smoothstep(0.45, 1.0, age)) * 0.62;
}
"""

const SOOT_CODE := """
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled;
varying flat vec2 seed;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}
void vertex() { seed = INSTANCE_CUSTOM.xy; }
void fragment() {
	vec2 p = (UV - 0.5) * 2.0;
	float n = noise(UV * 4.0 + seed * 23.0) * 0.65 + noise(UV * 11.0 + seed * 5.0) * 0.35;
	float mark = smoothstep(1.0, 0.35, length(p) + (n - 0.5) * 0.9);
	if (mark < 0.03) discard;
	ALBEDO = vec3(0.045, 0.04, 0.038);
	ALPHA = mark * (0.55 + 0.35 * seed.y);
}
"""

var store
var flames: MultiMeshInstance3D
var smoke: MultiMeshInstance3D
var soot: MultiMeshInstance3D
var lights: Array[OmniLight3D] = []
var _burnt: Dictionary = {} ## prédio -> milésimos com fuligem desenhada
var _soot_key := 0


func _init() -> void:
	set_process(false)


## Os focos e o estrago mudaram (delta ou retrato): refaz só o que mudou.
func rebuild() -> void:
	_rebuild_fires()
	_rebuild_soot()


## Estado novo de prédio: a fuligem só é refeita se algum deles tem (ou tinha) marca de fogo.
func scorch(ids: Array) -> void:
	for id in ids:
		if _burnt.has(id) or int(store.building_states.get(id, {}).get("burnt", 0)) > 0:
			_rebuild_soot()
			return


func _rebuild_fires() -> void:
	var fires: Array = store.fires.values() if store != null and store.kind != "Interior" else []
	if fires.is_empty():
		for node in [flames, smoke]:
			if node != null:
				node.visible = false
				node.multimesh.instance_count = 0
		for light in lights:
			light.queue_free()
		lights.clear()
		set_process(false)
		return
	if flames == null:
		flames = _multi("Flames", FLAME_CODE, 1)
		smoke = _multi("Smoke", SMOKE_CODE, 2)
	fires.sort_custom(func(a, b): return int(a.heat) > int(b.heat) if a.heat != b.heat else int(a.id) < int(b.id))
	var tongues: Array = []
	var puffs: Array = []
	var wanted := 0.0
	for fire in fires:
		wanted += _share(fire, FLAMES_FULL)
	var thin := minf(1.0, MAX_FLAMES / maxf(wanted, 1.0))
	for fire in fires:
		if tongues.size() >= MAX_FLAMES:
			break
		_burn(fire, thin, tongues, puffs)
	_fill(flames, tongues, MAX_FLAMES)
	_fill(smoke, puffs, MAX_SMOKE)
	_light(fires)
	apply_wind(store.weather_at(fires[0].rect.position) if store.has_method("weather_at") else {})


## O vento do motor leva a fumaça (chega com o tempo, não por quadro).
func apply_wind(weather: Dictionary) -> void:
	if smoke != null:
		(smoke.material_override as ShaderMaterial).set_shader_parameter("wind", Look.wind_push(weather))


static func _share(fire: Dictionary, full: float) -> float:
	var heat := float(fire.heat) / 1000.0
	return maxf(2.0, full * heat * clampf(sqrt(float(fire.rect.size.x * fire.rect.size.y)) / 6.0, 0.6, 1.6))


static func _roll(fire: Dictionary, i: int, salt: int) -> float:
	return float(hash(Vector3i(int(fire.id), i, salt)) & 0xffff) / 65536.0


## Chamas e fumaça de um foco: no prédio saem pela parede e, forte, pelo telhado; na lavoura e na mata, do chão.
func _burn(fire: Dictionary, thin: float, tongues: Array, puffs: Array) -> void:
	var heat := float(fire.heat) / 1000.0
	var info = store.buildings.get(int(fire.building_id)) if store.kind == "City" and int(fire.building_id) >= 0 else null
	var shape := _shape_of(info) if info != null and not info.footprint.is_empty() else {}
	var rect: Rect2i = fire.rect
	var base := {"crop": 0.55, "woods": 1.5}.get(String(fire.kind), 1.0) as float
	for i in int(ceilf(_share(fire, FLAMES_FULL) * thin)):
		var u := _roll(fire, i, 1)
		var v := _roll(fire, i, 2)
		var hot := i % 5 # no chão o fogo anda em manchas: cinco focos por quadro, as chamas em volta deles
		var at := Vector3(rect.position.x + clampf(_roll(fire, hot, 21) + (u - 0.5) * 0.32, 0.02, 0.98) * rect.size.x, 0.0,
			rect.position.y + clampf(_roll(fire, hot, 22) + (v - 0.5) * 0.32, 0.02, 0.98) * rect.size.y)
		if not shape.is_empty():
			if _roll(fire, i, 3) < clampf((heat - 0.15) * 1.6, 0.0, 0.75):
				at = _roof_point(shape, 0.12 + u * 0.76, 0.12 + v * 0.76).at - Vector3(0, 0.12, 0)
			else:
				var edge: Array = shape.edges[int(u * shape.edges.size()) % shape.edges.size()]
				at = edge[0] + edge[1] * 0.3 + Vector3(0, float(shape.height) * (0.25 + 0.55 * v), 0)
		var tall := base * (0.55 + heat * 1.35) * (0.7 + 0.6 * _roll(fire, i, 4))
		tongues.append([Transform3D(Basis.from_scale(Vector3(tall * 0.95, tall, 1.0)), at), Color(_roll(fire, i, 5), _roll(fire, i, 6), 0, 0)])
	var top := float(shape.get("height", 0.4 * base)) + float(shape.get("rise", 0.0)) * 0.6
	for i in int(ceilf(_share(fire, SMOKE_FULL) * thin)):
		if puffs.size() >= MAX_SMOKE:
			return
		var spot := Vector3(rect.position.x + (0.2 + 0.6 * _roll(fire, i, 7)) * rect.size.x, top, rect.position.y + (0.2 + 0.6 * _roll(fire, i, 8)) * rect.size.y)
		puffs.append([Transform3D(Basis.IDENTITY, spot),
			Color(_roll(fire, i, 9), _roll(fire, i, 10), 3.0 + 5.0 * heat, (0.9 + 1.3 * heat) * maxf(1.0, base * 0.8))])


func _light(fires: Array) -> void:
	var count := mini(MAX_LIGHTS, fires.size())
	while lights.size() > count:
		lights.pop_back().queue_free()
	while lights.size() < count:
		var light := OmniLight3D.new()
		light.light_color = Color("ff9a45")
		light.shadow_enabled = false
		light.distance_fade_enabled = true
		light.distance_fade_begin = 60.0
		light.distance_fade_length = 20.0
		add_child(light)
		lights.append(light)
	for i in count:
		var fire: Dictionary = fires[i]
		var heat := float(fire.heat) / 1000.0
		var center := Vector2(fire.rect.position) + Vector2(fire.rect.size) / 2.0
		lights[i].position = Vector3(center.x, Grid.floor_height() * 1.6, center.y)
		lights[i].omni_range = 6.0 + 9.0 * heat
		lights[i].light_energy = 1.0 + 3.0 * heat
		lights[i].set_meta("energy", lights[i].light_energy)
	set_process(true) # só com fogo na tela: o tremor das (até três) luzes


func _process(_delta: float) -> void:
	var t := Time.get_ticks_msec() / 1000.0
	for i in lights.size():
		lights[i].light_energy = float(lights[i].get_meta("energy", 1.0)) * (0.88 + 0.08 * sin(t * 9.0 + i * 2.1) + 0.06 * sin(t * 23.0 + i))


# ---------------------------------------------------------------- fuligem

## A marca do fogo no prédio que ainda não foi consertado (e no que arde agora): manchas na parede e no telhado, tantas quanto o estrago.
func _rebuild_soot() -> void:
	var burnt := {}
	if store != null and store.kind == "City":
		for id in store.building_states:
			var pm := int(store.building_states[id].get("burnt", 0))
			if pm > 0:
				burnt[id] = pm
		for fire in store.fires.values():
			if int(fire.building_id) >= 0:
				burnt[int(fire.building_id)] = maxi(int(fire.burnt), int(burnt.get(int(fire.building_id), 0)))
	var open := {}
	for fire in store.fires.values() if store != null and store.kind == "City" else []:
		if int(fire.building_id) < 0:
			open[int(fire.id)] = int(fire.burnt)
	var key := hash([burnt, open, store.kind if store != null else ""])
	if key == _soot_key:
		return
	_soot_key = key
	_burnt = burnt
	var marks: Array = []
	for fire in store.fires.values() if store != null and store.kind == "City" else []:
		if int(fire.building_id) < 0:
			_ash(fire, marks)
	for id in burnt:
		var info = store.buildings.get(int(id))
		if info != null and not info.footprint.is_empty() and info.get("work", {}).is_empty():
			_char(int(id), _shape_of(info), float(burnt[id]) / 1000.0, marks)
	if marks.is_empty():
		if soot != null:
			soot.visible = false
			soot.multimesh.instance_count = 0
		return
	if soot == null:
		soot = _multi("Soot", SOOT_CODE, 0)
	_fill(soot, marks, MAX_SOOT)


static func _char(id: int, shape: Dictionary, damage: float, marks: Array) -> void:
	var who := {"id": id}
	var i := 0
	for edge in shape.edges:
		i += 1
		if _roll(who, i, 11) > 0.12 + damage * 1.1:
			continue
		var out: Vector3 = edge[1]
		var size := 0.9 + 0.9 * _roll(who, i, 12) * (0.5 + damage)
		var basis := Basis(Vector3(out.z, 0, -out.x) * size, Vector3.UP * size, out)
		marks.append([Transform3D(basis, edge[0] + out * 0.045 + Vector3(0, float(shape.height) * (0.45 + 0.4 * _roll(who, i, 13)) - size * 0.5, 0)), _seed(who, i)])
	for j in int(ceilf(damage * 16.0)):
		var on := _roof_point(shape, 0.08 + 0.84 * _roll(who, j, 14), 0.08 + 0.84 * _roll(who, j, 15))
		var size := 1.0 + 1.5 * _roll(who, j, 16) * (0.4 + damage)
		var normal: Vector3 = on.normal
		var right := Vector3.UP.cross(normal).normalized() if absf(normal.y) < 0.99 else Vector3.RIGHT
		var up := normal.cross(right)
		marks.append([Transform3D(Basis(right * size, up * size, normal), on.at + normal * 0.04 - up * size * 0.5), _seed(who, 100 + j)])


## A terra queimada debaixo da lavoura e da mata em chamas, em volta das mesmas manchas; cresce com o que já queimou.
static func _ash(fire: Dictionary, marks: Array) -> void:
	var rect: Rect2i = fire.rect
	for i in 5 + int(float(fire.burnt) / 100.0):
		var hot := i % 5
		var size := 1.6 + 2.2 * _roll(fire, i, 23) * (0.5 + float(fire.burnt) / 1000.0)
		var at := Vector3(rect.position.x + clampf(_roll(fire, hot, 21) + (_roll(fire, i, 24) - 0.5) * 0.4, 0.05, 0.95) * rect.size.x, 0.05,
			rect.position.y + clampf(_roll(fire, hot, 22) + (_roll(fire, i, 25) - 0.5) * 0.4, 0.05, 0.95) * rect.size.y)
		marks.append([Transform3D(Basis(Vector3.RIGHT * size, Vector3.FORWARD * size, Vector3.UP), at + Vector3.BACK * size * 0.5), _seed(fire, i)])


static func _seed(who: Dictionary, i: int) -> Color:
	return Color(_roll(who, i, 17), _roll(who, i, 18), 0, 0)


# ---------------------------------------------------------------- forma do prédio

## A casca desenhada pelo renderizador de prédios: altura da parede, água do telhado e as arestas de fora ([centro no chão, para fora]).
func _shape_of(info: Dictionary) -> Dictionary:
	var cells := {}
	var lo := Vector2i(1 << 20, 1 << 20)
	var hi := Vector2i(-(1 << 20), -(1 << 20))
	for entry in info.footprint:
		var cell: Vector2i = info.cell + entry.cell
		cells[cell] = true
		lo = Vector2i(mini(lo.x, cell.x), mini(lo.y, cell.y))
		hi = Vector2i(maxi(hi.x, cell.x), maxi(hi.y, cell.y))
	var edges: Array = []
	for cell in cells:
		for dir in DIRS:
			if not cells.has(cell + dir):
				var out := Vector3(dir.x, 0, dir.y)
				edges.append([Grid.to_world(cell) + out * 0.5, out])
	var span := hi - lo + Vector2i.ONE
	var made := {} # planta recortada: um telhado por célula, quase liso
	if cells.size() == span.x * span.y:
		made = Buildings.made_of(info, Dress.body_of(store.building_states.get(int(info.id), {})), span)
	var top := maxi(1, int(info.get("floors", 1))) * Grid.floor_height()
	return {"height": float(made.get("wall_top", top)), "rise": float(made.get("rise", 0.0)), "made": made, "edges": edges, "lo": Vector2(lo), "span": Vector2(span)}


## Ponto da face de cima do telhado em u, v de 0 a 1, com a normal dela: o telhado de verdade da casa (`house_forms.gd`, #540).
static func _roof_point(shape: Dictionary, u: float, v: float) -> Dictionary:
	var at: Vector2 = Vector2(u, v) * shape.span
	var y := _roof_height(shape, at)
	var step := 0.05
	var normal := Vector3(y - _roof_height(shape, at + Vector2(step, 0)), step, y - _roof_height(shape, at + Vector2(0, step))).normalized()
	return {"at": Vector3(shape.lo.x + at.x, y, shape.lo.y + at.y), "normal": normal}


## `at` = medida a partir do canto da planta. A malha gira −90° quando a cumeeira anda em z: o vão vira −x (como em `building_renderer._roof_y`).
static func _roof_height(shape: Dictionary, at: Vector2) -> float:
	var made: Dictionary = shape.made
	if made.is_empty():
		return shape.height
	var from: Vector2 = at - shape.span / 2.0
	var up := Forms.roof_at(made, from.x, from.y) if made.axis_x else Forms.roof_at(made, from.y, -from.x)
	return float(shape.height) + up + float(made.thick) * (0.5 if made.form == "flat" else 1.0)


# ---------------------------------------------------------------- malhas

## Um quadrado de lado 1 com a base em y=0 (UV2.y = altura, para o balanço da ponta).
static func _quad() -> ArrayMesh:
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = PackedVector3Array([Vector3(-0.5, 0, 0), Vector3(0.5, 0, 0), Vector3(0.5, 1, 0), Vector3(-0.5, 1, 0)])
	arrays[Mesh.ARRAY_NORMAL] = PackedVector3Array([Vector3.BACK, Vector3.BACK, Vector3.BACK, Vector3.BACK])
	arrays[Mesh.ARRAY_TEX_UV] = PackedVector2Array([Vector2(0, 1), Vector2(1, 1), Vector2(1, 0), Vector2(0, 0)])
	arrays[Mesh.ARRAY_TEX_UV2] = PackedVector2Array([Vector2(0, 0), Vector2(1, 0), Vector2(1, 1), Vector2(0, 1)])
	arrays[Mesh.ARRAY_INDEX] = PackedInt32Array([0, 1, 2, 0, 2, 3])
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh


func _multi(node_name: String, code: String, priority: int) -> MultiMeshInstance3D:
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.use_custom_data = true
	multi.mesh = _quad()
	var shader := Shader.new()
	shader.code = code
	var material := ShaderMaterial.new()
	material.shader = shader
	material.render_priority = priority
	var instance := MultiMeshInstance3D.new()
	instance.name = node_name
	instance.multimesh = multi
	instance.material_override = material
	instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	instance.extra_cull_margin = 10.0 # o shader leva a chama e a fumaça para fora da caixa das instâncias
	add_child(instance)
	return instance


static func _fill(node: MultiMeshInstance3D, items: Array, cap: int) -> void:
	var count := mini(items.size(), cap)
	node.multimesh.instance_count = count
	for i in count:
		node.multimesh.set_instance_transform(i, items[i][0])
		node.multimesh.set_instance_custom_data(i, items[i][1])
	node.visible = count > 0
