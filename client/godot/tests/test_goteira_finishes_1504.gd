extends "res://tests/test_base.gd"
## #1504: acabamentos de Goteira: torre de controle e farol pelo nome, luz do esconderijo de noite, cabo do gancho e capa do planar.

const Marks := preload("res://Scenes/render/city_marks.gd")
const NightMarks := preload("res://Scenes/render/night_marks.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Parse := preload("res://Store/observable_parse.gd")
const SAMPLE := "res://tests/fixtures/power_presentation.json"

var layer
var director
var actor
var clock := 0.0


func after() -> void:
	NightMarks.night(0.0)


func test_the_tower_of_the_airfield_and_the_lighthouse_come_from_the_name() -> void:
	eq(Marks.of("Torre do aeródromo"), "control")
	eq(Marks.of("Farol da baía"), "lighthouse")
	eq(Marks.of("Escola do Farol"), "", "escola não é farol")
	check("lighthouse" in Marks.KINDS)


func _info() -> Dictionary:
	var footprint: Array = []
	for x in 4:
		for y in 3:
			footprint.append({"cell": Vector2i(x, y), "material": 0})
	return {"id": 1, "cell": Vector2i(2, 2), "floors": 2, "footprint": footprint}


func test_the_lighthouse_has_a_turning_beam_that_only_shows_at_night() -> void:
	var node := Node3D.new()
	tree.root.add_child(node)
	NightMarks.night(0.0)
	NightMarks.dress(node, _info(), "Farol da baía")
	var beam: Node3D = node.get_node("LighthouseBeam")
	eq(beam.get_child_count(), 2, "dois fachos")
	var paint: StandardMaterial3D = (beam.get_child(0) as MeshInstance3D).mesh.surface_get_material(0)
	eq(paint.albedo_color.a, 0.0, "de dia não se vê")
	NightMarks.night(1.3)
	check(paint.albedo_color.a > 0.05, "de noite acende")
	var before := beam.rotation.y
	beam._process(1.0)
	check(not is_equal_approx(beam.rotation.y, before), "gira")
	node.free()


func test_the_abandoned_shed_shows_a_few_dim_windows_at_night() -> void:
	var node := Node3D.new()
	NightMarks.night(1.3)
	NightMarks.dress(node, _info(), "Galpão abandonado")
	eq(node.get_child_count(), NightMarks.PANES.size())
	var paint: StandardMaterial3D = (node.get_child(0) as MeshInstance3D).mesh.surface_get_material(0)
	check(paint.albedo_color.a > 0.0 and paint.albedo_color.a < 1.0, "luz fraca")
	var other := Node3D.new()
	NightMarks.dress(other, _info(), "Galpão da fábrica")
	eq(other.get_child_count(), 0, "os outros galpões ficam como estavam")
	node.free()
	other.free()


func _setup() -> void:
	layer = PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	var open: Dictionary = layer.catalog.effects["rastro-ciano"].duplicate(true)
	open.id = "capa-abre"
	layer.catalog.effects["capa-abre"] = open
	tree.root.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	director = PowerDirector.new(layer)
	actor = NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(1, Vector2i(0, 0), 5, ActionLabels.new(), {})
	actor.set_detail(true)
	clock = 1000.0


func _end() -> void:
	director.clear()
	actor.free()
	layer.free()


func _tell(air: Dictionary, effect: String) -> void:
	var raw := {"manifested": true, "charge": 0.0, "energy": 40, "energyMax": 100, "casts": [{"effectId": effect, "startMs": 1000, "durationMs": 500}]}
	if not air.is_empty():
		raw.air = air
	director.observe(1, actor, Parse.power(raw), clock)


func _run(seconds: float) -> void:
	for _i in int(seconds * 60.0):
		clock += 1000.0 / 60.0
		director.step(1.0 / 60.0, clock)
		actor.advance(1.0 / 60.0)
		layer.advance(1.0 / 60.0)


func test_the_cable_goes_from_the_hand_to_the_hold_while_it_pulls() -> void:
	_setup()
	director.thread_of = func(_id: int, _path: Array, _wish: Variant) -> Dictionary: return {"at": Vector3(4, 6, 1), "solids": []}
	_tell({"kind": "tether", "height": 0.0, "startMs": 1000, "endMs": 4000, "apex": 6.0, "toCell": {"x": 8, "y": 0}, "anchorBuildingId": 77}, "fio-seda")
	_run(2.0) # o efeito do uso já acabou: o cabo fica enquanto puxa
	var cable: Node3D = layer.get_node_or_null("GearCable")
	check(cable != null and cable.visible, "o cabo está à vista")
	if cable != null:
		var end: Vector3 = cable.global_transform * Vector3(0, 0.5, 0)
		check(end.distance_to(Vector3(4, 6, 1)) < 0.05, "a ponta no ponto preso (%s)" % end)
		var grip: Vector3 = cable.global_transform * Vector3(0, -0.5, 0) # no ar o desenho sobe e o nó fica no chão: mede-se no plano
		check(Vector2(grip.x - actor.global_position.x, grip.z - actor.global_position.z).length() < 1.0 and grip.y > actor.global_position.y, "a outra na mão (%s)" % grip)
		_run(1.5)
		check(not cable.visible, "chegou: o cabo some")
	_end()


func test_who_glides_in_street_clothes_gets_a_cape_only_while_gliding() -> void:
	_setup()
	var glide := {"kind": "leap", "height": 8.0, "startMs": 1000, "endMs": 3000, "apex": 8.0, "toCell": {"x": 8, "y": 0}}
	_tell(glide, "capa-abre")
	_run(0.5)
	var cape: Node = actor.find_child("GlideCape", true, false)
	check(cape != null, "a capa abre no planar")
	_run(2.0)
	_tell({}, "capa-abre")
	_run(0.1)
	check(actor.find_child("GlideCape", true, false) == null, "no chão, sem capa")
	_end()


func test_a_leap_without_a_cape_effect_has_no_cape() -> void:
	_setup()
	_tell({"kind": "leap", "height": 8.0, "startMs": 1000, "endMs": 3000, "apex": 8.0, "toCell": {"x": 8, "y": 0}}, "rastro-ciano")
	_run(0.5)
	check(actor.find_child("GlideCape", true, false) == null)
	_end()


func test_the_square_lamps_light_up_at_night() -> void:
	NightMarks.night(1.3)
	var parts: Array = preload("res://Scenes/render/plot_layer.gd")._prop("lamp")
	var glows: Array = parts.filter(func(part: Array) -> bool: return part[1] is StandardMaterial3D and part[1].emission_enabled)
	check(not glows.is_empty(), "o poste da praça tem globo que acende")
	if not glows.is_empty():
		check(glows[0][1].emission_energy_multiplier > 1.0, "aceso de noite")
		NightMarks.night(0.0)
		eq(glows[0][1].emission_energy_multiplier, 0.0, "apagado de dia")
