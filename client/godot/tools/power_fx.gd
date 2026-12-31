extends Node3D
## #692: galeria dos efeitos de poder (só captura; nada vai para o jogo): cada efeito do dado de exemplo num pedaço de rua, com dois corpos,
## em alguns instantes da vida dele. Uso (sem API): godot --path client/godot res://tools/power_fx.tscn -- out=<pasta> [only=<id,id>]
## [light=day|dusk|night] [at=0.1,0.4] [cam=near|iso|low|back] [data=<arquivo json>] [stress=50] [forms=1] [poses=1] [damage=1]
## Os três últimos somam: juntos, saem as formas, as poses e o dano. `poses=<id de forma>` posa o corpo já naquela forma.

const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const Poses := preload("res://Scenes/power/power_poses.gd")

var args := {"out": "/tmp", "only": "", "light": "dusk", "at": "", "cam": "near", "data": "res://tests/fixtures/power_presentation.json", "stress": "0", "forms": "", "poses": "", "damage": ""}
var layer
var caster
var foe
var cam: Camera3D
var _kick := 0.0


func _ready() -> void:
	for arg in OS.get_cmdline_user_args():
		if "=" in arg:
			args[arg.get_slice("=", 0)] = arg.substr(arg.find("=") + 1)
	DirAccess.make_dir_recursive_absolute(args.out)
	_stage()
	layer = PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(args.data)))
	print("erros: ", layer.catalog.errors)
	layer.daylight = func() -> float: return {"day": 1.0, "dusk": 0.55, "night": 0.0}[args.light]
	layer.ground_at = func(_p: Vector3) -> float: return 0.0
	layer.fov_cb = func(v: float) -> void: _kick = v
	add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED # o relógio é o da galeria
	await _run()
	get_tree().quit()


func _stage() -> void:
	var look: Array = {"day": ["9cc4e8", 0.75, 1.25, -50.0, "fff4e0"], "dusk": ["4a5674", 0.42, 0.55, -24.0, "ffb27a"], "night": ["0d1222", 0.24, 0.10, -40.0, "9db4ff"]}[args.light]
	var world := WorldEnvironment.new()
	var env := Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color(look[0])
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = Color(look[0]).lightened(0.35)
	env.ambient_light_energy = look[1]
	env.tonemap_mode = Environment.TONE_MAPPER_ACES
	env.tonemap_exposure = 0.9
	env.glow_enabled = true # como no jogo (app_ui.gd)
	env.glow_intensity = 0.6
	env.glow_bloom = 0.0
	env.glow_hdr_threshold = 1.0
	env.glow_blend_mode = Environment.GLOW_BLEND_MODE_SCREEN
	world.environment = env
	add_child(world)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(look[3], 38, 0)
	sun.light_energy = look[2]
	sun.light_color = Color(look[4])
	sun.shadow_enabled = true
	add_child(sun)
	_box(Vector3(60, 0.2, 60), Vector3(0, -0.1, 0), Color("6f7a52"))
	_box(Vector3(60, 0.02, 3.4), Vector3(0, 0.0, 0), Color("8c7a62"))
	for i in 5:
		_box(Vector3(3.0, 2.4 + 0.4 * (i % 2), 2.4), Vector3(-7.5 + i * 3.7, 1.2, -4.6), Color("b59f7e") if i % 2 == 0 else Color("a88868"))
		_box(Vector3(3.3, 0.25, 2.7), Vector3(-7.5 + i * 3.7, 2.5 + 0.4 * (i % 2), -4.6), Color("7a4632"))
	cam = Camera3D.new()
	add_child(cam)
	cam.current = true
	NpcActor.frozen = false


func _box(size: Vector3, at: Vector3, color: Color) -> void:
	var node := MeshInstance3D.new()
	var box := BoxMesh.new()
	box.size = size
	node.mesh = box
	var m := StandardMaterial3D.new()
	m.albedo_color = color
	m.roughness = 0.95
	node.material_override = m
	node.position = at
	add_child(node)


