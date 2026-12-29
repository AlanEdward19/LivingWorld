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
		jobs.append(WorkerThreadPool.add_task(PersonSkin._work.bind(Form.of({"sex": "Male", "age": 20 + i, "height_cm": 170.0, "wear": {"top": "tunic"}, "cut": "short"}), 1, outs[i])))
	for job in jobs:
		WorkerThreadPool.wait_for_task_completion(job)
	check(outs.all(func(o): return o.has("mesh") and o.mesh.get_surface_count() == 1), "todas as malhas saíram")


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


## O coto à mostra leva faixa; dentro da manga é o pano que o cobre, sem faixa furando por baixo.
func test_the_stump_is_covered_once() -> void:
	for case in [[0.55, 2.0, false], [1.45, 0.75, true], [1.45, 2.0, false]]:
		var form: Dictionary = Form.of({"sex": "Male", "age": 30, "wear": {"top": "tunic", "sleeve": case[1]}, "missing": [{"limb": "arm", "side": "R", "level": case[0]}]})
		var linen := false
		for c: Color in Mesh_.build(form, 0).body.c:
			linen = linen or is_equal_approx(c.r, Mesh_.LINEN)
		check(linen == case[2], "coto em %.2f, manga %.2f: faixa %s" % [case[0], case[1], linen])


## A malha média aparece a dois passos da câmera: os dedos ainda fecham no cabo.
func test_the_middle_mesh_still_has_fingers() -> void:
	var form: Dictionary = Form.of({"sex": "Male", "age": 30})
	var built := range(4).map(func(l): return Mesh_.build(form, l))
	check(not built[1].coarse and Mold.bones.find("fingL") in built[1].body.bone, "a média tem os ossos dos dedos")
	check(built[2].coarse and not Mold.bones.find("fingL") in built[2].body.bone, "a leve não")


## De longe a mão e a manga perdem pontos: o punho tem de continuar dentro da manga, ou aparece um vão entre os dois.
func test_the_hand_stays_inside_the_sleeve_on_every_mesh() -> void:
	Mold.load_once()
	for top in ["tunic", "dress", "shirt"]:
		for body in [{"sex": "Male", "age": 30}, {"sex": "Female", "age": 70}, {"sex": "Male", "age": 8}]:
			var form: Dictionary = Form.of(body.merged({"wear": {"top": top, "sleeve": 2.0}}))
			var j: PackedVector3Array = Mesh_.joints(form)
			for level in 4:
				form["level"] = level
				var hand: PackedVector3Array = Mesh_._join(form, j, ["hands"], level, []).p
				var cloth: PackedVector3Array = Mesh_._join(form, j, ["top_" + top], level, []).p
				for side in [["foreL", "handL"], ["foreR", "handR"]]:
					var wrist: Vector3 = j[Mold.bones.find(side[1])]
					var along: Vector3 = (wrist - j[Mold.bones.find(side[0])]).normalized()
					var from := INF; var to := -INF
					for v in hand:
						if v.x * wrist.x > 0.0:
							from = minf(from, (v - wrist).dot(along))
					for v in cloth:
						if v.distance_to(wrist) < 0.09:
							to = maxf(to, (v - wrist).dot(along))
					check(to - from > 0.010, "%s, %s, malha %d: a mão entra %.1f cm na manga" % [top, side[1], level, (to - from) * 100.0])


func test_far_people_use_lighter_meshes_without_flicker() -> void:
	var Skin := load("res://Scenes/people/person_skin.gd")
	check(Skin.level_for(0.6, -1) == 0 and Skin.level_for(0.19, 0) == 1 and Skin.level_for(0.09, 1) == 2 and Skin.level_for(0.03, 1) == 3, "grande na tela a cheia, depois a média, pequena a leve e muito pequena a mínima")
	check(Skin.level_for(0.46, 0) == 0 and Skin.level_for(0.46, 1) == 1, "na divisa fica com a que tem")
	check(Skin.level_for(0.15, 1) == 1 and Skin.level_for(0.15, 2) == 2, "na outra divisa também")
	check(Skin.level_for(0.08, 2) == 2 and Skin.level_for(0.08, 3) == 3 and Skin.level_for(0.1, 3) == 2, "e na última")
	Mold.load_once()
	var sizes := range(4).map(func(l): return Mesh_.build(Form.of({"sex": "Female", "age": 30, "cut": "long", "wear": {"top": "dress"}}), l).body.p.size())
	check(sizes[1] < 3200 and sizes[2] < 950 and sizes[3] < 420 and sizes[3] > 200, "pontos por malha: %s" % [sizes])


