extends "res://tests/test_base.gd"
## #453: 3ª pessoa dentro de cômodo pequeno (2×2 e 3×3 células): com o corpo em cada canto e encostado em cada parede, em qualquer giro, nenhuma
## parede opaca fica entre a câmera e o corpo e a parede opaca cobre menos de 30% da tela; vizinho colado faz o braço girar para o lado aberto
## (pela mola, sem salto) em vez de encurtar; andar rente à parede não treme a câmera nem faz parede piscar.

const CameraRig := preload("res://Scenes/camera_rig.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const InteriorCamera := preload("res://Scenes/interior_camera.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Grid := preload("res://Scenes/grid.gd")

const MAX_COVER := 0.30
const ASPECT := 16.0 / 9.0
const DT := 0.016


## Planta `w`×`h` células com parede em todo o contorno (as arestas como o motor manda: a dentro, b fora) e uma porta no meio do lado de baixo.
func _plan(w: int, h: int) -> Dictionary:
	var cells: Array = []
	var walls: Array = []
	for y in h:
		for x in w:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
	for x in w:
		walls.append({"a": {"x": x, "y": -1}, "b": {"x": x, "y": 0}, "material": 1})
		if x != w / 2:
			walls.append({"a": {"x": x, "y": h - 1}, "b": {"x": x, "y": h}, "material": 1})
	for y in h:
		walls.append({"a": {"x": -1, "y": y}, "b": {"x": 0, "y": y}, "material": 1})
		walls.append({"a": {"x": w - 1, "y": y}, "b": {"x": w, "y": y}, "material": 1})
	var doors: Array = [{"a": {"x": w / 2, "y": h - 1}, "b": {"x": w / 2, "y": h}}]
	return {"building": 1, "floors": 1, "layout": [{"level": 0, "cells": cells, "walls": walls, "doors": doors}], "occupants": []}


## Cantos e meio de cada parede, a 0,3 célula da parede (o corpo encostado).
func _spots(w: int, h: int) -> Array:
	var near := 0.3
	var xs := [near, w / 2.0, w - near]
	var zs := [near, h / 2.0, h - near]
	var out: Array = []
	for x in xs:
		for z in zs:
			if x == w / 2.0 and z == h / 2.0:
				continue
			out.append(Vector3(x, 0, z))
	return out


## [casa, corpo, câmera] montados como o jogo monta (a casa adota o corpo; o rig recebe a casa e `others`, as cascas dos vizinhos).
func _scene(size: Vector2i, spot: Vector3, yaw_deg: float, others: Array = []) -> Array:
	var view := InteriorView.new()
	tree.root.add_child(view)
	view.immersive = true
	view.show_interior(_plan(size.x, size.y), Vector2i(0, 0), ActionLabels.new())
	var actor := NpcActor.new()
	actor.setup(1, Vector2i(int(spot.x), int(spot.z)), -1, ActionLabels.new())
	tree.root.add_child(actor)
	actor.position = spot
	view.guide_body(1, actor, 0)
	var rig := CameraRig.new()
	rig.add_child(Node3D.new())
	tree.root.add_child(rig)
	rig.blockers = func() -> Array:
		var out: Array = [[-1, view.floor_box(), view.floor_box(), view.wall_boxes(), true, view.room_boxes()]]
		out.append_array(others)
		return out
	rig.set_mode(rig.THIRD)
	rig.yaw = deg_to_rad(yaw_deg)
	rig.pitch = deg_to_rad(-15.0)
	rig.follow(actor)
	return [view, actor, rig]


## Um quadro do jogo: o rig anda e a casa recorta pelas paredes do lado da câmera (o que `interior_stage._sync_camera` faz).
func _frame(view: InteriorView, rig: CameraRig) -> void:
	rig._process(DT)
	view.set_view_direction(rig.camera.global_transform.basis.z)
	view.update_near(rig.camera.global_position)


func _free(made: Array) -> void:
	made[0].release_guided()
	for node in made:
		node.queue_free()


## A peça que o corpo encostado usa (a pia, a TV): entre ele e a parede mais perto, colada nela, na altura do tampo.
func _used_spot(size: Vector2i, spot: Vector3) -> Vector3:
	var gaps := {Vector3.LEFT: spot.x, Vector3.RIGHT: size.x - spot.x, Vector3.FORWARD: spot.z, Vector3.BACK: size.y - spot.z}
	var toward := Vector3.LEFT
	for dir: Vector3 in gaps:
		if float(gaps[dir]) < float(gaps[toward]):
			toward = dir
	var inner := 0.25 # a face de dentro da parede (painel de 0,22) com folga
	var at := spot + toward * (float(gaps[toward]) - inner)
	return Vector3(at.x, Grid.units(0.8), at.z)


func _chest(view: InteriorView, actor: Node3D) -> Vector3:
	return actor.global_position + Vector3(0, view.wall_height() * 0.55, 0)


func test_in_a_small_room_no_opaque_wall_hides_the_body_or_fills_the_screen() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var worst := 0.0
	var worst_tag := ""
	for size in [Vector2i(2, 2), Vector2i(3, 3)]:
		for spot: Vector3 in _spots(size.x, size.y):
			for yaw_deg in [0.0, 90.0, 180.0, 270.0, 45.0, 225.0]:
				var made := _scene(size, spot, yaw_deg)
				var view: InteriorView = made[0]
				var actor: Node3D = made[1]
				var rig: CameraRig = made[2]
				for i in 200:
					_frame(view, rig)
				var cam: Transform3D = rig.camera.global_transform
				var chest := _chest(view, actor)
				var tag := "cômodo %dx%d, corpo %s, giro %s" % [size.x, size.y, spot, yaw_deg]
				check(not view.opaque_between(cam.origin, chest), "nenhuma parede opaca entre a câmera e o peito: %s" % tag)
				check(not view.opaque_between(cam.origin, actor.global_position + Vector3(0, 0.1, 0)), "nem entre a câmera e os pés: %s" % tag)
				var used := _used_spot(size, spot)
				check(not view.opaque_between(cam.origin, used), "nem entre a câmera e a peça em uso (pia, TV) encostada na parede em %s: %s" % [used, tag])
				var cover := view.opaque_cover(cam, rig.camera.fov, ASPECT)
				if cover > worst:
					worst = cover
					worst_tag = tag
				check(cover < MAX_COVER, "parede opaca cobre %d%% da tela (< %d%%): %s" % [roundi(cover * 100.0), roundi(MAX_COVER * 100.0), tag])
				check((-cam.basis.z).dot((chest - cam.origin).normalized()) > cos(deg_to_rad(rig.camera.fov * 0.5)), "o corpo em quadro: %s" % tag)
				_free(made)
	print("  pior cobertura de parede opaca: %d%% (%s)" % [roundi(worst * 100.0), worst_tag])
	Grid.floor_meters = kept


## Encostado na parede de fora com um vizinho colado atrás: o braço gira para o lado aberto (pela mola, sem salto) e não encurta; a câmera
## não entra na casca do vizinho, o corpo segue em quadro e WASD segue a câmera como ela está.
func test_a_neighbor_right_behind_swings_the_arm_to_the_open_side_instead_of_shortening() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	var shell := AABB(Vector3(-4.0, 0.0, 3.4), Vector3(11.0, 5.0, 4.0)) # o vizinho, a meio metro da parede sul, mais alto que a casa
	var others: Array = [[7, shell, shell]]
	var made := _scene(Vector2i(3, 3), Vector3(1.5, 0, 2.7), 0.0, others) # giro 0: a câmera atrás do corpo, para o sul, sobre o vizinho
	var view: InteriorView = made[0]
	var actor: Node3D = made[1]
	var rig: CameraRig = made[2]
	var eye := actor.position + Vector3(0, rig.eye_height() + rig.shoulder_height(), 0)
	var straight := InteriorCamera.plan(eye, Basis(Vector3.UP, 0.0) * Basis(Vector3.RIGHT, deg_to_rad(-56.0)) * Vector3(0, 0, 1), deg_to_rad(-56.0),
		[-1, view.floor_box(), view.floor_box(), view.wall_boxes(), true, view.room_boxes()], 1.0, CameraRig.third_distance(), others, CameraRig.min_arm())
	check(absf(float(straight.swing)) > 0.1, "vizinho colado atrás: o plano gira o braço (%s rad)" % straight.swing)
	var last := Vector3.INF
	var worst_step := 0.0
	for i in 240:
		_frame(view, rig)
		var at := rig.camera.global_position
		if last != Vector3.INF and i > 2:
			worst_step = maxf(worst_step, at.distance_to(last))
		last = at
	var cam: Transform3D = rig.camera.global_transform
	check(not shell.has_point(cam.origin), "a câmera não entra no vizinho: %s" % cam.origin)
	check(absf(rig._swing) > 0.1, "o braço girou para o lado aberto (%s rad)" % rig._swing)
	check(worst_step < Grid.units(0.15), "o giro vem pela mola, sem salto (maior passo por quadro %s)" % worst_step)
	check(rig.arm >= InteriorCamera.SWING_KEEP * 0.95 * InteriorCamera.arm_for(eye, rig.view_pitch, [-1, view.floor_box(), view.floor_box(), view.wall_boxes(), true, view.room_boxes()], 1.0, CameraRig.third_distance(),
		Basis(Vector3.UP, rig._swing) * Basis(Vector3.RIGHT, rig.view_pitch) * Vector3(0, 0, 1)), "girado, o braço não encurta (%s)" % rig.arm)
	check((-cam.basis.z).dot((_chest(view, actor) - cam.origin).normalized()) > 0.9, "o corpo segue em quadro")
	var forward := -cam.basis.z
	var flat := Vector2(forward.x, forward.z).normalized()
	check(rig.heading().dot(flat) > 0.98, "W anda para onde a câmera olha, com o giro (%s · %s)" % [rig.heading(), flat])
	_free(made)
	Grid.floor_meters = kept


## Andando rente à parede (de um canto ao outro), a câmera desliza: sem tranco (a aceleração por quadro fica pequena) e nenhum painel de parede
## pisca (cada um troca de baixo para inteiro no máximo uma vez).
func test_walking_along_a_wall_has_no_camera_jitter_and_no_wall_flicker() -> void:
	var kept := Grid.floor_meters
	Grid.floor_meters = 3.0
	for yaw_deg in [180.0, 90.0, 0.0]:
		var made := _scene(Vector2i(3, 3), Vector3(0.3, 0, 0.3), yaw_deg)
		var view: InteriorView = made[0]
		var actor: Node3D = made[1]
		var rig: CameraRig = made[2]
		for i in 200:
			_frame(view, rig)
		var trail: Array = []
		var flips := {}
		var was := {}
		for i in 150: # 2,4 células em 2,4 s, rente à parede norte
			actor.position.x = 0.3 + 2.4 * float(i) / 150.0
			_frame(view, rig)
			trail.append(rig.camera.global_position - actor.global_position)
			for k in view._walls.size():
				var low := bool(view._walls[k].get("low", false))
				if was.has(k) and was[k] != low:
					flips[k] = int(flips.get(k, 0)) + 1
				was[k] = low
		var jerk := 0.0
		for i in range(1, trail.size() - 1):
			jerk = maxf(jerk, ((trail[i + 1] as Vector3) - 2.0 * (trail[i] as Vector3) + (trail[i - 1] as Vector3)).length())
		check(jerk < Grid.units(0.02), "giro %s: a câmera não treme rente à parede (pior tranco %s)" % [yaw_deg, jerk])
		var worst_flips := 0
		for k in flips:
			worst_flips = maxi(worst_flips, int(flips[k]))
		check(worst_flips <= 1, "giro %s: nenhuma parede pisca (pior painel trocou %d vezes)" % [yaw_deg, worst_flips])
		_free(made)
	Grid.floor_meters = kept
