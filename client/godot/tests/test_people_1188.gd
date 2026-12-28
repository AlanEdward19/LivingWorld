extends "res://tests/test_base.gd"
## #1188: o corpo novo sai só do dado da pessoa: igual para o mesmo dado, diferente para outro, sem número inválido, e a pele nova devolve o boneco.

const Form := preload("res://Scenes/people/person_form.gd")
const Mesh_ := preload("res://Scenes/people/person_mesh.gd")
const Mold := preload("res://Scenes/people/person_mold.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")


func _built(extra: Dictionary = {}) -> Dictionary:
	Mold.load_once()
	var data := {"sex": "Male", "age": 33, "height_cm": 177.0, "body": {}, "wear": {"top": "tunic"}, "cut": "short"}
	data.merge(extra, true)
	return Mesh_.build(Form.of(data), 1)


func _box(built: Dictionary) -> AABB:
	return Mesh_.to_mesh(built, null, null).get_aabb()


func test_same_data_same_body_and_other_data_other_body() -> void:
	eq(var_to_bytes(_built()), var_to_bytes(_built()), "o mesmo dado dá a mesma malha")
	var thin := _box(_built({"body": {"fat": 0.0}}))
	var fat := _box(_built({"body": {"fat": 1.0, "fat_belly": 1.0}}))
	check(fat.size.z > thin.size.z * 1.15, "o gordo tem mais barriga: %s contra %s" % [fat.size.z, thin.size.z])


func test_every_age_race_and_loss_builds_a_finite_mesh() -> void:
	for extra in [{"age": 0.6, "height_cm": 0.0}, {"age": 7, "height_cm": 0.0}, {"age": 80}, {"sex": "Female", "pregnancy": 1.0, "wear": {"top": "dress"}},
			{"height_cm": 132.0, "species": {"head": 1.22, "leg": 0.84, "girth": 1.42}}, {"height_cm": 250.0, "species": {"ear_point": 1.0}},
			{"missing": [{"limb": "arm", "side": "R", "level": 0.55}]}, {"missing": [{"limb": "leg", "side": "L", "level": 1.3, "aid": "peg"}]}]:
		var box := _box(_built(extra))
		check(box.is_finite() and box.size.y > 0.4 and box.size.y < 2.8, "malha sã para %s: %s" % [extra, box])


func test_new_skin_hides_the_doll_and_gives_it_back() -> void:
	var actor := NpcActor.new()
	actor.setup(5, Vector2i.ZERO, 5, null, {})
	var skin = PersonSkin.put_on(actor)
	skin.follow()
	check(skin.fig != null and skin.visible, "a pessoa nova está posta")
	skin.step_back(true)
	check(not skin.visible, "e sai quando o jogo pede o boneco")
	actor.free()


## A Vila monta dezenas de pessoas ao mesmo tempo nas linhas de trabalho: a leitura do molde não pode correr em paralelo (derrubava o jogo).
func test_many_people_built_at_once_on_worker_threads() -> void:
	Mold.pieces = {}; Mold.move = {}
	var outs: Array = []
	var jobs: Array = []
	for i in 12:
		outs.append({})
		jobs.append(WorkerThreadPool.add_task(PersonSkin._work.bind({"sex": "Male", "age": 20 + i, "height_cm": 170.0, "wear": {"top": "tunic"}, "cut": "short"}, 1, outs[i])))
	for job in jobs:
		WorkerThreadPool.wait_for_task_completion(job)
	check(outs.all(func(o): return o.has("built") and not o.built.body.p.is_empty()), "todas as malhas saíram")


func test_the_mold_leaves_memory_when_idle_and_comes_back() -> void:
	Mold.load_once()
	Mold._used = -100000
	Mold.begin()
	Mold.rest_if_idle()
	check(not Mold.pieces.is_empty(), "com alguém montando ele fica")
	Mold.end()
	Mold._used = -100000
	Mold.rest_if_idle()
	check(Mold.pieces.is_empty(), "parado, sai da memória")
	check(not _built().body.p.is_empty(), "e volta quando alguém muda")
