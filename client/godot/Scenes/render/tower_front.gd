extends RefCounted
## #1369: o prédio de fachada inteira (de `FROM` andares para cima; na cidade asfaltada, `urban_front.gd`, também o baixo). O térreo é desenhado como o de todo prédio (parede por
## aresta, porta, vidro); do primeiro andar ao topo sobem poucas caixas com a fachada no shader. Uma torre de 36 andares janela a janela eram milhares de peças. A altura,
## a planta e a colisão são as do motor: o recuo e a coroa só mudam o desenho.

const Grid := preload("res://Scenes/grid.gd")
const Urban := preload("res://Scenes/render/urban_front.gd")
const FROM := 4
const FRONT := preload("res://shaders/world/tower.gdshader")

static var _fronts := {} ## índice da fachada -> ShaderMaterial
static var _flats := {}
static var _lamp: StandardMaterial3D
static var _neon: StandardMaterial3D
static var _green: StandardMaterial3D
static var _globe: ShaderMaterial


static func is_tall(floors: int) -> bool:
	return floors >= FROM


## O prédio que leva a fachada inteira: o alto, ou o da avenida.
static func takes(info: Dictionary, form: Dictionary) -> bool:
	return is_tall(int(info.floors)) or not form.get("urban", {}).is_empty()


## `lofty`: com o térreo mais alto (`urban_front.ground`).
static func front(index: int, lofty := false) -> ShaderMaterial:
	var key := index * 2 + int(lofty)
	if not _fronts.has(key):
		var face: Array = Urban.face(index)
		var material := ShaderMaterial.new()
		material.shader = FRONT
		material.set_meta("own_paint", true) # `building_mesh.OWN`: o lote guarda a fachada
		material.set_shader_parameter("wall", face[0])
		material.set_shader_parameter("glass", face[1])
		material.set_shader_parameter("curtain", face[2])
		material.set_shader_parameter("ribs", face[3])
		material.set_shader_parameter("bay", face[4])
		material.set_shader_parameter("brick", face[5])
		material.set_shader_parameter("grime", face[6] if face.size() > 6 else 0.0)
		_fronts[key] = material
	var material := _fronts[key] as ShaderMaterial
	material.set_shader_parameter("story", Grid.floor_height())
	material.set_shader_parameter("lift", Grid.units(Urban.LIFT_M) if lofty else 0.0)
	return material


## #1504: as fachadas a partir deste índice mudaram de dono (outro mundo, outros bairros).
static func forget(from: int) -> void:
	for index in _fronts.keys():
		if int(index) / 2 >= from: # a chave guarda também se o térreo é alto
			_fronts.erase(index)


static var night_glow := 0.0
static var at_night: Array[Callable] = [] ## #1600: quem mais acende com a noite e a torre não carrega (a tela de título lê este arquivo, e não pode ler o desenho da cidade)


## A luz das janelas segue a noite, como a das casas (`day_cycle.gd`).
static func night(glow: float) -> void:
	night_glow = glow
	for index in _fronts:
		(_fronts[index] as ShaderMaterial).set_shader_parameter("glow", glow)
	Urban.night(glow)
	preload("res://Scenes/render/night_marks.gd").night(glow) # #1504
	Urban.Gazette.night(glow)
	preload("res://Scenes/render/bridges.gd").night(glow)
	preload("res://Scenes/render/highway_layer.gd").night(glow)
	for follower in at_night:
		follower.call(glow)
	if _globe != null:
		_globe.set_shader_parameter("glow", glow)
	for light in [_lamp, _neon, _green]:
		if light != null:
			light.emission_energy_multiplier = glow * 2.0


static func _flat(color: Color, metal := 0.0) -> StandardMaterial3D:
	var key := [color, metal]
	if not _flats.has(key):
		var material := StandardMaterial3D.new()
		material.albedo_color = color
		material.roughness = 0.75 - metal * 0.4
		material.metallic = metal
		_flats[key] = material
	return _flats[key]


