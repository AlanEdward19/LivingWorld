extends Node3D
## #1369: o cenário de um plano do filme, montado pelo dado (`film_book.gd`): céu, luz, câmera, peças que se movem, gente do jogo e efeitos. `at(t)` põe tudo no
## instante `t` do plano: é função do tempo, então pular, repetir e fotografar dão sempre a mesma imagem.

const Figure := preload("res://Scenes/people/person_figure.gd")
const Poses := preload("res://Scenes/people/person_poses.gd")
const FromNpc := preload("res://Scenes/people/person_from_npc.gd")
const MATTER := preload("res://shaders/film/matter.gdshader")
const HEAVEN := preload("res://shaders/film/heaven.gdshader")
const Country := preload("res://Scenes/render/country_front.gd")
const Book := preload("res://Scenes/film/film_book.gd")
const Rig := preload("res://Scenes/people/person_rig.gd")
const Lap := preload("res://Scenes/film/film_lap.gd")

const ORDER := ["carried", "cradle"] ## de trás para a frente: quem segura, a criança, os outros
const NEAR_M := 1.2 ## até onde quem está no colo ou ao lado acha quem segura a criança

var shot: Dictionary
var camera := Camera3D.new()
var fire_effect := Callable() ## (id do efeito, de, até): a camada de poderes do jogo desenha
var calm := false ## sem tremor nem clarão (acessibilidade)

var _pieces: Array = [] ## [{data, node, material, spots: [{at, scale, way}]}]
var _people: Array = []
var _fired := {}


func build(p_shot: Dictionary) -> void:
	shot = p_shot
	var heaven := ShaderMaterial.new()
	heaven.shader = HEAVEN
	for key in ["top", "low", "stars", "sun"]:
		heaven.set_shader_parameter(key, shot.sky[key])
	heaven.set_shader_parameter("sun_size", shot.sky.sunSize)
	heaven.set_shader_parameter("sun_at", shot.sky.sunAt)
	var world := WorldEnvironment.new()
	var env := Environment.new()
	env.background_mode = Environment.BG_SKY
	env.sky = Sky.new()
	env.sky.sky_material = heaven
	env.sky.radiance_size = Sky.RADIANCE_SIZE_64
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = (shot.sky.low as Color).lerp(Color.WHITE, 0.55)
	env.ambient_light_energy = shot.light.ambient
	env.tonemap_mode = Environment.TONE_MAPPER_FILMIC
	env.glow_enabled = true
	env.glow_intensity = 0.7
	env.glow_bloom = 0.08
	if shot.fog > 0.0:
		env.fog_enabled = true
		env.fog_density = shot.fog
		env.fog_light_color = shot.sky.low
		env.fog_sky_affect = 0.0
	world.environment = env
	add_child(world)
	var sun := DirectionalLight3D.new()
	sun.light_color = shot.light.color
	sun.light_energy = shot.light.energy
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 90.0
	add_child(sun)
	var from: Vector3 = shot.light.from
	sun.look_at_from_position(from, Vector3.ZERO, Vector3.UP if absf(from.normalized().y) < 0.99 else Vector3.RIGHT)
	add_child(camera)
	camera.fov = shot.camera.fov
	camera.far = 4000.0
	camera.current = true
	for data in shot.pieces:
		_piece(data)
	for i in shot.people.size():
		_person(shot.people[i], i)
	_family()
	if shot.camera.blur > 0.0: # o fundo fora de foco: o plano é do rosto
		var lens := CameraAttributesPractical.new()
		var focus: float = (shot.camera.to as Vector3).distance_to(shot.camera.lookTo)
		lens.dof_blur_far_enabled = true
		lens.dof_blur_far_distance = focus + 0.6
		lens.dof_blur_far_transition = focus * 1.5
		lens.dof_blur_amount = 0.16 * float(shot.camera.blur)
		camera.attributes = lens
	at(0.0)


