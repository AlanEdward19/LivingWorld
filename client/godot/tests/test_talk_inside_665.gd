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


func _run(rig: Node3D, view: Node3D, frames: int) -> void:
	for i in frames:
		rig._process(DT)
		view.set_view_direction(rig.camera.global_transform.basis.z)
		view.update_near(rig.camera.global_position)


## O par em `own_at` e `other_at` (células) com a câmera assentada antes e depois da conversa: {before, after, me, them}.
func _talk(view: Node3D, screen: SubViewport, own_at: Vector2, other_at: Vector2, sizes: Array, yaw_deg: float) -> Dictionary:
	var own := _body(1, own_at, sizes[0])
	var other := _body(2, other_at, sizes[1])
	view.guide_body(1, own, 0)
	var rig := CameraRig.new()
	rig.add_child(Node3D.new())
	screen.add_child(rig)
	rig.blockers = func() -> Array: return [[-1, view.floor_box(), view.floor_box(), view.wall_boxes(), true, view.room_boxes()]]
	rig.set_mode(rig.THIRD)
	rig.yaw = deg_to_rad(yaw_deg)
	rig.follow(own)
	rig.set_scene_framing(true, other) # a cena sem o giro: o braço de antes
	_run(rig, view, 200)
	var before: float = rig.arm
	rig.set_scene_framing(false)
	rig.frame_talk(other, func() -> Array: return PANELS)
	_run(rig, view, 200)
	var out := {"before": before, "after": rig.arm, "me": TalkProbe.body_rect(rig.camera, own), "them": TalkProbe.body_rect(rig.camera, other)}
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
	var info := _house()
	var view := InteriorView.new()
	tree.root.add_child(view)
	view.immersive = true
	view.show_interior(info, Vector2i.ZERO, ActionLabels.new(), int(info.get("buildingTypeId", -1)))
	view.set_floor(0)
	var screen := SubViewport.new()
	screen.size = SCREEN
	tree.root.add_child(screen)
	var least_gap := INF
	var least_tall := INF
	var most_growth := 0.0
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
			var along := Vector2(1, 0) if room.size.x > room.size.z else Vector2(0, 1)
			for far in [2.0, 3.0]: # o par em pontas do cômodo (o motor pôs o outro num móvel com a conversa aberta): cabe, mesmo que a câmera recue
				_check_whole(_talk(view, screen, mid - along * far * 0.5, mid + along * far * 0.5, [1.07, 1.0], yaw_deg), "longe (%.0f) em %s, giro %s" % [far, mid, yaw_deg])
	print("  conversa em casa: folga menor %.0f px, corpo menor %.0f px, braço até %.2f do de antes" % [least_gap, least_tall, most_growth])
	view.free()
	screen.free()
	Grid.floor_meters = kept
