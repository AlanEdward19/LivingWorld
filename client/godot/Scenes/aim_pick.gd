extends RefCounted
## #1504: a seleção é manual: só o que está sob a mira «+» (com uma folga pequena) vale para o anel e o E; sem nada sob ela, nada escolhido.
## Dois um atrás do outro: o da frente. O que foi clicado fica até sair do alcance ou a mira ir para cima de outra coisa.

const Grid := preload("res://Scenes/grid.gd")
const SLACK_PX := 12.0 ## folga em volta da silhueta
const HOLD_PX := 24.0 ## o de agora fica até a mira sair isto dele, se não houver outro bem embaixo dela

var who := "" ## "tipo:id" do de agora
var chosen := "" ## o clicado
var _under_at_choice := ""


## `gap_of(key)`: {gap: pixels da mira à silhueta (0 = em cima), depth: distância à câmera}, ou {} fora da vista.
func pick(keys: Array, gap_of: Callable) -> String:
	var best := ""
	var best_rank: Array = []
	var seen := {}
	for key in keys:
		var at: Dictionary = gap_of.call(key)
		if at.is_empty():
			continue
		seen[key] = float(at.gap)
		var rank: Array = [float(at.gap), float(at.depth)]
		if float(at.gap) <= SLACK_PX and (best == "" or rank < best_rank):
			best = key
			best_rank = rank
	var on_top := best != "" and float(seen[best]) <= 0.0
	if not chosen in keys or (on_top and best != chosen and best != _under_at_choice):
		chosen = ""
	if chosen != "":
		who = chosen
	elif not (best != who and not on_top and who in keys and float(seen.get(who, INF)) <= HOLD_PX):
		who = best
	return who


func choose(key: String, keys: Array, gap_of: Callable) -> void:
	chosen = ""
	_under_at_choice = pick(keys, gap_of)
	chosen = key
	who = key


## A pessoa: o segmento dos pés à cabeça com meia largura do corpo. {} atrás da câmera ou fora da cena.
static func body_on_screen(actor: Node3D, camera: Camera3D, aim: Vector2) -> Dictionary:
	if actor == null or not actor.visible or camera == null or not camera.is_inside_tree() or not actor.is_inside_tree():
		return {}
	var base := actor.global_position
	var head := base + Vector3(0, Grid.units(1.7) * actor.scale.y, 0)
	if camera.is_position_behind(head) or camera.is_position_behind(base):
		return {}
	var feet := camera.unproject_position(base)
	var half := camera.unproject_position(base + camera.global_basis.x * Grid.units(0.3)).distance_to(feet)
	var gap := Geometry2D.get_closest_point_to_segment(aim, feet, camera.unproject_position(head)).distance_to(aim) - half
	return {"gap": maxf(gap, 0.0), "depth": camera.global_position.distance_to(base)}


## Metros de altura do que a oferta dá só pela célula. Cabine, porta, escada e árvore passam da cabeça: com a caixa baixa, a mira na altura dos olhos ia por cima.
static func tall_of(kind: String) -> float:
	return 2.2 if kind in ["elevator", "door", "stairs", "nature", "woods"] else 1.2


## Uma coisa: o retângulo de tela que a caixa dela ocupa.
static func box_on_screen(box: AABB, camera: Camera3D, aim: Vector2) -> Dictionary:
	if camera == null or not camera.is_inside_tree():
		return {}
	var rect := Rect2()
	var any := false
	for i in 8:
		var corner := box.get_endpoint(i)
		if camera.is_position_behind(corner):
			continue
		var at := camera.unproject_position(corner)
		rect = rect.expand(at) if any else Rect2(at, Vector2.ZERO)
		any = true
	if not any:
		return {}
	return {"gap": aim.distance_to(aim.clamp(rect.position, rect.end)), "depth": camera.global_position.distance_to(box.get_center())}
