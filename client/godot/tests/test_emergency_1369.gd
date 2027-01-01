extends "res://tests/test_base.gd"
## #1369: a emergência chega do motor, o avião anda no caminho dela e o alerta diz para que lado e a que distância.

const Book := preload("res://Store/emergency_book.gd")
const Layer := preload("res://Scenes/render/emergency_layer.gd")
const View := preload("res://Scenes/emergency_view.gd")
const Airplane := preload("res://Scenes/render/airplane.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")


class Shop:
	var emergencies := {}


func test_the_book_follows_snapshot_and_delta() -> void:
	var store := Shop.new()
	Book.load_snapshot(store, {"emergencies": [{"id": 4, "kind": "plane", "x": 10, "y": 20, "fromX": 0, "fromY": 20, "heightM": 100.0, "startMs": 0, "endMs": 1000}]})
	eq(store.emergencies[4].at, Vector2(10.5, 20.5), "o centro da célula")
	Book.apply_delta(store, {"emergencyUpserts": [{"id": 5, "kind": "ledge", "npcId": 9, "x": 1, "y": 1}], "emergencyRemoved": [4]})
	eq(store.emergencies.keys(), [5], "uma acabou, outra começou")
	eq(store.emergencies[5].npc, 9, "quem está lá")


func test_a_failing_plane_loses_height_faster_and_faster() -> void:
	var scene := Book.parse({"id": 1, "kind": "plane", "x": 100, "y": 0, "fromX": 0, "fromY": 0, "heightM": 160.0, "startMs": 0, "endMs": 1000})
	var half := Layer.pose(scene, 500.0)
	eq(half.at.x, 50.5, "metade do caminho")
	eq(half.height, 120.0, "ainda três quartos da altura")
	eq(Layer.pose(scene, 5000.0).height, 0.0, "no chão")
	eq(Layer.pose(Book.parse({"kind": "flight", "heightM": 160.0, "endMs": 1000}), 999.0).height, 160.0, "o que só passa não desce")


func test_the_plane_has_the_size_of_one() -> void:
	var box := Airplane.shape().get_aabb()
	check(box.size.z > 24.0 and box.size.z < 30.0, "comprimento %.1f" % box.size.z)
	check(box.size.x > 24.0 and box.size.x < 30.0, "envergadura %.1f" % box.size.x)


func test_the_alert_says_how_far_and_how_high() -> void:
	eq(View.far_text({"meters": 2}), "aqui")
	eq(View.far_text({"meters": 340, "heightM": 60}), "340 m · 60 m de altura")
	eq(View.far_text({"meters": 1540}), "1,5 km")


func test_the_bodies_of_a_scene_have_their_poses() -> void:
	for pose in ["handsup", "threaten", "ledge"]:
		check(UseMotion.drawn_here(pose), pose)
