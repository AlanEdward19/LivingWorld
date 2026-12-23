extends Node3D
## #575: um lugar montado para o fundo do título, com os mesmos renderizadores do jogo: terreno, água e árvores (`terrain_renderer.gd`),
## ruas e lotes (`ground_renderer.gd`) e prédios (`building_renderer.gd`). Só desenho: nada aqui fala com o servidor.

const WorldStore := preload("res://Store/world_store.gd")
const Village := preload("res://Scenes/menu/menu_village.gd")
const TerrainRenderer := preload("res://Scenes/render/terrain_renderer.gd")
const GroundRenderer := preload("res://Scenes/render/ground_renderer.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const SkyBackdrop := preload("res://Scenes/render/sky_backdrop.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Grid := preload("res://Scenes/grid.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const People := preload("res://Scenes/menu/menu_people.gd")
const Trees := preload("res://Scenes/menu/menu_trees.gd")
const Front := preload("res://Scenes/menu/menu_front.gd")
const Warm := preload("res://Scenes/menu/menu_warm.gd")
const ShapeValidator := preload("res://Contract/shape_validator.gd")

const SHADE_REACH := 0.7 ## só a copa dentro desta fração do raio da vila faz sombra: com o sol baixo, a da mata cobriria a vila inteira
const HEARTHS := 7 ## chaminés com fumaça: as mais perto da câmera
const LAST := 7 ## a última parte da montagem

var place: Dictionary = {} ## o que está desenhado (menu_village.gd)
var store = WorldStore.new()
var terrain: TerrainRenderer
var ground: GroundRenderer
var buildings: BuildingRenderer
var people: People
var front: Front ## o primeiro plano: capim e cerca perto da câmera
var lens: Camera3D ## a câmera do fundo: o aquecimento dos programas de desenho aparece diante dela (atrás da imagem parada)
var land: Array = [] ## o chão além da janela, para o céu do fundo ([cores da borda, retângulo], `sky_backdrop.set_land`)
var season: Array = []


func _init(p_place: Dictionary) -> void:
	place = p_place
	terrain = TerrainRenderer.new()
	ground = GroundRenderer.new()
	buildings = BuildingRenderer.new()
	if not place.is_empty():
		people = People.new(place)
		front = Front.new()
	terrain.land_drawn.connect(func(edge: Dictionary, rect: Rect2) -> void: land = [edge, rect])
	terrain.season_drawn.connect(func(tint: Array) -> void: season = tint)
	for part in parts():
		part.visible = false
		add_child(part)


func parts() -> Array:
	return [terrain, ground, buildings, front, people].filter(func(n) -> bool: return n != null)


func _ready() -> void:
	if place.is_empty():
		return
	store.kind = "City"
	store.map_size = place.map_size
	store.terrain = place.terrain
	store.rivers = place.rivers
	store.roads = place.roads
	store.city = place.city
	store.buildings = place.buildings
	store.building_states = place.building_states
	store.climate = place.climate
	if (place.city.get("bounds", Rect2i()) as Rect2i).has_area(): # o jogo não põe árvore dentro da cidade
		store.cities = {place.city.id: {"bounds": place.city.bounds}}
	ground.store = store
	buildings.glow.in_city = true


var _built := 0 ## partes da montagem já feitas (`_step`)


## Uma parte da montagem por chamada (uma por quadro): nenhuma prende a tela.
func _step() -> void:
	match _built:
		0:
			if _warming():
				return
			terrain.clear_zones = place.clear + Village.clearing(place.focus, place.reach, place.angle)
		1:
			terrain.rebuild(store)
		2:
			buildings.rebuild(store, focus())
		3:
			ground.rebuild()
		4:
			if not _mounted():
				return
			_dress_woods()
		5:
			_gather_smoke()
		6:
			if people.add_one():
				return
		7:
			front.build(place)
	_built += 1


var _warm: Warm


## Um tipo de material por quadro antes da montagem (só na primeira da sessão).
func _warming() -> bool:
	if lens == null or FrameCost.unbounded_slices:
		return false
	if _warm == null:
		_warm = Warm.new(buildings, ground)
		_warm.position = Vector3(0, 0, -4)
		lens.add_child(_warm)
	if _warm.step():
		return true
	_warm.queue_free()
	return false


func _exit_tree() -> void:
	if _warm != null and is_instance_valid(_warm):
		_warm.queue_free()


## A mata do fundo é fixa: a árvore que a campina tirou (tamanho zero) sai de vez e a placa não a calcula mais. A copa ganha o contorno do
## fundo (`menu_trees.gd`). E a sombra é o que mais pesa: só projetam os prédios, a gente e a copa dentro da vila.
func _dress_woods() -> void:
	for node: GeometryInstance3D in terrain.find_children("*", "GeometryInstance3D", true, false):
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	for name in ["Crowns", "Trunks", "Rocks"]:
		for woods: MultiMeshInstance3D in terrain.find_children(name, "MultiMeshInstance3D", true, false):
			var shown: Array[int] = []
			for i in woods.multimesh.instance_count:
				if woods.multimesh.get_instance_transform(i).basis.y.length() >= 0.01:
					shown.append(i)
			if name == "Crowns":
				_split_crowns(woods, shown)
				continue
			woods.multimesh = _picked(woods.multimesh, shown)
			if name == "Trunks":
				woods.multimesh.mesh = woods.multimesh.mesh.duplicate()
				woods.multimesh.mesh.radial_segments = 6


## Cada copa na malha da espécie dela; as de dentro da vila, com sombra, num desenho à parte.
func _split_crowns(woods: MultiMeshInstance3D, shown: Array[int]) -> void:
	var groups := {"Firs": [], "Leaves": [], "Shade": []}
	for i in shown:
		var at := woods.multimesh.get_instance_transform(i).origin
		var cell := Grid.to_cell(at)
		groups["Firs" if Trees.is_conifer(cell) else "Leaves"].append(i)
		if Vector2(at.x - focus().x, at.z - focus().z).length() < float(place.reach) * SHADE_REACH:
			groups.Shade.append(i)
	for name: String in groups:
		if groups[name].is_empty():
			continue
		var node := MultiMeshInstance3D.new()
		node.name = name
		node.multimesh = _picked(woods.multimesh, groups[name])
		if name != "Shade":
			node.multimesh.mesh = Trees.conifer() if name == "Firs" else Trees.broadleaf()
		node.material_override = woods.material_override
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY if name == "Shade" else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		woods.add_sibling(node)
	woods.queue_free()


static func _picked(from: MultiMesh, ids: Array) -> MultiMesh:
	var out := MultiMesh.new()
	out.transform_format = MultiMesh.TRANSFORM_3D
	out.use_colors = from.use_colors
	out.mesh = from.mesh
	out.instance_count = ids.size()
	for i in ids.size():
		out.set_instance_transform(i, from.get_instance_transform(ids[i]))
		if from.use_colors:
			out.set_instance_color(i, from.get_instance_color(ids[i]))
	return out


## A fumaça das chaminés mais perto da câmera, num sistema de partículas só (o jogo tem um por quadrado da cidade), já no ar ao abrir.
func _gather_smoke() -> void:
	var tops: Array[Vector3] = []
	for smoke in buildings.find_children("*", "GPUParticles3D", true, false):
		tops.append_array(Array(smoke.get_meta("chimneys", PackedVector3Array())))
		smoke.queue_free()
	if tops.is_empty():
		return
	var eye := focus() + Basis(Vector3.UP, place.angle) * Village.eye(place.reach)
	tops.sort_custom(func(a: Vector3, b: Vector3) -> bool: return a.distance_squared_to(eye) < b.distance_squared_to(eye))
	var hearths := BuildingRenderer._smoke_at(PackedVector3Array(tops.slice(0, HEARTHS)))
	hearths.name = "Hearths"
	var puffs := hearths.process_material as ParticleProcessMaterial # é deste sistema (`_smoke_at` o duplica): de perto a bolinha vira pluma
	puffs.scale_min = 1.1
	puffs.scale_max = 2.2
	puffs.color = Color(0.86, 0.72, 0.74, 0.4)
	hearths.preprocess = hearths.lifetime
	hearths.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	buildings.add_child(hearths)


## Mostra mais uma parte por chamada; true quando tudo está à vista. O 1º desenho de cada uma compila os shaders dela.
func reveal() -> bool:
	for part: Node3D in parts():
		if not part.visible:
			part.visible = true
			return false
	return true


func focus() -> Vector3:
	var at: Vector2 = place.get("focus", Vector2.ZERO)
	return Vector3(at.x + 0.5, 0.0, at.y + 0.5)


## Termina a montagem já (testes, sem fatias): o jogo monta uma parte por quadro em `_process`.
func finish() -> void:
	while not settled():
		_step()
		buildings.step(1000.0)
		buildings.batches.flush(1000.0)
		terrain._process(0.0)


func _mounted() -> bool:
	return not terrain.building() and buildings.pending_count() == 0 and buildings.batches.pending() == 0


## Tudo montado e pronto para aparecer?
func settled() -> bool:
	return _built > LAST


func _process(delta: float) -> void:
	if place.is_empty():
		return
	if not settled():
		_step()
	elif visible:
		people.step(minf(delta, 0.1))
	ground.step(delta)
