extends RefCounted
const PlayerHud := preload("res://Scenes/player_hud.gd")
const Sync := preload("res://tests/test_walk_sync.gd")
const Flow := preload("res://tests/test_speed_flow_1361.gd")
static func hud() -> Node:
	var h := PlayerHud.new()
	h.set_process(false)
	h.player_id = "p"
	h.is_active = true
	h.api = Sync.FakeApi.new()
	h.time_view = {"speed": 1, "walkMaxSpeed": 10}
	h.body.ground = Flow.OpenGround.new()
	h.ground = h.body.ground
	h.fine = Vector2(20.5, 20.5)
	h.body.place(h.fine)
	return h
static func pose(at: Vector2, mps: float, seq: int, stop: float) -> Dictionary:
	return {"fx": at.x, "fy": at.y, "speedMps": mps, "cellMeters": 1.5, "floor": 0, "seq": seq, "running": mps > 0.0, "worldScale": 0.07, "runCeiling": 1.0, "stopM": stop}
