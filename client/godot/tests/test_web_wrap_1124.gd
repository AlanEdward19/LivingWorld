extends "res://tests/test_base.gd"
## #1124: a teia que prende uma pessoa a abraça, sem plano que atravesse o corpo; a que bate numa parede deita nela; e no ar não abre nenhuma.

const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const FxKit := preload("res://Scenes/power/fx_kit.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const PACK := "res://../../scenarios/packs/fio-e-telhado/pack.json"

var layer


func _setup() -> void:
	layer = PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(PACK)).blocks.Presentation)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	tree.root.add_child(layer)


func _person(id: int, at: Vector3) -> Node3D:
	var made := NpcActor.new()
	tree.root.add_child(made)
	made.setup(id, Vector2i(1, 1), 5, ActionLabels.new(), {})
	made.place(at)
	return made


func _advance(seconds: float) -> void:
	for _i in int(seconds * 60.0):
		layer.advance(1.0 / 60.0)


func test_the_web_hugs_the_person_and_follows() -> void:
	_setup()
	var one := _person(1, Vector3.ZERO)
	var other := _person(2, Vector3(3, 0, 0))
	other.rotation.y = 1.1
	var fx = layer.find(layer.play("fio-prende", {"actor": one, "target": other, "ms": 3000.0}))
	eq(fx.parts[1].mesh, FxKit.mesh("ball"), "um casulo, não um cartão")
	_advance(0.5)
	var size: Vector4 = fx.parts[1].get_instance_shader_parameter("p1")
	eq(fx.parts[1].get_instance_shader_parameter("p0").w, 2.0, "no estilo que abraça")
	check(size.x < 0.4 and size.z < size.x and size.y > size.x, "do tamanho do corpo: mais alto que largo, mais largo que fundo")
	check(absf(fx.parts[1].position.x - other.position.x) < 0.01 and absf(fx.parts[1].basis.get_euler().y - 1.1) < 0.01, "no corpo dela e virado com ela")
	other.position.x += 0.5
	_advance(0.1)
	check(absf(fx.parts[1].position.x - other.position.x) < 0.01, "e vai junto")
	one.free()
	other.free()
	layer.free()


func test_a_wall_gets_a_flat_web() -> void:
	_setup()
	var one := _person(1, Vector3.ZERO)
	var fx = layer.find(layer.play("fio-prende", {"actor": one, "to": Vector3(0, 2, -4), "normal": Vector3.BACK, "ms": 3000.0}))
	eq(fx.parts[1].mesh, FxKit.mesh("quad"), "deita na parede")
	one.free()
	layer.free()


func test_the_thread_leaves_from_the_hand_of_the_new_body() -> void:
	var one := _person(1, Vector3.ZERO)
	if one.skin == null or not one.skin.stands():
		var from: Vector3 = PowerBody.socket(one, "hands")
		check(from.y > 0.2 and from.y < 0.75, "no boneco, na ponta do braço caído (%.2f)" % from.y)
	else:
		var hand: Vector3 = one.skin.holder("handR").global_position - one.position
		check(PowerBody.socket(one, "hands").distance_to(hand) < 0.07, "na mão")
	one.free()
