extends "res://tests/test_base.gd"
## #1188: o corpo novo sai só do dado da pessoa: igual para o mesmo dado, diferente para outro, sem número inválido, e a pele nova devolve o boneco.

const Form := preload("res://Scenes/people/person_form.gd")
const Mesh_ := preload("res://Scenes/people/person_mesh.gd")
const Mold := preload("res://Scenes/people/person_mold.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const FromNpc := preload("res://Scenes/people/person_from_npc.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")


func _built(extra: Dictionary = {}) -> Dictionary:
	Mold.load_once()
	var data := {"sex": "Male", "age": 33, "height_cm": 177.0, "body": {}, "wear": {"top": "tunic"}, "cut": "short"}
	data.merge(extra, true)
	return Mesh_.build(Form.of(data), 1)


func _box(built: Dictionary) -> AABB:
	return Mesh_.to_mesh(built, null).get_aabb()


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


func test_who_cannot_walk_yet_never_stands_and_grown_people_do() -> void:
	for age in [0, 30]:
		var actor := NpcActor.new()
		actor.setup(5, Vector2i.ZERO, 5, null, {})
		actor.apply_observable({"name": "P", "sex": "Female", "age": age, "stage": "Child" if age < 13 else "Adult", "profession_id": 1, "profession_name": "", "height_cm": 68.0 if age == 0 else 165.0, "growth": 1.0})
		var skin = PersonSkin.put_on(actor)
		skin.follow()
		var r = skin.fig.rig
		var hip: float = r.at[Rig.PELVIS].y / r.at[Rig.HEAD].y
		check(hip < 0.35 if age == 0 else hip > 0.5, "com %d anos o quadril fica a %.2f da altura da cabeça" % [age, hip])
		actor.free()


## Estranhos têm rostos diferentes, e a mesma pessoa tem sempre o mesmo.
func test_strangers_do_not_share_a_face() -> void:
	var faces := []
	for id in 40:
		var face := []
		for i in FromNpc.FACE.size():
			face.append(FromNpc.trait_of(id, 100 + i, NpcLook.pick(id, 160 + i) % 10 < 4))
		faces.append(face)
	for a in faces.size():
		for b in a:
			var apart := 0
			for i in faces[a].size():
				apart += 1 if absf(faces[a][i] - faces[b][i]) > 0.25 else 0
			check(apart >= 5, "%d e %d só diferem em %d traços" % [a, b, apart])


func test_far_people_use_lighter_meshes_without_flicker() -> void:
	var Skin := load("res://Scenes/people/person_skin.gd")
	check(Skin.level_for(2.0, -1) == 0 and Skin.level_for(6.0, 0) == 1 and Skin.level_for(25.0, 1) == 2, "perto a cheia, depois a média, longe a leve")
	check(Skin.level_for(3.5, 0) == 0 and Skin.level_for(3.5, 1) == 1, "na divisa fica com a que tem")
	check(Skin.level_for(8.0, 1) == 1 and Skin.level_for(8.0, 2) == 2, "na outra divisa também")


func test_red_hair_ages_to_sand_and_white_never_to_pink() -> void:
	for red: Color in [Color("b5482a"), Color("d8552c"), Color("c03a20")]:
		for step in 11:
			var c: Color = load("res://Scenes/people/person_form.gd").of({"hair": red, "grey": step / 10.0}).paint.hair_tone
			check(c.h > 0.045 and c.h < 0.16, "matiz %.3f com %d0%% de brancos" % [c.h, step])
			check(c.s < 0.72, "o ruivo não é vermelho vivo: %.2f" % c.s)
