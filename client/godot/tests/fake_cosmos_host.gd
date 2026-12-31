extends RefCounted
## #689: o jogo de mentira em volta da visão do cosmos: um mapa de 300 m com quatro cidades, relógio e hora na mão do teste.

var time_ms := 1.0e10
var set_hour := NAN ## os passos de captura prendem a hora; aqui só é guardada
var at_hour := 12.0
var light := 1.0
var silent := false
var snow := 0.0
var edge := Vector3(0.30, 0.42, 0.20) ## a cor do chão na borda do mapa
var allowed := true
var scale := 1.0
var from_height := 300.0 ## o quanto do mapa se vê ao abrir
var detail := 2
var window := Vector2(1600.0, 900.0) ## a janela de verdade
var card_ms := 0.0 ## o que a placa diz que gastou
var held: Array = [] ## [nível, altura, coberto] de cada quadro
var released := 0
var quiet := false ## Opções: sem clarão
var aimed := Vector2i(-1, -1) ## onde a descida termina
var called: Array = [] ## cidades pedidas, na ordem; "" = desistiu
var built := true ## a cidade pedida já está montada?
var settled := 0
var settled_at := Vector2i(-1, -1) ## onde a câmera do mapa ficou: a queda, ou (-1, -1) = o meio da cidade
var town := "" ## a vila à vista da queda
var left := "" ## #1104: a cidade de onde se subiu
var back := true ## depois de desistir, o mapa do mundo já voltou?
var late: Array = [] ## os avisos de demora
var towns: Array = [
	{"id": "c1", "name": "Pedra Alta", "east": -60.0, "south": -30.0, "half": 24.0, "people": 140.0},
	{"id": "c2", "name": "Vau do Rio", "east": 70.0, "south": 20.0, "half": 18.0, "people": 60.0},
	{"id": "c3", "name": "Moinho", "east": 10.0, "south": 90.0, "half": 14.0, "people": 25.0},
	{"id": "c4", "name": "Serra", "east": 40.0, "south": -100.0, "half": 16.0, "people": 45.0}]


var feel := preload("res://Scenes/zoom_feel.gd").new()
var stands := {} ## #1376: o corpo em que o personagem está; vazio = o do mundo
var house := {}
var character := false


func zoom_feel() -> RefCounted: return feel
func stands_on(u: Dictionary) -> Dictionary: return {"universe": u.id, "system": u.system, "body": u.body}.merged(stands, true)
func house_on(u: Dictionary) -> Dictionary: return {"universe": u.id, "system": u.system, "body": u.body}.merged(house, true)
func has_character() -> bool: return character
func busy() -> bool: return false
func now_ms() -> float: return time_ms
func hour() -> float: return at_hour
func daylight() -> float: return light
func surroundings() -> Dictionary: return {"haze": Color(0.45, 0.55, 0.55), "reach_m": 90.0, "lit": Vector3.ONE * lerpf(0.25, 1.0, light), "snow": snow, "crown": Vector3(0.25, 0.42, 0.22)}
func stage() -> Dictionary: return {}
func land() -> Dictionary: return {"average": edge, "cell_m": 3.0, "farm_m": 900.0}.merged(preload("res://Scenes/cosmos/cosmos_land.gd").trees())
func muted() -> bool: return silent
func ui_theme() -> Theme: return preload("res://Scenes/ui_theme.gd").build()
func world_name() -> String: return "Mundo"
func render_scale() -> float: return scale
func pixels() -> Vector2: return window
func gpu_ms(_port: RID) -> float: return card_ms
func map_height() -> float: return 300.0
func view_height() -> float: return from_height
func quality() -> int: return detail
func map_camera() -> Dictionary: return {"yaw": PI / 4.0, "offset": Vector2(20.0, -10.0)}
func calm() -> bool: return quiet
func aim(cell: Vector2i) -> Vector2:
	aimed = cell
	return Vector2(cell)
func cities() -> Array: return towns
func still_allowed() -> bool: return allowed
## #1087: a cidade pedida durante a descida
func call_city(id: String) -> void: called.append(id)
func leave_city() -> void: called.append("")
func city_ready(_id: String) -> bool: return built
func settle_city(spot := Vector2i(-1, -1)) -> void:
	settled += 1
	settled_at = spot
func town_by(_cell: Vector2i) -> String: return town
func town_left() -> String: return left
func map_ready() -> bool: return back
func city_late(name: String) -> void: late.append(name)


func hold_map(u: float, height: float, covered: bool) -> void:
	held.append([u, height, covered])


func release_map() -> void:
	released += 1


func paint_ground(done: Callable) -> void:
	var terrain := {}
	var rivers := {}
	for y in 64:
		for x in 64:
			terrain[Vector2i(x, y)] = 1 if (x + y * 3) % 17 < 3 else (2 if Vector2(x - 20, y - 40).length() < 13.0 else 0)
		rivers[Vector2i(30 + int(sin(y * 0.2) * 6.0), y)] = true
	var painted: Array = preload("res://Scenes/cosmos/cosmos_host.gd").paint(Vector2i(64, 64), terrain, rivers)
	var c: Color = painted[1]
	done.call({"texture": ImageTexture.create_from_image(painted[0]), "size": Vector2(220.0, 220.0), "color": Vector3(c.r, c.g, c.b)})
