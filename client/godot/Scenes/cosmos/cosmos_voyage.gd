extends RefCounted
## #1181: uma nave a caminho, como o motor a disse (`docs/domain/cosmos-voyages.md`): ler, saber onde está entre uma leitura e outra e pôr em
## palavras. A conta é a do motor (`SpaceTravel.cs`): acelera até o meio, ou até a velocidade máxima, e freia igual. Nada aqui sorteia.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Text := preload("res://Scenes/cosmos/cosmos_text.gd")
const YEAR_MS := 3.15576e10
const LY_PER_YEAR2 := 1.0323 ## 1 g em anos-luz por ano²
const STATUS := {"underway": "a caminho", "adrift": "à deriva"}
const MOMENTS := {"departed": "Partiu", "fuelOut": "Ficou sem combustível", "found": "Foi achada e reabastecida", "ordered": "Ordem"}
const ORDERS := {"refuel": "abastecer", "repair": "consertar", "fault": "causar problema", "divert": "desviar", "ensure": "garantir a chegada", "prevent": "impedir a chegada"}
const MAX_CRAFTS := 32
const MAX_MOMENTS := 6 ## as últimas, na ficha


## O que quem joga sabe: {id, measured, way (do planeta à luz), magnitude, since_ms}; com observatório, também a distância, a velocidade e a hora.
static func lights(read, body: Variant) -> Array:
	var out: Array = []
	var now: float = read.num(read._dict(body), "timeMs", "/cosmos/voyages")
	for raw in read._list(body, "lights").slice(0, MAX_CRAFTS):
		var d: Dictionary = read._dict(raw)
		var where := "/cosmos/voyages[%d]" % out.size()
		var before: int = read.failed
		var measured: bool = d.get("leftLy") != null
		var c := {"id": read.text(d, "id", where), "known": false, "measured": measured, "magnitude": read.num(d, "magnitude", where), "since_ms": read.num(d, "sinceMs", where, -INF, INF, NAN), "status": "underway",
			"left": read.num(d, "leftLy", where, 0.0, 1e6, 1.0), "speed": read.num(d, "velocityC", where, 0.0, 1.0, 0.0), "eta_ms": read.num(d, "etaMs", where, -INF, INF, NAN), "read_ms": now, "accel": 0.0, "top": 1.0, "moments": []}
		c["way"] = _way(read, d, "posLy", "toLy", where)
		c["total"] = c.left
		if read.failed == before and c.way != Vector3.ZERO:
			out.append(c)
	return out


## O que quem administra sabe: tudo.
static func voyages(read, body: Variant) -> Array:
	var out: Array = []
	var now: float = read.num(read._dict(body), "timeMs", "/admin/cosmos/voyages")
	for raw in read._list(body, "voyages").slice(0, MAX_CRAFTS):
		var c := voyage(read, raw, now, "/admin/cosmos/voyages[%d]" % out.size())
		if not c.is_empty():
			out.append(c)
	return out


static func voyage(read, raw: Variant, now: float, where: String) -> Dictionary:
	var d: Dictionary = read._dict(raw)
	var before: int = read.failed
	var c := {"id": read.text(d, "id", where), "known": true, "measured": true, "status": read.text(d, "status", where), "name": read.text(d, "fromName", where),
		"cause": read.text(d, "endType", where, false), "depart_ms": read.num(d, "departMs", where), "eta_ms": read.num(d, "etaMs", where, -INF, INF, NAN), "read_ms": now, "accel": read.num(d, "accelerationG", where, 0.0, 1e4),
		"top": read.num(d, "maxVelocityC", where, 0.0, 1.0), "total": read.num(d, "distanceLy", where, 0.0, 1e6), "speed": read.num(d, "velocityC", where, 0.0, 1.0), "fuel": read.num(d, "fuel", where), "hull": read.num(d, "hull", where),
		"support": read.num(d, "supportYears", where), "health": read.num(d, "health", where), "age": read.num(d, "ageYears", where), "chance": read.num(d, "chance", where, 0.0, 1.0), "moments": []}
	c["way"] = _way(read, d, "fromLy", "toLy", where)
	var here := _between(read, d, "posLy", "toLy", where)
	c["left"] = here.dot(c.way) # negativo: passou do destino
	for m in read._list(d, "moments"):
		c.moments.append({"at_ms": read.num(m, "atMs", where), "kind": read.text(m, "kind", where), "what": read.text(m, "what", where, false), "name": read.text(m, "name", where, false)})
	return c if read.failed == before and c.way != Vector3.ZERO else {}


## De `to` a `from`, em anos-luz, nos eixos da eclíptica (a diferença é feita em precisão dupla).
static func _between(read, d: Dictionary, from: String, to: String, where: String) -> Vector3:
	var a: PackedFloat64Array = read.point(d, from, where)
	var b: PackedFloat64Array = read.point(d, to, where)
	if a.size() < 3 or b.size() < 3:
		return Vector3.ZERO
	return preload("res://Scenes/cosmos/cosmos_model.gd").tilted() * M.to3(read.turned(M.add(a, b, -1.0), 1.0))


static func _way(read, d: Dictionary, from: String, to: String, where: String) -> Vector3:
	return _between(read, d, from, to, where).normalized()


