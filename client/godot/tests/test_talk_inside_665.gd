extends "res://tests/test_base.gd"
## #665: a conversa dentro de casa. Em cada cômodo da casa do menu (a planta do motor), com o par a uma célula ou mais perto, em qualquer
## rumo de partida: os dois corpos inteiros na tela, sem um tapar o outro, cada um com 120 px ou mais a 1600×900, e o braço da câmera de
## cômodo não cresce mais que 10% por causa do giro. Na main a câmera ficava no rumo de antes e um corpo tapava o outro.

const InteriorView := preload("res://Scenes/interior_view.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const WorldStore := preload("res://Store/world_store.gd")
const TalkProbe := preload("res://Scenes/dev/talk_probe.gd")
const Grid := preload("res://Scenes/grid.gd")

const SCREEN := Vector2i(1600, 900)
const PANELS := [Rect2(1144, 64, 440, 820), Rect2(16, 475, 320, 410)] ## a coluna da conversa e o cartão do corpo
const MIN_TALL_PX := 120.0
const MAX_GROWTH := 1.10
const DT := 0.016
const MOST_TURN := 3.0 ## graus por quadro de 16 ms (o teto da mola são 2,75°); com o rumo trocado de uma vez eram 28° num giro de 90° e 56° num de 180°
const NEAR := 0.7 ## células: o par mais junto que a separação dos corpos deixa


func _house() -> Dictionary:
	var store := WorldStore.new()
	store._load_interior(JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/menu_family_house.json")))
	return store.interior


func _body(id: int, at: Vector2, height_scale: float) -> Node3D:
	var actor := NpcActor.new()
	actor.setup(id, Vector2i(at), -1, ActionLabels.new())
	tree.root.add_child(actor)
	actor.position = Vector3(at.x, 0, at.y) * Grid.CELL
	actor.scale = Vector3.ONE * height_scale
	return actor


func _run(rig: Node3D, view: Node3D, frames: int) -> float:
	var worst := 0.0 # o maior giro da vista num quadro, em graus
	for i in frames:
		var was: float = rig.view_yaw
		rig._process(DT)
		worst = maxf(worst, rad_to_deg(absf(wrapf(rig.view_yaw - was, -PI, PI))))
		view.set_view_direction(rig.camera.global_transform.basis.z)
		view.update_near(rig.camera.global_position)
	return worst


## A casa do menu, a tela de 1600×900 e a lista do que a câmera desvia.
func _stage() -> Array:
	var info := _house()
	var view := InteriorView.new()
	tree.root.add_child(view)
	view.immersive = true
	view.show_interior(info, Vector2i.ZERO, ActionLabels.new(), int(info.get("buildingTypeId", -1)))
	view.set_floor(0)
	var screen := SubViewport.new()
	screen.size = SCREEN
	tree.root.add_child(screen)
	return [view, screen]


## A câmera de 3ª pessoa assentada atrás de `own`, com a roda em `zoom`.
func _rig(view: Node3D, screen: SubViewport, own: Node3D, yaw_deg: float, zoom: float = 1.0) -> Node3D:
	view.guide_body(1, own, 0)
	var rig := CameraRig.new()
	rig.add_child(Node3D.new())
	screen.add_child(rig)
	rig.blockers = func() -> Array: return [[-1, view.floor_box(), view.floor_box(), view.wall_boxes(), true, view.room_boxes()]]
	rig.set_mode(rig.THIRD)
	rig.yaw = deg_to_rad(yaw_deg)
	rig.third_scale = zoom
	rig.follow(own)
	return rig


## O par em `own_at` e `other_at` (células) com a câmera assentada antes e depois da conversa: {before, after, me, them}.
func _talk(view: Node3D, screen: SubViewport, own_at: Vector2, other_at: Vector2, sizes: Array, yaw_deg: float, zoom: float = 1.0) -> Dictionary:
	var own := _body(1, own_at, sizes[0])
	var other := _body(2, other_at, sizes[1])
	var rig := _rig(view, screen, own, yaw_deg, zoom)
	rig.set_scene_framing(true, other) # a cena sem o giro: o braço de antes
	_run(rig, view, 200)
	var before: float = rig.arm
	rig.set_scene_framing(false)
	rig.frame_talk(other, func() -> Array: return PANELS)
	var per_frame := _run(rig, view, 200)
	var out := {"before": before, "after": rig.arm, "me": TalkProbe.body_rect(rig.camera, own), "them": TalkProbe.body_rect(rig.camera, other), "turn": per_frame,
		"total": rad_to_deg(absf(wrapf(rig.yaw - deg_to_rad(yaw_deg), -PI, PI)))}
	view.release_guided()
	for node in [rig, own, other]:
		node.free()
	return out


func _check_whole(m: Dictionary, tag: String) -> void:
	var frame := Rect2(Vector2.ZERO, SCREEN)
	check(m.me.size.y > 0.0 and m.them.size.y > 0.0 and frame.encloses(m.me) and frame.encloses(m.them), "os dois inteiros: %s" % tag)
	check(TalkProbe.gap(m.me, m.them) > 0.0, "sem sobreposição: %s" % tag)
	check(not PANELS.any(func(panel): return panel.intersects(m.me) or panel.intersects(m.them)), "nenhum sob o painel: %s" % tag)
	check(minf(m.me.size.y, m.them.size.y) >= MIN_TALL_PX, "%.0f px de altura: %s" % [minf(m.me.size.y, m.them.size.y), tag])


func test_in_every_room_both_bodies_are_whole_and_apart_and_the_camera_stays_close() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var made := _stage()
	var view: Node3D = made[0]
	var screen: SubViewport = made[1]
	var least_gap := INF
	var least_tall := INF
	var most_growth := 0.0
	var worst_turn := 0.0
	for room: AABB in view.room_boxes():
		var mid := Vector2(room.get_center().x, room.get_center().z) / Grid.CELL
		for yaw_deg in [0.0, 45.0, 90.0, 180.0, 250.0]:
			for step: Vector2 in [Vector2(1, 0), Vector2(0, 1), Vector2(NEAR, 0), Vector2(NEAR, NEAR) * 0.75]:
				for sizes in [[1.07, 1.0], [1.14, 0.75]]: # dois adultos; um adulto alto e uma criança
					var m := _talk(view, screen, mid - step * 0.5, mid + step * 0.5, sizes, yaw_deg)
					var tag := "corpos %s em %s, distância %s, giro %s: %s" % [sizes, mid, step, yaw_deg, m]
					_check_whole(m, tag)
					check(m.after <= m.before * MAX_GROWTH, "o braço foi de %.2f a %.2f: %s" % [m.before, m.after, tag])
					least_gap = minf(least_gap, TalkProbe.gap(m.me, m.them))
					least_tall = minf(least_tall, minf(m.me.size.y, m.them.size.y))
					most_growth = maxf(most_growth, m.after / m.before)
					worst_turn = maxf(worst_turn, m.turn)
			var along := Vector2(1, 0) if room.size.x > room.size.z else Vector2(0, 1)
			for far in [2.0, 3.0]: # o par em pontas do cômodo (o motor pôs o outro num móvel com a conversa aberta): cabe, mesmo que a câmera recue
				_check_whole(_talk(view, screen, mid - along * far * 0.5, mid + along * far * 0.5, [1.07, 1.0], yaw_deg), "longe (%.0f) em %s, giro %s" % [far, mid, yaw_deg])
	print("  conversa em casa: folga menor %.0f px, corpo menor %.0f px, braço até %.2f do de antes, giro até %.1f° por quadro" % [least_gap, least_tall, most_growth, worst_turn])
	check(worst_turn <= MOST_TURN, "a vista gira no máximo %.1f° por quadro (foram %.1f°)" % [MOST_TURN, worst_turn])
	view.free()
	screen.free()
	Grid.floor_meters = kept


## #308: a casa num lote da encosta (o patamar a 24 m): quem conversa é desenhado no espaço da casa, e o quadro é o mesmo do plano.
func test_the_house_on_a_hillside_frames_the_pair_as_on_the_plain() -> void:
	var made := _stage()
	var view: Node3D = made[0]
	var room: AABB = view.room_boxes()[0]
	var mid := Vector2(room.get_center().x, room.get_center().z) / Grid.CELL
	var seen: Array = []
	for terrace in [0.0, 16.0]:
		view.position.y = terrace
		var own := _body(1, mid - Vector2(0.5, 0), 1.07)
		var other := _body(2, mid + Vector2(0.5, 0), 1.0)
		other.reparent(view, false)
		var rig := _rig(view, made[1], own, 90.0)
		check(absf(own.global_position.y - terrace) < 0.001 and absf(other.global_position.y - terrace) < 0.001, "os dois no piso da casa")
		_run(rig, view, 100)
		rig.frame_talk(other, func() -> Array: return PANELS)
		_run(rig, view, 200)
		seen.append([TalkProbe.body_rect(rig.camera, own), TalkProbe.body_rect(rig.camera, other), rig.arm])
		_check_whole({"me": seen[-1][0], "them": seen[-1][1]}, "patamar a %.0f" % terrace)
		view.release_guided()
		for node in [rig, own, other]:
			node.free()
	check((seen[0][0] as Rect2).position.distance_to((seen[1][0] as Rect2).position) < 1.0 and absf(seen[0][2] - seen[1][2]) < 0.01, "o mesmo quadro nos dois: %s" % [seen])
	made[0].free()
	made[1].free()


## A roda não muda o tamanho do par: com ela em 1,8 um corpo de 170 px caía a 94. Aproximada (0,4) a câmera recua o que falta para caber.
func test_the_wheel_does_not_shrink_the_pair() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var made := _stage()
	for room: AABB in made[0].room_boxes():
		var mid := Vector2(room.get_center().x, room.get_center().z) / Grid.CELL
		for zoom in [0.4, 1.0, 1.8]:
			for yaw_deg in [0.0, 90.0, 250.0]:
				var m := _talk(made[0], made[1], mid - Vector2(0.5, 0), mid + Vector2(0.5, 0), [1.07, 1.0], yaw_deg, zoom)
				_check_whole(m, "roda em %.1f, giro %.0f, sala em %s" % [zoom, yaw_deg, mid])
				if zoom >= 1.0:
					check(m.after <= m.before * MAX_GROWTH, "roda em %.1f: o braço foi de %.2f a %.2f" % [zoom, m.before, m.after])
	made[0].free()
	made[1].free()
	Grid.floor_meters = kept


## O giro é o menor em que o par cabe com algum braço até o de antes: a conta percorria os braços por fora e aceitava um giro maior mais perto.
func test_the_turn_is_the_least_that_fits_at_any_arm() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var made := _stage()
	var view: Node3D = made[0]
	var turned := 0
	for room: AABB in view.room_boxes():
		var mid := Vector2(room.get_center().x, room.get_center().z) / Grid.CELL
		for yaw_deg in [0.0, 60.0, 135.0, 250.0]:
			for step: Vector2 in [Vector2(1, 0), Vector2(0, 1), Vector2(NEAR, NEAR)]:
				var own := _body(1, mid - step * 0.5, 1.07)
				var other := _body(2, mid + step * 0.5, 1.0)
				var rig := _rig(view, made[1], own, yaw_deg)
				rig.set_scene_framing(true, other)
				_run(rig, view, 200)
				var eye: Vector3 = rig.target + Vector3(0, rig.eye_height() + rig.shoulder_height(), 0)
				var most: float = rig.arm * 1.05
				var least := INF
				for turn in range(0, 181, 15):
					for sign in [1.0, -1.0]:
						for limit in [3.0, (3.0 + most) * 0.5, most]:
							var yaw: float = deg_to_rad(yaw_deg + turn * sign)
							var plan: Dictionary = CameraRig.plan_third(eye, yaw, rig.scene_pitch(), rig.third_distance(), rig.blockers.call(), rig.body_scale(), true, 0.0, minf(limit, most))
							var look := Basis(Vector3.UP, yaw + float(plan.get("swing", 0.0))) * Basis(Vector3.RIGHT, rig.scene_pitch())
							if least == INF and CameraRig.InteriorCamera.talk_fits(Transform3D(look, eye + look.z * float(plan.arm)), rig.camera.fov, Vector2(SCREEN),
									[[own.position, 1.07], [other.position, 1.0]], PANELS):
								least = turn
				rig.set_scene_framing(false)
				rig.frame_talk(other, func() -> Array: return PANELS)
				_run(rig, view, 200)
				var got := rad_to_deg(absf(wrapf(rig.yaw - deg_to_rad(yaw_deg), -PI, PI)))
				check(got <= least + 0.5, "girou %.0f° e bastavam %.0f° (sala em %s, giro %.0f, par %s)" % [got, least, mid, yaw_deg, step])
				turned += int(got > 1.0)
				view.release_guided()
				for node in [rig, own, other]:
					node.free()
	check(turned > 0, "a prova tem casos em que a câmera gira")
	view.free()
	made[1].free()
	Grid.floor_meters = kept


## Fechada a conversa o rumo de antes volta, com a mesma mola; quem mexeu o mouse ou saiu andando fica com o seu.
func test_the_heading_comes_back_unless_the_player_took_it() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var made := _stage()
	var view: Node3D = made[0]
	var room: AABB = view.room_boxes()[0]
	var mid := Vector2(room.get_center().x, room.get_center().z) / Grid.CELL
	for case in ["volta", "mouse no meio do giro", "mouse depois", "andou"]:
		var own := _body(1, mid - Vector2(0, 0.5), 1.07)
		var other := _body(2, mid + Vector2(0, 0.5), 1.0)
		var rig := _rig(view, made[1], own, 0.0)
		_run(rig, view, 100)
		rig.frame_talk(other, func() -> Array: return PANELS)
		if case == "mouse no meio do giro":
			_run(rig, view, 4)
			rig.look(Vector2(40, 0))
			var aimed: float = rig.yaw
			_run(rig, view, 100)
			eq(rig.yaw, aimed, "o mouse cancela o giro da conversa")
		else:
			_run(rig, view, 200)
			check(absf(wrapf(rig.yaw, -PI, PI)) > deg_to_rad(10.0), "preparo: a conversa girou a câmera")
			if case == "mouse depois":
				rig.look(Vector2(40, 0))
		var held: float = rig.yaw
		rig.set_scene_framing(false)
		if case == "andou":
			own.position.x += Grid.units(0.5)
		var worst := _run(rig, view, 200)
		check(worst <= MOST_TURN, "%s: a volta também tem teto (%.1f° num quadro)" % [case, worst])
		check(absf(wrapf(rig.yaw - (0.0 if case == "volta" else held), -PI, PI)) < 0.001, "%s: rumo final %.2f (conversa em %.2f)" % [case, rig.yaw, held])
		view.release_guided()
		for node in [rig, own, other]:
			node.free()
	view.free()
	made[1].free()
	Grid.floor_meters = kept


## Parede e móvel entre a câmera e quem conversa ficam translúcidos, como os do corpo; sem conversa, só os do corpo.
func test_what_hides_the_partner_turns_translucent() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var made := _stage()
	var view: Node3D = made[0]
	var hidden := {"parede": 0, "móvel": 0}
	for room: AABB in view.room_boxes():
		var mid := Vector2(room.get_center().x, room.get_center().z) / Grid.CELL
		for step: Vector2 in [Vector2(1, 0), Vector2(-1, 0), Vector2(0, 1), Vector2(0, -1)]:
			var own := _body(1, mid, 1.07)
			var other := _body(2, mid + step, 1.0)
			view.guide_body(1, own, 0)
			for away in 8:
				var at: Vector3 = view.to_global(view.to_local(other.global_position) + Vector3(0, 2.5, 0) + Vector3(2.5, 0, 0).rotated(Vector3.UP, away * PI / 4.0))
				for seen in [null, other]:
					view.also_seen = seen
					view.update_near(at)
					var from: Vector3 = view.to_local(at)
					var chest: Vector3 = view.to_local(other.global_position) + Vector3(0, view.wall_height() * 0.55, 0)
					for wall in view._walls:
						var node: MeshInstance3D = wall.node
						if node.visible and node.transparency < 0.5 and InteriorView._segment_hits_box(from, chest, node.position, (wall.mesh as BoxMesh).size * 0.5):
							hidden["parede"] += int(seen == null)
							check(seen == null, "parede opaca entre a câmera e quem conversa, sala em %s, lado %d" % [mid, away])
					for piece in view._pieces:
						var inverse: Transform3D = (piece.xf as Transform3D).affine_inverse()
						if piece.fade < 0.5 and (piece.bounds as AABB).intersects_segment(inverse * from, inverse * chest) != null:
							hidden["móvel"] += int(seen == null)
							check(seen == null, "móvel opaco entre a câmera e quem conversa, sala em %s, lado %d" % [mid, away])
			view.also_seen = null
			view.release_guided()
			own.free()
			other.free()
	print("  antes, tapavam quem conversa: %s" % hidden)
	check(hidden["parede"] + hidden["móvel"] > 0, "a prova tem casos em que algo tapava quem conversa: %s" % hidden)
	view.free()
	made[1].free()
	Grid.floor_meters = kept


## Na rua, com um prédio atrás do par: o giro do #655 (o braço foge da parede) não põe um corpo atrás do outro.
func test_on_the_street_by_a_wall_the_pair_stays_apart() -> void:
	var screen := SubViewport.new()
	screen.size = SCREEN
	tree.root.add_child(screen)
	# [folga do par até cada parede (m), parede ao lado, parede em frente]: uma parede, uma quina, um beco de 2,5 ou 3,5 m e o fundo dele.
	# Num beco de 1,5 m, com o par em fila ao longo dele, não há de onde ver um ao lado do outro: não entra aqui.
	for place in [[0.5, false, false], [1.0, false, false], [2.0, false, false], [0.5, true, false], [1.0, true, false],
			[1.0, false, true], [1.5, false, true], [1.0, true, true], [1.5, true, true]]:
		var gap_m: float = place[0]
		for step: Vector2 in [Vector2(1, 0), Vector2(0, 1), Vector2(0, -1), Vector2(-1, 0)]:
			for yaw_deg in [0.0, 90.0, 180.0, 270.0]:
				var own := _body(1, Vector2.ZERO, 1.07)
				var other := _body(2, step, 1.0)
				var near := maxf(own.position.z, other.position.z) + Grid.units(gap_m + 0.25)
				var box := AABB(Vector3(-8, 0, near), Vector3(16, 4, 8)) # a parede em +z, comprida
				var blocks: Array = [[1, box, box.grow(Grid.units(0.3)), []]]
				if place[1]:
					var side := AABB(Vector3(maxf(own.position.x, other.position.x) + Grid.units(gap_m + 0.25), 0, -8), Vector3(8, 4, near + 7.9))
					blocks.append([2, side, side.grow(Grid.units(0.3)), []])
				if place[2]:
					var front := AABB(Vector3(-8, 0, minf(own.position.z, other.position.z) - Grid.units(gap_m + 0.25) - 8), Vector3(16, 4, 8))
					blocks.append([3, front, front.grow(Grid.units(0.3)), []])
				var rig := CameraRig.new()
				rig.add_child(Node3D.new())
				screen.add_child(rig)
				rig.blockers = func() -> Array: return blocks
				rig.set_mode(rig.THIRD)
				rig.yaw = deg_to_rad(yaw_deg)
				rig.follow(own)
				for i in 60:
					rig._process(DT)
				rig.frame_talk(other, func() -> Array: return PANELS)
				for i in 250:
					rig._process(DT)
				var me := TalkProbe.body_rect(rig.camera, own)
				var them := TalkProbe.body_rect(rig.camera, other)
				var tag := "paredes %s, par %s, giro %.0f: %s e %s" % [place, step, yaw_deg, me, them]
				check(me.size.y > 0.0 and them.size.y > 0.0 and TalkProbe.gap(me, them) > 0.0, "um corpo atrás do outro: " + tag)
				check(not blocks.any(func(entry): return (entry[1] as AABB).has_point(rig.camera.global_position)), "a câmera entrou no prédio: " + tag)
				for node in [rig, own, other]:
					node.free()
	screen.free()


## Quando nada cabe a conta percorre todos os enquadramentos: dividida por quadros, nenhum paga mais que TALK_TRIES deles.
func test_when_nothing_fits_the_search_is_split_over_frames() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var made := _stage()
	var room: AABB = made[0].room_boxes()[0]
	var mid := Vector2(room.get_center().x, room.get_center().z) / Grid.CELL
	var own := _body(1, mid - Vector2(0.5, 0), 1.07)
	var other := _body(2, mid + Vector2(0.5, 0), 1.0)
	var rig := _rig(made[0], made[1], own, 0.0)
	_run(rig, made[0], 100)
	rig.frame_talk(other, func() -> Array: return [Rect2(Vector2.ZERO, SCREEN)]) # um painel do tamanho da tela
	var eye: Vector3 = rig.target + Vector3(0, rig.eye_height() + rig.shoulder_height(), 0)
	var frames := 0
	var slowest := 0
	while rig._talk_step >= 0 and frames < 50:
		var was: int = rig._talk_step
		var t0 := Time.get_ticks_usec()
		rig._solve_talk(eye, rig.blockers.call())
		slowest = maxi(slowest, Time.get_ticks_usec() - t0)
		check(rig._talk_step < 0 or rig._talk_step - was <= CameraRig.TALK_TRIES, "um quadro confere no máximo %d" % CameraRig.TALK_TRIES)
		frames += 1
	print("  nada cabe: %d quadros, o mais caro %d µs" % [frames, slowest])
	eq(frames, ceili(150.0 / CameraRig.TALK_TRIES), "a conta acaba em poucos quadros")
	check(not is_inf(rig._talk_limit) and not is_nan(rig._turn_goal), "e a câmera vai para o lado, o mais separado")
	made[0].release_guided()
	for node in [rig, own, other, made[0], made[1]]:
		node.free()
	Grid.floor_meters = kept


## Com quem fala às costas (180°), a 1ª pessoa também vira devagar: é o maior giro que há, e o que chega ao teto.
func test_the_widest_turn_keeps_the_speed_limit() -> void:
	var own := _body(1, Vector2.ZERO, 1.07)
	var other := _body(2, Vector2(0, 1), 1.0)
	var rig := CameraRig.new()
	rig.add_child(Node3D.new())
	tree.root.add_child(rig)
	rig.set_mode(rig.FIRST)
	rig.yaw = 0.0
	rig.follow(own)
	rig.frame_talk(other)
	var worst := 0.0
	for i in 150:
		var was: float = rig.view_yaw
		rig._process(DT)
		worst = maxf(worst, rad_to_deg(absf(wrapf(rig.view_yaw - was, -PI, PI))))
	check(worst <= MOST_TURN, "a vista gira no máximo %.1f° por quadro (foram %.1f°)" % [MOST_TURN, worst])
	check(absf(wrapf(rig.yaw - PI, -PI, PI)) < 0.001, "e chega a quem fala: %.2f" % rig.yaw)
	for node in [rig, own, other]:
		node.free()
