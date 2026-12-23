extends Node3D
## Vida no céu: sombras de nuvens que passam devagar sobre o mundo (essas nuvens não são desenhadas, para não tapar a vista
## isométrica) e o céu e o horizonte de fundo (#540, `render/sky_backdrop.gd`), cujas nuvens andam com o vento do motor. Só apresentação.

const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")
const Look := preload("res://Scenes/render/weather_look.gd")
const DRIFT := 0.0012 ## quanto o desenho das nuvens anda por segundo com brisa

const CLOUD_COUNT := 9
const HEIGHT := 14.0

var map_size := Vector2(30, 30)
var clouds: Array[Node3D] = []
var speed := 0.35
var paused := false ## simulação pausada: as nuvens também param
var backdrop: Backdrop
var wind := Vector2(0.35, 0.0) ## para onde as nuvens do céu vão (vento do motor; sem direção dele, a brisa de sempre)
var _drift := Vector2.ZERO


func _init() -> void:
	backdrop = Backdrop.new()
	add_child(backdrop)


## #540: o vento do motor empurra as nuvens do céu.
func set_weather(weather: Dictionary) -> void:
	var push := Look.wind_push(weather)
	wind = push * 3.0 if push.length() > 0.02 else Vector2(0.35, 0.0)


func build(p_map_size: Vector2) -> void:
	map_size = p_map_size
	for cloud in clouds:
		cloud.free()
	clouds.clear()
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
	if paused:
		return
	_drift -= wind * DRIFT * delta # a folha de nuvens anda para o lado do vento
	backdrop.set_drift(_drift)
	for cloud in clouds:
		cloud.position.x += speed * delta
		if cloud.position.x > map_size.x * 1.3:
			cloud.position.x = -map_size.x * 0.3


func _process(delta: float) -> void:
	advance(delta)
