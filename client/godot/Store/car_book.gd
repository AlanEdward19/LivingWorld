extends RefCounted
## #296: o carro de cada casa da cidade em foco: `livingState.cars` no retrato e `carUpserts`/`carRemoved` no delta. Só guarda o que o motor diz: a vaga, ou
## a ida em curso com a rota e o relógio dela (`at` faz a conta da posição).

const Grid := preload("res://Scenes/grid.gd")
const WorldTime := preload("res://Contract/world_time.gd")
const VehicleModels := preload("res://Scenes/render/vehicle_models.gd")
const BusStops := preload("res://Scenes/render/bus_stops.gd")
const EASE_S := 0.5 ## #1433: segundos de mundo em que o carro acaba de frear, e em que volta à velocidade dele
const AXLE_SHARE := 0.31 ## #1432: do meio do carro a cada eixo, em partes do comprimento: a do motor (`CarGround.AxleShare`), que só deixa o carro ir por onde a lataria cabe com esta conta


## CarVisual do servidor no formato do cliente (tempos em horas de mundo, como o relógio das rotas).
static func parse(raw: Dictionary) -> Dictionary:
	var car := {"id": int(raw.get("id", -1)), "cell": _cell(raw.get("location")), "head": Vector2i(int(raw.get("headX", 0)), int(raw.get("headY", 0))),
		"look": {"color": String(raw.get("color", "")), "sizeM": raw.get("sizeM", []), "style": raw.get("style") if raw.get("style") is Dictionary else {},
			"model": raw.get("model") if raw.get("model") is String else "", "wear": int(raw.get("wear", 0)), "dent": int(raw.get("dent", 0))}, "trip": {},
		"held_by": int(raw.heldBy) if raw.get("heldBy") != null else -1} # #1369: quem o tem erguido nas mãos
	var trip: Variant = raw.get("trip")
	if trip is Dictionary and trip.get("route") is Array and not (trip.route as Array).is_empty():
		car.trip = {"driver": int(trip.get("driver", -1)), "out": WorldTime.hours_f(trip.get("outMs"), 0.0), "home": WorldTime.hours_f(trip.get("homeMs"), 0.0),
			"cell_h": maxf(WorldTime.hours_f(trip.get("cellMs"), 0.0), 0.000001), "off": bool(trip.get("off", false)), "route": (trip.route as Array).map(_cell)}
		car.trip.riders = trip.get("riders") if trip.get("riders") is Array else [] # #1367: quem vai sentado no ônibus
		car.trip.waits = _waits(trip.get("waits"), car.trip.cell_h)
		car.trip.waits_back = _waits(trip.get("waitsBack"), car.trip.cell_h)
		var line: Variant = trip.get("line")
		var halves: bool = line is Array and (line as Array).size() == car.trip.route.size() # #1432: os pontos exatos, em meias células
		car.trip.points = (line as Array).map(func(p): return Vector2(_cell(p)) * 0.5) if halves else car.trip.route.map(func(p): return Vector2(p) + Vector2(0.5, 0.5))
		car.trip.axle = float(car.look.sizeM[0]) / Grid.cell_meters * AXLE_SHARE * (2.0 if halves else 1.0) if not car.look.sizeM.is_empty() else 0.0 # em passos da linha
	return car


## #1433: onde ele espera outro carro passar: [ponto da rota, quanto espera], o tempo em pontos da rota.
static func _waits(raw: Variant, cell_h: float) -> Array:
	return (raw as Array).map(func(w): return Vector2(float(w.get("at", 0)), WorldTime.hours_f(w.get("ms"), 0.0) / cell_h)) if raw is Array else []


## Quantos pontos andou em `steps` passos de tempo, descontadas as esperas: a conta do motor (`CarTrip.Along`).
static func _passed(steps: float, waits: Array) -> float:
	for wait: Vector2 in waits:
		if steps <= wait.x:
			break
		steps = maxf(wait.x, steps - wait.y)
	return steps


