extends Node3D
## #210/#869: o incêndio que o motor diz (`livingState.fires`: o que queima, onde, a força das chamas) e o que ele deixou no prédio (`burntPm` do estado
## do prédio). Chamas, fumaça e fuligem são três MultiMesh: uma chamada de desenho cada, animadas no shader (nenhum script por quadro), com teto fixo
## (`MAX_FLAMES`, `MAX_SMOKE`, `MAX_SOOT`); a luz é de no máximo `MAX_LIGHTS` focos, sem sombra. Sem fogo e sem estrago nada disso existe: os nós
## nascem no primeiro foco e somem com o último.

const Grid := preload("res://Scenes/grid.gd")
const Dress := preload("res://Scenes/render/building_dress.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const PartyWalls := preload("res://Scenes/render/party_walls.gd")
const Look := preload("res://Scenes/render/weather_look.gd")
const Shaders := preload("res://Scenes/render/fire_shaders.gd")

const MAX_FLAMES := 320
const MAX_SMOKE := 220
const MAX_SOOT := 600
const MAX_LIGHTS := 3
const MAX_PANES := 96 ## #869: vidros acesos e manchas de claridade no chão da rua (dois por janela)
const FLAMES_FULL := 26.0 ## chamas de um foco no auge
const SMOKE_FULL := 14.0
const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]

var store
var flames: MultiMeshInstance3D
var smoke: MultiMeshInstance3D
var soot: MultiMeshInstance3D
var panes: MultiMeshInstance3D ## #869: o clarão do cômodo em chamas nas janelas e no chão da rua em frente
var building_nodes: Callable = Callable() ## id do prédio -> o nó dele (para achar as janelas)
const LOTS: Array[String] = ["flames", "smoke", "panes", "soot"]
var veil_at: Callable = Callable() ## #1338: (prédio, ponto, é vidro aceso?) -> quanto do prédio se vê ali (1 = opaco)
var opacity := {} ## a opacidade posta em cada peça de cada lote, na ordem de `drawn`
var covered := -1 ## #869: a casa aberta em foco: o fogo dela é o de dentro (`house_fire.gd`)
var _dark := 0.0
var drawn := {} ## o que foi para cada lote ([[Transform3D, Color]]): o teste mede a geometria daqui
var lights: Array[OmniLight3D] = []
var _burnt: Dictionary = {} ## prédio -> milésimos com fuligem desenhada
var _soot_key := 0


func _init() -> void:
	set_process(false)


## Os focos e o estrago mudaram (delta ou retrato): refaz só o que mudou.
func rebuild() -> void:
	_rebuild_fires()
	_rebuild_soot()


## #308: o chão mudou de altura: as chamas, a marca na parede e a cinza vão com ele.
func relift() -> void:
	_soot_key = 0
	if store != null:
		rebuild()


## #1338: este prédio ficou translúcido, foi recortado ou voltou: o que o fogo pôs nele acompanha (só a opacidade, sem redesenhar).
func veil(id: int) -> void:
	if _burnt.has(id):
		for key: String in LOTS:
			_veil(key, id)


## A opacidade de cada peça do lote (de um prédio só, ou de todos): a do pedaço do prédio em que ela está.
func _veil(key: String, only := -1) -> void:
	var lot: MultiMeshInstance3D = get(key)
	var marks: Array = drawn.get(key, [])
	if lot == null or marks.is_empty():
		opacity.erase(key)
		return
	var shown: PackedFloat32Array = opacity.get(key, PackedFloat32Array())
	shown.resize(lot.multimesh.instance_count)
	for i in shown.size():
		var id := int(marks[i][2])
		if only >= 0 and id != only:
			continue
		shown[i] = veil_at.call(id, (marks[i][0] as Transform3D).origin, key == "panes") if id >= 0 and veil_at.is_valid() else 1.0
		lot.multimesh.set_instance_color(i, Color(1, 1, 1, shown[i]))
	opacity[key] = shown


## #869: a casa aberta mostra o fogo por dentro; aqui ele some (volta igual ao sair).
func cover(id: int) -> void:
	if id != covered:
		covered = id
		_soot_key = 0
		if store != null:
			rebuild()


## #869: 0 de dia, 1 de noite: de dia o clarão quase não se vê na rua.
func set_daylight(light: float) -> void:
	_dark = clampf(1.0 - light, 0.0, 1.0)
	if panes != null:
		(panes.material_override as ShaderMaterial).set_shader_parameter("dark", _dark)


## Estado novo de prédio: a fuligem só é refeita se algum deles tem (ou tinha) marca de fogo.
func scorch(ids: Array) -> void:
	for id in ids:
		if _burnt.has(id) or int(store.building_states.get(id, {}).get("burnt", 0)) > 0:
			_rebuild_soot()
			return