func _person(id: int, at: Vector3, yaw: float):
	var actor = NpcActor.new()
	add_child(actor)
	actor.setup(id, Vector2i(0, 0), 5, ActionLabels.new(), {})
	actor.apply_observable({"age": 28, "sex": "Male" if id == 7 else "Female", "stage": "Adult"})
	actor.set_detail(true)
	actor.position = at
	actor._from = at
	actor._to = at
	actor.rotation.y = yaw
	return actor


func _people() -> void:
	for node in [caster, foe]:
		if node != null:
			node.queue_free()
	caster = _person(7, Vector3(-1.9, 0, 0.3), PI * 0.5)
	foe = _person(12, Vector3(2.3, 0, 0.3), -PI * 0.5)


func _look(kind: String) -> void:
	var focus := Vector3(0.1, 0.75, 0)
	var from := Vector3(1.4, 1.15, 5.2)
	cam.fov = 50.0
	cam.projection = Camera3D.PROJECTION_PERSPECTIVE
	if kind in ["aura", "transform", "eyes", "shield", "portal"]:
		focus = caster.position + Vector3(0.35 if kind == "portal" else 0.0, 0.85, 0)
		from = Vector3(1.6, 0.55, 3.0)
	if kind == "eyes":
		focus = caster.position + Vector3(0.9, 0.95, 0)
		from = Vector3(1.6, 0.25, 1.9)
	if kind == "transform":
		from = Vector3(1.7, 0.9, 4.6)
	if kind == "sky":
		focus = Vector3(-1, 5.4, -4)
		from = Vector3(2.0, -4.6, 13.0)
	if args.cam == "iso":
		cam.projection = Camera3D.PROJECTION_ORTHOGONAL
		cam.size = 11.0
		focus = Vector3(0, 0.4, 0)
		from = Vector3(9, 11, 9)
	elif args.cam in ["close", "back"]:
		focus.y = 0.62
		from = Vector3(1.0, 0.3, 1.9)
	elif args.cam == "low":
		from.y = -0.45
	if kind == "tether" and args.cam in ["close", "side"]: # quem foi preso, de frente e de perfil
		focus = foe.position + Vector3(-0.2, 0.6, 0)
		from = Vector3(-2.0, 0.25, 0.35) if args.cam == "close" else Vector3(0.0, 0.2, 2.0)
	cam.position = focus + from
	cam.look_at(focus)


func _spec(kind: String) -> Dictionary:
	match kind:
		"beam", "projectile", "eyes":
			return {"actor": caster, "target": foe}
		"tether":
			if args.cam in ["close", "side"]: # #1124: num corpo
				return {"actor": caster, "target": foe}
			return {"actor": caster, "to": WALL_AT, "normal": Vector3.BACK, "room": Vector4(0.8, 2.2, 0.42, 1.95)} # a fachada da casa do meio
		"burst", "ground":
			return {"actor": caster, "to": Vector3(0.7, 0.45 if kind == "burst" else 0.0, 0.2)}
	return {"actor": caster}


const WALL_AT := Vector3(0.6, 1.95, -3.4)
const GESTURE := {"beam": "fire", "burst": "fire", "projectile": "cast", "portal": "cast", "ground": "cast", "tether": "cast"} ## como o diretor (`ONE_HAND`, `TWO_HANDS`)
const LEAD_S := 0.18 ## o braço já está à frente quando o efeito sai

const TIMES := {"aura": [0.12, 1.3], "beam": [0.08, 0.7], "projectile": [0.3, 0.6], "burst": [0.05, 0.16, 0.45, 1.0], "trail": [0.7, 1.0], "tether": [0.09, 0.8],
	"transform": [0.7, 1.12, 1.25, 1.5, 1.9], "shield": [0.2, 1.4], "eyes": [0.6], "ground": [0.1, 1.2, 4.0], "sky": [2.6], "portal": [0.25, 1.6]}


