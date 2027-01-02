extends RefCounted
## #1369: os filmes do cenário (`Presentation.films`): só dado, sem nó. Lê com tolerância, como `presentation.gd`: campo de tipo errado vira o padrão e a linha vai para
## `errors`; o motor já recusa o que está fora da faixa (`PresentationLoader.Films.cs`). As faixas daqui são as dele.

const SHAPES: Array[String] = ["box", "sphere", "cylinder", "cone", "capsule", "ring", "dome", "model"]
const MODELS: Array[String] = ["farmhouse", "barn", "silo", "windmill", "tractor", "pickup", "fence", "church", "water", "store", "cottage", "corn"] ## as peças de `country_front.gd`: a fazenda do filme é a do jogo
const SKINS: Array[String] = ["plain", "metal", "planet", "rock", "windows", "cloud"]
const POSES: Array[String] = ["stand", "walk", "run", "hold", "sit", "lie", "point", "cradle", "carried", "beside", "ground"]
const SHOTS_MAX := 16
const PIECES_MAX := 60
const PEOPLE_MAX := 14
const COPIES_MAX := 400


static func parse(raw: Variant, errors: Array[String] = []) -> Array:
	if raw is Dictionary and raw.get("presentation") is Dictionary:
		raw = raw.presentation
	var out: Array = []
	var list: Variant = raw.get("films") if raw is Dictionary else null
	for i in (list.size() if list is Array else 0):
		var film: Variant = list[i]
		if not film is Dictionary or not film.get("id") is String:
			errors.append("films[%d]: precisa de id" % i)
			continue
		var shots: Array = []
		for shot in _list(film.get("shots"), SHOTS_MAX):
			shots.append(_shot(shot))
		if not shots.is_empty():
			out.append({"id": film.id, "title": _text(film, "title"), "order": number(film, "order", 0.0, 0.0, 99.0), "shots": shots,
				"power": _text(film, "power"), "people": film.get("people") if film.get("people") is Array else []})
	out.sort_custom(func(a: Dictionary, b: Dictionary) -> bool: return a.order < b.order if a.order != b.order else a.id < b.id)
	return out


## O filme é de quem se joga? Sem `power` nem `people`, é de todos; com um deles, de quem tem o poder ou o nome.
static func belongs(film: Dictionary, called: String, powers: Array) -> bool:
	return (film.power == "" and film.people.is_empty()) or powers.has(film.power) or film.people.has(called)


static func seconds_of(film: Dictionary) -> float:
	var total := 0.0
	for shot in film.shots:
		total += shot.seconds
	return total


static func _shot(raw: Dictionary) -> Dictionary:
	var sky: Dictionary = _map(raw.get("sky"))
	var light: Dictionary = _map(raw.get("light"))
	var camera: Dictionary = _map(raw.get("camera"))
	var from := vector(camera.get("from"), Vector3(0, 2, 8))
	var look := vector(camera.get("look"), Vector3(0, 1, 0))
	var out := {"seconds": number(raw, "seconds", 5.0, 1.0, 30.0), "text": _text(raw, "text"), "pieces": [], "people": [], "fx": [],
		"sky": {"top": color(sky.get("top"), Color("02040d")), "low": color(sky.get("low"), Color("070816")), "stars": number(sky, "stars", 0.0, 0.0, 2.0),
			"sun": color(sky.get("sun"), Color("ffcf8a")), "sunSize": number(sky, "sunSize", 0.0, 0.0, 40.0), "sunAt": vector(sky.get("sunAt"), Vector3(0, 0.3, -1))},
		"light": {"color": color(light.get("color"), Color.WHITE), "energy": number(light, "energy", 1.2, 0.0, 6.0), "from": vector(light.get("from"), Vector3(4, 8, 5)),
			"ambient": number(light, "ambient", 0.5, 0.0, 3.0)},
		"camera": {"from": from, "to": vector(camera.get("to"), from), "look": look, "lookTo": vector(camera.get("lookTo"), look),
			"fov": number(camera, "fov", 50.0, 15.0, 100.0), "shake": number(camera, "shake", 0.0, 0.0, 2.0), "blur": number(camera, "blur", 0.0, 0.0, 1.0)},
		"fade": number(raw, "fade", 0.5, 0.0, 3.0), "flash": number(raw, "flash", -1.0, -1.0, 30.0), "fog": number(raw, "fog", 0.0, 0.0, 0.2)}
	for piece in _list(raw.get("pieces"), PIECES_MAX):
		out.pieces.append(_piece(piece))
	for person in _list(raw.get("people"), PEOPLE_MAX):
		var at := vector(person.get("at"), Vector3.ZERO)
		out.people.append({"age": number(person, "age", 30.0, 0.0, 100.0), "sex": _text(person, "sex", "Male"), "pose": _one(person, "pose", POSES), "at": at,
			"to": vector(person.get("to"), at), "yaw": number(person, "yaw", 0.0, -360.0, 360.0), "size": number(person, "size", 1.0, 0.1, 20.0),
			"skin": color(person.get("skin"), Color("c99570")), "hair": color(person.get("hair"), Color("2c1e16")), "top": color(person.get("top"), Color("8c8262")),
			"pants": color(person.get("pants"), Color("4b4a4e")), "cut": _text(person, "cut", "short"), "dress": person.get("dress") == true})
	for fx in _list(raw.get("fx"), 12):
		var at := vector(fx.get("at"), Vector3.ZERO)
		out.fx.append({"effect": _text(fx, "effect"), "at": at, "to": vector(fx.get("to"), at), "t": number(fx, "t", 0.0, 0.0, 30.0)})
	return out


