extends "res://tests/test_base.gd"
## #1443: quem passa rente às casas de uma rua de verdade (posições gravadas numa metrópole) não vê a câmera ir e voltar a cada quina.

const CameraRig := preload("res://Scenes/camera_rig.gd")
const Trail := preload("res://Scenes/dev/camera_trail.gd")
const Grid := preload("res://Scenes/grid.gd")
const WallProbe := preload("res://Scenes/dev/camera_wall_probe.gd")

const CHILD := 0.68
const STREET := [[13, 76, 87, 4, 5.29, 8], [18, 71, 87, 4, 4.9, 7], [25, 66, 87, 4, 4.9, 7], [35, 61, 87, 4, 5.07, 8],
	[14, 81, 76, 8, 5.07, 4], [15, 75, 77, 4, 4.9, 7], [20, 70, 76, 4, 5.77, 8], [30, 63, 77, 4, 5.77, 7]] ## id, x, z, largura, altura, fundo


func _street() -> Array:
	var out := []
	for h in STREET:
		var box := AABB(Vector3(h[1], 0, h[2]), Vector3(h[3], h[4], h[5]))
		out.append([h[0], box, AABB(box.position - Vector3(0.25, 0, 0.25), box.size + Vector3(0.5, 0.2, 0.5)), []])
	return out


## O corpo anda reto ao longo da rua, `z` a pouco da parede (87), olhando `look` graus para fora do rumo.
func _walk(boxes: Array, speed: float, look: float, z: float, tall: float) -> Array:
	var rig := CameraRig.new()
	var body := Node3D.new()
	rig.add_child(body)
	rig.blockers = func() -> Array: return boxes
	var rows := []
	var x := 64.0
	while x < 84.0:
		rows.append([1.0 / 60.0, x, 0.0, z, tall, wrapf(-PI / 2.0 + deg_to_rad(look), -PI, PI), deg_to_rad(-15.0)])
		x += speed / Grid.cell_meters / 60.0
	var out: Array = Trail.replay(rig, body, rows)
	rig.free()
	return out


func test_walking_and_running_along_the_houses_the_camera_does_not_sway() -> void:
	var before := Grid.cell_meters
	Grid.cell_meters = 1.5
	var boxes := _street()
	for tall in [CHILD, 1.0]:
		for speed in [1.4, 4.0]:
			var flips := 0
			var turns := 0
			var noticed := 0
			for look in [0.0, 20.0, 45.0, -45.0, 90.0]:
				for z in [86.5, 85.5]:
					var m: Dictionary = Trail.measure(_walk(boxes, speed, look, z, tall))
					var what := "corpo %.2f a %.1f m/s, olhar %d°, z %.1f" % [tall, speed, look, z]
					flips += m.dist_m["inversões"]
					turns += m.giro_graus["inversões"]
					noticed += m.dist_m["notadas"] + m.giro_graus["notadas"]
					check(m.dist_m.passo_max < STEP_M, "%s: sem salto de distância (%.2f m num quadro)" % [what, m.dist_m.passo_max])
					check(m.giro_graus.passo_max < 6.5, "%s: sem salto de rumo (%.1f graus num quadro)" % [what, m.giro_graus.passo_max])
			print("  corpo %.2f a %.1f m/s: distância %d inversões, giro %d, que se notam %d" % [tall, speed, flips, turns, noticed])
			check(flips <= FLIPS, "corpo %.2f a %.1f m/s: a distância troca de sentido %d vezes em 10 passeios (teto %d)" % [tall, speed, flips, FLIPS])
			check(turns <= TURNS, "corpo %.2f a %.1f m/s: a vista troca de sentido %d vezes em 10 passeios (teto %d)" % [tall, speed, turns, TURNS])
			check(noticed <= NOTICED, "corpo %.2f a %.1f m/s: %d idas e voltas que se notam em 10 passeios (teto %d)" % [tall, speed, noticed, NOTICED])
	Grid.cell_meters = before


const STEP_M := 0.6
const FLIPS := 18
const TURNS := 14
const NOTICED := 6 ## mais de 10 cm ou de 2 graus, ida e volta dentro de 2 s


func test_at_super_speed_the_camera_keeps_out_of_the_houses_and_does_not_sway() -> void:
	var before := Grid.cell_meters
	Grid.cell_meters = 1.5
	var boxes := _street()
	for tall in [CHILD, 1.0]:
		var flips := 0
		for look in [0.0, 20.0, 45.0, -45.0]:
			flips += Trail.measure(_walk(boxes, 30.0, look, 86.5, tall)).dist_m["inversões"]
		print("  corpo %.2f a 30 m/s: %d inversões" % [tall, flips])
		check(flips <= 10, "corpo %.2f a 30 m/s: %d trocas de sentido em 4 passagens" % [tall, flips])
	Grid.cell_meters = before


## A câmera não entra em casa nem no chão, em nenhuma das velocidades e olhares.
func test_along_the_houses_the_camera_is_never_inside_one() -> void:
	var before := Grid.cell_meters
	Grid.cell_meters = 1.5
	var boxes := _street()
	var inside := 0
	var low := 0
	for speed in [1.4, 4.0, 30.0]:
		for look in [0.0, 45.0, 90.0, 150.0]:
			for r in _walk(boxes, speed, look, 86.5, CHILD):
				var at := Vector3(r[7], r[8], r[9])
				low += 1 if at.y < Grid.units(0.1) else 0
				for entry in boxes:
					inside += 1 if (entry[1] as AABB).has_point(at) or WallProbe.roof_solid(entry[1], entry[2]).has_point(at) else 0
	eq([inside, low], [0, 0], "dentro de casa, sob o chão")
	Grid.cell_meters = before


## Parado ao lado da casa, o mouse vale na hora: a vista chega ao rumo pedido em menos de 0,2 s com o caminho livre.
func test_the_mouse_is_never_late() -> void:
	var rig := CameraRig.new()
	var body := Node3D.new()
	rig.add_child(body)
	rig.blockers = func() -> Array: return []
	rig.set_mode(rig.THIRD)
	rig.follow(body)
	for i in 60:
		rig._process(1.0 / 60.0)
	rig.yaw += deg_to_rad(30.0)
	for i in 12:
		rig._process(1.0 / 60.0)
	check(absf(wrapf(rig.view_yaw - rig.yaw, -PI, PI)) < deg_to_rad(1.0), "a vista acompanha o mouse (%.1f graus atrás)" % rad_to_deg(wrapf(rig.view_yaw - rig.yaw, -PI, PI)))
	rig.free()