## A troca de forma inteira: a energia junta, estoura e o corpo sai outro (com a aura da forma).
func _forms() -> void:
	const Transform := preload("res://Scenes/power/kinds/transform.gd")
	for id in layer.catalog.forms:
		if args.only != "" and not id in args.only.split(","):
			continue
		var form: Dictionary = layer.catalog.forms[id]
		_people()
		_look("aura")
		caster.rotation.y = (0.22 if args.cam != "back" else 1.1) * PI
		layer.clear()
		var body = PowerBody.new(caster)
		caster.power = body
		body.strike_pose("charge")
		var change: Array = layer.catalog.effects.values().filter(func(e): return e.kind == "transform")
		var fx: int = layer.play(change[0].id, {"actor": caster})
		var life: float = layer.find(fx).life
		var now := 0.0
		for mark in [life * 0.36, life * Transform.SWAP + 0.06, life * Transform.SWAP + 0.22, life + 0.9]:
			while now < mark:
				now += 1.0 / 60.0
				var k := now / (life * Transform.SWAP)
				body.power = minf(k, 1.0)
				body.heat = k if k < 1.0 else 0.0
				if k >= 1.0 and body.form.is_empty():
					body.wear(form)
					body.strike_pose("")
					if form.aura != "":
						layer.play(form.aura, {"actor": caster, "loop": true})
				body.step(1.0 / 60.0)
				caster.animate(1.0 / 60.0)
				layer.advance(1.0 / 60.0)
			layer.hold = 0.0
			await _shot("form-%s-%d" % [id, int(mark * 1000)])


func _poses() -> void:
	layer.clear() # a aura da última forma
	for name in Poses.NAMES:
		if args.only != "" and not name in args.only.split(","):
			continue
		_people()
		foe.visible = false
		cam.position = caster.position + Vector3(1.5, 0.95, 2.3)
		var up := 0.45 if name in Poses.AIRBORNE else 0.0
		cam.position.y += up
		cam.look_at(caster.position + Vector3(0.0, 0.62 + up, 0))
		cam.fov = 42.0
		caster.power = PowerBody.new(caster)
		if layer.catalog.forms.has(args.poses):
			caster.power.wear(layer.catalog.forms[args.poses], true)
		caster.power.strike_pose(name)
		caster.power.lift = 0.5 if name in Poses.AIRBORNE else 0.0
		var now := 0.0
		for mark in ({"charge": [0.25, 0.7, 1.2], "dash": [0.5, 0.61]}.get(name, [0.06, 0.35] if name in ["fire", "cast", "land"] else [0.5, 0.95])):
			while now < mark:
				now += 1.0 / 60.0
				caster.power.power = clampf(now / 1.0, 0.0, 1.0) if name == "charge" else 0.8 # a carga cresce: encolhido, depois de peito aberto
				caster.power.step(1.0 / 60.0)
				caster.animate(1.0 / 60.0)
			await _shot("pose-%s-%d" % [name, int(mark * 1000)])


func _run() -> void:
	if int(args.stress) > 0:
		await _stress(int(args.stress))
		return
	if args.forms != "":
		await _forms()
	if args.poses != "":
		await _poses()
	if args.damage != "": # por último: troca as casas da rua pelas feridas
		await _damaged()
	if args.forms + args.poses + args.damage != "":
		return
	for id in layer.catalog.effects:
		if args.only != "" and not id in args.only.split(","):
			continue
		var effect: Dictionary = layer.catalog.effects[id]
		_people()
		_look(effect.kind)
		if effect.kind == "portal":
			caster.rotation.y = 0.35 * PI
		layer.clear()
		if effect.kind == "tether" and not args.cam in ["close", "side"]:
			caster.rotation.y = atan2(WALL_AT.x - caster.position.x, WALL_AT.z - caster.position.z)
		if GESTURE.has(effect.kind):
			caster.power = PowerBody.new(caster)
			caster.power.strike_pose(GESTURE[effect.kind], true)
			for _i in int(LEAD_S * 60.0):
				caster.power.step(1.0 / 60.0)
				caster.animate(1.0 / 60.0)
		var spec := _spec(effect.kind)
		layer.play(id, spec)
		var marks: Array = TIMES[effect.kind]
		if args.at != "":
			marks = Array(args.at.split_floats(","))
		var now := 0.0
		for mark in marks:
			while now < float(mark):
				var dt := 1.0 / 60.0
				now += dt
				if caster.power != null:
					caster.power.step(dt)
					if now > 0.55 and effect.kind != "beam":
						caster.power.strike_pose("")
				for body in [caster, foe]:
					body.animate(dt)
				if effect.kind == "trail" and now < 0.7: # depois para: o rastro se apaga aos poucos
					caster.position += Vector3(dt * 5.5, 0, 0)
				if effect.kind == "shield" and absf(now - 1.2) < 0.009:
					layer.note_hit(caster, caster.position + Vector3(2, 0.9, 1.5))
				layer.advance(dt)
			layer.hold = 0.0
			await _shot("%s-%s-%d" % [effect.kind, id, int(float(mark) * 1000)])


