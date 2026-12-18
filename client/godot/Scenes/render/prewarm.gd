extends RefCounted
## #536: a primeira fumaça, o primeiro lote de prédios, a primeira pessoa e a primeira pessoa de longe juntada (#527) da sessão compilam
## programas de desenho e montam as formas guardadas (partículas; o corpo dos prédios; o material com contorno de luz das figuras; a malha
## da multidão): 40–140 ms no quadro em que a cidade aparece. Ao nascer o jogo, atrás da
## tela de entrada, um de cada aparece um instante diante da câmera e some: a troca de vista encontra tudo compilado. Nada disso é do
## mundo (sem id, sem estado do motor).

const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const FarMerge := preload("res://Scenes/render/npc_far_merge.gd")

const SECONDS := 1.5


static func run(camera: Node3D, labels) -> Node3D:
	if camera == null or not camera.is_inside_tree():
		return null
	var holder := Node3D.new()
	holder.name = "Prewarm"
	holder.position = Vector3(0, -0.5, -4)
	camera.add_child(holder)
	holder.add_child(BuildingRenderer._smoke(Vector3.ZERO))
	holder.add_child(BuildingRenderer._smoke_at(PackedVector3Array([Vector3.ZERO, Vector3(0.5, 0, 0)])))
	var wall := MeshInstance3D.new() # o corpo dos prédios em lote (cor por vértice)
	wall.mesh = BoxMesh.new()
	wall.material_override = Merge.body_material()
	wall.position = Vector3(-1, 0, 0)
	holder.add_child(wall)
	var person := NpcActor.new()
	holder.add_child(person)
	person.setup(-1, Vector2i.ZERO, 0, labels)
	person.position = Vector3(1, 0, 0)
	var far := NpcActor.new() # a pessoa de longe numa malha só (material da multidão e formas das peças guardadas)
	holder.add_child(far)
	far.setup(-2, Vector2i.ZERO, 0, labels)
	far.position = Vector3(2, 0, 0)
	far.set_far(true)
	FarMerge.new().refresh(far)
	camera.get_tree().create_timer(SECONDS).timeout.connect(func():
		if is_instance_valid(holder):
			holder.queue_free())
	return holder
