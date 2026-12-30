extends Node3D
## #575: os programas de desenho do fundo do título, um tipo de material por quadro, atrás da imagem parada. Sem isto, o terreno, o
## primeiro prédio e a primeira pessoa traziam 3 a 6 tipos novos cada um, num quadro só. É o mesmo cuidado de `render/prewarm.gd` na
## entrada do mundo, só com o que o fundo usa. O programa vive enquanto houver material do tipo dele (`kept`): voltar ao título não o refaz.

const Surface := preload("res://Scenes/render/terrain_surface.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Props := preload("res://Scenes/npc_props.gd")
const SkyBackdrop := preload("res://Scenes/render/sky_backdrop.gd")
const Leaf := preload("res://Scenes/render/leaf_material.gd")
const Front := preload("res://Scenes/menu/menu_front.gd")

static var kept: Array = []

var _todo: Array[Callable] = []


func _init(buildings: Node, ground: Node) -> void:
	name = "Warm"
	if not kept.is_empty():
		return
	_todo = [
		_people,
		func(): _show(Surface.material()),
		func():
			var water := Water.new()
			_show(water._water_material({}))
			water.free(),
		func(): _show(Leaf.make()),
		func(): _show(BuildingRenderer._shared_flat(Color("8a6a43"))),
		func(): _show(Merge.body_material()),
		func(): _show(buildings.window_material),
		func(): _show(ground._material),
		func(): _show(NpcActor._rim_material(Color("c08a6a"))),
		func(): _show(Props.material(Color.WHITE, true)),
		func(): _show(Front.material()),
		func(): _show(buildings.glow._material),
		func(): _keep(SkyBackdrop.new()),
		func(): _keep(Front.plume(PackedVector3Array([Vector3.ZERO, Vector3(0.5, 0, 0)]))),
	]


## #1188: o corpo novo, atrás da câmera: a placa começa a preparar o desenho dele enquanto o título está aberto, e ninguém espera.
func _people() -> void:
	if not PersonSkin.on:
		return
	var person := NpcActor.new()
	add_child(person)
	person.setup(-1, Vector2i.ZERO, 0, null)
	person.apply_observable({"age": 30, "sex": "Female", "profession_id": 0})
	person.position = Vector3(0, 0, 12)
	PersonSkin.put_on(person)
	person.skin.fig.mesh_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF


## Mais um tipo (um por quadro); false quando acabou.
func step() -> bool:
	if _todo.is_empty():
		return false
	_todo.pop_front().call()
	return true


func _show(material: Material) -> void:
	kept.append(material)
	var swatch := MeshInstance3D.new()
	swatch.mesh = BoxMesh.new()
	swatch.material_override = material
	swatch.scale = Vector3.ONE * 0.2
	swatch.position = Vector3(-1.0 + get_child_count() * 0.15, 0, 0)
	add_child(swatch)


func _keep(node: Node3D) -> void:
	add_child(node)
	if node is SkyBackdrop:
		kept.append(node.material)
