extends Node3D
## O que cai do céu, pelo tempo do dia do motor (AD-180): chuva (gotas esticadas), neve (flocos) e granizo (pedrinhas rápidas),
## com a quantidade pela intensidade e um teto fixo (`Look.RAIN_CAP`/`SNOW_CAP`). Duas GPUParticles3D com malha e material
## próprios, sem sombra, presas ao ponto de vista; LOD por `amount_ratio` (não reinicia as partículas). AD-189: o vento do motor (força
## e de onde vem, `windFromDeg`) inclina a queda para onde ele sopra; sem direção do motor, a queda é reta.
## #540: a gota tinha 0,5 px na vista da cidade (0,012 unidade): "Chuva forte" no relógio e nada na tela. Agora a gota, o floco e a
## queda têm o tamanho da VISTA: na ortogonal crescem com o zoom (mesmos px em qualquer distância) e a caixa em que nascem cobre a tela,
## alinhada com o giro da câmera; na câmera de gente ficam em metros. A casa em foco (aberta) tem telhado para a chuva: `shelter`.

const Look := preload("res://Scenes/render/weather_look.gd")

const VIEW := 22.0 ## a altura da vista ortogonal (unidades) em que a escala é 1
const DROP := Vector3(0.036, 0.62, 0.036) ## na escala 1: ~1,5 × 25 px a 900 linhas
const DROP_NEAR := Vector3(0.011, 0.42, 0.011) ## na câmera de gente (perto do olho a gota já é grande)
const FLAKE := 0.07
const HAIL := 0.06
const FALL_HEIGHT := 12.0
const RAIN_SPEED := 16.0
const RAIN_LIFE := 1.0

var rain: GPUParticles3D
var snow: GPUParticles3D
var roof: GPUParticlesCollisionBox3D ## #540: some com a gota que chega à casa aberta (dentro dela não chove)
var weather: Dictionary = {}
var ratio := 0.0 ## testável: fração das partículas ligadas agora (intensidade × LOD)
var tilt := Vector3.ZERO ## testável (AD-189): para onde o vento do motor empurra a queda (x, z); zero = reta
var view_scale := 1.0 ## testável: o tamanho da gota e da queda pela vista (1 a 22 unidades de altura)
var near_view := false ## câmera de gente (perspectiva): tamanhos em metros
var _lod := 1.0
var _extent := VIEW
var _yaw := 0.0
var _key := "-"


func _init() -> void:
	rain = _particles("Rain", Look.RAIN_CAP, RAIN_LIFE, _drop_mesh(DROP, Color(0.8, 0.87, 0.95, 0.5)))
	snow = _particles("Snow", Look.SNOW_CAP, 5.0, _flake_mesh())
	add_child(rain)
	add_child(snow)
	roof = GPUParticlesCollisionBox3D.new()
	roof.name = "Roof"
	roof.visible = false
	add_child(roof)
	roof.top_level = true


## Tempo novo (escopo ou região sob a câmera).
func apply(p_weather: Dictionary) -> void:
	weather = p_weather
	var fall := Look.falling(weather)
	# o clima chega a cada tick (a temperatura da hora muda): só reconfigura quando o que cai ou o vento mudou
	var push := Look.wind_push(weather)
	var key := "%s|%s|%s|%d|%d|%d" % [fall.kind, fall.ratio, fall.hail, roundi(float(weather.get("wind", 0.0))),
		roundi(push.x * 20.0), roundi(push.y * 20.0)]
	if key == _key:
		return
	_key = key
	tilt = Vector3(push.x, 0, push.y)
	_shape()
	_refresh()


## LOD e posição pelo ponto de vista (o app chama a cada quadro; só mexe no que mudou). `radius` = 1,5 × a altura da vista.
func follow(center: Vector3, radius: float, lod: float) -> void:
	if not is_equal_approx(lod, _lod):
		_lod = lod
		_refresh()
	if ratio <= 0.0:
		return
	var camera := get_viewport().get_camera_3d() if is_inside_tree() else null
	var near := camera != null and camera.projection == Camera3D.PROJECTION_PERSPECTIVE
	var yaw := camera.global_rotation.y if camera != null else 0.0
	var scale_now := 1.0 if near else clampf(radius / 1.5 / VIEW, 0.2, 12.0)
	if near != near_view or absf(scale_now / view_scale - 1.0) > 0.12 or absf(angle_difference(yaw, _yaw)) > 0.1:
		near_view = near
		view_scale = scale_now
		_yaw = yaw
		_shape()
	position = (camera.global_position if near else center) + Vector3(0, FALL_HEIGHT * 0.6 if near else FALL_HEIGHT * maxf(view_scale, 1.0), 0)


