extends "res://tests/test_base.gd"
## #1188: o que a folha de tons mostrou no pescoço: a pele furava a gola de quem é estreito.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const Labels := preload("res://Store/action_labels.gd")
const Form := preload("res://Scenes/people/person_form.gd")
const FromNpc := preload("res://Scenes/people/person_from_npc.gd")
const PersonMesh := preload("res://Scenes/people/person_mesh.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const Poses := preload("res://Scenes/people/person_poses.gd")
const HEAD_SKIN := [0, 1]
const TOP := 3


func _data(id: int, sex: String, age := 34) -> Dictionary:
	var actor := NpcActor.new()
	(Engine.get_main_loop() as SceneTree).root.add_child(actor)
	actor.setup(id, Vector2i.ZERO, 0, Labels.new(), {})
	actor.apply_observable({"stage": "Adult", "age": age, "sex": sex, "height_cm": 170})
	actor.apply_look({"skin_tone": 50, "hair_tone": 50, "hair_curl": 50, "build": 50 if id >= 7000 else 30})
	var data := FromNpc.of(actor)
	actor.free()
	return data


## Na pose do jogo (o osso do pescoço tem largura própria), nenhuma pele aparece com pano por cima dela, em volta do pescoço todo.
func test_the_neck_stays_under_the_collar_of_narrow_people() -> void:
	for id: int in [7013, 1025, 1469, 2283]: # estreitos de cabeça comum: a túnica deles era furada
		var form: Dictionary = Form.of(_data(id, "Male"))
		for level in 3:
			var made: Dictionary = PersonMesh.build(form, level)
			for turned: bool in [false, true]:
				var r := Rig.new()
				r.setup(form.size, made.joints)
				Poses.stand(r, form)
				if turned:
					r.rot[Rig.NECK] = Poses.e(0, 0.3); r.rot[Rig.HEAD] = Poses.e(0, 0.6)
					r.apply(false)
				var bad := _bare_under_cloth(made.body, _posed(made.body, r), r.at[Rig.NECK])
				check(bad <= 2, "pessoa %d, nível %d, %s: pele sob a gola em %d pontos" % [id, level, "de rosto virado" if turned else "de pé", bad])


func _posed(body: Dictionary, r: Rig) -> PackedVector3Array:
	var bones: Array[Transform3D] = []
	for i in Rig.COUNT: # o rosto não entra na conta: vai com a cabeça
		var at := mini(i, Rig.JAW - 1) if i < Rig.JAW else int(Rig.HEAD)
		bones.append(Transform3D(r.turn[at], r.at[at]) * r._fit[at])
	var out := PackedVector3Array()
	for i in body.p.size():
		var v := Vector3.ZERO
		for k in 4:
			v += bones[body.bone[i * 4 + k]] * body.p[i] * body.weight[i * 4 + k]
		out.append(v)
	return out


## Olhando de fora para o pescoço, em 48 direções e a cada 2,5 mm de altura: quantos pontos são de pele tendo pano mais acima.
func _bare_under_cloth(body: Dictionary, p: PackedVector3Array, neck: Vector3) -> int:
	const SIDES := 48
	const ROWS := 40
	const LOW := -0.05
	const STEP := 0.0025
	var far := PackedFloat32Array(); far.resize(SIDES * ROWS)
	var seen := PackedByteArray(); seen.resize(SIDES * ROWS)
	for t in range(0, body.tris[0].size(), 3):
		var part := int(body.c[body.tris[0][t]].r * 16.0 + 0.5)
		if part != TOP and not part in HEAD_SKIN:
			continue
		var a := p[body.tris[0][t]] - neck; var b := p[body.tris[0][t + 1]] - neck; var c := p[body.tris[0][t + 2]] - neck
		var low := minf(a.y, minf(b.y, c.y)); var high := maxf(a.y, maxf(b.y, c.y))
		if high < LOW or low > LOW + ROWS * STEP or minf(Vector2(a.x, a.z).length(), minf(Vector2(b.x, b.z).length(), Vector2(c.x, c.z).length())) > 0.30:
			continue
		var mid := (a + b + c) / 3.0
		var toward := atan2(mid.z, mid.x)
		var span := 0.0
		for q: Vector3 in [a, b, c]:
			span = maxf(span, absf(wrapf(atan2(q.z, q.x) - toward, -PI, PI)))
		for s in range(floori((toward - span) / TAU * SIDES), ceili((toward + span) / TAU * SIDES) + 1):
			var dir := Vector3(cos(s * TAU / SIDES), 0, sin(s * TAU / SIDES))
			for row in range(maxi(0, floori((low - LOW) / STEP)), mini(ROWS, ceili((high - LOW) / STEP) + 1)):
				var hit: Variant = Geometry3D.ray_intersects_triangle(Vector3(0, LOW + row * STEP, 0), dir, a, b, c)
				if hit != null:
					var at := posmod(s, SIDES) * ROWS + row
					var d := Vector2(hit.x, hit.z).length()
					if d > far[at]:
						far[at] = d; seen[at] = 1 if part == TOP else 2
	var bad := 0
	for s in SIDES:
		var cloth_above := false
		for row in range(ROWS - 1, -1, -1):
			cloth_above = cloth_above or seen[s * ROWS + row] == 1
			bad += int(cloth_above and seen[s * ROWS + row] == 2)
	return bad


## O rosto que se vê: a meio caminho da média (ninguém é caricatura), sem que dois estranhos fiquem iguais, e com poucos bem marcados.
func test_faces_stay_near_the_average_and_still_differ() -> void:
	var Look := preload("res://Scenes/npc_look.gd")
	var faces := []
	var strong := 0
	for id in 200:
		var face := []
		var marked := 0
		for i in FromNpc.FACE.size():
			var raw: float = FromNpc.trait_of(id, 100 + i, Look.pick(id, 160 + i) % 10 < 4)
			var seen: float = FromNpc.shown(id, FromNpc.FACE[i], raw)
			face.append(seen)
			marked += int(absf(seen - 0.5) > 0.3)
			if FromNpc.FACE[i] == "crooked":
				check(absf(seen - 0.5) <= absf(raw - 0.5) * 0.25, "%d: o rosto torto fica a um quarto" % id)
		strong += int(marked > 0)
		faces.append(face)
	check(strong >= 2 and strong <= 20, "bem marcados são poucos, mas existem: %d em 200" % strong)
	var least := 99
	for a in 40:
		for b in a:
			var apart := 0
			for i in faces[a].size():
				apart += int(absf(faces[a][i] - faces[b][i]) > 0.125)
			least = mini(least, apart)
	check(least >= 5, "dois estranhos só diferem em %d traços à vista" % least)


## Só depois dos 45 o rosto da mulher tem rugas, e ela tem sobrancelha.
func test_a_young_woman_has_brows_and_no_wrinkles() -> void:
	for age in [20, 32, 44]:
		var form: Dictionary = Form.of({"sex": "Female", "age": age})
		eq(form.paint.marks.x, 0.0, "%d anos, sem ruga" % age)
		check(not form.traits.has("aged"), "%d anos, sem vinco" % age)
		check(form.paint.marks2.x > 0.65, "%d anos, sobrancelha à vista: %.2f" % [age, form.paint.marks2.x])
	check(Form.of({"sex": "Female", "age": 66}).paint.marks.x > 0.5, "aos 66 tem")
