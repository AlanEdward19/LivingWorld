extends RefCounted
## #296: o carro de cada casa da cidade em foco: `livingState.cars` no retrato e `carUpserts`/`carRemoved` no delta. Só guarda o que o motor diz: a vaga, ou
## a ida em curso com a rota e o relógio dela (`at` faz a conta da posição).

const WorldTime := preload("res://Contract/world_time.gd")
const VehicleModels := preload("res://Scenes/render/vehicle_models.gd")


## CarVisual do servidor no formato do cliente (tempos em horas de mundo, como o relógio das rotas).
static func parse(raw: Dictionary) -> Dictionary:
	var car := {"id": int(raw.get("id", -1)), "cell": _cell(raw.get("location")), "head": Vector2i(int(raw.get("headX", 0)), int(raw.get("headY", 0))),
		"look": {"color": String(raw.get("color", "")), "sizeM": raw.get("sizeM", []), "style": raw.get("style") if raw.get("style") is Dictionary else {},
			"model": raw.get("model") if raw.get("model") is String else "", "wear": int(raw.get("wear", 0))}, "trip": {}}
	var trip: Variant = raw.get("trip")
	if trip is Dictionary and trip.get("route") is Array and not (trip.route as Array).is_empty():
		car.trip = {"driver": int(trip.get("driver", -1)), "out": WorldTime.hours_f(trip.get("outMs"), 0.0), "home": WorldTime.hours_f(trip.get("homeMs"), 0.0),
			"cell_h": maxf(WorldTime.hours_f(trip.get("cellMs"), 0.0), 0.000001), "off": bool(trip.get("off", false)), "route": (trip.route as Array).map(_cell)}
	return car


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
		var tail: Vector2i = trip.route[last]
		return {"at": Vector2(tail) + Vector2(0.5, 0.5), "head": Vector2(tail - trip.route[last - 1]) if last > 0 else Vector2(car.head), "moving": false, "away": trip.off}
	var going := out < float(last)
	if last < 1 or not going and back > float(last):
		return {"at": Vector2(car.cell) + Vector2(0.5, 0.5), "head": Vector2(car.head), "moving": false, "away": trip.off}
	var along := clampf(out if going else back, 0.0, float(last))
	var i := mini(int(along), last - 1)
	var a := Vector2(trip.route[i])
	var b := Vector2(trip.route[i + 1])
	return {"at": a.lerp(b, along - float(i)) + Vector2(0.5, 0.5), "head": (b - a) if going else (a - b), "moving": out >= 0.0 if going else back > 0.0, "away": false}


static func load_snapshot(store, state: Dictionary) -> void:
	store.cars.clear()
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
