extends "res://tests/test_base.gd"
## #1361: o raio dos olhos nasce nos olhos desenhados (parado, andando e no ar, criança e adulto), vai ao que está sob a mira com a
## inclinação da câmera e o motor recebe essa inclinação.

const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const PowerWire := preload("res://Scenes/power/power_wire.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Grid := preload("res://Scenes/grid.gd")
const SAMPLE := "res://tests/fixtures/power_presentation.json"


class Nobody:
	func nearest_npc(_at: Vector2) -> int:
		return -1


class Hud:
	var is_active := true
	var npc_id := 1
	var power_play = null


class Rig:
	var camera: Camera3D


class App:
	var player_hud := Hud.new()
	var rig := Rig.new()
	var selection := Nobody.new()
	var window: Viewport

	func get_viewport() -> Viewport:
		return window


func test_the_ray_leaves_both_drawn_eyes_and_follows_the_aim() -> void:
	var layer := PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	tree.root.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	for stage in ["adult", "child"]:
		var actor := NpcActor.new()
		tree.root.add_child(actor)
		actor.setup(1, Vector2i(0, 0), 5, ActionLabels.new(), {})
		actor.set_detail(true)
		actor.driven = true
		if stage == "child":
			actor.scale = Vector3.ONE * 0.7
		var goal := [Vector3(2, 6, 5)]
		layer.look = func(_from: Vector3) -> Variant: return goal[0]
		var id: int = layer.play("olhar-rubro", {"actor": actor, "ms": 60000.0})
		var fx = layer.find(id)
		for turn in [0.0, 1.9]:
			actor.rotation.y = turn
			for i in 20:
				actor.advance(1.0 / 60.0)
				layer.advance(1.0 / 60.0)
			actor.position.y += 2.0 # no ar: o raio vai junto
			layer.advance(1.0 / 60.0)
			var pivots: Array = actor._face.get_meta("eyes", [])
			eq(pivots.size(), 2, "o rosto desenhado tem dois olhos")
			for i in 2:
				var seen: Vector3 = fx.parts[i].global_position
				var near := minf(seen.distance_to(pivots[0].global_position), seen.distance_to(pivots[1].global_position))
				check(near <= Grid.units(0.05), "%s: o olho do raio a %.3f u do desenhado" % [stage, near])
			check(fx.parts[0].global_position.distance_to(fx.parts[1].global_position) > 0.02, "são dois raios, um por olho")
			eq(fx.to, goal[0], "vai ao ponto sob a mira")
		var before: Vector3 = actor._head.global_basis.z
		goal[0] = Vector3(2, -4, 5)
		layer.advance(1.0 / 60.0)
		eq(fx.to, goal[0], "acompanha a mira")
		check(actor._head.global_basis.z.y < before.y, "a cabeça acompanha")
		layer.clear()
		actor.free()
	layer.free()


func test_the_sky_keeps_the_camera_angle() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var app := App.new()
	app.window = tree.root
	app.rig.camera = camera
	var muzzle := Vector3(0, Grid.units(1.2), 0)
	for degrees in [-2.0, 25.0, 55.0]:
		camera.position = Vector3(0.6, Grid.units(2.4), Grid.units(4.0))
		camera.rotation_degrees = Vector3(degrees, 0, 0)
		camera.force_update_transform()
		var at: Vector2 = tree.root.get_visible_rect().size / 2.0 if Input.mouse_mode == Input.MOUSE_MODE_CAPTURED else tree.root.get_mouse_position()
		var ray := camera.project_ray_normal(at)
		var line: Vector3 = (PowerWire.look_point(app, muzzle) as Vector3) - muzzle
		var up := rad_to_deg(asin(ray.y))
		var drawn := rad_to_deg(asin(line.normalized().y))
		check(absf(up - drawn) <= 1.0, "câmera %.1f°, raio %.1f°" % [up, drawn])
		var sent: Dictionary = PowerWire.pitched(Vector3.ZERO, muzzle, muzzle + line, Grid.units(70.0))
		check(absf(float(sent.pitch) - up) <= 1.0, "o motor recebe %.1f° de %.1f°" % [sent.pitch, up])
		check(sent.cell is Vector2i, "e a célula à frente")
	camera.free()
