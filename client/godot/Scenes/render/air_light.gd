extends Node3D
## #1320: a luz que se vê no ar: feixes na mata com o sol baixo, halo e luz dos lampiões perto (`street_lights.gd`) e, no nível "Volume"
## das Opções, a névoa volumétrica do motor gráfico. O app chama `step` por quadro com o que o motor já disse da hora e do tempo.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const StreetLights := preload("res://Scenes/render/street_lights.gd")
const Shafts := preload("res://Scenes/render/light_shafts.gd")
const Look := preload("res://Scenes/render/weather_look.gd")

const VOLUME := 2
const MOVE := 2.0 ## a vista anda isto antes de escolher as árvores de novo
const TURN := 0.03 ## e o sol, isto

var street := StreetLights.new()
var forest: Shafts ## nasce na primeira mata com sol baixo
var scenery ## `scenery.gd`: onde há copa
var _at := Vector3.INF
var _sun := Vector3.ZERO


func _init() -> void:
	name = "AirLight"
	add_child(street)


## O quanto o ar mostra a luz (0 limpo, 1 neblina), do alcance da vista que o tempo do motor dá.
static func haze_of(weather: Dictionary) -> float:
	return clampf(1.0 - Look.haze_reach(weather) / Look.CLEAR_REACH, 0.0, 1.0)


## O quanto o sol está baixo o bastante para entrar de lado entre as copas: tudo até ~20 graus, nada a partir de ~48. Pura.
static func slant(sun: Vector3, light: float) -> float:
	return (1.0 - smoothstep(0.36, 0.75, sun.y)) * smoothstep(0.02, 0.2, light)


## A força do feixe na mata: sol baixo (`slant`) e céu aberto; a névoa o engrossa. Pura.
static func forest_strength(low: float, cover: float, mist: float) -> float:
	return clampf(low, 0.0, 1.0) * (1.0 - smoothstep(0.45, 0.75, cover)) * (0.085 + 0.05 * clampf(mist, 0.0, 1.0))


var haze := 0.0


## As luzes da rua, por quadro só o aviso de que um poste mudou (`lamps_moved`), que vale um quadro; o resto vem com a leitura lenta.
func light_street(focus: Vector3) -> void:
	if street.glow != null and street.glow.posts.lamps_moved:
		street.step(focus, haze)


func step(focus: Vector3, eye: Vector3, weather: Dictionary, sky: Dictionary, environment: Environment) -> void:
	haze = haze_of(weather)
	street.step(focus, haze, StreetLights.gloom(float(sky.light), float(sky.get("dim", 0.0))))
	var volume: bool = Levels.of("rays") >= VOLUME and bool(sky.outside)
	if environment.volumetric_fog_enabled != volume:
		environment.volumetric_fog_enabled = volume
	if volume:
		environment.volumetric_fog_density = 0.004 + 0.03 * haze + 0.012 * float(sky.mist)
		environment.volumetric_fog_length = 48.0
		environment.volumetric_fog_anisotropy = 0.55
		environment.volumetric_fog_ambient_inject = 0.15
	var strength: float = forest_strength(slant(sky.sun, sky.light), sky.cover, sky.mist) if Levels.of("rays") == 1 and sky.outside else 0.0
	if strength <= 0.004 or scenery == null:
		if forest != null and forest.visible:
			forest.visible = false
			_at = Vector3.INF
		return
	if forest == null:
		forest = Shafts.new()
		forest.name = "ForestShafts"
		forest.material.set_shader_parameter("clear_of_eye", 6.0)
		add_child(forest)
	if focus.distance_to(_at) > MOVE or (sky.sun as Vector3).distance_to(_sun) > TURN:
		_at = focus
		_sun = sky.sun
		forest.among_trees(scenery.crowns_near(focus, Shafts.TREE_REACH, Shafts.TREE_SHAFTS), _sun, eye)
	forest.shine(strength, Color(1.0, 0.93, 0.78))