static func _glow(color: Color) -> StandardMaterial3D:
	var material := StandardMaterial3D.new()
	material.albedo_color = color.darkened(0.3)
	material.emission_enabled = true
	material.emission = color
	material.emission_energy_multiplier = 0.0
	material.set_meta("own_paint", true)
	return material


## Do primeiro andar à cobertura. Cada prédio tira a coroa do que é (relógio, jornal, hospital, prédio público) ou, sem isso, do próprio id.
static func raise(root: Node3D, info: Dictionary, form: Dictionary, corner: Vector2i, span: Vector2i, height: float, door_out := Vector3(0, 0, 1)) -> void:
	if _lamp == null:
		_lamp = _glow(Color("ff3b2e"))
		_neon = _glow(Color("ff5a7a"))
		_green = _glow(Color("58f0a0"))
		_globe = ShaderMaterial.new()
		_globe.shader = preload("res://shaders/world/globe.gdshader")
	var urban: Dictionary = form.get("urban", {})
	var kind := String(urban.get("kind", ""))
	var floors := int(info.floors)
	var index := Urban.face_of(info, form)
	var skin := front(index, Urban.lofty(floors, kind))
	var wall: Color = Urban.face(index)[0]
	var trim := _flat(wall.darkened(0.25))
	var foot := Urban.ground(floors, kind)
	var middle := Vector3(corner.x + span.x / 2.0, 0.0, corner.y + span.y / 2.0)
	var wide := Vector2(span)
	var luck := luck_of(int(info.id))
	_box(root, Vector3(wide.x + 0.14, 0.14, wide.y + 0.14), middle + Vector3(0, foot, 0), trim, "TowerBand") # a cinta em cima do térreo
	var top := wide
	for step: Array in steps(kind, floors, luck, height, wide):
		var from: float = step[0]
		var to: float = step[1]
		top = step[2]
		_box(root, Vector3(top.x, to - from, top.y), middle + Vector3(0, (to + from) / 2.0, 0), skin, "Tower")
		_box(root, Vector3(top.x + 0.16, 0.22, top.y + 0.16), middle + Vector3(0, to + 0.02, 0), trim, "TowerBand") # a platibanda
	root.set_meta("tower_top", minf(top.x / wide.x, top.y / wide.y))
	if kind == "gazette":
		Urban.Gazette.crown(root, info, middle, wide, foot, height, door_out, String(urban.get("name", "")), skin, _flat)
		return
	if floors >= 3 and Urban.District.has_gargoyles(info):
		Urban.District.perch(root, middle, top, height, trim)
	_crown(root, kind, floors, luck, middle, top, height, wall, door_out, String(urban.get("name", "")))


## #1600: as caixas da torre, do primeiro andar ao topo: [de, até, planta]. Só conta: a cidade vista de longe (`far_city_model.gd`) as desenha fora do fio principal.
static func steps(kind: String, floors: int, luck: float, height: float, wide: Vector2) -> Array:
	var story := Grid.floor_height()
	var foot := Urban.ground(floors, kind)
	var tiers: Array = [[1.0, 1.0]] # [largura, até que parte da altura]
	if kind in ["press", "stone"]:
		tiers = [[1.0, 0.34], [0.84, 0.7], [0.68, 1.0]]
	elif kind == "gazette":
		tiers = Urban.Gazette.TIERS
	elif kind == "corp":
		tiers = [[1.0, 0.16], [0.86, 0.72], [0.72, 1.0]]
	elif floors >= 14 and kind in ["", "block", "hotel", "clock"]:
		tiers = [[[1.0, 0.62], [0.82, 0.84], [0.62, 1.0]], [[1.0, 1.0]], [[1.0, 0.3], [0.8, 1.0]], [[1.0, 0.75], [0.74, 1.0]], [[1.0, 1.0]], [[1.0, 0.45], [0.88, 0.8], [0.7, 0.93], [0.5, 1.0]]][int(luck * 6.0)]
	elif floors >= 7 and luck < 0.4:
		tiers = [[1.0, 0.7], [0.78, 1.0]]
	var out: Array = []
	var from := foot
	for tier in tiers:
		var to := story + roundf((height - story) / story * float(tier[1])) * story
		if to < height - 0.01 and to < (Urban.LIFTED + 1) * story: # dentro dos andares que cederam altura, o degrau cai na laje deles
			to += (foot - story) * (1.0 - (to / story - 1.0) / Urban.LIFTED)
		if to <= from:
			continue
		var top := wide * float(tier[0])
		if float(tier[0]) < 1.0:
			top = (top / 2.0).round() * 2.0 if minf(top.x, top.y) > 4.0 else top
		out.append([from, to, top])
		from = to
	return out