static func _piece(raw: Dictionary) -> Dictionary:
	var at := vector(raw.get("at"), Vector3.ZERO)
	var size := vector(raw.get("size"), Vector3.ONE)
	var rot := vector(raw.get("rot"), Vector3.ZERO)
	var copies: Dictionary = _map(raw.get("copies"))
	return {"shape": _one(raw, "shape", SHAPES), "model": _one(raw, "model", MODELS), "skin": _one(raw, "skin", SKINS), "at": at, "to": vector(raw.get("to"), at), "size": size, "grow": vector(raw.get("grow"), size),
		"rot": rot, "turn": vector(raw.get("turn"), Vector3.ZERO), "color": color(raw.get("color"), Color("9aa0a6")), "second": color(raw.get("second"), Color("4a4f55")),
		"glow": number(raw, "glow", 0.0, 0.0, 8.0), "alpha": number(raw, "alpha", 1.0, 0.0, 1.0), "fadeTo": number(raw, "fadeTo", number(raw, "alpha", 1.0, 0.0, 1.0), 0.0, 1.0),
		"crack": number(raw, "crack", 0.0, 0.0, 1.0), "crackTo": number(raw, "crackTo", number(raw, "crack", 0.0, 0.0, 1.0), 0.0, 1.0),
		"grain": number(raw, "grain", 3.0, 0.05, 40.0), "from": number(raw, "from", 0.0, 0.0, 30.0), "until": number(raw, "until", 99.0, 0.0, 99.0),
		"copies": {} if copies.is_empty() else {"count": int(number(copies, "count", 10.0, 1.0, COPIES_MAX)), "area": vector(copies.get("area"), Vector3(10, 0, 10)),
			"clear": number(copies, "clear", 0.0, 0.0, 500.0), "vary": number(copies, "vary", 0.3, 0.0, 1.0), "seed": int(number(copies, "seed", 1.0, 0.0, 99999.0)),
			"fly": number(copies, "fly", 0.0, 0.0, 200.0)}}


static func number(from: Dictionary, key: String, fallback: float, low: float, high: float) -> float:
	var v: Variant = from.get(key)
	return clampf(float(v), low, high) if v is float or v is int else fallback


static func vector(raw: Variant, fallback: Vector3) -> Vector3:
	if raw is Array and raw.size() == 3 and raw.all(func(v) -> bool: return v is float or v is int):
		return Vector3(raw[0], raw[1], raw[2])
	return fallback


static func color(raw: Variant, fallback: Color) -> Color:
	return Color.html(raw) if raw is String and Color.html_is_valid(raw) else fallback


static func _one(from: Dictionary, key: String, options: Array[String]) -> String:
	return from[key] if from.get(key) is String and from[key] in options else options[0]


static func _text(from: Dictionary, key: String, fallback := "") -> String:
	return from[key] if from.get(key) is String else fallback


static func _map(raw: Variant) -> Dictionary:
	return raw if raw is Dictionary else {}


static func _list(raw: Variant, most: int) -> Array:
	return (raw as Array).slice(0, most).filter(func(v) -> bool: return v is Dictionary) if raw is Array else []
