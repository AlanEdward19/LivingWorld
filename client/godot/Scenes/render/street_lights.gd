extends Node3D
## #1320: as luzes práticas da rua: os lampiões mais perto de quem olha viram luz de verdade (sem sombra), que pega em gente, parede e chão;
## os de longe seguem com a mancha pintada (`lamp_glow.gd`). Na neblina e na chuva cada lampião perto ganha um halo. Conta fixa: `COUNT`
## luzes reaproveitadas, escolhidas de novo só quando a vista anda ou um poste muda. De dia não há nó nenhum aceso.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Grid := preload("res://Scenes/grid.gd")
const UseFx := preload("res://Scenes/render/use_fx.gd")

const COUNT := [0, 3, 14] ## por nível
const RANGES := [0.0, 3.0, 4.2] ## o custo é por ponto da tela que elas tocam: seis de 4,2 levavam 0,5 ms de placa na praça
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const ENERGY := 0.85
const COLOR := Color("ffb066")
const DUSK := Vector2(0.80, 0.98) ## a falta de luz no céu (sol baixo, inverno, nuvem pesada) em que a luz de verdade começa a subir e está cheia; antes disso só a mancha pintada
const RISE := 0.2 ## da luz inteira, a cada passo (10 por segundo): trocar de lampião leva meio segundo para cada lado e não estala
const HOLD := 0.8 ## a folga que segura o lampião já escolhido
const JUMP := 12.0 ## a vista que salta isto (outra rua, outra pessoa) já chega com as luzes no lugar
const STEP := 0.5 ## a vista anda isto antes de uma nova escolha
const HALO := 1.5 ## diâmetro do halo (unidades)

var glow ## `lamp_glow.gd`: a noite, os postes e a casa aberta
var lights: Array[OmniLight3D] = []
var halo: MultiMeshInstance3D
var haze := 0.0 ## 0 ar limpo, 1 neblina fechada
var _around := Vector3.INF
var _night := 0.0
var _dark := -1.0 ## `gloom` da última leitura; sem ela, a noite da mancha pintada
var _spots := PackedVector3Array()
var _share := PackedFloat32Array() ## quanto de cada luz já acendeu (0 a 1)
var _wanted := PackedVector3Array()
var _easing := false
var _count := 0


func _init() -> void:
	name = "StreetLights"


## Os `count` pontos de `from` mais perto de `at` no plano; quem está em `held` ganha a folga `HOLD`, e empate fica com a ordem dos postes. Pura.
static func nearest(from: PackedVector3Array, at: Vector3, count: int, held := PackedVector3Array()) -> PackedVector3Array:
	var far := PackedFloat32Array()
	for spot in from:
		far.append(Vector2(spot.x - at.x, spot.z - at.z).length() - (HOLD if held.find(spot) >= 0 else 0.0))
	var order := range(from.size())
	order.sort_custom(func(a: int, b: int) -> bool: return far[a] < far[b] if far[a] != far[b] else a < b)
	var out := PackedVector3Array()
	for i in mini(count, order.size()):
		out.append(from[order[i]])
	return out


func bulbs() -> PackedVector3Array:
	var out := PackedVector3Array()
	for id in glow.posts._lamps:
		if id != glow.covered:
			for at: Vector2 in glow.posts._lamps[id]:
				out.append(Vector3(at.x, Grid.lift_at(at.x, at.y) + LampPosts.bulb_y(), at.y))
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
	var moved: bool = at.distance_to(_around) > STEP or not visible or glow.posts.lamps_moved or count != _count
	var fresh := not visible or at.distance_to(_around) > JUMP
	visible = true
	if moved:
		_around = at
		_count = count
		_choose(at, count, fresh)
	if moved or _easing or not is_equal_approx(night, _night) or absf(air - haze) > 0.02:
		_night = night
		haze = air
		_ease()
		_shine()


## Os `count` lampiões que devem iluminar. Quem já ilumina leva a vantagem `HOLD`: a meia distância entre dois, e num cruzamento com vários
## iguais, ninguém fica trocando. `fresh`: a vista saltou ou a rua acabou de acender, e as luzes já nascem no lugar.
func _choose(at: Vector3, count: int, fresh: bool) -> void:
	var all := bulbs()
	while lights.size() < count:
		var light := OmniLight3D.new()
		light.light_color = COLOR
		light.omni_attenuation = 1.3
		light.shadow_enabled = false
		light.light_specular = 0.4
		light.light_volumetric_fog_energy = 2.0
		light.visible = false
		add_child(light)
		lights.append(light)
		_spots.append(Vector3.INF)
		_share.append(0.0)
	for i in lights.size():
		lights[i].omni_range = RANGES[Levels.of("lamps")]
		if fresh or i >= count or all.find(_spots[i]) < 0: # o poste que saiu apaga na hora
			_spots[i] = Vector3.INF
			_share[i] = 0.0
	_wanted = nearest(all, at, count, _spots)
	if fresh:
		for i in _wanted.size():
			_spots[i] = _wanted[i]
			_share[i] = 1.0


## Um passo da troca: a luz que saiu da escolha apaga aos poucos, muda de lampião só depois de apagada e acende aos poucos no novo.
func _ease() -> void:
	var waiting: Array[Vector3] = []
	for spot in _wanted:
		if _spots.find(spot) < 0:
			waiting.append(spot)
	_easing = false
	for i in lights.size():
		if _share[i] <= 0.0 and _wanted.find(_spots[i]) < 0:
			_spots[i] = waiting.pop_front() if i < _count and not waiting.is_empty() else Vector3.INF
		var goal := 1.0 if _spots[i] != Vector3.INF and _wanted.find(_spots[i]) >= 0 else 0.0
		_share[i] = move_toward(_share[i], goal, RISE)
		_easing = _easing or _share[i] != goal or (goal == 0.0 and i < _count and not waiting.is_empty())
		lights[i].visible = _share[i] > 0.0
		if lights[i].visible:
			lights[i].position = _spots[i]
			lights[i].light_energy = ENERGY * _night * _share[i]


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
	halo.multimesh.instance_count = _wanted.size()
	for i in _wanted.size():
		halo.multimesh.set_instance_transform(i, Transform3D(Basis(), _wanted[i]))


static func _halo_material() -> StandardMaterial3D:
	var out := StandardMaterial3D.new()
	out.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	out.blend_mode = BaseMaterial3D.BLEND_MODE_ADD
	out.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	out.billboard_mode = BaseMaterial3D.BILLBOARD_ENABLED
	out.albedo_texture = UseFx._soft_dot()
	out.disable_fog = true
	return out
