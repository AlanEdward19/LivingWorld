extends Node3D
## Vida no céu: sombras de nuvens que passam devagar sobre o mundo (essas nuvens não são desenhadas, para não tapar a vista
## isométrica) e o céu e o horizonte de fundo (#540, `render/sky_backdrop.gd`), cujas nuvens andam com o vento do motor. Só apresentação.

const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")
const Look := preload("res://Scenes/render/weather_look.gd")
const Grid := preload("res://Scenes/grid.gd")
signal lightning(level: float) ## #540: o clarão de agora (0..1), a cada quadro enquanto dura
signal struck(far: float) ## #540: caiu um raio, a `far` (0 perto, 1 longe): o trovão vem depois

## O relâmpago da tempestade do motor: um clarão macio (sobe em 0,06 s e some em ~0,6 s), nunca mais de um a cada 9 s (sem estrobo).
const FLASH_SECONDS := 0.7
const STORM_MIN := 9.0
const STORM_MAX := 32.0
const DRIFT := 0.0012 ## quanto o desenho das nuvens anda por segundo com brisa

const CLOUD_COUNT := 9
const HEIGHT := 14.0

var map_size := Vector2(30, 30)
var clouds: Array[Node3D] = []
var speed := 0.35
var paused := false ## simulação pausada: as nuvens também param
var backdrop: Backdrop
var wind := Vector2(0.35, 0.0) ## para onde as nuvens do céu vão (vento do motor; sem direção dele, a brisa de sempre)
var storm := false
var _drift := Vector2.ZERO
var _above := 0.0 ## #308: quanto as nuvens subiram para passar por cima da serra
var _next_flash := 4.0
var _flash_age := -1.0 ## segundos desde o raio (-1 = nenhum)
var _flash_power := 1.0
var _rng := RandomNumberGenerator.new() ## só a hora do clarão (apresentação); se há tempestade, quem diz é o motor


func _init() -> void:
	_rng.randomize()
	backdrop = Backdrop.new()
	add_child(backdrop)


## #540: o vento do motor empurra as nuvens do céu.
func set_weather(weather: Dictionary) -> void:
	var push := Look.wind_push(weather)
	storm = bool(weather.get("storm", false))
	wind = push * 3.0 if push.length() > 0.02 else Vector2(0.35, 0.0)


func build(p_map_size: Vector2) -> void:
	map_size = p_map_size
	for cloud in clouds:
		cloud.free()
	clouds.clear()
	_above = 0.0
	var material := StandardMaterial3D.new()
	material.albedo_color = Color(1, 1, 1, 0.92)
	material.roughness = 1.0
	for i in CLOUD_COUNT:
		var cloud := Node3D.new()
		var puffs := 3 + i % 3
		for j in puffs:
			var puff := MeshInstance3D.new()
			var sphere := SphereMesh.new()
			sphere.radius = 1.4 + float((i * 7 + j * 3) % 5) * 0.25
			sphere.height = sphere.radius * 1.3
			puff.mesh = sphere
			puff.material_override = material
			puff.position = Vector3(j * 1.8 - puffs * 0.9, float(j % 2) * 0.3, float((i + j) % 3) * 0.7)
			puff.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_SHADOWS_ONLY
			cloud.add_child(puff)
		cloud.position = Vector3(fmod(i * 11.3, map_size.x * 1.6) - map_size.x * 0.3, HEIGHT + float(i % 3), fmod(i * 7.7, map_size.y * 1.4))
		add_child(cloud)
		clouds.append(cloud)


func advance(delta: float) -> void:
	_step_flash(delta) # o clarão já aceso se apaga mesmo com o jogo pausado
	if _above != Grid.hill_top: # #308: dentro do morro a nuvem não faria sombra na encosta
		for cloud in clouds:
			cloud.position.y += Grid.hill_top - _above
		_above = Grid.hill_top
	if paused:
		return
	_step_storm(delta)
	_drift -= wind * DRIFT * delta # a folha de nuvens anda para o lado do vento
	backdrop.set_drift(_drift)
	for cloud in clouds:
		cloud.position.x += speed * delta
		if cloud.position.x > map_size.x * 1.3:
			cloud.position.x = -map_size.x * 0.3


func _step_flash(delta: float) -> void:
	if _flash_age >= 0.0:
		_flash_age += delta
		var level := flash_at(_flash_age) * _flash_power
		if _flash_age >= FLASH_SECONDS:
			_flash_age = -1.0
			level = 0.0
		lightning.emit(level)


func _step_storm(delta: float) -> void:
	if not storm:
		return
	_next_flash -= delta
	if _next_flash <= 0.0:
		_next_flash = _rng.randf_range(STORM_MIN, STORM_MAX)
		var far := _rng.randf()
		_flash_power = lerpf(1.0, 0.45, far)
		_flash_age = 0.0
		struck.emit(far)


## A forma do clarão: sobe rápido, cai devagar. Pura.
static func flash_at(age: float) -> float:
	return smoothstep(0.0, 0.06, age) * pow(clampf(1.0 - age / FLASH_SECONDS, 0.0, 1.0), 2.0)


func _process(delta: float) -> void:
	advance(delta)