func at(t: float) -> void:
	var u := clampf(t / float(shot.seconds), 0.0, 1.0)
	var ease := smoothstep(0.0, 1.0, u)
	var eye: Vector3 = (shot.camera.from as Vector3).lerp(shot.camera.to, ease)
	var look: Vector3 = (shot.camera.look as Vector3).lerp(shot.camera.lookTo, ease)
	if shot.camera.shake > 0.0 and not calm:
		var s: float = shot.camera.shake * 0.12
		eye += Vector3(sin(t * 37.0) + sin(t * 23.0), sin(t * 41.0 + 1.0), sin(t * 29.0 + 2.0)) * s
	camera.look_at_from_position(eye, look if eye.distance_squared_to(look) > 0.0001 else look + Vector3.FORWARD)
	for piece in _pieces:
		_move(piece, t)
	for person in _people:
		_act(person, t, u)
	if fire_effect.is_valid():
		for i in shot.fx.size():
			if t >= shot.fx[i].t and not _fired.has(i):
				_fired[i] = true
				fire_effect.call(shot.fx[i].effect, shot.fx[i].at, shot.fx[i].to)


## O clarão branco do plano (a explosão), de 1 a 0 em um segundo e meio; nenhum com «Reduzir clarões».
func flash(t: float) -> float:
	return 0.0 if calm or shot.flash < 0.0 or t < shot.flash else maxf(0.0, 1.0 - (t - shot.flash) / 1.5)


func _piece(data: Dictionary) -> void:
	var material := ShaderMaterial.new()
	material.shader = MATTER
	material.set_shader_parameter("skin", Book.SKINS.find(data.skin))
	for key: Array in [["tone", "color"], ["second", "second"], ["glow", "glow"], ["alpha", "alpha"], ["crack", "crack"], ["grain", "grain"]]:
		material.set_shader_parameter(key[0], data[key[1]])
	var mesh: Mesh = Country.mesh_of(data.model) if data.shape == "model" else _mesh(data.shape)
	var spots: Array = []
	var node: GeometryInstance3D
	if data.copies.is_empty():
		var one := MeshInstance3D.new()
		one.mesh = mesh
		node = one
		spots.append({"at": Vector3.ZERO, "scale": Vector3.ONE, "way": Vector3.ZERO, "turn": 0.0})
	else:
		var many := MultiMeshInstance3D.new()
		many.multimesh = MultiMesh.new()
		many.multimesh.transform_format = MultiMesh.TRANSFORM_3D
		many.multimesh.mesh = mesh
		var rng := RandomNumberGenerator.new()
		rng.seed = data.copies.seed
		var area: Vector3 = data.copies.area
		for _i in data.copies.count:
			var spot := Vector3.ZERO
			for _try in 12:
				spot = Vector3(rng.randf_range(-area.x, area.x), rng.randf_range(-area.y, area.y), rng.randf_range(-area.z, area.z))
				if Vector2(spot.x, spot.z).length() >= data.copies.clear:
					break
			var v: float = data.copies.vary
			spots.append({"at": spot, "scale": Vector3(rng.randf_range(1.0 - v * 0.5, 1.0 + v * 0.5), rng.randf_range(1.0 - v, 1.0 + v), rng.randf_range(1.0 - v * 0.5, 1.0 + v * 0.5)),
				"way": (spot if spot != Vector3.ZERO else Vector3.UP).normalized() * rng.randf_range(0.5, 1.5) * float(data.copies.fly), "turn": rng.randf_range(-1.5, 1.5)})
		many.multimesh.instance_count = spots.size()
		many.custom_aabb = AABB(Vector3.ONE * -2000.0, Vector3.ONE * 4000.0)
		node = many
	if data.shape != "model": # a peça pronta traz as próprias cores; `glow` acende as janelas
		node.material_override = material
	else:
		for i in mesh.get_surface_count():
			if mesh.surface_get_material(i) is StandardMaterial3D:
				(mesh.surface_get_material(i) as StandardMaterial3D).emission_energy_multiplier = data.glow
	if data.shape != "model" and data.glow > 0.0 or data.skin == "cloud" or data.alpha < 1.0:
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(node)
	_pieces.append({"data": data, "node": node, "material": material, "spots": spots})


