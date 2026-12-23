extends Node3D
## #575: um lugar montado para o fundo do título, com os mesmos renderizadores do jogo: terreno, água e árvores (`terrain_renderer.gd`),
## ruas e lotes (`ground_renderer.gd`) e prédios (`building_renderer.gd`). Só desenho: nada aqui fala com o servidor.

const WorldStore := preload("res://Store/world_store.gd")
const Village := preload("res://Scenes/menu/menu_village.gd")
const TerrainRenderer := preload("res://Scenes/render/terrain_renderer.gd")
const GroundRenderer := preload("res://Scenes/render/ground_renderer.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")

var place: Dictionary = {} ## o que está desenhado (menu_village.gd)
var store = WorldStore.new()
var terrain: TerrainRenderer
var ground: GroundRenderer
var buildings: BuildingRenderer


func _init(p_place: Dictionary) -> void:
	place = p_place
	terrain = TerrainRenderer.new()
	add_child(terrain)
	ground = GroundRenderer.new()
	add_child(ground)
	buildings = BuildingRenderer.new()
	add_child(buildings)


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
	terrain.clear_zones = place.clear + Village.clearing(place.focus, place.reach)
	terrain.rebuild(store)
	buildings.rebuild(store, focus())
	ground.rebuild()


func focus() -> Vector3:
	var at: Vector2 = place.get("focus", Vector2.ZERO)
	return Vector3(at.x + 0.5, 0.0, at.y + 0.5)


## Termina a montagem já (o primeiro lugar do menu: o 1º quadro mostra a vila inteira, não casas aparecendo). O terreno monta em
## segundo plano enquanto os prédios saem aqui.
func finish() -> void:
	while buildings.pending_count() > 0:
		buildings.step(1000.0)
	while not settled():
		buildings.batches.flush(1000.0)
		terrain._process(0.0)
		OS.delay_usec(200)


## Tudo montado (o terreno e os lotes de prédio montam em segundo plano)?
func settled() -> bool:
	return not terrain.building() and buildings.pending_count() == 0 and buildings.batches.pending() == 0


func _process(delta: float) -> void:
	ground.step(delta)
