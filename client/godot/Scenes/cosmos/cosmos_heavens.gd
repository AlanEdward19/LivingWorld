extends "res://Scenes/cosmos/cosmos_layer.gd"
## #689: o fundo e as escalas grandes: o céu visto de dentro da galáxia, as estrelas vizinhas, nebulosas, a galáxia em volume e o que há
## além. Os desenhos caros (o céu, o disco e as nebulosas) são assados UMA vez em textura e soltos com a visão.

const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const Quality := preload("res://Scenes/cosmos/cosmos_quality.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Textures := preload("res://Scenes/cosmos/cosmos_textures.gd")
const SKY := preload("res://shaders/cosmos/sky.gdshader")
const SKY_BAKE := preload("res://shaders/cosmos/sky_bake.gdshader")
const STARS := preload("res://shaders/cosmos/stars.gdshader")
const NEBULA := preload("res://shaders/cosmos/nebula.gdshader")
const NEBULA_BAKE := preload("res://shaders/cosmos/nebula_bake.gdshader")
const GALAXY := preload("res://shaders/cosmos/galaxy.gdshader")
const GALAXY_BAKE := preload("res://shaders/cosmos/galaxy_bake.gdshader")
const GALAXY_SOFT := preload("res://shaders/cosmos/galaxy_soft.gdshader")
const GALAXY_STARS := preload("res://shaders/cosmos/galaxy_stars.gdshader")
const DEEP := preload("res://shaders/cosmos/deep.gdshader")

const LOOSE_STARS := 26000
const NEBULAE := 16

var data
var sky_view: SubViewport
var disk_view: SubViewport
var soft_view: SubViewport ## o disco borrado, para o gás longe do plano
var cloud_view: SubViewport ## as nebulosas
var _quality := Quality.level(Quality.HIGH)
var _soften := 0 ## quadros até borrar o disco recém-assado
var seen := {} ## estrela -> {at, px, depth, show}
var _sky: GeometryInstance3D
var _deep: GeometryInstance3D
var _stars: GeometryInstance3D
var _nebulae: GeometryInstance3D
var _galaxy: GeometryInstance3D
var _loose: GeometryInstance3D
var _baked_for := "" ## universo cuja galáxia está assada
var _star_count := -1
var chosen := "" ## a estrela sob o cursor
var burst := 0.0 ## a supernova em curso: brilho 0..1
var burst_at := PackedFloat64Array([0.0, 0.0, 0.0]) ## e onde (metros, da casa)
var _places := PackedVector3Array() ## anos-luz, da casa
var _named: Array[int] = []
var _to_screen := Transform3D.IDENTITY ## anos-luz -> eixos da câmera
var _size := Vector2.ONE
var _zoom := 1.0
var _presence := 0.0


func build(p_data) -> void:
	data = p_data
	sky_view = _bake(SKY_BAKE, Textures.SKY_SIZE)
	disk_view = _bake(GALAXY_BAKE, Textures.DISK_SIZE)
	soft_view = _bake(GALAXY_SOFT, Textures.SOFT_SIZE)
	cloud_view = _bake(NEBULA_BAKE, Vector2i.ONE * int(_quality.atlas))
	soft_view.get_child(0).material.set_shader_parameter("disk_tex", disk_view.get_texture())
	_sky = part(quad(), SKY, -100)
	_deep = part(quad(), DEEP, -99)
	_galaxy = part(quad(), GALAXY, -90)
	_loose = part(crowd(quad(), LOOSE_STARS), GALAXY_STARS, -80)
	put(_sky, {"sky_tex": sky_view.get_texture()})
	put(_galaxy, {"disk_tex": disk_view.get_texture(), "soft_tex": soft_view.get_texture()})


## Menos nebulosas e estrelas de enfeite, e a textura delas menor; as estrelas do servidor ficam todas.
func set_quality(level: Dictionary) -> void:
	_quality = level
	_loose.multimesh.visible_instance_count = mini(level.loose, LOOSE_STARS)
	if _nebulae != null:
		_nebulae.multimesh.visible_instance_count = mini(level.nebulae, NEBULAE)
	var side := Vector2i.ONE * int(level.atlas)
	if cloud_view.size != side:
		cloud_view.size = side
		cloud_view.get_child(0).size = side
		if _nebulae != null:
			cloud_view.render_target_update_mode = SubViewport.UPDATE_ONCE


func _bake(shader: Shader, side: Vector2i) -> SubViewport:
	var view := SubViewport.new()
	view.size = side
	view.disable_3d = true
	view.transparent_bg = true
	view.render_target_update_mode = SubViewport.UPDATE_DISABLED
	var rect := ColorRect.new()
	rect.size = side
	var material := ShaderMaterial.new()
	material.shader = shader
	material.set_shader_parameter("noise_tex", noise)
	rect.material = material
	view.add_child(rect)
	add_child(view)
	return view


## A galáxia do universo em foco: a de casa, e a dos ramos com o mesmo céu, pelos dados do motor; a dos outros, pelo céu deles.
func galaxy_look(model) -> Dictionary:
	var g: Dictionary = data.universe.galaxy
	if model.at_home() or data.universes.any(func(u: Dictionary) -> bool: return u.id == model.universe_id and u.cosmos == data.universe.id):
		return {"arms": float(g.arms), "wind": 1.0 / tan(g.pitch), "bar": clampf(float(g.bulge) * 3.0, 0.0, 0.8), "galaxy_seed": M.seed01(int(data.universe.seed)) * TAU}
	for u in data.universes:
		if u.id == model.universe_id:
			var key: Variant = u.cosmos if u.cosmos != "" else u.seed
			return {"wind": 3.2 + M.seed01(key, 3) * 1.6, "arms": 2.0 + floorf(M.seed01(key, 1) * 4.0), "bar": M.seed01(key, 2) * 0.8, "galaxy_seed": M.seed01(key) * TAU}
	return {"arms": 3.0, "wind": 3.9, "bar": 0.3, "galaxy_seed": 0.0}


func _bake_for(model) -> void:
	if _baked_for == model.universe_id:
		return
	var look := galaxy_look(model)
	var disk: ShaderMaterial = disk_view.get_child(0).material
	for key in look:
		disk.set_shader_parameter(key, look[key])
		_loose.material_override.set_shader_parameter(key, look[key])
	disk_view.render_target_update_mode = SubViewport.UPDATE_ONCE
	_soften = 2
	if _baked_for == "":
		var home := M.to3(data.universe.galaxy.home, 1.0e-20)
		var bake: ShaderMaterial = sky_view.get_child(0).material
		bake.set_shader_parameter("seed", M.seed01(int(data.universe.seed)) * 9.0)
		bake.set_shader_parameter("core_dir", (-home).normalized() if home.length() > 0.0 else Vector3.RIGHT)
		sky_view.render_target_update_mode = SubViewport.UPDATE_ONCE
	_baked_for = model.universe_id


func _build_stars(model) -> void:
	_star_count = data.neighbours.size()
	for old in [_stars, _nebulae]:
		if old != null:
			parts.erase(old)
			old.queue_free()
	var multi := crowd(quad(), _star_count + 1, true, true) # a última é a supernova, que pode ser de uma estrela fora da lista
	multi.set_instance_custom_data(_star_count, Color(0.0, 0.0, 0.0, 0.0))
	multi.set_instance_color(_star_count, Color.BLACK)
	_places.resize(_star_count)
	_named.clear()
	for i in _star_count:
		var s: Dictionary = data.neighbours[i]
		_places[i] = M.to3(s.pos, 1.0 / M.LIGHT_YEAR)
		if s.name != "" or s.id == data.universe.system:
			_named.append(i)
		multi.set_instance_transform(i, Transform3D(Basis.IDENTITY, M.to3(s.pos, 1.0 / M.LIGHT_YEAR)))
		var rim := smoothstep(data.NEIGHBOUR_LY, data.NEIGHBOUR_LY * lerpf(0.35, 0.95, M.seed01(s.id, 9)), M.length(s.pos) / M.LIGHT_YEAR) # a lista acaba numa bolha; as estrelas rareiam até lá
		multi.set_instance_color(i, (M.star_tint(s.temp_k) if s.temp_k > 0.0 else Color(1.0, 0.6, 0.3)) * maxf(rim, 0.04))
		var mag := clampf((log(maxf(s.luminosity, 1e-3)) / log(10.0) + 2.0) / 6.5, 0.0, 1.0)
		multi.set_instance_custom_data(i, Color(mag * mag, 1.0 if s.kind == "blackHole" else (2.0 if s.kind == "neutron" else 0.0), 0.0, 0.0))
	_stars = part(multi, STARS, -70)
	# nebulosas: enfeite do espaço entre as estrelas, sempre as mesmas para a mesma semente
	var clouds := crowd(quad(), NEBULAE, false, true)
	var gas: Array[Vector4] = []
	var tints := [Color(0.86, 0.22, 0.24), Color(0.80, 0.42, 0.20), Color(0.20, 0.55, 0.62), Color(0.42, 0.28, 0.78), Color(0.84, 0.30, 0.42)]
	for i in NEBULAE:
		var key := "%s/nebulosa%d" % [str(data.universe.seed), i]
		var turn := TAU * M.seed01(key) # sem repartir a volta em fatias iguais: ninguém monta nebulosa em roda
		var far := lerpf(40.0, 210.0, M.seed01(key, 1))
		var at: Vector3 = model.galaxy_basis * Vector3(cos(turn) * far, lerpf(-46.0, 46.0, M.seed01(key, 2)), sin(turn) * far)
		clouds.set_instance_transform(i, Transform3D(Basis.IDENTITY, at))
		var tint: Color = tints[int(M.seed01(key, 5) * tints.size()) % tints.size()]
		gas.append(Vector4(tint.r, tint.g, tint.b, M.seed01(key, 3)))
		clouds.set_instance_custom_data(i, Color(0.0, lerpf(16.0, 58.0, pow(M.seed01(key, 4), 1.6)), 0.0, 0.0))
	_nebulae = part(clouds, NEBULA, -75)
	put(_nebulae, {"cloud_tex": cloud_view.get_texture()})
	cloud_view.get_child(0).material.set_shader_parameter("clouds", gas)
	cloud_view.render_target_update_mode = SubViewport.UPDATE_ONCE
	set_quality(_quality)


func update(model, camera, screen: Vector2, now_ms: float, clock: float) -> void:
	_bake_for(model)
	if _soften > 0:
		_soften -= 1
		if _soften == 0:
			soft_view.render_target_update_mode = SubViewport.UPDATE_ONCE
	if _star_count != data.neighbours.size():
		_build_stars(model)
	seen.clear()
	var u: float = camera.level
	var home: bool = model.at_home()
	var inward: Basis = model.galaxy_basis.transposed()
	var px := 2.0 * tan(deg_to_rad(camera.fov) * 0.5) / screen.y
	_novae(now_ms)
	var burst_dir: Vector3 = (inward * M.to3(M.add(burst_at, model.home_offset, -1.0), 1.0 / M.LIGHT_YEAR)).normalized()
	if appear(_sky, smoothstep(0.22, 0.5, u) * (1.0 - smoothstep(2.58, 2.90, u)) if home else 0.0):
		put(_sky, {"view_to_sky": inward * camera.basis, "gain": lerpf(0.55, 1.0, smoothstep(1.2, 2.2, u)), "nova": Vector4(burst_dir.x, burst_dir.y, burst_dir.z, burst), "pixel": px})
	if appear(_deep, smoothstep(2.62, 2.92, u)):
		put(_deep, {"view_to_sky": inward * camera.basis, "foam": smoothstep(3.22, 3.80, u), "clock": clock})
	var ly: float = M.LIGHT_YEAR * camera.unit
	var origin: Vector3 = camera.seen(M.mul(model.home_offset, -1.0)) if home else Vector3.ZERO
	var near := smoothstep(2.02, 2.36, u) * (1.0 - smoothstep(2.70, 2.93, u)) if home else 0.0
	if appear(_nebulae, near * smoothstep(2.15, 2.45, u)):
		put(_nebulae, {"origin_at": origin, "unit": ly, "clock": clock})
	if appear(_stars, near):
		put(_stars, {"origin_at": origin, "unit": ly, "unit_px": px, "clock": clock, "burst_of": float(_star_count) if burst > 0.0 else -1.0, "burst": burst})
		var turn: Basis = camera.basis.transposed()
		_to_screen = Transform3D(turn * Basis.from_scale(Vector3.ONE * ly), turn * origin)
		_size = screen
		_zoom = 1.0 / px
		_presence = near
		_mark_stars(near)
	var whole := smoothstep(2.60, 2.90, u) * (1.0 - smoothstep(3.52, 3.82, u))
	var radius: float = data.universe.galaxy.radius
	if appear(_galaxy, whole):
		var eye := M.add(camera.eye, model.galaxy_center(), -1.0)
		put(_galaxy, {"view_to_galaxy": inward * camera.basis, "eye_at": inward * M.to3(eye, 1.0 / radius)})
	if appear(_loose, whole * smoothstep(2.70, 2.96, u)):
		put(_loose, {"centre_at": camera.seen(model.galaxy_center()), "galaxy_axes": model.galaxy_basis, "unit": radius * camera.unit, "unit_px": px})


## A supernova no lugar que o motor diz, esteja ou não na lista de vizinhas. A magnitude dele é a do auge e o fim é quando ela some a olho
## nu: entre os dois o brilho cai em linha reta, em magnitudes.
func _novae(now_ms: float) -> void:
	burst = 0.0
	for e in data.events:
		if e.kind == "supernova" and not e.at.is_empty() and now_ms >= e.start_ms and now_ms <= e.end_ms:
			var faded := lerpf(e.magnitude, maxf(Read.NAKED_EYE, e.magnitude), (now_ms - e.start_ms) / maxf(e.end_ms - e.start_ms, 1.0))
			var now := maxf(Read.strength("supernova", faded), 0.05)
			if now > burst:
				burst = now
				burst_at = e.at
	if burst > 0.0:
		_stars.multimesh.set_instance_transform(_star_count, Transform3D(Basis.IDENTITY, M.to3(burst_at, 1.0 / M.LIGHT_YEAR)))


## Onde caíram na tela as estrelas que ganham rótulo: as que têm nome e a do cursor. As outras milhares só se procuram no clique.
func _mark_stars(presence: float) -> void:
	for i in _named:
		_mark(i, _to_screen * _places[i], presence)
	if data.neighbour_at.has(chosen):
		_mark(data.neighbour_at[chosen], _to_screen * _places[data.neighbour_at[chosen]], presence)


func _mark(i: int, local: Vector3, presence: float) -> void:
	var at := _project(local)
	if local.z < -1e-6 and at.x > -20.0 and at.y > -20.0 and at.x < _size.x + 20.0 and at.y < _size.y + 20.0:
		seen[data.neighbours[i].id] = {"at": at, "px": 5.0, "depth": -local.z, "show": presence}


func _project(local: Vector3) -> Vector2:
	return _size * 0.5 + Vector2(local.x, -local.y) * _zoom / maxf(-local.z, 1e-6)


## A estrela mais perto do ponto da tela, a até `reach` pixels: {id, d, show}; vazio se nenhuma.
func star_near(point: Vector2, reach: float) -> Dictionary:
	if _stars == null or not _stars.visible:
		return {}
	var found := -1
	var best := reach
	var all: PackedVector3Array = _to_screen * _places # a conta de todas de uma vez, no motor
	for i in all.size():
		if all[i].z < -1e-6:
			var d := point.distance_to(_project(all[i]))
			if d < best:
				best = d
				found = i
	return {"id": data.neighbours[found].id, "d": best, "show": _presence} if found >= 0 else {}