func test_red_hair_ages_to_sand_and_white_never_to_pink() -> void:
	for red: Color in [Color("b5482a"), Color("d8552c"), Color("c03a20")]:
		for step in 11:
			var c: Color = load("res://Scenes/people/person_form.gd").of({"hair": red, "grey": step / 10.0}).paint.hair_tone
			check(c.h > 0.045 and c.h < 0.16, "matiz %.3f com %d0%% de brancos" % [c.h, step])
			check(c.s < 0.72, "o ruivo não é vermelho vivo: %.2f" % c.s)


## A boca por dentro é só da frente do rosto: a máscara dela pegava também o meio de trás da cabeça, e a nuca saía com uma fenda preta.
func test_the_mouth_is_only_at_the_front() -> void:
	var built: Dictionary = Mesh_.build(Form.of({"sex": "Male", "age": 48, "height_cm": 169.0, "body": {"fat": 0.95}, "wear": {"top": "tunic"}, "cut": "tuft"}), 0)
	var body: Dictionary = built.body
	var head: Vector3 = built.joints[4]
	var behind := 0
	for i in body.p.size():
		if roundi(body.c[i].r * 16.0) == 8 and body.p[i].z < head.z - 0.03:
			behind += 1
	eq(behind, 0, "pontos da boca atrás da cabeça")


## O globo do olho fica atrás da pele em qualquer rosto: em rosto estreito a borda dele saía pela têmpora, branca.
func test_the_eyeball_stays_behind_the_skin_on_every_face() -> void:
	Mold.load_once()
	var eyes := [Mold.bones.find("eyeL"), Mold.bones.find("eyeR")]
	var faces: Array = [{"wide": 0.03, "eye_apart": 0.97, "eye_big": 0.06, "eye_tilt": 0.05}, {"wide": 0.03, "eye_deep": 0.1, "eye_tilt": 0.85}]
	for id in range(1000, 1012):
		var got := {}
		for i in FromNpc.FACE.size():
			got[FromNpc.FACE[i]] = FromNpc.trait_of(id, 100 + i, NpcLook.pick(id, 160 + i) % 10 < 4)
		faces.append(got)
	const EYE := 2 # a parte, em tools/people/mold.py
	var worst := 0.0
	for f in faces.size():
		var body: Dictionary = Mesh_.build(Form.of({"sex": "Male" if f % 2 else "Female", "age": 30, "face": faces[f]}), 0).body
		var balls := [PackedVector3Array(), PackedVector3Array()]
		var skin := PackedInt32Array()
		skin.resize(body.p.size())
		for i in body.p.size():
			var e := eyes.find(body.bone[i * 4])
			if e >= 0 and body.weight[i * 4] > 0.99 and roundi(body.c[i].r * 16.0) == EYE:
				balls[e].append(body.p[i])
			elif roundi(body.c[i].r * 16.0) != EYE:
				skin[i] = 1
		for ball in balls:
			eq(ball.size(), 49, "o globo está na malha")
			var box := AABB(ball[0], Vector3.ZERO)
			for v in ball:
				box = box.expand(v)
			var mid := box.get_center()
			var front := PackedFloat32Array() # a pele mais à frente em cada ponto do globo
			front.resize(ball.size()); front.fill(-INF)
			var t: PackedInt32Array = body.tris[0]
			for k in range(0, t.size(), 3):
				var a: Vector3 = body.p[t[k]]
				if skin[t[k]] == 0 or absf(a.x - mid.x) > 0.03 or absf(a.y - mid.y) > 0.03 or a.z < mid.z - 0.04:
					continue
				var b: Vector3 = body.p[t[k + 1]]; var c: Vector3 = body.p[t[k + 2]]
				for q in ball.size():
					var v: Vector3 = ball[q]
					var d: float = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y)
					if absf(d) < 1e-12: continue
					var w1: float = ((v.x - a.x) * (c.y - a.y) - (c.x - a.x) * (v.y - a.y)) / d
					var w2: float = ((b.x - a.x) * (v.y - a.y) - (v.x - a.x) * (b.y - a.y)) / d
					if w1 >= 0.0 and w2 >= 0.0 and w1 + w2 <= 1.0:
						front[q] = maxf(front[q], a.z + (b.z - a.z) * w1 + (c.z - a.z) * w2)
			for q in ball.size():
				if front[q] > -INF and ball[q].z < box.position.z + box.size.z * 0.6 and absf(ball[q].y - mid.y) > box.size.y * 0.2: # a borda, acima e abaixo da abertura
					worst = maxf(worst, ball[q].z - front[q])
	check(worst < 0.002, "o globo passa %.1f mm da pele" % (worst * 1000.0))