## A sorte do prédio, 0 a 1: os degraus e a coroa dele.
static func luck_of(id: int) -> float:
	return absf(float(hash([id, 5]) % 1000) / 1000.0)


static func _crown(root: Node3D, kind: String, floors: int, luck: float, middle: Vector3, top: Vector2, height: float, wall: Color, out: Vector3, name: String) -> void:
	var foot := Grid.floor_height()
	var small := minf(top.x, top.y)
	var roof := middle + Vector3(0, height, 0)
	var grey := _flat(Color("6b7276"))
	match kind:
		"clock": # os quatro mostradores e o telhado em ponta
			_box(root, Vector3(small * 0.7, foot * 2.6, small * 0.7), roof + Vector3(0, foot * 1.3, 0), _flat(wall), "TowerHouse")
			for side in [Vector3(1, 0, 0), Vector3(-1, 0, 0), Vector3(0, 0, 1), Vector3(0, 0, -1)]:
				var face: Vector3 = roof + Vector3(0, foot * 1.35, 0) + side * small * 0.35
				_round(root, small * 0.27, 0.1, face, side, _flat(Color("2b2f33")))
				_round(root, small * 0.24, 0.14, face, side, _flat(Color("f4efdf")))
				for hand in [[0.5, small * 0.18], [2.4, small * 0.13]]:
					var bar := _box(root, Vector3(0.09, hand[1], 0.05), face + side * 0.1, _flat(Color("1b1d20")), "TowerHand")
					bar.basis = Basis(Vector3.UP, atan2(side.x, side.z)) * Basis(Vector3(0, 0, 1), hand[0]) * Basis(Vector3.RIGHT, 0.0)
					bar.position += bar.basis.y * float(hand[1]) * 0.4
			_spire(root, small * 0.52, foot * 2.4, roof + Vector3(0, foot * 3.8, 0), _flat(Color("3f5a55"), 0.3))
			return
		"press": # o globo que gira, num pedestal, com o nome do jornal em volta
			var base := small * 0.98
			_round(root, base * 0.52, foot * 0.9, roof + Vector3(0, foot * 0.45, 0), Vector3.UP, _flat(wall))
			_round(root, base * 0.36, foot * 1.0, roof + Vector3(0, foot * 1.3, 0), Vector3.UP, _flat(wall.lightened(0.12)))
			var ball := MeshInstance3D.new()
			var sphere := SphereMesh.new()
			sphere.radius = base * 0.56
			sphere.height = base * 1.12
			sphere.radial_segments = 48
			sphere.rings = 24
			ball.mesh = sphere
			ball.material_override = _globe
			ball.rotation.z = 0.36
			ball.position = roof + Vector3(0, foot * 1.7 + base * 0.56, 0)
			ball.set_meta("keep_piece", true)
			_named(root, ball, "TowerGlobe")
			var hoop := MeshInstance3D.new() # o meridiano de bronze que segura o eixo
			var torus := TorusMesh.new()
			torus.inner_radius = base * 0.60
			torus.outer_radius = base * 0.65
			torus.rings = 48
			torus.ring_segments = 8
			hoop.mesh = torus
			hoop.basis = Basis(Vector3.UP, atan2(out.x, out.z)) * Basis(Vector3(0, 0, 1), 0.36) * Basis(Vector3.RIGHT, PI / 2.0)
			hoop.position = ball.position
			hoop.material_override = _flat(Color("b08a3c"), 0.6)
			_named(root, hoop, "TowerHoop")
			for side in [out, -out, Vector3(out.z, 0, out.x), -Vector3(out.z, 0, out.x)]:
				var letters := Urban._letters(name.to_upper(), base * 1.25, 1.7, roof + Vector3(0, foot * 0.5, 0) + side * (base * 0.52 + 0.35), side)
				letters.visibility_range_end = 0.0
				letters.outline_size = 14
				letters.modulate = Color("f4dc9a")
				letters.outline_modulate = Color("2a2113")
				root.add_child(letters)
			return
		"stone": # #1504: degraus de pedra, quatro pináculos e a agulha
			_box(root, Vector3(small * 0.72, foot * 1.4, small * 0.72), roof + Vector3(0, foot * 0.7, 0), _flat(wall), "TowerHouse")
			_spire(root, small * 0.5, foot * 3.2, roof + Vector3(0, foot * 3.0, 0), _flat(wall.darkened(0.4), 0.2))
			for x: float in [-1.0, 1.0]:
				for z: float in [-1.0, 1.0]:
					_spire(root, 0.7, foot * 1.5, roof + Vector3(x * (top.x * 0.5 - 0.6), foot * 0.75, z * (top.y * 0.5 - 0.6)), _flat(wall.darkened(0.25)))
			_mast(root, roof + Vector3(0, foot * 4.4, 0), foot * 1.2)
			return
		"cathedral": # o telhado da nave, as duas torres da frente com agulha e a rosácea
			var along_out := out.abs()
			var side_way := Vector3(out.z, 0, out.x).abs()
			var deep: float = top.x if out.x != 0.0 else top.y
			var broad: float = top.y if out.x != 0.0 else top.x
			var nave := MeshInstance3D.new()
			var ridge := PrismMesh.new()
			ridge.size = Vector3(broad, foot * 2.2, deep)
			nave.mesh = ridge
			nave.material_override = _flat(Color("2f3538"), 0.1)
			nave.basis = Basis(Vector3.UP, atan2(out.x, out.z))
			nave.position = roof + Vector3(0, foot * 1.1, 0)
			_named(root, nave, "TowerNave")
			for hand: float in [-1.0, 1.0]:
				var bell: Vector3 = roof + out * (deep * 0.5 - broad * 0.13) + side_way * hand * broad * 0.37
				_box(root, Vector3(broad * 0.26, foot * 3.0, broad * 0.26), bell + Vector3(0, foot * 1.5, 0), _flat(wall), "TowerHouse")
				_spire(root, broad * 0.19, foot * 3.4, bell + Vector3(0, foot * 4.7, 0), _flat(Color("2f3538"), 0.2))
			_round(root, broad * 0.17, 0.3, roof + out * (deep * 0.5) + Vector3(0, -foot * 1.2, 0), out, _flat(wall.darkened(0.35)))
			_round(root, broad * 0.14, 0.4, roof + out * (deep * 0.5) + Vector3(0, -foot * 1.2, 0), out, _flat(Color("5a3f6e"), 0.4))
			_box(root, along_out * 0.24 + side_way * 0.24 + Vector3(0, foot * 0.9, 0), roof + Vector3(0, foot * 2.6, 0), grey, "TowerMast")
			return
		"corp": # a cunha de vidro negro, as quatro arestas acesas e o emblema com a inicial do dono
			var peak := foot * 5.0
			var wedge := MeshInstance3D.new()
			var prism := PrismMesh.new()
			prism.left_to_right = 0.0
			prism.size = Vector3(small, peak, small)
			wedge.mesh = prism
			wedge.material_override = _flat(Color("1b3a33"), 0.7)
			wedge.basis = Basis(Vector3.UP, atan2(out.x, out.z))
			wedge.position = roof + Vector3(0, peak / 2.0, 0)
			_named(root, wedge, "TowerWedge")
			var along := Vector3(out.z, 0, out.x)
			for side in [out, -out]:
				var ring: Vector3 = roof + side * (small * 0.5) + Vector3(0, -small * 0.62, 0)
				_round(root, small * 0.44, 0.16, ring, side, _green, 6)
				_round(root, small * 0.38, 0.24, ring, side, _flat(Color("101816")), 6)
				var turn: float = 1.0 if side == out else -1.0
				_box(root, along.abs() * small * 0.11 + side.abs() * 0.34 + Vector3(0, small * 0.46, 0), ring - along * turn * small * 0.12, _green, "TowerMark")
				_box(root, along.abs() * small * 0.34 + side.abs() * 0.34 + Vector3(0, small * 0.11, 0), ring - Vector3(0, small * 0.175, 0), _green, "TowerMark")
			for x: float in [-1.0, 1.0]:
				for z: float in [-1.0, 1.0]:
					_box(root, Vector3(0.18, height * 0.27, 0.18), middle + Vector3(x * top.x * 0.5, height * 0.865, z * top.y * 0.5), _green, "TowerEdge")
			_mast(root, roof - along * small * 0.46 + Vector3(0, peak, 0), 5.0)
			return
		"hospital":
			for side in [out, -out]:
				var at: Vector3 = roof + side * (top.y if side.x == 0.0 else top.x) * 0.5 + Vector3(0, -foot * 0.9, 0)
				_box(root, side.abs() * 0.16 + (Vector3.ONE - side.abs()) * Vector3(1.9, 0.6, 1.9), at, _flat(Color("c4261f")), "TowerCross")
				_box(root, side.abs() * 0.16 + (Vector3.ONE - side.abs()) * Vector3(0.6, 1.9, 0.6), at, _flat(Color("c4261f")), "TowerCross")
			_round(root, small * 0.36, 0.1, roof + Vector3(0, 0.12, 0), Vector3.UP, _flat(Color("3d4347"))) # o heliponto
			_round(root, small * 0.30, 0.12, roof + Vector3(0, 0.12, 0), Vector3.UP, _flat(Color("e8e6df")))
			_round(root, small * 0.27, 0.14, roof + Vector3(0, 0.12, 0), Vector3.UP, _flat(Color("3d4347")))
			return
		"civic", "bank":
			if floors <= 6: # o frontão e a cúpula
				_round(root, small * 0.26, foot * 0.8, roof + Vector3(0, foot * 0.4, 0), Vector3.UP, _flat(Color("d9d2c2")))
				var dome := MeshInstance3D.new()
				var half := SphereMesh.new()
				half.radius = small * 0.26
				half.height = small * 0.26
				half.is_hemisphere = true
				half.radial_segments = 24
				half.rings = 8
				dome.mesh = half
				dome.material_override = _flat(Color("4f7f73"), 0.3)
				dome.position = roof + Vector3(0, foot * 0.8, 0)
				_named(root, dome, "TowerDome")
				_box(root, Vector3(0.07, 1.4, 0.07), roof + Vector3(0, foot * 0.8 + small * 0.26 + 0.7, 0), grey, "TowerMast")
				return
		"marquee":
			_round(root, top.y * 0.5, top.x * 0.98, roof + Vector3(0, -top.y * 0.22, 0), Vector3.RIGHT, _flat(Color("5b6a66"), 0.2)) # a cobertura em arco
			return
		"hotel" when floors > 1: # no de um andar basta o letreiro
			var sign := roof + out * (top.y if out.x == 0.0 else top.x) * 0.5 + Vector3(out.z, 0, out.x) * top.x * 0.36
			var long := minf(height * 0.4, 14.0)
			var low := maxf(height - long * 1.05, Urban.sign_low(floors, kind) + 0.5) # #214: acima da cabeça de quem passa
			_box(root, Vector3(0.5, long, 0.5), Vector3(sign.x, low + long / 2.0, sign.z) + out * 0.3, _neon, "TowerNeon")
	var house := Vector3(top.x * 0.42, foot * 1.1, top.y * 0.36)
	if floors >= 20 and luck < 0.35: # a ponta facetada
		_box(root, Vector3(small * 0.7, foot, small * 0.7), roof + Vector3(0, foot * 0.5, 0), _flat(wall), "TowerHouse")
		_spire(root, small * 0.5, foot * 4.0, roof + Vector3(0, foot * 3.0, 0), _flat(wall.lerp(Color("5a7f86"), 0.6), 0.5))
		_mast(root, roof + Vector3(0, foot * 5.0, 0), floors * 0.1)
	elif floors >= 20 and luck < 0.6: # as duas aletas
		for side in [-1.0, 1.0]:
			_box(root, Vector3(0.5, foot * 3.0, top.y), roof + Vector3(side * (top.x * 0.5 - 0.25), foot * 1.5, 0), _flat(wall.lightened(0.1)), "TowerFin")
		_mast(root, roof, floors * 0.16)
	else:
		_box(root, house, roof + Vector3((luck - 0.5) * top.x * 0.3, house.y / 2.0, 0), _flat(wall.darkened(0.15)), "TowerHouse")
		if floors >= 16:
			_mast(root, roof + Vector3((luck - 0.5) * top.x * 0.3, house.y, 0), floors * 0.16)
		elif luck > 0.55 and floors >= 3: # a caixa d'água de madeira
			var tank := roof + Vector3(-top.x * 0.28, 0, top.y * 0.24)
			for leg in [Vector3(0.4, 0, 0.4), Vector3(-0.4, 0, 0.4), Vector3(0.4, 0, -0.4), Vector3(-0.4, 0, -0.4)]:
				_box(root, Vector3(0.08, 1.0, 0.08), tank + leg + Vector3(0, 0.5, 0), grey, "TowerTank")
			_round(root, 0.75, 1.3, tank + Vector3(0, 1.6, 0), Vector3.UP, _flat(Color("7a5a3f")))
			_spire(root, 0.85, 0.5, tank + Vector3(0, 2.5, 0), _flat(Color("4a4038")), 14)
		for i in 3: # os aparelhos de ar
			_box(root, Vector3(0.7, 0.45, 0.5), roof + Vector3(top.x * (0.3 - 0.13 * i), 0.3, -top.y * 0.34), grey, "TowerAir")


