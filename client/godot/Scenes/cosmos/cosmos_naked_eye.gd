extends RefCounted
## #1376: a ficha de quem conduz alguém. Vale a lista do que se PODE dizer (cor, brilho e tamanho aparente, vistos de onde a pessoa está);
## campo novo do servidor não aparece aqui sozinho. O resto se descobre (#1377). Hoje a vista do espaço só abre para quem observa.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")

const NO_LANDING := "Ainda não é possível pousar em outros planetas"
const UNKNOWN := "Ainda não se sabe mais sobre este lugar"
const SUN_MAGNITUDE := -26.7 ## a 1 UA, com a luz do nosso sol
const AU := 1.495978707e11
const ALBEDO := 0.3
const FAINTEST := 6.0 ## magnitude: depois disto o olho não vê
const DISK_DEG := 0.2
const POINT_DEG := 0.0167 ## um minuto de arco: abaixo disto o olho vê um ponto

## Até que magnitude vale cada palavra.
const BRIGHT := [[-20.0, "ofusca"], [-3.0, "dos mais fortes do céu"], [1.5, "forte"], [4.0, "médio"], [FAINTEST, "fraco, só com o céu bem escuro"]]


static func lines(what: Dictionary, view) -> Array:
	var out: Array = []
	if what.kind == "body" and not String(what.id).begins_with("incursion:"):
		if view.at_place(view.here()) and what.id == view.here().body:
			return [["Aqui", "é onde você está"]]
		out = _body(what.id, view)
		out.append(["Pouso", NO_LANDING])
	elif what.kind == "star":
		var s: Dictionary = view.data.neighbour(what.id)
		if not s.is_empty():
			out = _seen(_magnitude(s.luminosity, M.length(s.pos)), M.star_color(s.temp_k), 0.0)
	out.append(["Mais", UNKNOWN])
	return out


static func _body(id: String, view) -> Array:
	var place: Dictionary = view.here()
	var system: Dictionary = view.model.system
	if view.model.system_id != place.system or not system.bodies.has(place.body):
		return _seen(INF, Color.WHITE, 0.0)
	var b: Dictionary = system.bodies[id]
	var at := _where(system, id, view.now_ms)
	var from := _where(system, place.body, view.now_ms)
	var away := maxf(M.length(M.add(at, from, -1.0)), 1.0)
	var light: float = view.data.neighbour(place.system).get("luminosity", 1.0)
	var size := rad_to_deg(2.0 * b.radius / away)
	if b.is_star:
		return _seen(_magnitude(light, away), M.star_color(b.temp_k), size)
	return _seen(_magnitude(light * ALBEDO * pow(b.radius / away, 2.0), maxf(M.length(at), 1.0)), b.colors[0] if not b.colors.is_empty() else Color.WHITE, size)


## Onde o corpo está de verdade (m, a partir da estrela), sem a compressão do desenho.
static func _where(system: Dictionary, id: String, t_ms: float) -> PackedFloat64Array:
	var out := PackedFloat64Array([0.0, 0.0, 0.0])
	while id != "" and id != system.star:
		var b: Dictionary = system.bodies[id]
		if b.a > 0.0:
			out = M.add(out, M.orbit_position(b, t_ms))
		id = b.parent
	return out


static func _magnitude(light: float, away: float) -> float:
	return SUN_MAGNITUDE - 2.5 * log(light / pow(maxf(away, 1.0) / AU, 2.0)) / log(10.0) if light > 0.0 else INF


static func _seen(magnitude: float, color: Color, size_deg: float) -> Array:
	for step in BRIGHT:
		if magnitude < step[0]:
			return [["Cor", tone(color)], ["Brilho", step[1]], ["Tamanho no céu", "um disco" if size_deg > DISK_DEG else ("um disco bem pequeno" if size_deg > POINT_DEG else "um ponto")]]
	return [["Brilho", "não se vê a olho nu"]]


static func tone(c: Color) -> String:
	if c.s < 0.15:
		return "branca"
	for step in [[0.045, "avermelhada"], [0.11, "alaranjada"], [0.19, "amarelada"], [0.45, "esverdeada"], [0.72, "azulada"], [0.93, "arroxeada"]]:
		if c.h < step[0]:
			return step[1]
	return "avermelhada"