## Na axila o peso passa do tronco ao braço aos poucos: num salto, o pano rasgava em dentes com o braço à frente.
func test_the_armpit_cloth_follows_the_arm_little_by_little() -> void:
	Mold.load_once()
	var arm := [Mold.bones.find("armL"), Mold.bones.find("foreL")]
	var pit: Vector3 = Mold.rest[arm[0]] + Vector3(0.037, -0.093, 0.0)
	for top in ["tunic", "dress", "tee", "shirt", "smock"]:
		var m = Mold.pieces["top_" + top]
		var share := func(v: int) -> float:
			var sum := 0.0
			for k in 4:
				if m.bone[v * 4 + k] in arm: sum += m.weight[v * 4 + k]
			return sum
		var worst := 0.0
		var t: PackedInt32Array = m.tris[0]
		for i in range(0, t.size(), 3):
			for k in 3:
				var a := t[i + k]; var b := t[i + (k + 1) % 3]
				if m.p[a].distance_to(pit) < 0.08 and m.p[b].distance_to(pit) < 0.08:
					worst = maxf(worst, absf(share.call(a) - share.call(b)) / maxf(m.p[a].distance_to(m.p[b]), 0.01))
		check(worst < 16.0, "%s: o peso salta %.1f por metro na axila" % [top, worst])


## Cabelo e barba são dado que muda na mesma pessoa durante o jogo: o corpo se refaz, o boneco e a pele nova são os mesmos.
func test_hair_and_beard_grow_on_the_same_person() -> void:
	var actor := NpcActor.new()
	actor.setup(5, Vector2i.ZERO, 5, null, {})
	actor.skin = PersonSkin.put_on(actor)
	var skin = actor.skin
	var genes := {"skin_tone": 40, "hair_tone": 30, "hair_curl": 10, "build": 50}
	var seen := []
	for step in [[0.0, 0.0], [0.1, 0.4], [0.3, 0.7], [0.6, 0.95], [1.0, 0.95]]:
		skin.due = false
		actor.apply_look(genes.merged({"person": {"sex": "Male", "age": 30, "hair_len": step[0], "beard": step[1]}}))
		check(skin.due, "o look novo pede o corpo novo")
		skin.refit(0, true)
		seen.append([skin.fig.form.cut, skin.fig.form.beard])
	eq(seen, [["", ""], ["crop", ""], ["short", "full"], ["bob", "long"], ["long", "long"]], "raspado, curtinho, curto, médio e longo")
	check(is_same(skin, actor.skin), "sem recriar a pessoa")
	actor.apply_look(genes.merged({"person": {"sex": "Male", "age": 30, "hair_len": 0.3}}))
	skin.refit(0)
	check(skin._job >= 0, "monta em segundo plano")
	skin.refit(0, true)
	eq(skin.fig.form.cut, "short", "pedida para já, não espera nem perde a que estava em montagem")
	skin.due = false
	actor.apply_outfit({"kind": "shirt", "name": "camisa", "color": "#3366aa", "dirt": 0, "condition": 100})
	check(skin.due, "a roupa trocada também")
	actor.free()


## Mais longe o corpo novo se desenha menos vezes: o boneco não calcula a pose que ninguém vê. Peça trocada, LOD novo e gente de perto não esperam.
func test_the_doll_does_not_pose_when_the_body_would_not_draw_it() -> void:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(5, Vector2i.ZERO, 5, null, {})
	actor.skin = PersonSkin.put_on(actor)
	var skin = actor.skin
	skin.pinned = true
	actor.advance(0.02)
	var now: int = skin._posed
	check(skin.waits(now + 1) and not skin.waits(now + 16), "de perto e parado: a cada 16 ms")
	actor.routed = true; actor.stepping = true; skin._seen_frac = 0.5
	check(not skin.waits(now + 1), "de perto e andando: toda pose")
	actor.routed = false; actor.stepping = false
	skin._pace = 33
	check(skin.waits(now + 10), "de longe, cedo demais: espera")
	check(not skin.waits(now + 33), "na hora: posa")
	var hat: Node3D = actor._hat
	actor._hat = Node3D.new()
	check(not skin.waits(now + 10), "peça trocada não espera")
	actor._hat.free()
	actor._hat = hat
	skin.step_back(false)
	check(not skin.waits(now + 10), "LOD novo não espera")
	actor.free()
