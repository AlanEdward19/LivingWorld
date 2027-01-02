extends "res://tests/test_base.gd"
## #1370: a forma que troca o corpo inteiro por uma criatura: a pessoa some, a criatura fica no chão, anda com a pose dela e devolve o corpo ao sair.

const CreatureMesh := preload("res://Scenes/power/creature_mesh.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const PACK := "res://../../scenarios/packs/doze-vidas/pack.json"


func _catalog():
	return Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(PACK)).blocks.Presentation)


func _person() -> Node3D:
	var made := NpcActor.new()
	tree.root.add_child(made)
	made.setup(1, Vector2i(1, 1), 5, ActionLabels.new(), {})
	made.place(Vector3.ZERO)
	PersonSkin.put_on(made)
	return made


func _ghost(form: Dictionary) -> Dictionary: # a malha pronta antes de vestir
	return CreatureMesh.of(form.creature, true)


func test_every_life_of_the_watch_is_another_creature() -> void:
	var catalog = _catalog()
	eq(catalog.errors, [] as Array[String], "o dado do pacote é todo lido")
	var seen := {}
	for id in catalog.forms:
		var form: Dictionary = catalog.forms[id]
		check(not form.creature.is_empty(), "%s tem corpo próprio" % id)
		var body := _ghost(form)
		var verts: PackedVector3Array = body.mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
		check(verts.size() > 1500 and verts.size() < 20000, "%s: malha de tamanho razoável (%d)" % [id, verts.size()])
		check(verts.size() == body.mesh.surface_get_arrays(0)[Mesh.ARRAY_NORMAL].size() and not is_nan(verts[0].x), "%s: malha inteira" % id)
		seen[form.creature.key] = true
	check(seen.size() == catalog.forms.size(), "nenhuma repete a outra")


func test_the_person_gives_way_to_the_creature_and_comes_back() -> void:
	var catalog = _catalog()
	for id in ["barro-antigo", "mola-do-brejo", "noite-liquida"]:
		var form: Dictionary = catalog.forms[id]
		var body := _ghost(form)
		var one := _person()
		check(one.skin.stands(), "o corpo novo está à vista")
		one.power = PowerBody.new(one)
		one.power.wear(form, true)
		one.animate(0.1)
		one.power.creature.follow(0.1)
		check(one.power.creature.visible and not one.skin.fig.visible, "%s: só a criatura se vê" % id)
		eq(one.power._parts.size(), 0, "%s: sem peças penduradas" % id)
		var low := INF
		for e in body.soles:
			low = minf(low, (one.power.creature._at[e[0]] + one.power.creature._turn[e[0]] * (e[1] - body.bones[e[0]].at)).y - e[2])
		check(absf(low - float(form.creature.hover)) < 0.08, "%s: pisa no chão ou paira o que diz (%.2f)" % [id, low])
		check(one.power.creature.point("handR") != null, "%s: tem mão de onde o poder sai" % id)
		one.power.remove()
		check(one.power.creature == null and one.skin.fig.visible, "%s: a pessoa volta" % id)
		one.free()


func test_a_creature_from_the_creator_needs_only_data() -> void:
	var errors: Array = []
	var own := CreatureMesh.read({"skin": "scales", "colors": ["33aa55"], "joints": {"hip": [0, 0.5, 0], "head": [0, 0.9, 0.2]},
		"flesh": [{"on": "hip", "from": [0, 0.3, 0], "to": [0, 0.7, 0.1], "r": [0.3, 0.2]}, {"on": "head", "from": [0, 0.9, 0.2], "r": [0.15]}]}, "minha", errors)
	eq(errors, [], "aceita")
	eq(CreatureMesh.of(own, true).bones.map(func(b): return b.name), ["hip", "head"], "a cabeça presa ao quadril, sem peito nem pescoço")
	CreatureMesh.read({"skin": "nada", "colors": ["33aa55"], "joints": {"hip": [0, 0.5, 0]}, "flesh": []}, "ruim", errors)
	eq(errors.size(), 1, "e diz o que não conhece")


## A API escreve os campos vazios como nulo; o arquivo do pacote não os traz.
func test_the_bones_come_the_same_from_the_engine_with_nulls() -> void:
	var file: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(PACK)).blocks.Presentation
	var sent := file.duplicate(true)
	for form in sent.forms:
		for bone in form.creature.get("bones", []):
			bone["of"] = bone.get("of")
	var here = Presentation.parse(file)
	var there = Presentation.parse(sent)
	eq(there.errors, [] as Array[String])
	for id in here.forms:
		eq(there.forms[id].creature.get("key", 0), here.forms[id].creature.key, id)


func test_the_flash_of_the_change_is_on_the_new_body() -> void:
	var form: Dictionary = _catalog().forms["barro-antigo"]
	_ghost(form)
	var one := _person()
	one.power = PowerBody.new(one)
	one.power._cover(0.5)
	one.power.wear(form, true)
	one.power._cover(0.5)
	check(one.power.creature.material_overlay != null, "o clarão passa para a criatura")
	one.free()