## A casa aberta em foco (caixa do prédio em unidades do mundo): a gota morre no telhado dela. Caixa vazia = nenhuma.
func shelter(box: AABB) -> void:
	var on := box.size != Vector3.ZERO and ratio > 0.0
	if roof.visible != on:
		roof.visible = on
	if on and (roof.size != box.size or roof.position != box.get_center()):
		roof.size = box.size
		roof.position = box.get_center()


## Tamanho, velocidade, direção e caixa de nascimento pela vista e pelo que cai.
func _shape() -> void:
	rotation.y = _yaw # a caixa segue o giro da vista: as gotas nascem todas onde a tela alcança
	var k := view_scale
	var g := maxf(k, 1.0) # a queda: de perto a gota fica fina, mas continua a nascer acima dos telhados
	var here := tilt.rotated(Vector3.UP, -_yaw)
	(rain.draw_pass_1 as BoxMesh).size = DROP_NEAR if near_view else DROP * k
	_configure(rain.process_material, Vector3(here.x * 0.6, -1, here.z * 0.6), RAIN_SPEED * g * 0.9, RAIN_SPEED * g * 1.1, 0.0)
	var flake := snow.draw_pass_1 as SphereMesh
	var size := (HAIL if bool(Look.falling(weather).hail) else FLAKE) * (0.35 if near_view else k)
	flake.radius = size
	flake.height = size * 2.0
	if bool(Look.falling(weather).hail):
		_configure(snow.process_material, Vector3(here.x * 0.3, -1, here.z * 0.3), 9.0 * g, 12.0 * g, 0.0)
	else:
		_configure(snow.process_material, Vector3(here.x * 0.9, -1, here.z * 0.9), 2.0 * g, 2.8 * g, 0.4 * g)
	# meia largura e meio fundo do chão que a vista alcança (16:9 a −35°); de perto, em volta do olho
	# (a vista olha a queda de lado: perto, a caixa precisa ir além da tela o tanto que a gota aparece antes de chegar ao chão)
	_extent = 11.0 if near_view else VIEW * k + 9.0 * (g - k)
	var half := Vector3(_extent, 0.5 * g, _extent)
	for node: GPUParticles3D in [rain, snow]:
		(node.process_material as ParticleProcessMaterial).emission_box_extents = half
		var margin := FALL_HEIGHT * g
		node.visibility_aabb = AABB(Vector3(-_extent - margin, -margin * 2.0, -_extent - margin), Vector3((_extent + margin) * 2.0, margin * 2.5, (_extent + margin) * 2.0))


func _refresh() -> void:
	var fall := Look.falling(weather)
	ratio = float(fall.ratio) * _lod
	var rain_on: bool = ratio > 0.0 and fall.kind == "rain"
	var snow_on: bool = ratio > 0.0 and (fall.kind == "snow" or bool(fall.hail))
	rain.amount_ratio = ratio if rain_on else 0.0
	snow.amount_ratio = (ratio if fall.kind == "snow" else ratio * 0.3) if snow_on else 0.0
	for pair in [[rain, rain_on], [snow, snow_on]]:
		pair[0].emitting = pair[1]
		pair[0].visible = pair[1]


static func _configure(process: ParticleProcessMaterial, direction: Vector3, v_min: float, v_max: float, gravity: float) -> void:
	process.direction = direction.normalized()
	process.initial_velocity_min = v_min
	process.initial_velocity_max = v_max
	process.gravity = Vector3(0, -gravity, 0)


func _particles(label: String, amount: int, lifetime: float, mesh: Mesh) -> GPUParticles3D:
	var particles := GPUParticles3D.new()
	particles.name = label
	particles.amount = amount
	particles.amount_ratio = 0.0
	particles.lifetime = lifetime
	particles.emitting = false
	particles.visible = false
	particles.collision_base_size = 0.01
	var process := ParticleProcessMaterial.new()
	process.emission_shape = ParticleProcessMaterial.EMISSION_SHAPE_BOX
	process.emission_box_extents = Vector3(_extent, 0.5, _extent)
	process.spread = 2.0
	process.particle_flag_align_y = true # a gota acompanha a direção da queda
	process.collision_mode = ParticleProcessMaterial.COLLISION_HIDE_ON_CONTACT
	particles.process_material = process
	particles.draw_pass_1 = mesh
	particles.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	return particles


static func _drop_mesh(size: Vector3, color: Color) -> Mesh:
	var drop := BoxMesh.new()
	drop.size = size
	drop.material = _unshaded(color)
	return drop


static func _flake_mesh() -> Mesh:
	var flake := SphereMesh.new()
	flake.radius = FLAKE
	flake.height = FLAKE * 2.0
	flake.radial_segments = 4
	flake.rings = 2
	flake.material = _unshaded(Color(1, 1, 1, 0.9))
	return flake


static func _unshaded(color: Color) -> StandardMaterial3D:
	var material := StandardMaterial3D.new()
	material.albedo_color = color
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA if color.a < 1.0 else BaseMaterial3D.TRANSPARENCY_DISABLED
	return material
