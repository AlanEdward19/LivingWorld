extends "res://tests/test_base.gd"
## #1188: o corpo novo acompanha tudo o que o jogo faz com o boneco: o tamanho na tela em qualquer câmera, a queda, a morte, a forma de poder, a
## corrida que o olho não segue, o véu do pulo do tempo e o sono.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const PoseLod := preload("res://Scenes/render/pose_lod.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const LyingPeople := preload("res://Scenes/render/lying_people.gd")
const SkipVeil := preload("res://Scenes/skip_veil.gd")
const Fall := preload("res://Scenes/dev/fall_scene.gd")
const Grid := preload("res://Scenes/grid.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const IDLE := 5
const ADULT := {"stage": "Adult", "age": 30, "sex": "Female", "height_cm": 168, "profession_name": "Lavrador"}
const FORM := {"id": "forma-do-teste", "scale": 1.3, "tint": "#40c080", "hair": {"color": "#ff00aa", "style": "spikes", "lift": 0.6, "glow": 1.0}, "eyes": "#00ffee",
	"glow": {"color": "#11ddaa", "strength": 0.8}, "outfit": {"color": "#224466"}, "parts": [
		{"shape": "cone", "anchor": "head", "at": [0.08, 0.10, 0.0], "size": [0.05, 0.2, 0.05], "color": "#ffffff", "mirror": true},
		{"shape": "ring", "anchor": "handL", "size": [0.1, 0.06, 0.1], "mirror": true}, {"shape": "ring", "anchor": "footR", "size": [0.12, 0.06, 0.12]},
		{"shape": "ring", "anchor": "waist", "size": [0.34, 0.06, 0.28]}, {"shape": "cape", "anchor": "back", "size": [0.4, 0.6, 0.1]}]}


func _actor(id := 3, obs := ADULT) -> Node3D:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(id, Vector2i.ZERO, IDLE, ActionLabels.new(), {})
	actor.apply_observable(obs)
	actor.set_detail(true)
	actor.skin = PersonSkin.put_on(actor)
	actor.skin.pinned = true
	actor.advance(0.05)
	return actor


func _camera(at: Vector3, ortho := 0.0) -> Camera3D:
	var cam := Camera3D.new()
	tree.root.add_child(cam)
	cam.global_position = at
	cam.look_at(Vector3(0, 0.55, 0))
	cam.far = 500.0
	if ortho > 0.0:
		cam.projection = Camera3D.PROJECTION_ORTHOGONAL
		cam.size = ortho
	cam.make_current()
	return cam


func _head_y(actor) -> float:
	return (actor.skin.global_transform * actor.skin.fig.rig.at[Rig.HEAD]).y


## A câmera isométrica nunca fica a menos de 80 unidades: a malha e o ritmo saem do tamanho na tela, não da distância.
func test_the_isometric_view_up_close_shows_the_good_mesh_at_full_pace() -> void:
	var cam := _camera(Vector3(0, 57, 57), 3.0)
	var actor := _actor()
	actor.skin.pinned = false
	actor.skin.check()
	check(actor.skin._pace == 0, "38%% da tela posa em todo quadro (%d ms)" % actor.skin._pace)
	check(PersonSkin.level_for(actor.skin._seen_frac, -1) <= 1, "com a malha média ou a cheia (%.2f da tela)" % actor.skin._seen_frac)
	cam.size = 60.0
	actor.skin.check()
	check(actor.skin._pace > 60 and PersonSkin.level_for(actor.skin._seen_frac, -1) == 3, "e de cima da vila a mínima, com menos poses")
	actor.free()
	cam.free()


## De 7 a 9 unidades na terceira pessoa ainda se vê cada passo; o jogador e o escolhido, de qualquer tamanho.
func _poses_in_a_second(actor, fps: float) -> int:
	var skin = actor.skin
	var last := 0
	var count := 0
	for f in int(fps):
		var now := int((f + 1) * 1000.0 / fps)
		if now - last >= skin.pace():
			last = skin.next_turn(last, now)
			count += 1
	return count


func test_nobody_big_on_screen_waits_and_the_chosen_never_do() -> void:
	for far in [2.0, 7.5, 8.0, 9.0, 14.0, 40.0]:
		var cam := _camera(Vector3(0, 0.55, far))
		cam.fov = 67.0
		var actor := _actor()
		actor.skin.pinned = false
		actor.skin.check()
		var lod := PoseLod.new()
		lod.begin(cam, 16.0 / 9.0)
		var frac: float = lod.screen_frac(actor.global_position, actor.scale.y)
		check(absf(frac - actor.skin._seen_frac) < 0.12 * frac, "a mesma medida do ritmo da pose: %.3f e %.3f" % [frac, actor.skin._seen_frac])
		if frac >= PoseLod.FULL_FRAC:
			for fps in [60.0, 75.0, 104.0, 144.0]: # parado: nunca menos de 60 poses num segundo, a qualquer FPS
				check(_poses_in_a_second(actor, fps) >= 60, "a %.1f unidades (%.3f da tela), a %d FPS: %d poses por segundo" % [far, frac, fps, _poses_in_a_second(actor, fps)])
			actor.routed = true; actor.stepping = true
			if frac >= PersonSkin.STRIDE_FRAC:
				check(actor.skin.pace() == 0, "andando de perto, todo quadro: o pé no chão não escorrega")
			else:
				for fps in [60.0, 104.0, 144.0]:
					check(_poses_in_a_second(actor, fps) >= 60, "andando a %.1f unidades, a %d FPS: 60 ou mais" % [far, fps])
			actor.routed = false; actor.stepping = false
		actor.skin._posed = -1000
		actor.skin.follow()
		var now: int = actor.skin._posed
		check(actor.skin.fig == null if frac < PersonSkin.TINY[1] else actor.skin.waits(now + 20) == (frac < PoseLod.FULL_FRAC), "a %.0f unidades só quem é pequeno espera mais que um sexagésimo: %d ms" % [far, actor.skin._pace])
		if actor.skin.fig != null:
			actor._set_tool_kind("axe" if actor._tool_kind != "axe" else "hoe")
			check(not actor.skin.waits(now + 1), "quem pega uma peça não espera: ela ficaria no ar")
		for case in ["driven", "is_self", "_selected"]:
			actor.set(case, true)
			check(not actor.skin.waits(now + 1), "%s a %.0f unidades não espera" % [case, far])
			actor.set(case, false)
		actor.free()
		cam.free()


## Derrubado, o corpo novo cai com o boneco.
func test_who_falls_falls_with_the_new_body_too() -> void:
	var scene := Fall.new()
	scene.build(tree)
	var actor = scene.add(1, Vector2(4.5, 4.5), 175, {}, 0.0)
	actor.skin = PersonSkin.put_on(actor)
	actor.skin.pinned = true
	for i in 10:
		scene.frame()
	var stood := _head_y(actor)
	var path = scene.hit(1, Vector2(1, 0.0), 6.0, {})
	var low := INF
	while scene.clock < path.up - 100.0:
		scene.frame()
		if actor.loose != null and actor.loose.weight >= 1.0:
			var doll: float = actor._head.global_position.y
			low = minf(low, _head_y(actor))
			check(absf(_head_y(actor) - doll) < 0.30, "a cabeça vai com a do boneco: %.2f e %.2f" % [_head_y(actor), doll])
	check(stood > 0.8 and low < 0.35, "de pé %.2f, no chão %.2f" % [stood, low])
	scene.free_all()


## E quem morreu fica deitado, mesmo quando o corpo novo só fica pronto depois de ele assentar.
func test_the_dead_lie_down_even_if_the_body_is_built_later() -> void:
	for early in [true, false]:
		var layer := Node3D.new()
		tree.root.add_child(layer)
		var lying := LyingPeople.new()
		lying.layer = layer
		var actor := _actor(9)
		actor.reparent(layer)
		if not early:
			actor.skin.free()
			actor.skin = null
			actor.skin = PersonSkin.put_on(actor, false)
			actor.skin.pinned = true
		lying.take(9, {"at": Vector2(0.5, 0.5), "way": Vector2(1, 0), "building": -1}, actor)
		for i in 400:
			lying.step(1.0 / 60.0)
		check(not lying.busy(), "assentou")
		if not early:
			actor.skin.refit(1, true)
		check(_head_y(actor) < 0.35 and actor.skin.visible, "deitado no chão: cabeça a %.2f" % _head_y(actor))
		check(actor.skin.fig.mesh_node.visibility_range_end > 0.0, "e de muito longe a placa o pula")
		lying.clear()
		layer.free()


## A montagem na hora pode pedir outra (a câmera longe quer outra malha): o resultado dessa segunda não se perde.
func test_a_build_asked_during_another_one_arrives() -> void:
	var cam := _camera(Vector3(0, 1, 9))
	var actor := _actor()
	actor.skin.pinned = false
	actor.skin.due = true
	actor.skin._key = 0
	actor.skin._shape = 0
	actor.skin.refit(0, true)
	check(actor.skin._job >= 0, "a pose de quem acabou de ser montado pediu a malha de longe")
	for i in 200:
		if actor.skin._job < 0:
			break
		await tree.process_frame
	check(actor.skin.level > 0 and actor.skin.fig.rig._off.size() > 0, "e ela chegou (nível %d)" % actor.skin.level)
	actor.free()
	cam.free()


## No zoom máximo da isométrica só quem está na tela tem a malha de perto; a vizinhança inteira nela não cabia na placa.
func test_the_isometric_view_keeps_the_good_mesh_for_who_is_on_screen() -> void:
	var cam := _camera(Vector3(46, 46.55, 46), 3.0)
	var aspect := 16.0 / 9.0
	var right := cam.global_basis.x
	check(PersonSkin.level_for(PoseLod.size_frac(cam, Vector3.ZERO, 1.0, aspect), -1) <= 1, "no meio da tela")
	check(PersonSkin.level_for(PoseLod.size_frac(cam, right * 2.4, 1.0, aspect), -1) <= 1, "na beira da tela")
	check(PersonSkin.level_for(PoseLod.size_frac(cam, right * 9.0, 1.0, aspect), -1) >= 2, "a três telas dela, uma leve")
	check(PersonSkin.level_for(PoseLod.size_frac(cam, right * 30.0, 1.0, aspect), -1) == 3, "longe dela, a mínima")
	cam.free()


## Muito longe fica o boneco, com as peças da forma de poder, e a malha sai da placa; perto outra vez, volta o corpo novo.
func test_a_speck_in_the_distance_gives_its_mesh_back() -> void:
	var cam := _camera(Vector3(0, 1, 4))
	var actor := _actor()
	actor.power = PowerBody.new(actor)
	actor.power.wear(Presentation.parse({"forms": [FORM]}).forms["forma-do-teste"])
	actor.skin.refit(0, true)
	actor.skin.pinned = false
	actor.advance(0.05)
	check(actor.skin.stands(), "de perto, o corpo novo")
	for i in 200: # a malha que a pose pediu chega antes
		if actor.skin._job < 0:
			break
		await tree.process_frame
	cam.global_position = Vector3(0, 1, 90)
	actor.skin.check()
	check(actor.skin.fig == null and not actor.skin.visible, "um ponto na distância não tem malha própria")
	check(actor._torso.layers != 0 and actor._body.visible, "e o boneco se desenha")
	check(actor.power._parts.all(func(e): return not actor.skin.is_ancestor_of(e[0]) and not e[0].is_queued_for_deletion()), "com as peças dele")
	cam.global_position = Vector3(0, 1, 4)
	actor.skin.check()
	for i in 200:
		await tree.process_frame
		if actor.skin.fig != null:
			break
	check(actor.skin.stands() and actor._torso.layers == 0, "de perto, volta")
	actor.free()
	cam.free()


## Quem espera a vez de ser montado não refaz a conta da pessoa em todo quadro (com a câmera no meio da praça isso custava metade do FPS).
func test_who_waits_for_a_turn_does_not_work_every_frame() -> void:
	var actor := _actor()
	PersonSkin._building = actor.skin # a vez é de outro
	actor.skin.due = true
	var before := Time.get_ticks_usec()
	for i in 200:
		actor.skin.refit(1)
	var spent := (Time.get_ticks_usec() - before) / 200.0
	PersonSkin._building = null
	check(actor.skin.due and spent < 12.0, "esperar custa quase nada (%.1f us por pessoa e quadro)" % spent)
	actor.free()


class HookSpy extends Rig:
	var node: Node3D
	var held := false
	func attach(_instance: RID) -> void:
		held = node.is_inside_tree() # antes disso a própria malha solta os ossos ao entrar


## Quem muda de lugar na árvore (o morto, quem entra em casa) continua preso aos ossos, em vez de voltar à pose do molde.
func test_the_bones_hold_when_the_person_changes_parent() -> void:
	var actor := _actor()
	var spy := HookSpy.new()
	spy.node = actor.skin.fig.mesh_node
	var before = actor.skin.fig.rig
	actor.skin.fig.rig = spy
	var other := Node3D.new()
	tree.root.add_child(other)
	actor.reparent(other)
	check(spy.held, "presa depois de a malha entrar na árvore")
	actor.skin.fig.rig = before
	other.free()


## A forma de poder inteira, do dado, no corpo que se vê: tamanho, pele, cabelo, olhos, roupa, luz, peças e a energia da troca.
func test_a_power_form_shows_on_the_new_body() -> void:
	var form: Dictionary = Presentation.parse({"forms": [FORM]}).forms["forma-do-teste"]
	var actor := _actor()
	var skin = actor.skin
	var tall := _head_y(actor)
	var before: Dictionary = skin.fig.form.paint
	var body = PowerBody.new(actor)
	actor.power = body
	body.wear(form)
	body.step(1.0 / 60.0)
	check(skin.fig.mesh_node.material_overlay != null, "a energia da troca passa pelo corpo novo")
	check(skin.due, "e o corpo se refaz")
	skin.refit(0, true)
	for i in 90:
		body.step(1.0 / 60.0)
		actor.advance(1.0 / 60.0)
	var paint: Dictionary = skin.fig.form.paint
	check(skin.fig.mesh_node.material_overlay == null, "que apaga no fim")
	check(absf(_head_y(actor) / tall - 1.3) < 0.03, "cresceu 1,3 vez: %.2f" % (_head_y(actor) / tall))
	eq(Color(paint.top_tone, 1.0), Color("#224466"), "a roupa do dado")
	eq(Color(paint.eye_tone, 1.0), Color("#00ffee"), "o olho do dado")
	check(paint.skin_tone.g > paint.skin_tone.r and before.skin_tone.g < before.skin_tone.r, "a pele tomou o tom")
	check(absf(paint.hair_tone.h - Color("#ff00aa").h) < 0.03, "o cabelo do dado")
	check(skin._aura.g > 0.05 and skin._aura.a > 0.1, "a roupa e o cabelo acendem: %s" % skin._aura)
	check(skin._crest != null and skin._crest.mesh == actor._hair_mesh.mesh and skin.fig.form.cut == "", "o cabelo que se ergue no lugar do penteado")
	eq(body._parts.size(), 7, "todas as peças")
	var r: Rig = skin.fig.rig
	for entry in body._parts:
		var node: MeshInstance3D = entry[0]
		check(skin.is_ancestor_of(node) and node.is_visible_in_tree() and node.layers == 1, "%s à vista" % entry[1].anchor)
		var bone: int = {"head": Rig.HEAD, "hand": Rig.HAND_L, "foot": Rig.FOOT_L, "wais": Rig.PELVIS, "back": Rig.CHEST}[String(entry[1].anchor).left(4)]
		var least := INF
		for b in ([bone, bone + 6] if bone == Rig.HAND_L else ([bone, bone + 3] if bone == Rig.FOOT_L else [bone])):
			least = minf(least, node.global_position.distance_to(skin.global_transform * r.at[b]))
		check(least < 0.36, "%s junto do osso: %.2f" % [entry[1].anchor, least])
	body.wear({})
	check(skin.due, "sem a forma, outra vez")
	skin.refit(0, true)
	for i in 60:
		body.step(1.0 / 60.0)
		actor.advance(1.0 / 60.0)
	check(skin.fig.form.paint.hash() == before.hash() and skin._crest == null and skin._aura == Color(0, 0, 0, 0), "volta sem resíduo")
	actor.free()


## Longe, na bolha e na primeira pessoa quem se desenha é o boneco: as peças da forma voltam para ele.
func test_the_pieces_go_with_whoever_is_drawn() -> void:
	var form: Dictionary = Presentation.parse({"forms": [FORM]}).forms["forma-do-teste"]
	var actor := _actor()
	actor.power = PowerBody.new(actor)
	actor.power.wear(form, true)
	check(actor.power._parts.all(func(e): return actor.skin.is_ancestor_of(e[0])), "no corpo novo")
	actor.set_far(true)
	check(actor.power._parts.all(func(e): return not actor.skin.is_ancestor_of(e[0])), "de longe, no boneco")
	actor.set_far(false)
	actor.advance(0.05)
	check(actor.power._parts.all(func(e): return actor.skin.is_ancestor_of(e[0])), "de volta")
	actor.free()


func _hoe(actor) -> void:
	actor._set_tool_kind("hoe")
	actor._get_tool().visible = true


func _drawn(actor) -> Array:
	return actor.find_children("*", "GeometryInstance3D", true, false).filter(func(n): return n.is_visible_in_tree() and n.layers != 0 and n.transparency < 1.0)


## Rápido demais para o olho comum: some com tudo o que veste, segura e leva, em qualquer troca de vista, e volta inteiro.
func test_a_blurred_runner_is_not_seen_at_all() -> void:
	var kit = preload("res://tests/test_design_held_47.gd").new()
	for case in ["ferramenta", "carro", "saco", "forma", "muleta", "longe"]:
		var actor := _actor()
		match case:
			"ferramenta": _hoe(actor)
			"carro":
				actor.spec = actor.spec.merged({"held": {"item_id": 4, "design_id": 9010, "pose": "hold"}}, true)
				actor.set_held_design(kit._cart(9010))
				actor._refresh_held()
				check(actor._held.get_parent() == actor, "o carro vai atrás, fora do corpo")
			"saco":
				actor._sack = preload("res://Scenes/npc_props.gd").sack(actor._body, {"total": 3, "name": "trigo", "color": Color.TAN})
			"forma":
				actor.power = PowerBody.new(actor)
				actor.power.wear(Presentation.parse({"forms": [FORM]}).forms["forma-do-teste"])
			"muleta":
				actor.look = {"person": {"missing": [{"limb": "leg", "side": "L", "level": 1.0, "aid": "crutch"}]}}
		actor.skin.refit(0, true)
		actor.advance(0.05)
		var before := _drawn(actor)
		check(before.size() > 0 and actor.skin.visible, "%s: à vista (%d peças)" % [case, before.size()])
		actor.blurred = true
		eq(_drawn(actor), [], "%s: correndo, nada dele se vê" % case)
		for i in 4:
			actor.advance(0.05)
		if case == "longe":
			actor.set_far(true)
			actor.set_far(false)
			actor.set_detail(false)
			actor.set_detail(true)
			actor.advance(0.05)
		eq(_drawn(actor).map(func(n): return str(n.get_path())), [], "%s: nem na pose seguinte" % case)
		actor.blurred = false
		actor.advance(0.05)
		check(_drawn(actor).size() == before.size() and actor.skin.visible, "%s: volta inteiro (%d de %d)" % [case, _drawn(actor).size(), before.size()])
		actor.free()


## #1361: o rastro pede a pessoa na pose de agora, com o que ela leva, sem remontar nada, mesmo enquanto ela não se vê.
func test_the_trail_can_ask_for_the_person_as_she_is_now() -> void:
	var actor := _actor()
	_hoe(actor)
	actor.advance(0.05)
	actor.blurred = true
	actor.glide_to(Vector3(0, 0, 6), 2.0)
	var poses := []
	for i in 2:
		for k in 8:
			actor.advance(0.05)
		var shape: int = actor.skin._shape
		var echo: Node3D = actor.skin.echo()
		tree.root.add_child(echo)
		var body: MeshInstance3D = echo.get_child(0)
		check(body.mesh == actor.skin.fig.mesh_node.mesh and actor.skin._shape == shape, "a mesma malha, sem outra montagem")
		check(body.global_position.distance_to(actor.skin.fig.mesh_node.global_position) < 0.001 and body.is_visible_in_tree(), "no lugar dela, à vista")
		check(echo.get_child_count() >= 2, "com o que ela segura")
		eq(body.get_instance_shader_parameter("top_tone"), actor.skin.fig.form.paint.top_tone, "na cor da roupa dela")
		poses.append(actor.skin.fig.rig.at[Rig.FOOT_L])
		echo.free()
	check(poses[0] != poses[1], "e a pose segue mesmo sem ninguém a ver")
	actor.free()


## Quem voa sobe o que o motor manda, sem esticar a perna, e deitado no ar vai inteiro.
func test_who_flies_goes_up_whole() -> void:
	var actor := _actor()
	var ground := _head_y(actor)
	var stood: float = actor._head.global_position.y
	var body = PowerBody.new(actor)
	actor.power = body
	body.lift = 2.0
	body.strike_pose("hover")
	for i in 60:
		actor.advance(1.0 / 60.0)
	var doll: float = actor._head.global_position.y
	check(absf(_head_y(actor) - ground - (doll - stood)) < 0.25, "subiu com o boneco: %.2f e %.2f" % [_head_y(actor) - ground, doll - stood])
	body.strike_pose("fly")
	for i in 90:
		actor.advance(1.0 / 60.0)
	var r: Rig = actor.skin.fig.rig
	var trunk := (r.at[Rig.NECK] - r.at[Rig.PELVIS]).normalized()
	var legs := (r.at[Rig.PELVIS] - (r.at[Rig.FOOT_L] + r.at[Rig.FOOT_R]) * 0.5).normalized()
	check(trunk.dot(legs) > 0.75, "as pernas seguem o tronco: %.2f" % trunk.dot(legs))
	actor.free()


## #1368: a câmera descarta quem está fora da caixa da malha; ela sobe com quem voa e volta com quem pousa.
func test_who_flies_stays_in_view() -> void:
	var actor := _actor()
	var body = PowerBody.new(actor)
	actor.power = body
	var node: MeshInstance3D = actor.skin.fig.mesh_node
	var rest := node.custom_aabb
	for step in [["", 0.0], ["hover", 0.5], ["hover", 30.0], ["fly", 30.0], ["fly", 4.0], ["land", 0.0]]:
		body.lift = step[1]
		body.strike_pose(step[0])
		for i in 90:
			actor.advance(1.0 / 60.0)
			var r: Rig = actor.skin.fig.rig
			for bone in [Rig.HEAD, Rig.PELVIS, Rig.HAND_L, Rig.HAND_R, Rig.FOOT_L, Rig.FOOT_R]:
				if not node.custom_aabb.has_point(r.at[bone]):
					failures.append("%s a %.1f: o osso %d em %s fora da caixa %s" % [step[0], step[1], bone, r.at[bone], node.custom_aabb])
					actor.free()
					return
	eq(node.custom_aabb, rest, "no chão, a caixa de sempre")
	actor.free()


## #1368: avançar no ar é andar para o motor, e a passada punha a bacia à altura das pernas sobre o chão: quem voava em frente era desenhado na rua,
## lá embaixo, e sumia da vista. O mesmo para quem anda num telhado.
func test_who_moves_up_there_is_drawn_up_there() -> void:
	var actor := _actor()
	var body = PowerBody.new(actor)
	actor.power = body
	body.lift = 10.0
	for pose in ["fly", "hover", "glide", ""]:
		body.strike_pose(pose)
		for i in 60:
			actor.advance(1.0 / 60.0)
		var still: float = actor.skin.fig.rig.at[Rig.HEAD].y
		actor._rig.gait = 1.0
		actor.skin._posed = -1000
		actor.skin.follow()
		var moving: float = actor.skin.fig.rig.at[Rig.HEAD].y
		check(still > 10.0 and absf(moving - still) < 0.35, "'%s': a cabeça a %.2f parado e a %.2f avançando" % [pose, still, moving])
	actor.free()


## #1368: o tamanho na tela é o de onde a pessoa é desenhada: pairando perto da câmera tem a malha de perto, e não vira um ponto na distância.
func test_who_hovers_near_the_camera_has_the_near_mesh() -> void:
	var cam := _camera(Vector3(0, 200.5, 1.5))
	cam.look_at(Vector3(0, 200.5, 0))
	var actor := _actor()
	actor.power = PowerBody.new(actor)
	actor.power.lift = 200.0 / actor.scale.y
	actor.skin.refit(1, true)
	actor.skin.pinned = false
	actor.skin.check()
	check(actor.skin.fig != null, "não perde o corpo")
	for i in 200: # a malha de perto é montada fora do quadro, quando chega a vez
		if actor.skin.level == 0 and actor.skin._job < 0:
			break
		await tree.process_frame
		actor.skin.check()
	eq(actor.skin.level, 0, "e tem a malha de perto")
	actor.free()
	cam.free()


## O véu do pulo do tempo apanha também o corpo que ficou pronto depois da lista de peças.
func test_the_veil_fades_a_body_that_came_late() -> void:
	var actor := _actor()
	actor.skin.free()
	actor.skin = null
	actor.skin = PersonSkin.put_on(actor, false)
	actor.skin.pinned = true
	var veil := SkipVeil.new()
	actor.veil = veil
	veil._fade(actor, 0.5)
	actor.skin.refit(1, true)
	check(actor.skin.fig.mesh_node.transparency > 0.4, "nasce esmaecido: %.2f" % actor.skin.fig.mesh_node.transparency)
	veil._fade(actor, 1.0)
	check(actor.skin.fig.mesh_node.transparency == 0.0, "e volta inteiro")
	actor.free()


## Quem se deita tira o chapéu; quem se levanta o põe.
func test_nobody_sleeps_with_the_hat_on() -> void:
	var actor := _actor(4, {"stage": "Adult", "age": 40, "sex": "Male", "height_cm": 172, "profession_name": "Lavrador"})
	if actor._hat == null:
		actor._set_hat("straw")
		actor.skin.refit(0, true)
		actor.advance(0.05)
	check(actor.skin.fig.form.hat != "", "de chapéu")
	actor.skin.due = false
	actor.set_use_motion("sleep")
	actor.advance(0.05)
	check(actor.skin.due, "deitado, o corpo se refaz")
	actor.skin.refit(0, true)
	eq(actor.skin.fig.form.hat, "", "sem chapéu")
	actor.free()


## Sujar ou desbotar a roupa só muda a cor: a malha não se refaz.
func test_dirt_and_wear_do_not_rebuild_the_mesh() -> void:
	var actor := _actor()
	actor.apply_outfit({"kind": "work", "color": "#3366aa", "dirt": 10, "condition": 100})
	actor.skin.refit(0, true)
	var mesh: Mesh = actor.skin.fig.mesh_node.mesh
	var tone: Color = actor.skin.fig.form.paint.top_tone
	actor.apply_outfit({"kind": "work", "color": "#3366aa", "dirt": 80, "condition": 40})
	actor.skin.refit(0)
	check(actor.skin._job < 0 and actor.skin.fig.mesh_node.mesh == mesh, "a mesma malha")
	check(actor.skin.fig.form.paint.top_tone != tone, "outra cor: %s" % actor.skin.fig.form.paint.top_tone)
	actor.free()


## Uma rua inteira que entra na tela: uma pessoa montada por vez, a maior na frente.
func test_a_street_that_comes_into_view_is_built_one_by_one() -> void:
	for row in [["longe", 8.5, 0.3, 1], ["a poucos passos", 0.0, 1.5, PersonSkin.LINES]]: # #1399: perto e ainda sem corpo, algumas de uma vez
		var cam := _camera(Vector3(0, 1.0, 6.0))
		var all := []
		for i in 6:
			var actor := NpcActor.new()
			tree.root.add_child(actor)
			actor.setup(20 + i, Vector2i.ZERO, IDLE, ActionLabels.new(), {})
			actor.apply_observable(ADULT)
			actor.global_position = Vector3(i - 3, 0, -float(row[1]) - i * float(row[2]))
			all.append(actor)
		var most := 0
		var order := []
		for f in 600:
			for actor in all:
				actor.skin.check() if actor.skin.fig == null else actor.skin.follow()
			await tree.process_frame
			most = maxi(most, all.filter(func(a): return a.skin._job >= 0).size())
			for a in all:
				if a.skin.fig != null and not order.has(a.npc_id):
					order.append(a.npc_id)
			if order.size() == all.size():
				break
		eq(order.size(), all.size(), "%s: todos ficaram prontos" % row[0])
		check(most <= int(row[3]), "%s: %d montagens de uma vez" % [row[0], most])
		if row[0] != "longe":
			check(order.find(20) <= 2, "o de perto não fica para o fim: %s" % [order])
		for actor in all:
			actor.free()
		cam.free()


## De volta da figura de longe só um corpo se desenha, com a sombra dele; e na primeira pessoa a própria cabeça não entra na tela.
func test_only_one_body_is_drawn_after_every_change_of_view() -> void:
	var actor := _actor()
	var shadow: int = actor.skin.fig.mesh_node.cast_shadow
	actor.set_far(true)
	check(not actor.skin.visible and actor._torso.layers == 1, "de longe, o boneco")
	actor.set_far(false)
	check(actor.skin.visible and actor._torso.layers == 0, "de perto, no mesmo quadro, só o corpo novo")
	actor.advance(0.05)
	eq(actor.skin.fig.mesh_node.cast_shadow, shadow, "com a sombra de antes")
	actor.set_first_person(true)
	actor.advance(0.05)
	check(not actor.skin.visible and actor._skin_mesh.layers == NpcActor.OWN_HEAD_LAYER and actor._torso.layers == 1, "primeira pessoa: os braços do boneco, sem a cabeça (%d)" % actor._skin_mesh.layers)
	actor.set_first_person(false)
	actor.advance(0.05)
	check(actor.skin.visible and actor._skin_mesh.layers == 0, "e volta")
	actor.free()


## O formato do rosto que o jogador escolhe ao criar a pessoa muda o rosto dela.
func test_the_face_shape_of_the_creator_changes_the_face() -> void:
	var wide := []
	for shape in [0, 50, 100]:
		var actor := NpcActor.new()
		actor.setup(5, Vector2i.ZERO, IDLE, null, {"skin_tone": 40, "hair_tone": 30, "hair_curl": 10, "build": 50, "face_shape": shape})
		actor.apply_observable(ADULT)
		PersonSkin.put_on(actor)
		wide.append(float(actor.skin.fig.form.traits.get("face_w", 0.0)) - float(actor.skin.fig.form.traits.get("long", 0.0)))
		actor.free()
	check(wide[1] - wide[0] > 0.5 and wide[2] - wide[1] > 0.5, "de comprido a largo: %s" % [wide])


## Chegando perto e voltando, em nenhum quadro falta corpo: até a malha nova chegar fica a de antes, ou o boneco. (A malha trazer a pessoa inteira
## em cada nível é de test_people_look_1188::test_what_the_card_swaps_in_is_the_whole_person.)
func test_there_is_a_body_in_every_frame_while_the_mesh_changes() -> void:
	var cam := _camera(Vector3(0, 1.0, 60.0))
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(31, Vector2i.ZERO, IDLE, ActionLabels.new(), {})
	actor.apply_observable(ADULT)
	actor.set_detail(true)
	var seen := {}
	var empty := []
	var both := []
	for far in [60.0, 14.0, 5.0, 1.7, 5.0, 14.0, 60.0, 1.7]:
		cam.global_position = Vector3(0, 1.0, far)
		for f in 90:
			actor.advance(0.05)
			await tree.process_frame
			var fig = actor.skin.fig if actor.skin != null else null
			var new_one: bool = fig != null and fig.mesh_node.is_visible_in_tree() and fig.mesh_node.mesh != null and fig.mesh_node.mesh.get_surface_count() > 0
			var doll: bool = actor._torso.is_visible_in_tree() and actor._torso.layers != 0
			if not (new_one or doll): empty.append(far)
			if new_one and doll: both.append(far)
			seen[actor.skin.level if new_one else -1] = true
			if f > 8 and actor.skin != null and actor.skin._job < 0 and not actor.skin.due: break
	check(empty.is_empty(), "quadros sem corpo a %s" % [empty])
	check(both.is_empty(), "quadros com dois corpos a %s" % [both])
	check(seen.has(-1) and seen.has(0) and seen.size() >= 4, "o passeio passou pelo boneco e pelas malhas (%s)" % [seen.keys()])
	actor.free()
	cam.free()


## Quem anda e posa 62 vezes por segundo não treme: nos quadros entre uma pose e outra o corpo, a roupa e a ferramenta vão juntos com a pessoa.
func test_between_two_poses_body_clothes_and_tool_go_together() -> void:
	const Kit := preload("res://tests/test_grips_1188.gd")
	for fps in [60.0, 104.0, 144.0]:
		var actor := _actor()
		var skin = actor.skin
		_hoe(actor)
		for i in 20: actor.advance(0.05)
		skin._seen_frac = 0.12
		actor.routed = true; actor.stepping = true
		var last := 0
		var waited := 0
		var worst := 0.0
		var apart := 0.0
		for f in int(fps):
			var now := int((f + 1) * 1000.0 / fps)
			actor.position.x += 1.4 / fps # anda: a pessoa inteira sai do lugar em todo quadro
			var before: Transform3D = skin.global_transform.affine_inverse() * actor._get_tool().global_transform
			if now - last < skin.pace():
				waited += 1
				apart = maxf(apart, before.origin.distance_to(skin.global_transform.affine_inverse() * actor._get_tool().global_position))
				check(skin.fig.mesh_node.global_transform.origin.distance_to(skin.global_position) < 0.001, "a malha está onde a pessoa está")
			else:
				last = skin.next_turn(last, now)
				actor.advance(1.0 / fps)
			if actor._get_tool().is_visible_in_tree():
				worst = maxf(worst, minf(Kit.gap(actor._get_tool(), Kit.palm(actor, 0)), Kit.gap(actor._get_tool(), Kit.palm(actor, 1))))
		check(waited > 0 or fps <= 60.0, "a %d FPS houve quadros entre poses" % fps)
		check(worst < Kit.NEAR_M and apart < 0.001, "a %d FPS a ferramenta fica na mão em todo quadro (%.1f cm)" % [fps, worst * 100.0])
		actor.free()


## Quem não se vê (dentro de casa, atrás da câmera) não segura a malha cheia; à vista de novo, ela volta.
func test_who_is_not_seen_gives_back_the_full_mesh() -> void:
	var cam := _camera(Vector3(0, 0.9, 1.6))
	var actor := _actor()
	actor.skin.pinned = false
	actor.skin.check()
	eq(actor.skin.level, 0, "de perto, a cheia")
	actor.visible = false
	PersonSkin._sent_at = -100; PersonSkin._bid = 0.0
	actor.skin.rest_hidden()
	for i in 300:
		if actor.skin._job < 0: break
		await tree.process_frame
	eq(actor.skin.level, PersonSkin.HIDDEN_LEVEL, "escondida, a média")
	check(actor.skin.fig.mesh_node.mesh != null, "e continua com corpo")
	actor.visible = true
	for i in 300:
		actor.advance(0.02)
		check(actor.skin.visible and actor.skin.level <= 1, "ao sair, em nenhum quadro a malha de longe nem o boneco (nível %d)" % actor.skin.level)
		if actor.skin.level == 0 and actor.skin._job < 0: break
		await tree.process_frame
	eq(actor.skin.level, 0, "à vista, a cheia de novo")
	cam.look_at(Vector3(0, 0.9, 9.0))
	check(PersonSkin.level_for(PoseLod.size_frac(cam, actor.global_position, 1.0, 16.0 / 9.0), 0) == 1, "atrás da câmera, a média")
	for turn in 12: # a câmera vira depressa, de costas até de frente
		cam.rotate_y(PI / 12.0)
		actor.advance(0.02)
		await tree.process_frame
		check(actor.skin.visible and actor.skin.level <= 1, "virando depressa, no pior caso a média (nível %d)" % actor.skin.level)
	actor.free()
	cam.free()


## A conta curta dos ossos (tronco e membros já no lugar) dá o mesmo corpo que a inteira, parado, andando, com peça na mão e de longe.
func test_the_short_way_puts_every_bone_where_the_long_one_does() -> void:
	for level in [0, 2]:
		for walks in [false, true]:
			var actor := _actor()
			actor.skin.refit(level, true)
			_hoe(actor)
			if walks:
				actor.routed = true; actor.stepping = true
			for i in 30:
				if walks: actor.position.x += 0.03
				actor.advance(0.03)
			var r = actor.skin.fig.rig
			actor.skin._posed = -1000
			actor.skin.follow()
			var at: PackedVector3Array = r.at.duplicate()
			var turn: Array = r.turn.duplicate()
			r.apply(true)
			var off := 0.0
			for i in r.JAW:
				if r.coarse and r.SMALL[i]: continue
				off = maxf(off, at[i].distance_to(r.at[i]) + (turn[i].x - r.turn[i].x).length() + (turn[i].y - r.turn[i].y).length())
			check(off < 0.002, "nível %d, andando %s: %.4f" % [level, walks, off])
			actor.free()


## Num grupo colado na câmera a malha cheia fica com os dois maiores na tela (e com quem se escolheu); os outros usam a média, e ninguém fica sem corpo.
func test_only_the_closest_two_carry_the_full_mesh() -> void:
	var cam := _camera(Vector3(0, 0.6, 1.4))
	var group := []
	for i in 5:
		var actor := _actor(30 + i)
		actor.position = Vector3(0.12 * (i - 2), 0, 0.1 * i)
		actor._from = actor.position; actor._to = actor.position
		actor.skin.pinned = false
		group.append(actor)
	for i in 400:
		for actor in group: actor.skin.check()
		await tree.process_frame
	eq(group.map(func(one): return one.skin.level), [1, 1, 1, 0, 0], "os dois da frente")
	group[0]._selected = true
	for i in 200:
		for actor in group: actor.skin.check()
		await tree.process_frame
	eq(group[0].skin.level, 0, "o escolhido também")
	group[4].free()
	for i in 200:
		for actor in group.slice(0, 4): actor.skin.check()
		await tree.process_frame
	eq(group[2].skin.level, 0, "quando um sai, o seguinte toma o lugar")
	for actor in group.slice(0, 4): actor.free()
	cam.free()


## #1361: correndo, o corpo novo também corre: o cotovelo dobrado perto de 90 graus, os braços em vaivém e a mão junto do corpo.
func test_who_runs_pumps_the_bent_arms() -> void:
	var actor := _actor()
	actor.running = true
	actor.routed = true; actor.stepping = true
	var bends := []; var ahead := []
	for i in 240:
		actor.position.z += 0.05
		actor.advance(1.0 / 60.0)
		if i < 120: continue
		var r = actor.skin.fig.rig
		var up: Vector3 = (r.at[r.FORE_L] - r.at[r.ARM_L]).normalized(); var low: Vector3 = (r.at[r.HAND_L] - r.at[r.FORE_L]).normalized()
		bends.append(rad_to_deg(up.angle_to(low))); ahead.append(r.at[r.HAND_L].z - r.at[r.ARM_L].z)
	check(actor._rig.run > 0.8, "corre (%.2f)" % actor._rig.run)
	check(bends.min() > 50.0 and bends.max() < 135.0, "o cotovelo fica dobrado (de %.0f a %.0f graus)" % [bends.min(), bends.max()])
	check(ahead.max() - ahead.min() > 0.2, "e a mão vai e vem (%.2f m)" % (ahead.max() - ahead.min()))
	actor.free()


## #1361: a rajada de quem passou correndo acha a malha do corpo novo, e só enquanto é ela que se desenha.
func test_the_gust_finds_the_new_body() -> void:
	var actor := _actor()
	actor.advance(0.02)
	eq(actor.skin.gust_mesh(), actor.skin.fig.mesh_node, "a malha da pessoa")
	eq(preload("res://Scenes/speed/speed_gusts.gd").parts_of(actor).size(), 1, "é a peça que a rajada move")
	actor.set_far(true)
	actor.skin.follow()
	eq(actor.skin.gust_mesh(), null, "a figura de longe não é este corpo")
	actor.free()


## #1361: o corpo novo ficou pronto no meio da corrida ou da rajada: o pano que voa passa a ser o dele, sem esperar o vento mudar.
func test_the_gust_goes_over_to_the_new_body_when_it_is_ready() -> void:
	var gusts: Node = preload("res://Scenes/speed/speed_gusts.gd").new()
	tree.root.add_child(gusts)
	var actor := _actor()
	var skin = actor.skin
	actor.skin = null
	var pull := Vector3(-1.0, 0.0, 0.0)
	gusts.run(actor, 28.0, false, pull)
	gusts._blow(actor, Vector3.RIGHT, 0.0)
	gusts.step(0.01)
	check(gusts._runners.values()[0].parts.size() > 1, "antes, voam as peças do boneco")
	check(gusts.swept.values()[0].parts.size() > 1, "e a rajada também as acha")
	actor.skin = skin
	gusts.run(actor, 28.0, false, pull)
	gusts.step(0.01); gusts.step(0.01)
	for one in [gusts._runners.values()[0], gusts.swept.values()[0]]:
		eq(one.parts.size(), 1, "depois, uma malha só")
		eq(one.parts[0][0], skin.fig.mesh_node, "a do corpo novo")
	actor.free()
	gusts.free()


## #1379: a peça do boneco só troca de camada fora de cena: ligada à luz, derrubava o jogo ao fechar.
func test_the_doll_leaves_the_scene_before_it_changes_layers() -> void:
	var text := FileAccess.get_file_as_string("res://Scenes/people/person_skin.gd")
	eq(text.count(".layers = "), 1, "só `_set_layers` troca a camada")
	check(text.find("instance_set_visible(piece.get_instance(), false)") < text.find("piece.layers = value"), "e tira a peça de cena antes")
