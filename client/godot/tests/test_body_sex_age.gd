extends "res://tests/test_base.gd"
## #454: sexo e idade legíveis no corpo procedural: a razão ombro/quadril difere por sexo, o cabelo embranquece e a postura curva com a
## idade, a criança tem proporção de criança, e a prévia do criador passa pelo MESMO caminho do mundo (sem malha nova por pessoa).

const NpcActor := preload("res://Scenes/npc_actor.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const Look := preload("res://Scenes/npc_look.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const CharacterPreview := preload("res://Scenes/character_preview.gd")


func _obs(sex: String, age: int, stage: String, height: float = 168.0) -> Dictionary:
	return {"sex": sex, "age": age, "stage": stage, "profession_id": 1, "profession_name": "Lavrador", "height_cm": height}


func _actor(id: int, obs: Dictionary, look: Dictionary = {}) -> Node3D:
	var actor := NpcActor.new()
	actor.setup(id, Vector2i(0, 0), 5, ActionLabels.new(), look)
	actor.apply_observable(obs)
	actor.set_detail(true)
	actor.animate(0.05)
	return actor


func _person(sex: String, age: int, stage: String) -> Dictionary:
	return {"sex": sex, "ageYears": age, "lifeStage": stage, "professionId": 1, "profession": "Lavrador", "look": {"skinTone": 35,
		"hairTone": 85, "hairCurl": 20, "build": 50, "eyeTone": 30, "faceShape": 50, "outfit": 2, "heightM": 1.66}}


func test_only_the_sex_changes_and_the_shoulder_to_hip_ratio_differs() -> void:
	for age in [25, 45, 70]:
		var stage := "elder" if age >= 65 else "adult"
		var man := Look.body_shape(stage, false, age)
		var woman := Look.body_shape(stage, true, age)
		check(Look.shoulder_hip_ratio(man) - Look.shoulder_hip_ratio(woman) > 0.25,
			"%d anos: ombro/quadril do homem (%.2f) acima do da mulher (%.2f)" % [age, Look.shoulder_hip_ratio(man), Look.shoulder_hip_ratio(woman)])
		check(float(woman.hand) < float(man.hand) and float(woman.arm_girth) < float(man.arm_girth), "%d anos: mão e braço mais finos nela" % age)
		check(man.torso != woman.torso, "%d anos: tronco por sexo (idosa não usa o tronco do idoso)" % age)
	var boy := Look.body_shape("child", false, 8)
	var girl := Look.body_shape("child", true, 8)
	eq(Look.shoulder_hip_ratio(boy), Look.shoulder_hip_ratio(girl), "antes da puberdade o corpo não difere por sexo")
	var teen := Look.body_shape("adult", false, 15)
	check(float(teen.shoulder_x) < float(Look.body_shape("adult", false, 25).shoulder_x), "o rapaz de 15 ainda não alargou o ombro")


func test_from_twenty_to_seventy_the_hair_lightens_and_greys_and_the_posture_bends() -> void:
	for id in [3, 17, 41, 90, 512]:
		var young := _actor(id, _obs("Female", 20, "Adult"), {"skin_tone": 40, "hair_tone": 85, "hair_curl": 10, "build": 50})
		var old := _actor(id, _obs("Female", 70, "Elder"), {"skin_tone": 40, "hair_tone": 85, "hair_curl": 10, "build": 50})
		var hair_young: Color = young._hair_mesh.material_override.albedo_color
		var hair_old: Color = old._hair_mesh.material_override.albedo_color
		check(hair_old.get_luminance() > hair_young.get_luminance() + 0.2, "id %d: aos 70 o cabelo clareia" % id)
		check(hair_old.s < hair_young.s - 0.2, "id %d: aos 70 o cabelo perde a cor (fios brancos)" % id)
		check(float(old.shape.stoop) > float(young.shape.stoop) + 0.08 and young.shape.stoop == 0.0, "id %d: as costas curvam com a idade" % id)
		check(old._body.rotation.x > young._body.rotation.x + 0.05, "id %d: a idosa de pé está curvada" % id)
		young.free()
		old.free()
	eq(Look.grey_of(8, 3), 0.0, "criança não tem fio branco")
	eq(Look.grey_of(70, 41), Look.grey_of(70, 41), "mesma pessoa, mesmo grisalho (determinístico pela semente)")


func test_a_child_has_child_proportions_and_the_old_face_shows_its_age() -> void:
	var child := _actor(5, _obs("Female", 8, "Child", 127.0))
	var woman := _actor(5, _obs("Female", 30, "Adult"))
	var elder := _actor(5, _obs("Female", 72, "Elder"))
	check(child._head.scale.y > woman._head.scale.y * 1.15, "criança tem a cabeça maior para o corpo")
	eq(child._torso.mesh, NpcMesh.torso("child"), "criança usa o tronco de criança")
	eq(elder._torso.mesh, NpcMesh.torso("elder_female"), "a idosa tem tronco de mulher idosa")
	check(elder._face.get_child_count() > woman._face.get_child_count() + 3, "o rosto da idosa tem as linhas da idade")
	check(elder._arms[0].position.y < woman._arms[0].position.y, "o ombro cai com a idade")
	for actor in [child, woman, elder]:
		actor.free()


func test_the_creator_preview_draws_the_same_body_as_the_world_with_shared_meshes() -> void:
	var person := _person("Female", 65, "Elder")
	var preview := CharacterPreview.new()
	preview.show_character(person)
	var world := _actor(0, CharacterPreview.body_of(person), preview.last_look)
	var actor = preview.actor
	eq(actor.shape, world.shape, "mesma forma pelo mesmo caminho (body_shape)")
	eq(actor.shape, Look.body_shape("elder", true, 65), "a prévia lê sexo, idade e fase do motor")
	check(actor._torso.mesh == world._torso.mesh, "mesma malha de tronco (cache, nenhuma malha nova)")
	check(actor._hair_mesh.material_override == world._hair_mesh.material_override, "mesmo cabelo grisalho (material compartilhado)")
	check(actor._rig._hand_nodes[0].mesh == world._rig._hand_nodes[0].mesh, "mesma mão (malha compartilhada)")
	var man := _actor(1, CharacterPreview.body_of(_person("Male", 65, "Elder")))
	check(man._torso.mesh != world._torso.mesh and man._rig._hem.mesh != world._rig._hem.mesh, "homem: tronco e túnica próprios")
	preview.free()
	world.free()
	man.free()
