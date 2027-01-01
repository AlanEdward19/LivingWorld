extends Node
## #1443 (só com --steps): grava, quadro a quadro, por onde o corpo e a câmera da 3ª pessoa passaram, e mede o balanço.
##   camtrail:rec,<arquivo.json>   começa a gravar (o corpo, o olhar, a câmera e os prédios em volta)
##   camtrail:stop                 grava o arquivo e imprime a medida
##   camtrail:go,<walk|run|fast>,<s>[,<rumo em graus>]   anda para lá segurando as teclas do jogador (`fast`: dois toques na de correr)
## O mesmo arquivo volta pela câmera sem o jogo (`replay`): duas versões dela, o mesmo trajeto.

const Grid := preload("res://Scenes/grid.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const FAR_M := 0.05 ## ida e volta menor que isto não se vê
const TURN_DEG := 1.0
const NOTICE := 2.0 ## ida e volta dentro de 2 s que já se nota: 10 cm de distância, 2 graus de vista

var app: Node
var path := ""
var rows: Array = []
var boxes := {}


static func run(target: Node, arg: String) -> void:
	var old = target.get_node_or_null("CameraTrail")
	if arg.begins_with("rec,"):
		if old != null:
			old.free()
		var trail = load("res://Scenes/dev/camera_trail.gd").new()
		trail.name = "CameraTrail"
		trail.app = target
		trail.path = arg.trim_prefix("rec,")
		trail.process_priority = 1000
		target.add_child(trail)
	elif arg.begins_with("go,"):
		await _go(target, arg.split(","))
	elif old != null:
		old.save()
		old.free()


static func _go(target: Node, a: PackedStringArray) -> void:
	if a.size() > 3:
		target.rig.yaw = deg_to_rad(float(a[3]))
	await target.get_tree().create_timer(0.6).timeout
	var from: Vector3 = target.rig.following.global_position
	_press("forward", true)
	if a[1] == "fast":
		_press("run", true)
		await target.get_tree().create_timer(0.08).timeout
		_press("run", false)
		await target.get_tree().create_timer(0.08).timeout
	if a[1] != "walk":
		_press("run", true)
	await target.get_tree().create_timer(float(a[2])).timeout
	_press("run", false)
	_press("forward", false)
	print("camtrail: %s %.1f m, de %s a %s" % [a[1], target.rig.following.global_position.distance_to(from) * Grid.cell_meters, from, target.rig.following.global_position])
	await target.get_tree().create_timer(0.6).timeout


static func _press(action: String, down: bool) -> void:
	var event := InputEventKey.new()
	event.keycode = PlayPrefs.code(action) as Key
	event.physical_keycode = event.keycode
	event.pressed = down
	Input.parse_input_event(event)


func _process(delta: float) -> void:
	var rig = app.rig
	if rig.mode != rig.THIRD or not is_instance_valid(rig.following):
		return
	for entry in rig._boxes:
		if not (entry.size() > 4 and bool(entry[4])):
			boxes[entry[0]] = entry
	rows.append(row(rig, delta))


## [dt, corpo xyz, escala, rumo e inclinação pedidos, câmera xyz, rumo e inclinação dela, tamanho do braço, giro, deslize, ombro]
static func row(rig, delta: float) -> Array:
	var at: Vector3 = rig.following.global_position if rig.following.is_inside_tree() else rig.following.position
	var xf: Transform3D = rig._last_xf
	return [delta, at.x, at.y, at.z, rig.body_scale(), rig.yaw, rig.pitch, xf.origin.x, xf.origin.y, xf.origin.z, atan2(xf.basis.z.x, xf.basis.z.z), asin(clampf(-xf.basis.z.y, -1.0, 1.0)),
		rig.arm, rig._swing, rig._slide.length(), rig.shoulder, rig._reach, rig.lift]


func save() -> void:
	var flat := []
	for id in boxes:
		var e: Array = boxes[id]
		flat.append([id, _pack(e[1]), _pack(e[2])])
	var file := FileAccess.open(path, FileAccess.WRITE)
	file.store_string(JSON.stringify({"cell": Grid.cell_meters, "floor": Grid.floor_meters, "rows": rows, "boxes": flat}))
	file.close()
	print("camtrail: ", path, " ", measure(rows))


static func _pack(b: AABB) -> Array:
	return [b.position.x, b.position.y, b.position.z, b.size.x, b.size.y, b.size.z]


static func unpack(b: Array) -> AABB:
	return AABB(Vector3(b[0], b[1], b[2]), Vector3(b[3], b[4], b[5]))


## O balanço de um trajeto: a distância da câmera à cabeça (m) e o quanto a vista gira além do que o olhar pediu (graus). Conta as inversões
## de sentido (de mais de FAR_M e TURN_DEG), o maior deslocamento dentro de um segundo, a maior velocidade e o maior passo num quadro só.
static func measure(rows: Array) -> Dictionary:
	var far := PackedFloat32Array()
	var turn := PackedFloat32Array()
	var tilt := PackedFloat32Array()
	var times := PackedFloat32Array()
	var clock := 0.0
	for r in rows:
		clock += r[0]
		times.append(clock)
		var head := Vector3(r[1], r[2] + Grid.units(1.6) * r[4], r[3])
		far.append(Vector3(r[7], r[8], r[9]).distance_to(head) * Grid.cell_meters)
		var off := rad_to_deg(wrapf(r[10] - r[5], -PI, PI))
		turn.append(off if turn.is_empty() else turn[-1] + wrapf(off - turn[-1], -180.0, 180.0))
		tilt.append(rad_to_deg(r[11] - r[6]))
	var out := {"s": snappedf(clock, 0.1)}
	for it in [["dist_m", far, FAR_M], ["giro_graus", turn, TURN_DEG], ["inclina_graus", tilt, TURN_DEG]]:
		out[it[0]] = _swings(it[1], times, it[2])
	return out


static func _swings(v: PackedFloat32Array, t: PackedFloat32Array, least: float) -> Dictionary:
	var flips := 0
	var way := 0
	var top := v[0] if not v.is_empty() else 0.0
	var fastest := 0.0
	var step := 0.0
	var travel := 0.0
	var second := 0.0
	var from := 0
	for i in range(1, v.size()):
		var moved := absf(v[i] - v[i - 1])
		travel += moved
		step = maxf(step, moved)
		fastest = maxf(fastest, moved / maxf(t[i] - t[i - 1], 0.001))
		while t[i] - t[from] > 1.0:
			from += 1
		second = maxf(second, absf(v[i] - v[from]))
		if way == 0:
			if absf(v[i] - top) > least:
				way = 1 if v[i] > top else -1
				top = v[i]
		elif (v[i] - top) * way > 0.0:
			top = v[i]
		elif absf(v[i] - top) > least:
			way = -way
			flips += 1
			top = v[i]
	var back := 0.0 # a maior ida e volta em 2 s
	var seen := 0 # quantas passam do que se nota
	var last := -9.0
	for i in range(1, v.size()):
		if is_equal_approx(v[i], v[i - 1]):
			continue
		var before := Vector2(v[i], v[i]) # (menor, maior) no segundo de antes, e no de depois
		var after := before
		var j := i - 1
		while j >= 0 and t[i] - t[j] <= 1.0:
			before = Vector2(minf(before.x, v[j]), maxf(before.y, v[j]))
			j -= 1
		j = i + 1
		while j < v.size() and t[j] - t[i] <= 1.0:
			after = Vector2(minf(after.x, v[j]), maxf(after.y, v[j]))
			j += 1
		var there := maxf(minf(v[i] - before.x, v[i] - after.x), minf(before.y - v[i], after.y - v[i]))
		back = maxf(back, there)
		if there > least * NOTICE and t[i] - last > 1.0:
			seen += 1
			last = t[i]
	var span: float = maxf(t[-1] - t[0], 0.001) if t.size() > 1 else 1.0
	return {"ida_e_volta": snappedf(back, 0.001), "notadas": seen, "inversões": flips, "por_s": snappedf(travel / span, 0.01), "pico_1s": snappedf(second, 0.01), "vel_max": snappedf(fastest, 0.1), "passo_max": snappedf(step, 0.001)}


## Leva o corpo gravado (`rows`: os quadros de `row`) por uma câmera nova e devolve as linhas que ela dá. `offset` afasta o trajeto (m).
static func replay(rig, body: Node3D, rows: Array, warm: int = 90) -> Array:
	var out := []
	var first: Array = rows[0]
	body.position = Vector3(first[1], first[2], first[3])
	body.scale = Vector3.ONE * float(first[4])
	rig.yaw = first[5]
	rig.pitch = first[6]
	rig.set_mode(rig.THIRD)
	rig.follow(body)
	for i in warm:
		rig._process(1.0 / 60.0)
	for r in rows:
		body.position = Vector3(r[1], r[2], r[3])
		rig.yaw = r[5]
		rig.pitch = r[6]
		rig._process(r[0])
		out.append(row(rig, r[0]))
	return out