func _move(piece: Dictionary, t: float) -> void:
	var data: Dictionary = piece.data
	var node: Node3D = piece.node
	var last: float = minf(data.until, shot.seconds)
	node.visible = t >= data.from and t <= data.until
	if not node.visible:
		return
	var life := t - float(data.from)
	var u := clampf(life / maxf(last - float(data.from), 0.01), 0.0, 1.0)
	var size: Vector3 = (data.size as Vector3).lerp(data.grow, u)
	var spin: Vector3 = (data.rot as Vector3) + (data.turn as Vector3) * life
	var turned := Basis.from_euler(spin * (PI / 180.0))
	var middle: Vector3 = (data.at as Vector3).lerp(data.to, u)
	piece.material.set_shader_parameter("alpha", lerpf(data.alpha, data.fadeTo, u))
	piece.material.set_shader_parameter("crack", lerpf(data.crack, data.crackTo, u))
	if node is MultiMeshInstance3D:
		for i in piece.spots.size():
			var spot: Dictionary = piece.spots[i]
			var own: Vector3 = size * spot.scale
			var here: Vector3 = middle + spot.at + spot.way * life
			if data.shape in ["box", "cylinder", "cone"] and data.copies.fly == 0.0: # plantada no chão: a altura que varia sobe, não afunda
				here.y += (own.y - size.y) * 0.5
			var basis := turned if data.copies.fly == 0.0 else Basis(Vector3(0.3, 0.8, 0.5).normalized(), spot.turn * (1.0 + life)) * turned
			node.multimesh.set_instance_transform(i, Transform3D(basis.scaled_local(own), here))
	else:
		node.transform = Transform3D(turned.scaled_local(size), middle)


static func _mesh(shape: String) -> Mesh:
	match shape:
		"sphere":
			var ball := SphereMesh.new()
			ball.radius = 0.5
			ball.height = 1.0
			return ball
		"dome":
			var dome := SphereMesh.new()
			dome.radius = 0.5
			dome.height = 0.5
			dome.is_hemisphere = true
			return dome
		"cylinder", "cone":
			var tube := CylinderMesh.new()
			tube.top_radius = 0.0 if shape == "cone" else 0.5
			tube.bottom_radius = 0.5
			tube.height = 1.0
			tube.radial_segments = 28
			return tube
		"capsule":
			var pill := CapsuleMesh.new()
			pill.radius = 0.25
			pill.height = 1.0
			return pill
		"ring":
			var ring := TorusMesh.new()
			ring.inner_radius = 0.42
			ring.outer_radius = 0.5
			ring.rings = 48
			return ring
	return BoxMesh.new()


func _person(data: Dictionary, i: int) -> void:
	var fig := Figure.new()
	add_child(fig)
	var face := {}
	for k in FromNpc.FACE.size():
		face[FromNpc.FACE[k]] = FromNpc.shown(900 + i * 7, FromNpc.FACE[k], FromNpc.trait_of(900 + i * 7, 100 + k, false))
	fig.dress({"sex": data.sex, "age": data.age, "face": face, "skin": data.skin, "hair": data.hair, "cut": data.cut, "wear": {"top": "dress" if data.dress else "shirt", "boots": false,
		"belt": not data.dress, "dirt": 0.0, "worn": 0.1, "colors": {"top": data.top, "pants": data.pants, "shoe": Color("2b2624")}}})
	fig.scale = Vector3.ONE * float(data.size)
	_people.append({"data": data, "fig": fig, "salt": float(i) * 0.37})