func _rebuild_fires() -> void:
	var fires: Array = store.fires.values().filter(func(fire): return covered < 0 or int(fire.building_id) != covered) if store != null and store.kind != "Interior" else []
	if fires.is_empty():
		for node in [flames, smoke, panes]:
			if node != null:
				node.visible = false
				node.multimesh.instance_count = 0
		drawn.erase("flames")
		drawn.erase("smoke")
		drawn.erase("panes")
		for light in lights:
			light.queue_free()
		lights.clear()
		set_process(false)
		return
	if flames == null:
		flames = _lot("Flames", Shaders.FLAME_CODE, 1)
		smoke = _lot("Smoke", Shaders.SMOKE_CODE, 2)
		panes = _lot("Panes", Shaders.PANE_CODE, 1)
		set_daylight(1.0 - _dark)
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
	drawn.flames = tongues
	drawn.smoke = puffs
	drawn.panes = _glows(fires)
	Shaders.fill(flames, tongues, MAX_FLAMES)
	Shaders.fill(smoke, puffs, MAX_SMOKE)
	Shaders.fill(panes, drawn.panes, MAX_PANES)
	for key in ["flames", "smoke", "panes"]:
		_veil(key)
	_light(fires)
	apply_wind(store.weather_at(fires[0].rect.position) if store.has_method("weather_at") else {})


func _lot(node_name: String, code: String, priority: int) -> MultiMeshInstance3D:
	var lot := Shaders.multi(node_name, code, priority, null, true)
	lot.extra_cull_margin = 10.0 # o shader levanta a fumaça e dobra a chama para fora da caixa do lote
	add_child(lot)
	return lot


## #869: as janelas da casa em chamas acesas por dentro, primeiro as do andar onde o fogo começou, e a claridade delas no chão em frente.
func _glows(fires: Array) -> Array:
	var out: Array = []
	if not building_nodes.is_valid():
		return out
	for fire in fires:
		if int(fire.building_id) < 0:
			continue
		var node = building_nodes.call(int(fire.building_id))
		if node == null or not is_instance_valid(node):
			continue
		var heat := clampf(float(fire.heat) / 1000.0, 0.0, 1.0)
		var seat_level := int(fire.get("seat", {}).get("level", 0))
		var number := 0
		for pane: Array in node.get_meta("panes", []):
			number += 1
			var far := absi(int(pane[3]) - seat_level)
			var force := clampf(heat * 1.7 - far * 0.45 - _roll(fire, number, 31) * (1.0 - heat) * 0.7, 0.0, 1.0)
			if force < 0.08:
				continue
			if out.size() + 2 > MAX_PANES:
				return out
			var face: Vector3 = pane[1]
			var along := Vector3(face.z, 0, -face.x)
			var size: float = pane[2]
			var at: Vector3 = pane[0]
			var seed_x := _roll(fire, number, 32)
			var seed_y := _roll(fire, number, 33)
			out.append([Transform3D(Basis(along * size * 0.96, Vector3.UP * size * 0.96, face), at + face * 0.035 - Vector3.UP * size * 0.48), Color(seed_x, seed_y, 0.0, force), int(fire.building_id)])
			if int(pane[3]) == 0: # só a do térreo clareia o chão em frente
				var reach := 1.6 + 2.2 * force
				var foot := Grid.on_ground(at + face * 0.03, 0.07)
				var ahead := Grid.on_ground(at + face * reach, 0.07) - foot # deitada na rua em frente, na encosta também
				out.append([Transform3D(Basis(along * size * 2.4, ahead, Vector3.UP), foot), Color(seed_x, seed_y, 1.0, force), int(fire.building_id)])
	return out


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
		if shape.is_empty():
			at.y = Grid.lift_at(at.x, at.z)
		else:
			if _roll(fire, i, 3) < clampf((heat - 0.15) * 1.6, 0.0, 0.75):
				at = _roof_point(shape, 0.12 + u * 0.76, 0.12 + v * 0.76).at - Vector3(0, 0.12, 0)
			else:
				var edge: Array = shape.edges[int(u * shape.edges.size()) % shape.edges.size()]
				at = edge[0] + edge[1] * 0.3 + Vector3(0, float(shape.height) * (0.25 + 0.55 * v), 0)
		var tall := base * (0.55 + heat * 1.35) * (0.7 + 0.6 * _roll(fire, i, 4))
		tongues.append([Transform3D(Basis.from_scale(Vector3(tall * 0.95, tall, 1.0)), at), Color(_roll(fire, i, 5), _roll(fire, i, 6), 0, 0), int(fire.building_id)])
	var top := float(shape.get("height", 0.4 * base)) + float(shape.get("rise", 0.0)) * 0.6
	for i in int(ceilf(_share(fire, SMOKE_FULL) * thin)):
		if puffs.size() >= MAX_SMOKE:
			return
		var spot := Vector3(rect.position.x + (0.2 + 0.6 * _roll(fire, i, 7)) * rect.size.x, 0.0, rect.position.y + (0.2 + 0.6 * _roll(fire, i, 8)) * rect.size.y)
		spot.y = top + (Grid.lift_at(spot.x, spot.z) if shape.is_empty() else float(shape.level))
		puffs.append([Transform3D(Basis.IDENTITY, spot),
			Color(_roll(fire, i, 9), _roll(fire, i, 10), 3.0 + 5.0 * heat, (0.9 + 1.3 * heat) * maxf(1.0, base * 0.8)), int(fire.building_id)])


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
		lights[i].position = Grid.on_ground(Vector3(center.x, 0.0, center.y), Grid.floor_height() * 1.6)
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
		if int(id) != covered and info != null and not info.footprint.is_empty() and info.get("work", {}).is_empty():
			_char(int(id), _shape_of(info), float(burnt[id]) / 1000.0, marks)
	if marks.is_empty():
		drawn.erase("soot")
		if soot != null:
			soot.visible = false
			soot.multimesh.instance_count = 0
		return
	if soot == null:
		soot = _lot("Soot", Shaders.SOOT_CODE, 0)
	drawn.soot = marks
	Shaders.fill(soot, marks, MAX_SOOT)
	_veil("soot")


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
		marks.append([Transform3D(basis, edge[0] + out * 0.045 + Vector3(0, float(shape.height) * (0.45 + 0.4 * _roll(who, i, 13)) - size * 0.5, 0)), _seed(who, i), id])
	for j in int(ceilf(damage * 16.0)):
		var on := _roof_point(shape, 0.08 + 0.84 * _roll(who, j, 14), 0.08 + 0.84 * _roll(who, j, 15))
		var size := 1.0 + 1.5 * _roll(who, j, 16) * (0.4 + damage)
		var normal: Vector3 = on.normal
		var right := Vector3.UP.cross(normal).normalized() if absf(normal.y) < 0.99 else Vector3.RIGHT
		var up := normal.cross(right)
		marks.append([Transform3D(Basis(right * size, up * size, normal), on.at + normal * 0.04 - up * size * 0.5), _seed(who, 100 + j), id])