func _stress(count: int) -> void:
	_people()
	_look("burst")
	var ids: Array = layer.catalog.effects.keys()
	for i in count:
		var at := Vector3(-6 + (i % 10) * 1.3, 0.5, -2 + int(i / 10.0) * 1.0)
		layer.play(ids[i % ids.size()], {"from": at, "to": at + Vector3(1.5, 0, 1), "loop": true})
	for _i in 30:
		layer.advance(1.0 / 60.0)
	var started := Time.get_ticks_usec()
	for _i in 200:
		layer.advance(1.0 / 60.0)
	print("stress: efeitos=", layer.active(), " desenhos=", layer.draws(), " nos=", layer.nodes_made(), " us/quadro=", (Time.get_ticks_usec() - started) / 200.0)
	await _shot("stress")


func _shot(name: String) -> void:
	for _i in 2:
		await get_tree().process_frame
	await RenderingServer.frame_post_draw
	get_viewport().get_texture().get_image().save_png("%s/%s.png" % [args.out, name])
	print("shot ", name)


## Quatro casas do jogo com a estrutura cada vez mais ferida, da rua, de cima e de perto.
func _damaged() -> void:
	for child in get_children().filter(func(n: Node) -> bool: return n is MeshInstance3D and n.mesh is BoxMesh and n.mesh.size.y > 0.21):
		child.visible = false
	layer.clear()
	for body in [caster, foe]:
		if body != null:
			body.visible = false
	var town := preload("res://Scenes/render/building_renderer.gd").new()
	add_child(town)
	var pms := [120, 380, 650, 1000]
	for i in 4:
		var plan: Array = []
		for cell in [Vector2i(0, 0), Vector2i(1, 0), Vector2i(2, 0), Vector2i(0, 1), Vector2i(1, 1), Vector2i(2, 1), Vector2i(0, 2), Vector2i(1, 2)] + ([] if i == 1 else [Vector2i(2, 2)]):
			plan.append({"cell": cell, "material": i % 2 if cell != Vector2i(1, 2) else 3})
		town.upsert({"id": 40 + i, "cell": Vector2i(-9 + i * 5, -4), "floors": 1 + i % 2, "type": i, "footprint": plan, "walls": [], "doors": [{"cell": Vector2i(1, 2), "side": 2}], "damage_pm": pms[i]}, {"building_id": 40 + i, "function": "structure"})
	for shot in [["rua", Vector3(0.5, 2.6, 8.5), Vector3(0.5, 0.9, -2)], ["cima", Vector3(9, 11, 9), Vector3(0.5, 0, -2)], ["perto", Vector3(3.2, 1.1, 2.4), Vector3(3.0, 0.9, -1)], ["ruina", Vector3(6.0, 1.3, 2.6), Vector3(7.6, 0.9, -1.2)]]:
		cam.position = shot[1]
		cam.look_at(shot[2])
		cam.fov = 60.0
		for i in 6:
			await get_tree().process_frame
		await RenderingServer.frame_post_draw
		get_viewport().get_texture().get_image().save_png("%s/dano-%s.png" % [args.out, shot[0]])
