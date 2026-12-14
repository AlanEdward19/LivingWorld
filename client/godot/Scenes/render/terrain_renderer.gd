extends Node3D
## Terreno (#450: superfície contínua, `terrain_surface.gd`), água (#451: `water_renderer.gd`) e a vegetação (Scenery). Rua e lote não são terreno: o chão da cidade que
## o motor expõe (camada `Roads`, `lot` do prédio) é desenhado por cima, em `ground_renderer.gd` (AD-177).

const Grid := preload("res://Scenes/grid.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Surface := preload("res://Scenes/render/terrain_surface.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")

const TERRAIN_COLORS: Array[Color] = [
	Color("6aa84f"), Color("c9b777"), Color("7a8a5a"), Color("8a8f98"), Color("4a7fa8"), Color("a67c52"),
]

var store
var terrain_root: Node3D
var scenery
var ground_mesh: MeshInstance3D ## #450: uma malha só para o chão inteiro (um draw call)
var ground_material: ShaderMaterial ## a estação muda só os uniformes daqui: a malha fica
var water ## #451: a água contínua (`water_renderer.gd`)
var _surface: Dictionary = {} ## o que `Surface.build` devolveu (cores de base por canto; testável)
var tint: Array = [Vector3.ONE, Vector3.ZERO] ## testável: a estação de agora como [escala, deslocamento] da cor
var _season_key := "-"


var _drawn_signature := "" ## #249: o que o chão desenhado representa (terreno, rios, tamanho, cidades); igual = nada a refazer


func rebuild(p_store) -> void:
	store = p_store
	var rects_now: Array = []
	for id in store.cities:
		rects_now.append(store.cities[id].bounds)
	var signature := "%d|%s|%d|%d|%d" % [store.terrain_rev, store.map_size, rects_now.hash(), store.terrain.size(), store.rivers.size()]
	if terrain_root != null and signature == _drawn_signature:
		return # troca de escopo (mundo, cidade, reenvio do canal): o terreno é o mesmo, fica como está
	_drawn_signature = signature
	if terrain_root != null:
		if terrain_root.is_inside_tree():
			terrain_root.queue_free()
		else:
			terrain_root.free()
		terrain_root = null
	if store.terrain.is_empty():
		return
	terrain_root = Node3D.new()
	terrain_root.name = "Terrain"
	add_child(terrain_root)
	_season_key = "-"
	var data := Surface.build(store.terrain, store.rivers, TERRAIN_COLORS)
	_surface = data
	ground_material = Surface.material()
	ground_mesh = MeshInstance3D.new()
	ground_mesh.name = "Ground"
	ground_mesh.mesh = Surface.mesh_of(data)
	ground_mesh.material_override = ground_material
	terrain_root.add_child(ground_mesh)
	water = Water.new()
	water.name = "WaterRenderer"
	terrain_root.add_child(water)
	water.rebuild(store.rivers)
	var picker := StaticBody3D.new()
	picker.set_meta("ground", true)
	var shape := CollisionShape3D.new()
	var box := BoxShape3D.new()
	box.size = Vector3(store.map_size.x, 0.3, store.map_size.y)
	shape.shape = box
	shape.position = Vector3(store.map_size.x / 2.0, -0.15, store.map_size.y / 2.0)
	picker.add_child(shape)
	terrain_root.add_child(picker)
	var rects: Array = []
	for id in store.cities:
		rects.append(store.cities[id].bounds)
	scenery = Scenery.new()
	scenery.name = "Scenery"
	terrain_root.add_child(scenery)
	scenery.trees_state = trees_state
	scenery.clear_zones = clear_zones
	scenery.build(store.terrain, store.rivers, rects)
	apply_season(store.climate)


## #243: as árvores cortadas, como o motor diz (`GET /world/trees`); o terreno refeito as reaplica.
var trees_state: Array = []
var clear_zones: Array = [] ## #258: as zonas sem árvore que o motor diz (quintal limpo, rua e calçada)


func apply_clear(zones: Array) -> void:
	clear_zones = zones
	if scenery != null:
		scenery.apply_clear(zones)


func apply_trees(list: Array) -> void:
	trees_state = list
	if scenery != null:
		scenery.apply_trees(list)


static func season_signature(climate: Dictionary) -> String:
	if climate.is_empty():
		return ""
	var weather := Season.weather_of(climate)
	var leaves := Season.foliage_of(climate) # AD-189: a copa muda com a folhagem do motor (uma vez por dia, no máximo)
	return "%s|%.2f|%s|%s|%s|%.2f|%.2f|%s" % [Season.season_key(climate), Season.snow_cover(climate), Season.drought(climate),
		String(weather.get("ground", "")), bool(weather.get("frost", false)), float(leaves.get("fraction", -1.0)),
		float(leaves.get("turning", -1.0)), String(leaves.get("phase", ""))]


## Paleta da estação e do chão do tempo (neve, lama, congelado, geada) no terreno, na água e nas copas: só troca os uniformes
## (o chão não refaz malha) quando a estação, a cobertura de neve, a seca ou o chão mudam (a temperatura da hora não recolore nada).
func apply_season(climate: Dictionary) -> void:
	var signature := season_signature(climate)
	if signature == _season_key or ground_material == null:
		return
	_season_key = signature
	tint = Surface.season_tint(climate)
	ground_material.set_shader_parameter("tint_scale", tint[0])
	ground_material.set_shader_parameter("tint_offset", tint[1])
	if water != null:
		water.apply_climate(climate)
	if scenery != null:
		scenery.apply_season(climate)


## A cor de base (sem estação nem ruído) no canto de célula `corner` (testável); transparente fora do terreno.
func corner_color(corner: Vector2i) -> Color:
	if _surface.is_empty():
		return Color(0, 0, 0, 0)
	var lo: Vector2i = _surface.lo
	var x := corner.x - lo.x
	var y := corner.y - lo.y
	if x < 0 or y < 0 or x >= int(_surface.nx) or y >= int(_surface.ny):
		return Color(0, 0, 0, 0)
	return _surface.colors[y * int(_surface.nx) + x]


## A cor que o chão mostra no canto (estação de agora aplicada; testável).
func shown_color(corner: Vector2i) -> Color:
	return Surface.shown(corner_color(corner), tint)


const CUT_SHARE := 0.35 ## #448: o raio do chão em foco que nenhuma copa tapa, pela altura da vista isométrica (o povoado de 3×3 cabe inteiro)
var _cut_signature := ""


## #448: recorta da vista as árvores que tapariam o chão em volta de `center` (o alvo da câmera isométrica na cidade); `center` INF devolve
## todas. Só refaz quando o foco muda de célula, o giro muda de grau ou o zoom muda meia unidade: parado, custo zero por quadro.
func cut_view(center: Vector3, zoom_size: float, yaw: float, pitch: float) -> void:
	if scenery == null or not is_instance_valid(scenery):
		return
	var on := center.is_finite() and pitch < 0.0
	var signature := "%d|%d|%d|%d|%d|%d" % [scenery.get_instance_id(), int(on), floori(center.x) if on else 0, floori(center.z) if on else 0,
		roundi(rad_to_deg(yaw)) if on else 0, roundi(zoom_size * 2.0) if on else 0]
	if signature == _cut_signature:
		return
	_cut_signature = signature
	if not on:
		scenery.cut_view(Vector2.ZERO, 0.0, Vector2.ZERO, 0.0)
		return
	scenery.cut_view(Vector2(center.x, center.z), zoom_size * CUT_SHARE, Vector2(sin(yaw), cos(yaw)), tan(-pitch))