## A terra queimada debaixo da lavoura e da mata em chamas, em volta das mesmas manchas; cresce com o que já queimou.
static func _ash(fire: Dictionary, marks: Array) -> void:
	var rect: Rect2i = fire.rect
	for i in 5 + int(float(fire.burnt) / 100.0):
		var hot := i % 5
		var size := 1.6 + 2.2 * _roll(fire, i, 23) * (0.5 + float(fire.burnt) / 1000.0)
		var at := Vector3(rect.position.x + clampf(_roll(fire, hot, 21) + (_roll(fire, i, 24) - 0.5) * 0.4, 0.05, 0.95) * rect.size.x, 0.05,
			rect.position.y + clampf(_roll(fire, hot, 22) + (_roll(fire, i, 25) - 0.5) * 0.4, 0.05, 0.95) * rect.size.y)
		var flat := Basis(Vector3.RIGHT * size, Vector3.FORWARD * size, Vector3.UP)
		marks.append([Transform3D(Grid.laid(flat, at), Grid.on_ground(at, at.y) + Grid.laid(Basis.from_scale(Vector3.ONE * size), at).z * 0.5), _seed(fire, i), -1])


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
	var level := PartyWalls.level_of(info) # #308: o patamar do lote: a parede, o telhado e a fumaça sobem com ele
	var edges: Array = []
	for cell in cells:
		for dir in DIRS:
			if not cells.has(cell + dir):
				var out := Vector3(dir.x, 0, dir.y)
				edges.append([Grid.flat(cell, level) + out * 0.5, out])
	var span := hi - lo + Vector2i.ONE
	var made := {} # planta recortada: um telhado por célula, quase liso
	if cells.size() == span.x * span.y:
		made = PartyWalls.made_of(info, Dress.body_of(store.building_states.get(int(info.id), {})), span)
	var top := maxi(1, int(info.get("floors", 1))) * Grid.floor_height()
	return {"height": float(made.get("wall_top", top)), "rise": float(made.get("rise", 0.0)), "level": level, "made": made, "edges": edges, "lo": Vector2(lo), "span": Vector2(span)}


## Ponto da face de cima do telhado em u, v de 0 a 1, com a normal dela: o telhado de verdade da casa (`house_forms.gd`, #540).
static func _roof_point(shape: Dictionary, u: float, v: float) -> Dictionary:
	var at: Vector2 = Vector2(u, v) * shape.span
	var y := _roof_height(shape, at)
	var step := 0.05
	var normal := Vector3(y - _roof_height(shape, at + Vector2(step, 0)), step, y - _roof_height(shape, at + Vector2(0, step))).normalized()
	return {"at": Vector3(shape.lo.x + at.x, y + float(shape.get("level", 0.0)), shape.lo.y + at.y), "normal": normal}


## `at` = medida a partir do canto da planta. A malha gira −90° quando a cumeeira anda em z: o vão vira −x (como em `building_renderer._roof_y`).
static func _roof_height(shape: Dictionary, at: Vector2) -> float:
	var made: Dictionary = shape.made
	if made.is_empty():
		return shape.height
	var from: Vector2 = at - shape.span / 2.0
	var up := Forms.roof_at(made, from.x, from.y) if made.axis_x else Forms.roof_at(made, from.y, -from.x)
	return float(shape.height) + up + float(made.thick) * (0.5 if made.form == "flat" else 1.0)
