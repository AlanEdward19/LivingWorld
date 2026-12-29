extends Node3D
## #1320: as luzes práticas da rua: os lampiões mais perto de quem olha viram luz de verdade (sem sombra), que pega em gente, parede e chão;
## os de longe seguem com a mancha pintada (`lamp_glow.gd`). Na neblina e na chuva cada lampião perto ganha um halo. Conta fixa: `COUNT`
## luzes reaproveitadas, escolhidas de novo só quando a vista anda ou um poste muda. De dia não há nó nenhum aceso.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Grid := preload("res://Scenes/grid.gd")
const UseFx := preload("res://Scenes/render/use_fx.gd")

const COUNT := [0, 3, 14] ## por nível
const RANGES := [0.0, 3.0, 4.2] ## o custo é por ponto da tela que elas tocam: seis de 4,2 levavam 0,5 ms de placa na praça
const BULB_Y := 0.9
const ENERGY := 0.85
const COLOR := Color("ffb066")
const DUSK := Vector2(0.80, 0.98) ## a falta de luz no céu (sol baixo, inverno, nuvem pesada) em que a luz de verdade começa a subir e está cheia; antes disso só a mancha pintada
const FADE := 4.0 ## o mais longe dos escolhidos some aos poucos nesta folga até o seguinte: trocar de lampião não estala
const STEP := 0.3 ## a vista anda isto antes de uma nova escolha
const HALO := 1.5 ## diâmetro do halo (unidades)

var glow ## `lamp_glow.gd`: a noite, os postes e a casa aberta
var lights: Array[OmniLight3D] = []
var halo: MultiMeshInstance3D
var haze := 0.0 ## 0 ar limpo, 1 neblina fechada
var _around := Vector3.INF
var _night := 0.0
var _dark := -1.0 ## `gloom` da última leitura; sem ela, a noite da mancha pintada
var _spots := PackedVector3Array()
var _share := PackedFloat32Array() ## quanto de cada luz, pela folga até o primeiro lampião que ficou de fora


func _init() -> void:
	name = "StreetLights"


## Os `count` pontos de `from` mais perto de `at`. Pura.
static func nearest(from: PackedVector3Array, at: Vector3, count: int) -> PackedVector3Array:
	var order := range(from.size())
	order.sort_custom(func(a: int, b: int) -> bool: return from[a].distance_squared_to(at) < from[b].distance_squared_to(at))
	var out := PackedVector3Array()
	for i in mini(count, order.size()):
		out.append(from[order[i]])
	return out


## A parte de cada um dos `count` primeiros de `near` (do mais perto ao mais longe): inteira, e zero na distância do seguinte. Pura.
static func shares(near: PackedVector3Array, at: Vector3, count: int) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	var far := func(spot: Vector3) -> float: return Vector2(spot.x - at.x, spot.z - at.z).length() # no plano: a altura da lâmpada não conta
	var edge: float = far.call(near[count]) if near.size() > count else INF
	for i in mini(count, near.size()):
		out.append(smoothstep(0.0, FADE, edge - far.call(near[i])) if edge < INF else 1.0)
	return out


func bulbs() -> PackedVector3Array:
	var out := PackedVector3Array()
	for id in glow.posts._lamps:
		if id != glow.covered:
			for at: Vector2 in glow.posts._lamps[id]:
				out.append(Vector3(at.x, Grid.lift_at(at.x, at.y) + BULB_Y, at.y))
	return out


## A falta de luz no céu (0 dia claro, 1 noite): a hora e a estação (`light`) e a nuvem (`dim`). Pura.
static func gloom(light: float, dim: float) -> float:
	return 1.0 - light * (1.0 - dim)


func step(at: Vector3, air: float, dark := -1.0) -> void:
	if dark >= 0.0:
		_dark = dark
	var count: int = COUNT[Levels.of("lamps")]
	var night: float = smoothstep(DUSK.x, DUSK.y, _dark if _dark >= 0.0 else float(glow._level)) if glow != null and glow.visible else 0.0
	if count == 0 or night <= 0.02:
		if visible:
			visible = false
			_around = Vector3.INF
		return
	var moved: bool = at.distance_to(_around) > STEP or not visible or glow.posts.lamps_moved
	visible = true
	if moved:
		_around = at
		var near := nearest(bulbs(), at, count + 1)
		_share = shares(near, at, count)
		_place(near.slice(0, count))
	if moved or not is_equal_approx(night, _night) or absf(air - haze) > 0.02:
		_night = night
		haze = air
		for i in _spots.size():
			lights[i].light_energy = ENERGY * night * _share[i]
			lights[i].visible = _share[i] > 0.02
		_shine()


func _place(spots: PackedVector3Array) -> void:
	_spots = spots
	while lights.size() < spots.size():
		var light := OmniLight3D.new()
		light.light_color = COLOR
		light.omni_attenuation = 1.3
		light.shadow_enabled = false
		light.light_specular = 0.4
		light.light_volumetric_fog_energy = 2.0
		add_child(light)
		lights.append(light)
	for i in lights.size():
		lights[i].visible = i < spots.size()
		lights[i].omni_range = RANGES[Levels.of("lamps")]
		if i < spots.size():
			lights[i].position = spots[i]


func _shine() -> void:
	var on := haze > 0.05 and Levels.on("rays")
	if halo == null:
		if not on:
			return
		halo = MultiMeshInstance3D.new()
		halo.name = "Halos"
		halo.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		halo.multimesh = MultiMesh.new()
		halo.multimesh.transform_format = MultiMesh.TRANSFORM_3D
		var quad := QuadMesh.new()
		quad.size = Vector2.ONE * HALO
		quad.material = _halo_material()
		halo.multimesh.mesh = quad
		add_child(halo)
	halo.visible = on
	if not on:
		return
	(halo.multimesh.mesh as QuadMesh).material.albedo_color = Color(COLOR, 0.3 * haze * _night)
	halo.multimesh.instance_count = _spots.size()
	for i in _spots.size():
		halo.multimesh.set_instance_transform(i, Transform3D(Basis(), _spots[i]))


static func _halo_material() -> StandardMaterial3D:
	var out := StandardMaterial3D.new()
	out.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	out.blend_mode = BaseMaterial3D.BLEND_MODE_ADD
	out.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	out.billboard_mode = BaseMaterial3D.BILLBOARD_ENABLED
	out.albedo_texture = UseFx._soft_dot()
	out.disable_fog = true
	return out
