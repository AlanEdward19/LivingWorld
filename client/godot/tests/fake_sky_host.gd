extends Node
## #904: o jogo de mentira em volta do céu visto do chão: relógio, luz e chão na mão do teste. Faz o papel do jogo e o do `sky_host.gd`.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")

var app = null ## sem jogo por trás: ninguém mexe na luz do sol
var store := {"map_size": Vector2i(100, 100)}
var time_ms := 1.0e10
var at_hour := 23.0
var rate := 0.01
var paused := false
var light_now := 0.0
var clear := 1.0
var from_above := false
var inside := false
var in_space := false
var coming := Vector2i(-1, -1) ## a queda para onde a câmera desce
var quiet := false
var eye_at := Vector3(50.0, 1.6, 70.0)
var left := {} ## leavings
var projects := {} ## design id -> {parts, materials}
var asked: Array = [] ## projetos pedidos
var on_land := {} ## os que já se pode apontar
var warmed := 0 ## quantas vezes o céu pediu para aquecer
var flashes: Array = []
var shakes: Array = []


func now_ms() -> float: return time_ms
func daylight() -> float: return light_now
func hour() -> float: return at_hour
func clear_sky() -> float: return clear
func viewer() -> Vector3: return eye_at
func looks_down() -> bool: return from_above
func indoors() -> bool: return inside
func on_the_ground() -> bool: return not in_space
func coming_down() -> Vector2i: return coming
func ground(at: Vector3) -> Vector3: return Vector3(at.x, preload("res://Scenes/grid.gd").lift_at(at.x, at.z), at.z)
func wind() -> Vector2: return Vector2(1.0, 0.0)
func snow() -> float: return 0.0
func light() -> Color: return Color(0.5, 0.5, 0.5)
func calm() -> bool: return quiet
func muted() -> bool: return false
func flash(level: float) -> void: flashes.append(level)
func shake(amount: float) -> void: shakes.append(amount)
func leavings() -> Dictionary: return left
func hold() -> Node: return self
func warm() -> void: warmed += 1
func landed(ids: Dictionary) -> void: on_land = ids


func design(id: int) -> Variant:
	if not projects.has(id):
		asked.append(id)
	return projects.get(id)