## Quantos anos-luz faltam agora; negativo = passou do destino.
static func left_at(c: Dictionary, now_ms: float) -> float:
	if not c.measured:
		return c.left
	if c.status == "underway" and not is_nan(c.eta_ms):
		var y := maxf((c.eta_ms - now_ms) / YEAR_MS, 0.0)
		if c.accel > 0.0 and c.left > 0.0:
			return coming(c, y)
		var whole := maxf((c.eta_ms - c.read_ms) / YEAR_MS, 1e-12) # só com o que se mede daqui, ou de volta depois de passar: freada constante
		return c.left * minf(pow(y / whole, 2.0), 1.0)
	return c.left - c.speed * (now_ms - c.read_ms) / YEAR_MS


## A distância que falta a `y` anos da chegada: a freada, o cruzeiro e, antes dele, a aceleração.
static func coming(c: Dictionary, y: float) -> float:
	var a: float = c.accel * LY_PER_YEAR2
	var leg := _leg(c)
	var cruise := maxf(c.total - 2.0 * leg.ly, 0.0) / maxf(leg.speed, 1e-12)
	if y <= leg.years:
		return _started(a, y)
	if y <= leg.years + cruise:
		return leg.ly + (y - leg.years) * leg.speed
	return c.total - _started(a, maxf(2.0 * leg.years + cruise - y, 0.0))


static func _leg(c: Dictionary) -> Dictionary:
	var a: float = c.accel * LY_PER_YEAR2
	var gamma := minf(1.0 / sqrt(maxf(1.0 - c.top * c.top, 1e-12)), 1.0 + a * c.total * 0.5)
	var momentum := sqrt(gamma * gamma - 1.0)
	return {"ly": (gamma - 1.0) / a, "years": momentum / a, "speed": momentum / gamma}


static func _started(a: float, y: float) -> float:
	var p := a * y
	return p * y / (1.0 + sqrt(1.0 + p * p)) # (√(1+p²) − 1)/a, sem perder os últimos quilômetros


## Para onde o motor joga a chama: 1 = para o destino (freia), −1 = para trás (acelera), 0 = parado.
static func engine(c: Dictionary, now_ms: float) -> int:
	if c.status != "underway":
		return 0
	if not c.known:
		return 1 # só se vê quem freia
	if is_nan(c.eta_ms):
		return 0
	var y: float = (c.eta_ms - now_ms) / YEAR_MS
	var leg := _leg(c)
	if y <= leg.years:
		return 1
	return -1 if y >= leg.years + maxf(c.total - 2.0 * leg.ly, 0.0) / maxf(leg.speed, 1e-12) else 0


static func title(c: Dictionary) -> String:
	if c.known:
		return "Nave de " + c.name
	return "Algo que freia para cá" if c.measured else "Um brilho novo no céu"


static func kind(c: Dictionary) -> String:
	if c.known:
		return "Viagem %s" % STATUS.get(c.status, c.status)
	return "Medido pelo observatório" if c.measured else "Não é estrela: não estava ali antes"


## Quanto falta para chegar, na hora que a tela mostra: a mesma conta no nome, na ficha e na resposta de uma ordem.
static func until(c: Dictionary, now_ms: float) -> String:
	return Text.span(c.eta_ms - now_ms) if c.eta_ms > now_ms else "instantes"


## O que se lê junto da nave: o nome e o tempo que falta, no relógio do mundo.
static func label(c: Dictionary, now_ms: float) -> String:
	if not c.measured:
		return "Brilho novo"
	if c.status == "adrift":
		return title(c) + " · à deriva"
	return title(c) + (" · " + until(c, now_ms) if not is_nan(c.eta_ms) else " · assim não chega")


static func lines(c: Dictionary, now_ms: float) -> Array:
	var out: Array = []
	if not is_nan(c.get("since_ms", NAN)):
		out.append(["Visto há", Text.span(now_ms - c.since_ms)])
	if c.measured:
		var left := left_at(c, now_ms)
		out.append(["Falta" if left >= 0.0 else "Passou daqui", Text.length(absf(left) * M.LIGHT_YEAR)])
		out.append(["Chega em", until(c, now_ms) if not is_nan(c.eta_ms) else "assim não chega"])
	if not c.known:
		return out
	out.append(["Fugiu de", Text.EVENT_TYPES.get(c.cause, "um mundo que acabou")])
	out.append(["A bordo", aboard(int(c.age))])
	out.append(["Saúde", percent(c.health)])
	out.append(["Combustível", Text.number(maxf(c.fuel, 0.0) * 100.0) + "% do que a viagem inteira pede"])
	out.append(["Casco", percent(c.hull)])
	out.append(["Ar e comida", Text.span(c.support * YEAR_MS)])
	for m in c.moments.slice(-MAX_MOMENTS):
		out.append(["Há " + Text.span(now_ms - m.at_ms), moment(m)])
	return out


static func aboard(years: int) -> String:
	if years < 2:
		return "um bebê"
	return "uma criança de %d anos" % years if years < 13 else "uma pessoa de %d anos" % years


static func percent(x: float) -> String:
	return Text.number(roundf(x * 100.0)) + "%"


static func moment(m: Dictionary) -> String:
	if m.kind == "hazard":
		return m.name if m.name != "" else m.what
	if m.kind == "ordered":
		return "Ordem: " + ORDERS.get(m.what, m.what)
	return MOMENTS.get(m.kind, m.kind)