## Quem está no colo ou junto de alguém se liga a quem segura a criança mais perto dele; quem segura se mexe primeiro.
func _family() -> void:
	var holders := _people.filter(func(p: Dictionary) -> bool: return p.data.pose == "cradle")
	for person in _people:
		if person.data.pose == "carried":
			person.fig.add_child(Lap.blanket(float(person.fig.form.size.tall), person.data.top))
		if not person.data.pose in ["carried", "beside"]:
			continue
		var here: Vector3 = person.data.at
		if person.data.pose == "beside":
			for one in _people:
				if one.data.pose == "carried" and Vector2(here.x - one.data.at.x, here.z - one.data.at.z).length() < NEAR_M:
					person.child = one
		for one in holders:
			if here.distance_to(one.data.at) < minf(NEAR_M, here.distance_to(person.with.data.at) if person.has("with") else INF):
				person.with = one
	_people.sort_custom(func(a: Dictionary, b: Dictionary) -> bool: return ORDER.find(a.data.pose) > ORDER.find(b.data.pose))


func _act(person: Dictionary, t: float, u: float) -> void:
	var data: Dictionary = person.data
	var fig = person.fig
	var here: Vector3 = (data.at as Vector3).lerp(data.to, u)
	var way: Vector3 = (data.to as Vector3) - (data.at as Vector3)
	fig.position = here
	fig.rotation.y = atan2(way.x, way.z) if way.length_squared() > 0.01 and data.pose in ["walk", "run"] else deg_to_rad(data.yaw)
	var r = fig.rig
	var breath := sin((t + person.salt) * 1.7)
	match data.pose:
		"walk", "run":
			var run := 1.0 if data.pose == "run" else 0.0
			var pace: float = (r.thigh + r.shin) * lerpf(0.42, 0.62, run) * 2.0 * float(data.size)
			Poses.walk(r, fig.form, (t / float(shot.seconds)) * way.length() / maxf(pace, 0.05) + person.salt, run)
		"sit":
			if data.age < 2.0:
				Poses.baby_sit(r, fig.form, breath)
			else:
				Poses.sit(r, fig.form)
		"cradle":
			Lap.cradle(r, fig.form, breath, sin((t + person.salt) * 0.9))
		"carried":
			if person.has("with"):
				fig.transform = person.with.fig.transform * Lap.seat(person.with.fig.form, sin((t + person.with.salt) * 0.9))
			else:
				fig.transform = Transform3D(Basis(Vector3.UP, deg_to_rad(data.yaw)), here) * Lap.bed(float(fig.form.size.tall)).scaled(Vector3.ONE * float(data.size))
			r.hip = Lap.tuck(r, fig.form, breath, 0.0)
		"ground":
			Lap.ground(r, fig.form, breath)
		"beside":
			if person.has("with"):
				var hers = person.with.fig
				var mine: Transform3D = fig.transform.affine_inverse() * hers.transform
				var arms := [mine * hers.rig.at[Rig.ARM_L], mine * hers.rig.at[Rig.ARM_R]]
				arms.sort_custom(func(a: Vector3, b: Vector3) -> bool: return a.length() < b.length())
				Lap.beside(r, fig.form, breath, arms[0], arms[1], mine * (Lap.seat(hers.form) * (Vector3(0, 0.10, 0.05) * Lap.scale_of(hers.form))))
			elif person.has("child"):
				Lap.farewell(r, fig.form, breath, fig.transform.affine_inverse() * (person.child.fig.transform * (Vector3(0, 0.13, 0.05) * float(person.child.fig.form.size.tall))))
			else:
				Poses.stand(r, fig.form, 0.4, breath)
		"lie":
			if data.age < 2.0:
				Poses.baby_lie(r, fig.form, breath)
			else:
				Poses.lie_flat(r, fig.form, breath)
				r.face.blink = 1.0
		"hold":
			Poses.stand(r, fig.form, 0.3, breath)
			Poses.hold(r, fig.form, Vector3(0, float(fig.form.size.tall) * 0.62, float(fig.form.size.tall) * 0.20), 0.22)
		"point":
			Poses.stand(r, fig.form, 0.4, breath)
			r.apply(false)
			r.reach(Rig.ARM_R, Vector3(-0.25, float(fig.form.size.tall) * 1.05, 0.55), Vector3(-0.6, -0.8, 0))
		_:
			Poses.stand(r, fig.form, sin(person.salt * 9.0), breath)
	fig.draw()