static func _mast(root: Node3D, at: Vector3, tall: float) -> void:
	_box(root, Vector3(0.2, tall, 0.2), at + Vector3(0, tall / 2.0, 0), _flat(Color("6b7276")), "TowerMast")
	_box(root, Vector3(0.34, 0.34, 0.34), at + Vector3(0, tall, 0), _lamp, "TowerLamp")


static func _spire(root: Node3D, wide: float, tall: float, at: Vector3, material: Material, sides := 4) -> void:
	var node := MeshInstance3D.new()
	var mesh := CylinderMesh.new()
	mesh.top_radius = 0.0
	mesh.bottom_radius = wide
	mesh.height = tall
	mesh.radial_segments = sides
	mesh.rings = 1
	node.mesh = mesh
	node.material_override = material
	node.position = at
	node.rotation.y = PI / 4.0 if sides == 4 else 0.0
	_named(root, node, "TowerSpire")


## Um disco ou cilindro de eixo `axis`.
static func _round(root: Node3D, radius: float, deep: float, at: Vector3, axis: Vector3, material: Material, sides := 28) -> void:
	var node := MeshInstance3D.new()
	var mesh := CylinderMesh.new()
	mesh.top_radius = radius
	mesh.bottom_radius = radius
	mesh.height = deep
	mesh.radial_segments = sides
	mesh.rings = 1
	node.mesh = mesh
	node.material_override = material
	node.position = at
	if absf(axis.y) < 0.5:
		node.basis = Basis(Vector3.UP.cross(axis).normalized(), PI / 2.0)
	_named(root, node, "TowerRound")


static func _box(root: Node3D, size: Vector3, at: Vector3, material: Material, part: String) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	var mesh := BoxMesh.new()
	mesh.size = size
	node.mesh = mesh
	node.material_override = material
	node.position = at
	_named(root, node, part)
	return node


static func _named(root: Node3D, node: MeshInstance3D, part: String) -> void:
	node.name = part
	node.set_meta("part", part)
	root.add_child(node)
