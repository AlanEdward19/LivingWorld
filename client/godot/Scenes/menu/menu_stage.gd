extends Node3D
## #575: um lugar montado para o fundo do título, com os mesmos renderizadores do jogo: terreno, água e árvores (`terrain_renderer.gd`),
## ruas e lotes (`ground_renderer.gd`) e prédios (`building_renderer.gd`). Só desenho: nada aqui fala com o servidor.

const WorldStore := preload("res://Store/world_store.gd")
const Village := preload("res://Scenes/menu/menu_village.gd")
const TerrainRenderer := preload("res://Scenes/render/terrain_renderer.gd")
const GroundRenderer := preload("res://Scenes/render/ground_renderer.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")

const SHADE_ROOM := 6.0 ## células além do raio da vila em que a copa ainda faz sombra

var place: Dictionary = {} ## o que está desenhado (menu_village.gd)
var store = WorldStore.new()
var terrain: TerrainRenderer
var ground: GroundRenderer
var buildings: BuildingRenderer


func _init(p_place: Dictionary) -> void:
	place = p_place
	terrain = TerrainRenderer.new()
	ground = GroundRenderer.new()
	buildings = BuildingRenderer.new()
	for part: Node3D in [terrain, ground, buildings]:
		part.visible = false
		add_child(part)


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


var _built := 0 ## partes da montagem já feitas (`_step`)


## Uma parte da montagem por chamada (uma por quadro): nenhuma prende a tela.
func _step() -> void:
	match _built:
		0:
			terrain.clear_zones = place.clear + Village.clearing(place.focus, place.reach)
		1:
			terrain.rebuild(store)
		2:
			buildings.rebuild(store, focus())
		3:
			ground.rebuild()
		4:
			if not _mounted():
				return
			_trim_woods()
		5:
			_trim_smoke()
	_built += 1


## A mata do fundo é fixa: a árvore que a zona limpa escondeu (tamanho zero) sai de vez e a placa não a calcula mais. E a sombra é o que
## mais pesa: só projeta o que se vê projetar, os prédios e a copa perto da vila. O chão é plano, tronco e pedra somem debaixo da copa e
## do telhado, e a sombra da mata longe cai dentro da névoa.
func _trim_woods() -> void:
	for node: GeometryInstance3D in terrain.find_children("*", "GeometryInstance3D", true, false):
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	for name in ["Crowns", "Trunks", "Rocks"]:
		for woods: MultiMeshInstance3D in terrain.find_children(name, "MultiMeshInstance3D", true, false):
			var shown: Array[int] = []
			var near: Array[int] = []
			for i in woods.multimesh.instance_count:
				var at := woods.multimesh.get_instance_transform(i)
				if at.basis.y.length() < 0.01:
					continue
				shown.append(i)
				if Vector2(at.origin.x, at.origin.z).distance_to(Vector2(focus().x, focus().z)) < float(place.reach) + SHADE_ROOM:
					near.append(i)
			if name == "Crowns":
				var shade := MultiMeshInstance3D.new()
				shade.name = "CrownShade"
				shade.multimesh = _picked(woods.multimesh, near)
				shade.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
				woods.add_sibling(shade)
			woods.multimesh = _picked(woods.multimesh, shown)
			if name == "Trunks":
				woods.multimesh.mesh = woods.multimesh.mesh.duplicate()
				woods.multimesh.mesh.radial_segments = 6


static func _picked(from: MultiMesh, ids: Array[int]) -> MultiMesh:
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


## Sem fumaça de chaminé: mal se vê de longe, atrás dos botões, e custava 10% do quadro do título em partículas translúcidas.
func _trim_smoke() -> void:
	for smoke in buildings.find_children("*", "GPUParticles3D", true, false):
		smoke.queue_free()


## Mostra mais uma parte por chamada; true quando tudo está à vista. O 1º desenho de cada uma compila os shaders dela.
func reveal() -> bool:
	for part: Node3D in [terrain, ground, buildings]:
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
	return _built > 5


func _process(delta: float) -> void:
	if _built <= 5 and not place.is_empty():
		_step()
	ground.step(delta)