## ... e, perto de uma espera, freando e arrancando aos poucos: a média de um instante antes a um depois.
static func _along(steps: float, waits: Array, ease_steps: float) -> float:
	if waits.is_empty():
		return steps
	var sum := 0.0
	for k in 5:
		sum += _passed(steps + ease_steps * (k - 2) * 0.5, waits)
	return sum / 5.0


static func _cell(raw: Variant) -> Vector2i:
	return Vector2i(int(raw.get("x", 0)), int(raw.get("y", 0))) if raw is Dictionary else Vector2i.ZERO


## Onde o carro está na hora `now` (horas de mundo): `at` em células (o meio da célula é +0,5), `head` para onde aponta, `moving` andando com alguém ao volante (antes de `out`, quem dirige ainda vem a pé),
## `away` fora do mapa. A mesma conta do motor (`DailyCar.PointOf`): sai da vaga em `out`, uma célula a cada `cell_h`, e chega de volta em `home`.
static func at(car: Dictionary, now: float) -> Dictionary:
	var trip: Dictionary = car.trip
	if trip.is_empty():
		return {"at": Vector2(car.cell) + Vector2(0.5, 0.5), "head": Vector2(car.head), "moving": false, "away": false}
	var last: int = trip.route.size() - 1
	var out: float = (now - trip.out) / trip.cell_h
	var back: float = (trip.home - now) / trip.cell_h
	if trip.driver < 0: # ninguém ao volante: parado no fim da rota, onde quem dirigia foi pego
		var tail: Vector2 = trip.points[last]
		return {"at": tail, "head": tail - trip.points[last - 1] if last > 0 else Vector2(car.head), "moving": false, "away": trip.off}
	var waits: Array = trip.get("waits", [])
	var rests: Array = trip.get("waits_back", [])
	var going := _passed(out, waits) < float(last)
	if last < 1 or not going and _passed(back, rests) > float(last):
		return {"at": Vector2(car.cell) + Vector2(0.5, 0.5), "head": Vector2(car.head), "moving": false, "away": trip.off}
	var ease_steps: float = EASE_S / 3600.0 / trip.cell_h
	var along := clampf(_along(out, waits, ease_steps) if going else _along(back, rests, ease_steps), 0.0, float(last))
	var front := _on(trip.points, along + trip.axle) # os dois eixos rodam em cima da linha: na curva o carro vira com eles
	var rear := _on(trip.points, along - trip.axle)
	if trip.axle <= 0.0:
		front = _on(trip.points, minf(along + 0.01, last))
		rear = _on(trip.points, maxf(along - 0.01, 0.0))
	return {"at": (front + rear) * 0.5, "head": ((front - rear) if going else (rear - front)).normalized(), "moving": out >= 0.0 if going else back > 0.0, "away": false}


## O ponto da linha a `s` passos do começo; antes e depois dela, em frente no rumo da ponta.
static func _on(points: Array, s: float) -> Vector2:
	var i := clampi(floori(s), 0, points.size() - 2)
	return (points[i] as Vector2).lerp(points[i + 1], s - i)


static func load_snapshot(store, state: Dictionary) -> void:
	store.cars.clear()
	BusStops.all = state.get("transitStops") if state.get("transitStops") is Array else [] # #1367
	var models: Variant = state.get("vehicleModels")
	if models is Array and not models.is_empty(): # #1426: antes dos carros que os citam
		VehicleModels.catalog.clear()
		for model in models:
			if model is Dictionary:
				VehicleModels.catalog[String(model.get("id", ""))] = model
	for raw in state.get("cars", []) if state.get("cars") is Array else []:
		if raw is Dictionary:
			store.cars[int(raw.get("id", -1))] = parse(raw)


static func apply_delta(store, delta: Dictionary) -> void:
	var changed := false
	for raw in delta.get("carUpserts", []) if delta.get("carUpserts") is Array else []:
		if raw is Dictionary:
			store.cars[int(raw.get("id", -1))] = parse(raw)
			changed = true
	for removed in delta.get("carRemoved", []) if delta.get("carRemoved") is Array else []:
		changed = store.cars.erase(int(removed)) or changed
	if changed:
		store.burst.tell(store, &"cars_changed")
