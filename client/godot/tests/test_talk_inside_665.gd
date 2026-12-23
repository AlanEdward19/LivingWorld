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
const App := preload("res://Scenes/app.gd")
const Grid := preload("res://Scenes/grid.gd")

const SCREEN := Vector2i(1600, 900)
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
		for step: Vector2 in [Vector2(1, 0), Vector2(0, 1), Vector2(NEAR, 0), Vector2(NEAR, NEAR) * 0.75]:
			for sizes in [[1.07, 1.0], [1.14, 0.75]]: # dois adultos; um adulto alto e uma criança
				for yaw_deg in [0.0, 45.0, 90.0, 180.0, 250.0]:
					var own := _body(1, mid - step * 0.5, sizes[0])
					var other := _body(2, mid + step * 0.5, sizes[1])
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
					rig.frame_talk(other, App.talk_yaw(mid - step * 0.5, mid + step * 0.5, rig.yaw, false, App.TALK_TURN_INSIDE))
					_run(rig, view, 200)
					var me := TalkProbe.body_rect(rig.camera, own)
					var them := TalkProbe.body_rect(rig.camera, other)
					var tag := "corpos %s em %s, distância %s, giro %s: %s e %s" % [sizes, mid, step, yaw_deg, me, them]
					var frame := Rect2(Vector2.ZERO, SCREEN)
					check(me.size.y > 0.0 and them.size.y > 0.0 and frame.encloses(me) and frame.encloses(them), "os dois inteiros: %s" % tag)
					check(TalkProbe.gap(me, them) > 0.0, "sem sobreposição: %s" % tag)
					check(minf(me.size.y, them.size.y) >= MIN_TALL_PX, "%.0f px de altura: %s" % [minf(me.size.y, them.size.y), tag])
					check(rig.arm <= before * MAX_GROWTH, "o braço foi de %.2f a %.2f: %s" % [before, rig.arm, tag])
					least_gap = minf(least_gap, TalkProbe.gap(me, them))
					least_tall = minf(least_tall, minf(me.size.y, them.size.y))
					most_growth = maxf(most_growth, rig.arm / before)
					view.release_guided()
					for node in [rig, own, other]:
						node.free()
	print("  conversa em casa: folga menor %.0f px, corpo menor %.0f px, braço até %.2f do de antes" % [least_gap, least_tall, most_growth])
	view.free()
	screen.free()
	Grid.floor_meters = kept
