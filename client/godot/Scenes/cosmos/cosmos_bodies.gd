extends Node3D
## #689: os corpos do sistema em foco. Cada um é um quadrado (dois triângulos) em que o shader resolve a esfera por pixel: planeta com a
## superfície do servidor, rocha, gigante, estrela ou buraco negro. Um desenho por corpo, e só dos que cabem na escala de agora.

const SkyNoise := preload("res://Scenes/render/sky_noise.gd")
const Quality := preload("res://Scenes/cosmos/cosmos_quality.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Land := preload("res://Scenes/cosmos/cosmos_land.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")

const FAR := 40000.0 ## unidades: quem está além é trazido para cá com o mesmo tamanho aparente
const QUIET_AURORA := 0.925 ## seno da latitude do anel de aurora em dia calmo
const CORE_SKY := 3.2 ## no centro da galáxia o céu é muito mais claro
const IMPACT_SHOW_S := 60.0
const FULL_ALT := 1.6 ## altura (raios) abaixo da qual o corpo é desenhado na tela inteira
const SHADERS := {
	"planet": preload("res://shaders/cosmos/planet.gdshader"), "rock": preload("res://shaders/cosmos/rock.gdshader"), "gas": preload("res://shaders/cosmos/gas.gdshader"),
	"star": preload("res://shaders/cosmos/star.gdshader"), "hole": preload("res://shaders/cosmos/hole.gdshader")}

var data
var noise: Texture3D
var sky: Texture2D
var nodes := {} ## corpo -> MeshInstance3D
var on_screen := {} ## corpo -> {at: Vector2, px: float, depth: float}: rótulos e clique usam o que foi desenhado
var clock := 0.0
var other: MeshInstance3D = null ## o planeta do outro universo (incursão)
var _quad := QuadMesh.new()
var _impacts := {} ## acontecimento -> relógio em que apareceu
var _quality := Quality.level(Quality.HIGH)


func _init() -> void:
	_quad.size = Vector2(2.0, 2.0)


func clear() -> void:
	for id in nodes:
		nodes[id].queue_free()
	nodes.clear()
	on_screen.clear()
	if other != null:
		other.queue_free()
		other = null


## Nasce tudo escondido: a placa compila os shaders antes de a escala do sistema entrar na tela.
func warm(model) -> void:
	for id in model.system.order:
		_node_of(model.body(id))


func _node_of(b: Dictionary) -> MeshInstance3D:
	var look := look_of(b, data.surfaces.has(b.id))
	var node: MeshInstance3D = nodes.get(b.id)
	if node == null or node.get_meta("look") != look:
		if node != null:
			node.queue_free()
		node = _make(look)
		nodes[b.id] = node
		_dress(node, b)
	return node


static func look_of(b: Dictionary, has_surface: bool) -> String:
	if b.kind == "blackHole":
		return "hole"
	if b.is_star:
		return "star"
	if b.kind in ["gasGiant", "iceGiant"]:
		return "gas"
	return "planet" if has_surface else "rock"


func set_quality(level: Dictionary) -> void:
	_quality = level
	for node in nodes.values() + ([other] if other != null else []):
		_detail(node)


func _detail(node: MeshInstance3D) -> void:
	var m: ShaderMaterial = node.material_override
	match node.get_meta("look"):
		"planet":
			for field in ["octaves", "air_steps", "soft_foot"]:
				m.set_shader_parameter(field, _quality[field])
		"hole":
			m.set_shader_parameter("steps", _quality.hole_steps)


func _make(look: String) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = _quad
	node.custom_aabb = AABB(Vector3.ONE * -1e6, Vector3.ONE * 2e6) # perto do mapa o centro do planeta fica a 40 mil unidades: sem isto a placa o descarta
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var material := ShaderMaterial.new()
	material.shader = SHADERS[look]
	material.set_shader_parameter("noise_tex", noise)
	node.material_override = material
	node.set_meta("look", look)
	_detail(node)
	node.visible = false
	add_child(node)
	return node


static func _v(c: Color) -> Vector3:
	return Vector3(c.r, c.g, c.b)


static func _pick(list: Array, i: int, fallback: Color) -> Vector3:
	return _v(list[i]) if list.size() > i else _v(fallback)


## O que não muda por quadro: cores, ar, anéis, semente.
func _dress(node: MeshInstance3D, b: Dictionary) -> void:
	var look: String = node.get_meta("look")
	var set_to := func(field: String, value: Variant) -> void: node.material_override.set_shader_parameter(field, value)
	set_to.call("body_seed", M.seed01(b.id) * 40.0)
	var extent := 1.02
	var pressure: float = b.air.get("pressure", 0.0)
	var air_color: Array = b.air.get("colors", [])
	match look:
		"planet":
			extent = 1.07
			set_to.call("air", clampf(pow(pressure, 0.35), 0.0, 1.4) if not b.air.is_empty() else 0.0)
			set_to.call("cloud_amount", 1.0 if pressure > 0.05 else 0.0)
		"rock":
			var ice: bool = b.icy
			extent = 1.055
			set_to.call("color_a", _pick(b.colors, 0, Color(0.55, 0.62, 0.68) if ice else Color(0.30, 0.27, 0.24)))
			set_to.call("color_b", _pick(b.colors, 1, Color(0.24, 0.26, 0.30) if ice else Color(0.12, 0.105, 0.095)))
			set_to.call("air", clampf(pow(pressure, 0.35) * 0.6, 0.0, 1.0))
			set_to.call("veil", smoothstep(1.2, 20.0, pressure))
			set_to.call("air_color", _pick(air_color, 0, Color(0.45, 0.6, 1.0)))
			set_to.call("caps", 0.6 if pressure > 0.001 and pressure < 5.0 else 0.0)
			set_to.call("craters", (1.0 - smoothstep(0.001, 0.8, pressure)) * (0.35 if b.radius < 3.0e5 else 1.0))
			set_to.call("cracks", 1.0 if ice and b.kind != "comet" else 0.0)
			set_to.call("lumpy", 1.0 if b.radius < 3.0e5 else 0.0)
			if b.radius < 3.0e5:
				extent = 1.4
			if b.kind == "comet": # o núcleo é gelo sob uma crosta quase preta
				set_to.call("color_a", Vector3(0.20, 0.185, 0.17))
				set_to.call("color_b", Vector3(0.09, 0.085, 0.08))
		"gas":
			extent = 1.03
			var icy: bool = b.kind == "iceGiant"
			set_to.call("color_a", _pick(b.colors, 0, Color(0.40, 0.68, 0.72) if icy else Color(0.74, 0.60, 0.42)))
			set_to.call("color_b", _pick(b.colors, 1, Color(0.18, 0.40, 0.52) if icy else Color(0.36, 0.17, 0.07)))
			set_to.call("color_c", _pick(b.colors, 2, Color(0.55, 0.78, 0.84) if icy else Color(0.50, 0.12, 0.04)))
			set_to.call("contrast", 0.35 if icy else 1.0)
			set_to.call("bands", 6.0 if icy else 9.0 + M.seed01(b.id, 3) * 5.0)
		"star":
			extent = 6.0
			var tint := M.star_tint(b.temp_k)
			set_to.call("tint", _v(tint))
			set_to.call("boil", clampf(pow(6.957e8 / b.radius, 0.35), 0.3, 1.2) if b.radius > 6.957e8 else 1.0)
			set_to.call("spots", clampf((7000.0 - b.temp_k) / 3000.0, 0.0, 0.8))
			set_to.call("pulse", 1.6 if b.kind == "neutron" else 0.0)
			if b.kind == "neutron":
				extent = 14.0
		"hole":
			extent = 26.0
			set_to.call("sky_tex", sky)
			set_to.call("sky_gain", CORE_SKY if b.id == data.universe.galaxy.core else 1.0)
			set_to.call("disk", 1.0 if not b.disk.is_empty() else 0.0)
			if not b.disk.is_empty():
				set_to.call("disk_in", b.disk.inner)
				set_to.call("disk_out", b.disk.outer)
	if not b.rings.is_empty():
		extent = maxf(extent, b.rings.outer / b.radius * 1.02)
		set_to.call("ring_inner_outer", Vector3(b.rings.inner / b.radius, b.rings.outer / b.radius, b.rings.opacity))
		set_to.call("ring_color", _pick(b.rings.colors, 0, Color(0.7, 0.6, 0.45)))
	set_to.call("extent", extent)
	node.set_meta("extent", extent)


## Tamanho mínimo (raio em pixels) na escala do sistema: o planeta de verdade seria menor que um pixel.
static func least_px(b: Dictionary) -> float:
	if b.is_star:
		return 17.0
	return clampf(2.4 + 3.0 * log(maxf(b.radius, 1.0) / 1.0e6) / log(10.0), 1.8, 8.5)


## Entre o planeta e o sistema quase tudo é vazio: a família em foco fica maior que na escala do sistema, para a viagem ter o que seguir.
static func swollen(b: Dictionary, model, u: float) -> float:
	var focus: Dictionary = model.body(model.body_id)
	if b.is_star:
		return least_px(b)
	var near := 17.0 if b.id == focus.id else (6.0 if b.parent != model.system.star and (b.parent == focus.id or b.parent == focus.parent or b.id == focus.parent) else 0.0)
	return lerpf(maxf(near, least_px(b)), least_px(b), smoothstep(1.52, 1.92, u))


## Raio desenhado (m) com `height` metros na tela de `screen_h` pixels.
static func drawn_radius(b: Dictionary, model, u: float, height: float, screen_h: float) -> float:
	var grow := smoothstep(1.24, 1.42, u)
	if b.is_star:
		grow *= 1.0 - smoothstep(2.12, 2.42, u)
	var least := swollen(b, model, u) * height / screen_h * grow
	return sqrt(b.radius * b.radius + least * least)


## Presença da camada: quem não é da família do corpo em foco só entra na escala do sistema.
static func presence_of(b: Dictionary, model, u: float) -> float:
	var out := 1.0 - (smoothstep(2.25, 2.45, u) if b.is_star else smoothstep(2.10, 2.28, u))
	if b.id == model.body_id or b.is_star:
		return out
	var focus: Dictionary = model.body(model.body_id)
	if b.parent != model.system.star and not b.parent == "":
		var family: bool = b.parent == model.body_id or b.parent == focus.parent
		return out * (1.0 - smoothstep(1.50, 1.72, u)) * (1.0 if family else 0.0)
	return out * (1.0 if b.id == focus.parent else smoothstep(1.22, 1.55, u))


func update(model, camera, screen: Vector2, delta: float) -> void:
	clock += delta
	on_screen.clear()
	var u: float = camera.level
	if not model.at_home() or u > 2.5:
		for id in nodes:
			nodes[id].visible = false
		_hide_other()
		return
	for id in nodes.keys():
		if not model.system.bodies.has(id):
			nodes[id].queue_free()
			nodes.erase(id)
	var view: Basis = camera.basis
	var pixel := deg_to_rad(camera.fov) / (screen.y * fine)
	var star: Dictionary = model.body(model.system.star)
	var sun := M.star_tint(star.temp_k) if star.temp_k > 0.0 else Color(1.0, 0.8, 0.6)
	var sun_light := _v(Color.WHITE.lerp(sun, 0.35))
	for id in model.system.order:
		var b: Dictionary = model.body(id)
		var show := presence_of(b, model, u)
		if show <= 0.003:
			_hide(id)
			continue
		var at: PackedFloat64Array = model.positions[id]
		var parent: String = b.parent
		if parent != "" and parent != model.system.star:
			var boss: Dictionary = model.body(parent)
			var big: float = drawn_radius(boss, model, u, camera.height, screen.y)
			var off := M.add(at, model.positions[parent], -1.0)
			var gap := maxf(M.length(off), 1.0)
			at = M.add(model.positions[parent], off, sqrt(1.0 + 9.0 * (big * big - boss.radius * boss.radius) / (gap * gap))) # nunca dentro do planeta inchado
		var radius := drawn_radius(b, model, u, camera.height, screen.y)
		var to_eye := M.add(camera.eye, at, -1.0)
		var far := M.length(to_eye)
		var node := _node_of(b)
		var look: String = node.get_meta("look")
		var reach: float = node.get_meta("extent")
		var alt := (far - radius) / radius
		var spot := -M.to3(to_eye, camera.unit)
		var ahead := -view.z.dot(spot)
		var px: float = radius / camera.height * screen.y * camera.distance / maxf(far, 1.0)
		if alt > FULL_ALT and (px * reach < 0.25 or not _in_view(spot, radius * reach * camera.unit, view, camera.fov, screen)):
			node.visible = false
			continue
		var r_units := radius * float(camera.unit)
		if spot.length() > FAR:
			r_units *= FAR / spot.length()
			spot *= FAR / spot.length()
		node.visible = true
		node.position = spot
		var axes: Basis = model.bases[id]
		var inward := axes.transposed()
		var m: ShaderMaterial = node.material_override
		var towards := M.to3(to_eye, 1.0 / far)
		m.set_shader_parameter("cam_dir", inward * towards)
		m.set_shader_parameter("cam_alt", alt)
		m.set_shader_parameter("view_to_body", inward * view)
		m.set_shader_parameter("r_units", r_units)
		m.set_shader_parameter("full", alt < maxf(FULL_ALT, reach - 0.9))
		m.set_shader_parameter("pixel", pixel)
		m.set_shader_parameter("presence", show)
		m.set_shader_parameter("clock", clock)
		var from_sun := M.length(model.positions[id])
		if from_sun > 0.0:
			m.set_shader_parameter("sun_dir", inward * M.to3(model.positions[id], -1.0 / from_sun))
			m.set_shader_parameter("sun_color", sun_light)
			_shade(m, model, b, inward, star, from_sun)
		match look:
			"planet":
				_planet(m, model, camera, b, inward, towards, alt)
			"star":
				_star(m, id, model)
			"hole":
				m.set_shader_parameter("body_to_sky", model.galaxy_basis.transposed() * axes)
		if ahead > 0.0:
			on_screen[id] = {"at": _project(spot, view, camera.fov, screen), "px": px, "depth": far, "show": show, "way": spot.normalized(), "size": minf(radius / far, 1.0)}
	_cover(model, camera)
	_incursion(model, camera, screen, view, pixel, sun_light)


## Quem está atrás do corpo em foco não ganha nome nem clique.
func _cover(model, camera) -> void:
	var to: Vector3 = M.to3(M.add(model.positions[model.body_id], camera.eye, -1.0))
	var far := to.length()
	var radius: float = model.body(model.body_id).radius
	if far <= 0.0:
		return
	var limb := sqrt(maxf(1.0 - pow(minf(radius / far, 1.0), 2.0), 0.0))
	for id in on_screen:
		if id != model.body_id and on_screen[id].depth > far and on_screen[id].way.dot(to / far) > limb:
			on_screen[id].show = 0.0


## Um corpo está na frente do que fica no rumo `way`, a `far` metros? Vale o tamanho desenhado.
func hides(way: Vector3, far: float) -> bool:
	for id in on_screen:
		var s: Dictionary = on_screen[id]
		if not s.has("size") or s.show < 0.5:
			continue
		var along: float = way.dot(s.way)
		var inside: float = along * along - 1.0 + s.size * s.size
		if along > 0.0 and inside > 0.0 and far > s.depth * (along - sqrt(inside)):
			return true
	return false


func _hide(id: String) -> void:
	if nodes.has(id):
		nodes[id].visible = false


static func _project(spot: Vector3, view: Basis, fov: float, screen: Vector2) -> Vector2:
	var local := spot * view # = view⁻¹ · spot
	var k := screen.y * 0.5 / tan(deg_to_rad(fov) * 0.5) / maxf(-local.z, 1e-9)
	return screen * 0.5 + Vector2(local.x, -local.y) * k


static func _in_view(spot: Vector3, r: float, view: Basis, fov: float, screen: Vector2) -> bool:
	var local := spot * view
	if -local.z < -r:
		return false
	var half := tan(deg_to_rad(fov) * 0.5)
	var wide := half * screen.x / screen.y
	return absf(local.x) < -local.z * wide + r * sqrt(1.0 + wide * wide) and absf(local.y) < -local.z * half + r * sqrt(1.0 + half * half)


## Eclipses: quem está entre este corpo e a estrela faz sombra de verdade (o planeta na lua, a lua no planeta).
func _shade(m: ShaderMaterial, model, b: Dictionary, inward: Basis, star: Dictionary, from_sun: float) -> void:
	var count := 0
	m.set_shader_parameter("sun_size", star.radius / maxf(from_sun, star.radius * 2.0))
	for other_id in model.system.order:
		var o: Dictionary = model.body(other_id)
		if count >= 2 or o.is_star or o.id == b.id or not (o.parent == b.id or b.parent == o.id):
			continue
		var rel := M.add(model.positions[other_id], model.positions[b.id], -1.0)
		var at := inward * M.to3(rel, 1.0 / b.radius)
		var toward_sun := inward * M.to3(model.positions[b.id], -1.0 / from_sun)
		if at.dot(toward_sun) <= 0.0 or at.cross(toward_sun).length() > 1.2 + o.radius / b.radius * 2.0:
			continue
		m.set_shader_parameter("occluder_a" if count == 0 else "occluder_b", Vector4(at.x, at.y, at.z, o.radius / b.radius))
		count += 1
	if count < 1:
		m.set_shader_parameter("occluder_a", Vector4.ZERO)
	if count < 2:
		m.set_shader_parameter("occluder_b", Vector4.ZERO)


var fine := 1.0 ## pixels da vista por pixel da interface: o detalhe do chão segue a imagem de verdade
var ground := {"texture": null, "rect": Vector4.ZERO, "color": Vector3(0.2, 0.25, 0.1), "light": 1.0, "lit": Vector3.ONE, "haze": Color.BLACK, "reach_m": 1.0, "haze_left": 0.0,
	"snow": 0.0, "crown": Vector3(0.25, 0.42, 0.22), "photo": {}, "scene_light": Vector3.ONE, "water": Vector3(0.16, 0.30, 0.42), "land": {}} ## o mapa pintado e a névoa em volta dele, para a passagem


const LAND := ["edge_colors", "average", "tint_scale", "tint_offset", "cell_m", "tree_tall", "tree_wide", "tree_trunk", "river_half", "farm_m", "fringe_m"] ## `host.land()` -> `country.gdshaderinc`


func _planet(m: ShaderMaterial, model, camera, b: Dictionary, inward: Basis, towards: Vector3, alt: float) -> void:
	var s: Dictionary = data.surfaces[b.id]
	m.set_shader_parameter("land_tex", s.land)
	m.set_shader_parameter("relief_tex", s.relief)
	m.set_shader_parameter("surface_size", Vector2(s.size))
	var home: bool = model.on_home_body() and b.id == model.body_id
	if home:
		var place: Vector2 = model.site()
		var local := M.ground_basis(place.x, place.y)
		var spot := M.add(model.positions[b.id], M.from3(model.bases[b.id] * local.y, b.radius))
		m.set_shader_parameter("anchor_dir", local.y)
		m.set_shader_parameter("anchor_east", local.x)
		m.set_shader_parameter("anchor_south", local.z)
		m.set_shader_parameter("cam_from_anchor", inward * M.to3(M.add(camera.eye, spot, -1.0), 1.0 / b.radius))
		var near: float = 1.0 - smoothstep(0.10, 0.42, camera.level)
		m.set_shader_parameter("close_up", near)
		m.set_shader_parameter("map_blend", 1.0)
		m.set_shader_parameter("map_light", ground.lit) # perto, a luz do mapa; subindo, uma vez só, a do sol e do ar (`close_up`)
		m.set_shader_parameter("body_m", b.radius)
		m.set_shader_parameter("site_snow", ground.snow)
		m.set_shader_parameter("ground_noise", SkyNoise.texture())
		m.set_shader_parameter("crown", ground.crown)
		var land: Dictionary = ground.land
		m.set_shader_parameter("map_ground", Land.edge_color(land) if land.has("average") else ground.color)
		for name_of in LAND:
			if land.has(name_of):
				m.set_shader_parameter(name_of, land[name_of])
		if not land.has("average"):
			m.set_shader_parameter("average", ground.color)
		var mouths: Array[Vector4] = []
		mouths.assign(land.get("river_out", []))
		m.set_shader_parameter("river_count", mouths.size())
		mouths.resize(Land.MOUTHS)
		m.set_shader_parameter("river_out", mouths)
		m.set_shader_parameter("river_color", ground.water)
		m.set_shader_parameter("map_haze", Vector4(ground.haze.r, ground.haze.g, ground.haze.b, ground.haze_left))
		m.set_shader_parameter("haze_reach", ground.reach_m / b.radius)
		m.set_shader_parameter("map_rect", ground.rect if ground.texture != null else Vector4.ZERO)
		if ground.texture != null:
			m.set_shader_parameter("map_tex", ground.texture)
		var photo: Dictionary = ground.photo
		m.set_shader_parameter("shot_on", 1.0 if photo.get("texture") != null else 0.0)
		if photo.get("texture") != null:
			m.set_shader_parameter("shot_tex", photo.texture)
			m.set_shader_parameter("shot_across", photo.across)
			m.set_shader_parameter("shot_up", photo.up)
			m.set_shader_parameter("shot_light", photo.light)
	else:
		m.set_shader_parameter("anchor_dir", inward * towards)
		m.set_shader_parameter("cam_from_anchor", inward * towards * alt)
		m.set_shader_parameter("close_up", 0.0)
		m.set_shader_parameter("map_blend", 0.0)
		m.set_shader_parameter("map_haze", Vector4.ZERO)
	var w: Dictionary = data.weathers.get(b.id, {})
	m.set_shader_parameter("has_weather", w.get("texture") != null)
	var centres: Array[Vector4] = []
	var kinds: Array[Vector4] = []
	if not w.is_empty():
		if w.texture != null:
			m.set_shader_parameter("weather_tex", w.texture)
		for storm in w.storms:
			var c := M.to3(M.surface_dir(storm.lat, storm.lon))
			centres.append(Vector4(c.x, c.y, c.z, storm.radius_km * 1000.0 / b.radius))
			kinds.append(Vector4(lerpf(0.55, 1.0, storm.intensity), 1.0 if storm.lat >= 0.0 else -1.0, float(storm.rank), M.seed01(storm.id) * 50.0))
	m.set_shader_parameter("storm_count", centres.size())
	while centres.size() < 8:
		centres.append(Vector4.ZERO)
		kinds.append(Vector4.ZERO)
	m.set_shader_parameter("storm_pos", centres)
	m.set_shader_parameter("storm_info", kinds)
	var solar := under("solarStorm", b.id, now_ms)
	m.set_shader_parameter("aurora", 0.32 + 0.9 * solar.force)
	m.set_shader_parameter("aurora_at", lerpf(QUIET_AURORA, minf(sin(solar.event.aurora_lat + deg_to_rad(3.0)), QUIET_AURORA), smoothstep(0.0, 0.3, solar.force)) if solar.force > 0.0 else QUIET_AURORA)
	var shower := under("meteorShower", b.id, now_ms)
	m.set_shader_parameter("meteors", shower.force)
	m.set_shader_parameter("meteor_from", inward * shower.event.radiant if shower.force > 0.0 else Vector3.ZERO)
	_impact(m, b)


var now_ms := 0.0


## O acontecimento mais forte em curso naquele corpo: {force 0..1 (sobe e desce nas pontas), event}.
func under(kind: String, id: String, t_ms: float) -> Dictionary:
	var out := {"force": 0.0, "event": {}}
	for e in data.events:
		if e.kind != kind or e.body != id or t_ms < e.start_ms or t_ms > e.end_ms:
			continue
		var edge := maxf((e.end_ms - e.start_ms) * 0.08, 1.0)
		var force: float = clampf(minf(t_ms - e.start_ms, e.end_ms - t_ms) / edge, 0.15, 1.0) * e.strength
		if force > out.force:
			out = {"force": force, "event": e}
	return out


## O choque dura segundos na tela, seja qual for a velocidade do mundo: conta do quadro em que apareceu. Depois fica a marca, se abriu cratera.
func _impact(m: ShaderMaterial, b: Dictionary) -> void:
	var at := Vector4(0.0, 1.0, 0.0, -1.0)
	var size := 0.0
	var crater := 1.0
	var newest := INF
	for e in data.events:
		if e.kind != "impact" or e.body != b.id or now_ms < e.start_ms:
			continue
		if not _impacts.has(e.id):
			_impacts[e.id] = clock if now_ms - e.start_ms < 8.64e7 else -INF # já era antigo ao abrir: não encena
		var age: float = minf(clock - float(_impacts[e.id]), 1.0e4)
		if age >= newest or (age >= IMPACT_SHOW_S and e.crater_m <= 0.0):
			continue
		newest = age
		var c := M.to3(M.surface_dir(e.lat, e.lon))
		at = Vector4(c.x, c.y, c.z, age)
		crater = 1.0 if e.crater_m > 0.0 else 0.0
		size = clampf(e.crater_m / b.radius * 6.0, 0.012, 0.4) if e.crater_m > 0.0 else 0.012 + 0.03 * e.strength
	m.set_shader_parameter("impact_pos", at)
	m.set_shader_parameter("impact_size", size)
	m.set_shader_parameter("impact_crater", crater)


## A erupção acontece na estrela antes de a tempestade chegar ao planeta: do aviso até a chegada, cada vez mais fraca.
func flare_of(star: String, model, t_ms: float) -> float:
	var best := 0.0
	for e in data.events:
		if e.kind == "solarStorm" and model.system.bodies.has(e.body) and model.system.star == star:
			var until: float = e.start_ms if e.warning_ms < e.start_ms else e.end_ms
			if t_ms >= e.warning_ms and t_ms <= until:
				best = maxf(best, e.strength * (1.0 - 0.7 * (t_ms - e.warning_ms) / maxf(until - e.warning_ms, 1.0)))
	return best


func _star(m: ShaderMaterial, id: String, model) -> void:
	m.set_shader_parameter("flare", flare_of(id, model, now_ms) * (0.55 + 0.45 * sin(clock * 0.35)))
	m.set_shader_parameter("flare_dir", Vector3(0.95, 0.30, 0.25).normalized())


func _hide_other() -> void:
	if other != null:
		other.visible = false


## A incursão no céu: o planeta do outro universo, mais perto quanto mais ela avança, com a borda em conflito.
func _incursion(model, camera, screen: Vector2, view: Basis, pixel: float, sun_light: Vector3) -> void:
	var mine: Dictionary = {}
	for i in data.incursions:
		if model.on_home_body() and (i.a == model.universe_id or i.b == model.universe_id):
			mine = i
	var show := smoothstep(0.52, 0.80, camera.level) * (1.0 - smoothstep(1.32, 1.50, camera.level))
	if mine.is_empty() or show <= 0.003:
		_hide_other()
		return
	var home: Dictionary = model.body(model.body_id)
	var skin: Dictionary = data.surfaces.get(home.id, {})
	if other == null:
		other = _make("planet" if not skin.is_empty() else "rock")
		_dress(other, home)
		var o: ShaderMaterial = other.material_override
		o.set_shader_parameter("body_seed", 77.0)
		o.set_shader_parameter("air_color", Vector3(0.62, 0.16, 1.0))
		o.set_shader_parameter("aurora", 1.3)
		o.set_shader_parameter("aurora_color", Vector3(1.0, 0.22, 0.75))
		o.set_shader_parameter("extent", 1.09)
	if not skin.is_empty() and other.get_meta("look") == "planet":
		other.material_override.set_shader_parameter("land_tex", skin.land)
		other.material_override.set_shader_parameter("relief_tex", skin.relief)
		other.material_override.set_shader_parameter("surface_size", Vector2(skin.size))
	var gap := lerpf(6.0, 2.55, mine.progress)
	# no céu do mapa, do lado de onde a câmera olha: nunca atrás dela
	var side: Vector3 = (camera.frame.x * 0.86 - camera.frame.z * 0.50 - camera.frame.y * 0.10).normalized()
	var at := M.add(model.positions[home.id], M.from3(side, home.radius * gap))
	var to_eye := M.add(camera.eye, at, -1.0)
	var far := M.length(to_eye)
	var turn := Basis(Vector3.UP, clock * 0.01 + 2.4)
	var inward := turn.transposed()
	other.visible = true
	other.position = -M.to3(to_eye, camera.unit)
	var m: ShaderMaterial = other.material_override
	var towards := M.to3(to_eye, 1.0 / far)
	var from_sun := M.length(model.positions[home.id])
	m.set_shader_parameter("cam_dir", inward * towards)
	m.set_shader_parameter("cam_alt", far / home.radius - 1.0)
	m.set_shader_parameter("anchor_dir", inward * towards)
	m.set_shader_parameter("cam_from_anchor", inward * towards * (far / home.radius - 1.0))
	m.set_shader_parameter("view_to_body", inward * view)
	m.set_shader_parameter("sun_dir", inward * M.to3(model.positions[home.id], -1.0 / from_sun))
	m.set_shader_parameter("sun_color", sun_light * Vector3(0.95, 0.80, 1.0))
	m.set_shader_parameter("r_units", home.radius * camera.unit)
	m.set_shader_parameter("full", far / home.radius - 1.0 < 0.6)
	m.set_shader_parameter("pixel", pixel)
	m.set_shader_parameter("clock", clock + 100.0)
	m.set_shader_parameter("presence", show * lerpf(0.55, 1.0, mine.progress) * (0.90 + 0.10 * sin(clock * 1.7) * sin(clock * 5.3)))
	on_screen["incursion:" + mine.id] = {"at": _project(other.position, view, camera.fov, screen), "px": home.radius / camera.height * screen.y * camera.distance / far, "depth": far, "show": show}
