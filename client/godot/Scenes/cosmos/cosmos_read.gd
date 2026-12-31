extends RefCounted
## #689: a borda do contrato do cosmos (#687, `docs/domain/cosmos-api.md`): as rotas falam em anos-luz, km, graus, kPa e unidades do Sol,
## com z para o norte; daqui sai um dicionário já conferido em metros, radianos, atmosferas e milissegundos do mundo, com Y para o norte. Campo ausente ou absurdo não passa: a leitura devolve {} (ou pula o item) e `errors` diz a rota e o campo.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Tones := preload("res://Scenes/cosmos/cosmos_tones.gd")
const KINDS := ["rocky", "dwarf", "gasGiant", "iceGiant", "moon", "asteroid", "comet"]
const KM := 1000.0
const KPA_PER_ATM := 101.325
const SUN_MASS := 1.98847e30
const STAR_DAY_MS := 2.16e9 ## a rota não dá a rotação da estrela: 25 dias, a do Sol
const SEED_SPAN := 4503599627370496.0 ## a semente do motor tem 64 bits; o JSON do Godot só guarda 53 inteiros
const BELT_THICKNESS := 0.10
const NAKED_EYE := 6.0 ## magnitude aparente do que mal se vê a olho nu
const STORM_KINDS := ["cyclone", "tropicalDepression", "tropicalStorm", "hurricane"] ## do menos ao mais importante
const MAX_STORMS := 8 ## o shader desenha até 8
const STARS := ["star", "whiteDwarf", "neutron", "blackHole"]
const MAX_ORBIT_E := 0.9995
const MAX_BODIES := 96 ## corpos de um sistema que o cliente desenha (o resto vira cinturão no motor)
const MAX_SYSTEMS := 4096
const MAX_UNIVERSES := 128
const RARE := 64 ## tipo de estrela com até tantas na lista não é cortado
const MAX_GRID := 4096 * 2048

var errors: Array[String] = [] ## as primeiras; `failed` conta todas
var failed := 0


func fail(where: String, field: String, why: String) -> void:
	failed += 1
	if errors.size() < 20:
		errors.append("%s: campo '%s' %s" % [where, field, why])


## Número finito em [low, high]; ausente usa `fallback` se houver um.
func num(d: Dictionary, field: String, where: String, low := -INF, high := INF, fallback: Variant = null) -> float:
	var raw: Variant = d.get(field)
	if raw == null:
		if fallback == null:
			fail(where, field, "ausente")
			return NAN
		return float(fallback)
	if not (raw is float or raw is int) or not is_finite(float(raw)):
		fail(where, field, "não é número")
		return NAN
	if float(raw) < low or float(raw) > high:
		fail(where, field, "fora da faixa (%s)" % str(raw))
		return NAN
	return float(raw)


## Graus da rota em radianos.
func angle(d: Dictionary, field: String, where: String, low := -INF, high := INF, fallback: Variant = null) -> float:
	return deg_to_rad(num(d, field, where, low, high, fallback))


## A semente vem em texto (acima de 2^53 o número do JSON perde precisão) ou em número, como no contrato antigo: a mesma semente dá o mesmo valor.
func seed_of(d: Dictionary, where: String) -> int:
	var given: Variant = d.get("seed")
	if given is String:
		if given == "" or given.length() > 20 or not given.lstrip("0123456789").is_empty():
			fail(where, "seed", "não é um inteiro sem sinal")
			return 0
		var rest := 0
		for digit: String in given: # algarismo por algarismo: 64 bits sem sinal não cabem no int
			rest = (rest * 10 + int(digit)) % int(SEED_SPAN)
		return rest
	var raw := num(d, "seed", where)
	return int(fposmod(raw, SEED_SPAN)) if is_finite(raw) else 0


## [x, y, z] com z para o norte -> metros com Y para o norte.
static func turned(p: PackedFloat64Array, k: float) -> PackedFloat64Array:
	return PackedFloat64Array([p[0] * k, p[2] * k, -p[1] * k])


func text(d: Dictionary, field: String, where: String, needed := true) -> String:
	var raw: Variant = d.get(field)
	if raw is String and raw != "":
		return raw
	if raw is float or raw is int:
		return str(int(raw))
	if needed:
		fail(where, field, "ausente")
	return ""


func point(d: Dictionary, field: String, where: String) -> PackedFloat64Array:
	var raw: Variant = d.get(field)
	if raw is Array and raw.size() == 3:
		for v in raw:
			if not (v is float or v is int) or not is_finite(float(v)):
				fail(where, field, "não é [x, y, z]")
				return PackedFloat64Array()
		return PackedFloat64Array([float(raw[0]), float(raw[1]), float(raw[2])])
	fail(where, field, "não é [x, y, z]")
	return PackedFloat64Array()


## Cores "#rrggbb" em linear; as inválidas são ditas e puladas.
func colors(raw: Variant, where: String) -> Array[Color]:
	var out: Array[Color] = []
	if raw is Array:
		for c in raw:
			if c is String and Color.html_is_valid(c):
				out.append(Color.html(c).srgb_to_linear())
			else:
				fail(where, "colors", "tem cor inválida")
	return out


static func _dict(raw: Variant) -> Dictionary:
	return raw if raw is Dictionary else {}


static func _list(raw: Variant, key: String) -> Array:
	if raw is Array:
		return raw
	var inner: Variant = _dict(raw).get(key)
	return inner if inner is Array else []


func universe(body: Variant) -> Dictionary:
	var where := "/cosmos/universe"
	var d := _dict(body)
	var home := _dict(d.get("home"))
	var galaxy := _dict(d.get("galaxy"))
	var before := failed
	var radius_ly := num(galaxy, "radiusLy", where + ".galaxy", 10.0, 1e7)
	var at := point(home, "pos", where + ".home")
	var out := {"id": text(d, "universeId", where), "name": text(d, "name", where, false), "seed": seed_of(d, where), "time_ms": num(d, "timeMs", where),
		"system": text(home, "systemId", where + ".home"), "body": text(home, "bodyId", where + ".home"),
		"has_site": home.get("lat") != null and home.get("lon") != null, # opcional: servidor antigo não diz onde o mapa fica no planeta
		"lat": angle(home, "lat", where + ".home", -90.0, 90.0, 0.0), "lon": angle(home, "lon", where + ".home", -360.0, 360.0, 0.0),
		"home_ly": at, "sector_ly": num(galaxy, "sectorLy", where + ".galaxy", 0.01, 1e6), "max_r": int(num(galaxy, "maxQueryRadius", where + ".galaxy", 0, 1000)),
		"galaxy": {"name": text(galaxy, "name", where, false), "core": text(galaxy, "coreId", where + ".galaxy", false), "radius": radius_ly * M.LIGHT_YEAR, "arms": int(num(galaxy, "arms", where + ".galaxy", 0, 24)),
			"pitch": angle(galaxy, "armPitchDeg", where + ".galaxy", 1.0, 89.0, 13.0), "bulge": num(galaxy, "bulgeRadiusLy", where + ".galaxy", 0.0, 1e7, 0.0) / maxf(radius_ly, 1.0)}}
	if failed > before:
		return {}
	out.galaxy["home"] = turned(at, M.LIGHT_YEAR)
	return out


## As que cabem. Se é preciso cortar, sai do fim, mas nunca um tipo raro (o único buraco negro da vizinhança estava depois do corte).
static func _fitting(all: Array) -> Array:
	if all.size() <= MAX_SYSTEMS:
		return all
	var of_kind := {}
	for raw in all:
		var kind := _kind_of(raw)
		of_kind[kind] = of_kind.get(kind, 0) + 1
	var rare := all.slice(MAX_SYSTEMS).filter(func(raw: Variant) -> bool: return of_kind[_kind_of(raw)] <= RARE)
	return all.slice(0, MAX_SYSTEMS - rare.size()) + rare.slice(0, MAX_SYSTEMS)


static func _kind_of(raw: Variant) -> String:
	return str(raw.get("kind", "")) if raw is Dictionary else ""


## Estrelas em volta. `pos` em metros a partir da casa (`home_ly`), nos eixos da galáxia com Y para o norte dela.
func systems(body: Variant, home_ly: PackedFloat64Array) -> Array:
	var out: Array = []
	for raw in _fitting(_list(body, "systems")):
		var s := _star(_dict(raw), "/cosmos/systems[%d]" % out.size(), home_ly)
		if not s.is_empty():
			out.append(s)
	return out


func _star(d: Dictionary, where: String, home_ly: PackedFloat64Array) -> Dictionary:
	var before := failed
	var kind := text(d, "kind", where)
	if kind != "" and not kind in STARS:
		fail(where, "kind", "desconhecido (%s)" % kind)
	var at := point(d, "pos", where)
	var out := {"id": text(d, "id", where), "name": text(d, "name", where, false), "class": text(d, "class", where, false), "giant": d.get("giant") == true,
		"temp_k": num(d, "tempK", where, 0.0, 5e7), "radius": num(d, "radius", where, 1e-9, 1e5) * M.SUN_RADIUS, "luminosity": num(d, "luminosity", where, 0.0, 1e12),
		"mass": num(d, "mass", where, 0.0, 1e12, 1.0) * SUN_MASS, "kind": kind}
	if failed > before:
		return {}
	out["pos"] = turned(PackedFloat64Array([at[0] - home_ly[0], at[1] - home_ly[1], at[2] - home_ly[2]]), M.LIGHT_YEAR)
	return out


func system(body: Variant) -> Dictionary:
	var d := _dict(body)
	var id := text(d, "id", "/cosmos/systems/{id}")
	var where := "/cosmos/systems/" + id
	var sun := _star(_dict(d.get("star")), where + ".star", PackedFloat64Array([0.0, 0.0, 0.0]))
	if sun.is_empty() or id == "":
		return {}
	var star: String = sun.id
	var bodies := {star: _star_body(sun, d, where)}
	var order: Array[String] = [star]
	for raw in _list(d, "bodies").slice(0, MAX_BODIES):
		var b := _body(_dict(raw), where)
		if b.is_empty():
			continue
		if b.parent == "":
			b.parent = star
		if not bodies.has(b.parent) or b.parent == b.id: # o pai vem antes do filho; sem ele o corpo não tem onde girar
			fail(where + "/" + b.id, "parentId", "não existe antes dele (%s)" % b.parent)
			continue
		bodies[b.id] = b
		order.append(b.id)
	var belts: Array = []
	for raw in _list(d, "belts"):
		var w := _dict(raw)
		var at := "%s.belts[%d]" % [where, belts.size()]
		var before := failed
		var ice := text(w, "kind", at, false) == "ice"
		var two: Array[Color] = []
		two.assign([Color(0.34, 0.43, 0.55), Color(0.11, 0.145, 0.20)] if ice else [Color(0.25, 0.195, 0.14), Color(0.10, 0.082, 0.066)])
		var belt := {"id": text(w, "id", at, false), "inner": num(w, "innerKm", at, 1.0) * KM, "outer": num(w, "outerKm", at, 1.0) * KM, "count": int(num(w, "count", at, 0.0, 1e12)),
			"seed": seed_of(w, at), "thickness": clampf(sin(angle(w, "inclinationDeg", at, 0.0, 90.0, 6.0)), 0.01, BELT_THICKNESS * 2.0), "colors": two}
		if failed == before and belt.outer > belt.inner:
			belts.append(belt)
	return {"id": id, "name": text(d, "name", where, false), "star": star, "bodies": bodies, "order": order, "belts": belts}


static func _still(id: String, name: String, kind: String, is_star: bool) -> Dictionary:
	var colors_of: Array[Color] = []
	return {"id": id, "name": name, "kind": kind, "is_star": is_star, "radius": 1.0, "mass": 0.0, "temp_k": 0.0, "parent": "", "a": 0.0, "e": 0.0, "i": 0.0, "node": 0.0, "peri": 0.0, "m0": 0.0,
		"period_ms": 0.0, "node_ms": 0.0, "apsis_ms": 0.0, "rotation_ms": 0.0, "rotation0": 0.0, "tilt": 0.0, "azimuth": 0.0, "azimuth_ms": 0.0, "colors": colors_of, "icy": false, "habitable": false,
		"insolation": 0.0, "gravity": 0.0, "magnitude": NAN, "air": {}, "rings": {}, "disk": {}, "life": {}}


func _star_body(sun: Dictionary, d: Dictionary, where: String) -> Dictionary:
	var out := _still(sun.id, sun.name, sun.kind, true)
	out.merge({"radius": sun.radius, "mass": sun.mass, "temp_k": sun.temp_k, "rotation_ms": STAR_DAY_MS}, true)
	var hole := _dict(d.get("blackHole"))
	if sun.kind == "blackHole" and not hole.is_empty():
		var before := failed
		var horizon := num(hole, "horizonKm", where + ".blackHole", 1e-3)
		var disk := _dict(hole.get("disk"))
		var inner := num(disk, "innerKm", where + ".blackHole.disk", 1e-3) if not disk.is_empty() else 0.0
		var outer := num(disk, "outerKm", where + ".blackHole.disk", 1e-3) if not disk.is_empty() else 0.0
		if failed == before:
			out.radius = horizon * KM
			if outer > inner: # em horizontes; além de 14 o quadro é só disco, e o desenho corta
				out.disk = {"inner": clampf(inner / horizon, 1.6, 8.0), "outer": clampf(outer / horizon, 6.0, 14.0), "temp_k": num(disk, "peakTempK", where, 0.0, INF, 0.0)}
	return out


func _body(d: Dictionary, where: String) -> Dictionary:
	var id := text(d, "id", where)
	var at := where + "/" + id
	var before := failed
	var kind := text(d, "kind", at)
	if kind != "" and not kind in KINDS:
		fail(at, "kind", "desconhecido (%s)" % kind)
	var out := _still(id, text(d, "name", at, false), kind, false)
	out.merge({"parent": text(d, "parentId", at, false), "radius": num(d, "radiusKm", at, 1e-3, 1e7) * KM, "mass": num(d, "massKg", at, 0.0, INF, 0.0),
		"a": num(d, "a", at, 1e-3) * KM, "e": num(d, "e", at, 0.0, MAX_ORBIT_E), "i": angle(d, "i", at), "node": angle(d, "node", at), "peri": angle(d, "peri", at), "m0": angle(d, "m0", at),
		"period_ms": num(d, "periodMs", at, 1.0), "node_ms": num(d, "nodePeriodMs", at, -INF, INF, 0.0), "apsis_ms": num(d, "apsisPeriodMs", at, -INF, INF, 0.0),
		"rotation_ms": num(d, "rotationMs", at, -INF, INF, 0.0), "rotation0": angle(d, "rotation0Deg", at, -INF, INF, 0.0), "tilt": angle(d, "axialTiltDeg", at, -360.0, 360.0, 0.0),
		"azimuth": angle(d, "axisAzimuthDeg", at, -INF, INF, 0.0), "azimuth_ms": num(d, "axisPeriodMs", at, -INF, INF, 0.0), "temp_k": num(d, "equilibriumTempK", at, 0.0, 1e5, 0.0),
		"insolation": num(d, "insolation", at, 0.0, INF, 0.0), "gravity": num(d, "gravity", at, 0.0, INF, 0.0), "habitable": d.get("habitable") == true}, true)
	if d.get("civilization") is Dictionary: # #1376: quem mora lá, só o agregado
		out.life = {"people": num(d.civilization, "population", at + ".civilization", 0.0, INF, 0.0)}
	if d.get("absoluteMagnitude") != null:
		out.magnitude = num(d, "absoluteMagnitude", at)
	var air := _dict(d.get("atmosphere"))
	if not air.is_empty():
		out.air = {"pressure": num(air, "pressure", at + ".atmosphere", 0.0, 1e9, 0.0) / KPA_PER_ATM, "colors": colors(air.get("colors"), at + ".atmosphere"), "layers": _list(air, "layers"), "gases": _list(air, "composition")}
		out.temp_k = num(air, "surfaceTempK", at + ".atmosphere", 0.0, 1e5, out.temp_k)
	var rings := _dict(d.get("rings"))
	if not rings.is_empty():
		out.rings = {"inner": num(rings, "innerKm", at + ".rings", 1e-3) * KM, "outer": num(rings, "outerKm", at + ".rings", 1e-3) * KM,
			"opacity": num(rings, "opacity", at + ".rings", 0.0, 1.0, 0.8), "colors": colors([rings.color] if rings.get("color") is String else [], at + ".rings")}
	if failed > before:
		return {}
	out.icy = Tones.icy(out)
	out.colors = Tones.of(out)
	return out


## Força 0..1 de um acontecimento, para o desenho. Cada tipo do motor tem a sua `magnitude`: nT na tempestade solar, meteoros por hora na
## chuva, Mt de TNT no impacto, magnitude aparente (menor = mais brilhante) no cometa e na supernova.
static func strength(kind: String, magnitude: float) -> float:
	match kind:
		"solarStorm":
			return clampf(inverse_lerp(log(100.0), log(1800.0), log(maxf(magnitude, 1.0))), 0.1, 1.0)
		"meteorShower":
			return clampf(sqrt(maxf(magnitude, 0.0) / 150.0), 0.1, 1.0)
		"impact":
			return clampf((log(maxf(magnitude, 1e-3)) / log(10.0) + 2.0) / 8.0, 0.05, 1.0)
		"comet", "supernova":
			return clampf((NAKED_EYE - magnitude) / 12.0, 0.0, 1.0)
	return 1.0


## Acontecimentos. `at` (só com `data.pos`) sai em metros a partir da casa, nos eixos da galáxia; `radiant` é a direção de onde vêm os
## meteoros, na eclíptica.
func events(body: Variant, home_ly := PackedFloat64Array([0.0, 0.0, 0.0])) -> Array:
	var out: Array = []
	for raw in _list(body, "events").slice(0, 256):
		var d := _dict(raw)
		var where := "/cosmos/events[%d]" % out.size()
		var before := failed
		var e := {"id": text(d, "id", where), "kind": text(d, "kind", where), "body": text(d, "bodyId", where, false), "start_ms": num(d, "startMs", where), "end_ms": num(d, "endMs", where),
			"lat": angle(d, "lat", where, -90.0, 90.0, 0.0), "lon": angle(d, "lon", where, -360.0, 360.0, 0.0), "placed": d.get("lat") != null and d.get("lon") != null, "magnitude": num(d, "magnitude", where, -INF, INF, 0.0), "data": _dict(d.get("data"))}
		e.merge(_event_data(e, where + ".data", home_ly))
		if failed == before:
			out.append(e)
	return out


func _event_data(e: Dictionary, where: String, home_ly: PackedFloat64Array) -> Dictionary:
	var d: Dictionary = e.data
	var at := PackedFloat64Array()
	if d.get("pos") != null:
		var p := point(d, "pos", where)
		if not p.is_empty():
			at = turned(PackedFloat64Array([p[0] - home_ly[0], p[1] - home_ly[1], p[2] - home_ly[2]]), M.LIGHT_YEAR)
	var radiant := Vector3.ZERO
	if d.get("radiant") != null:
		var r := point(d, "radiant", where)
		if not r.is_empty():
			radiant = M.to3(turned(r, 1.0)).normalized()
	return {"type": text(d, "type", where, false), "name": text(d, "name", where, false), "source": text(d, "sourceId", where, false), "strength": strength(e.kind, e.magnitude), "at": at, "radiant": radiant,
		"warning_ms": num(d, "warningMs", where, -INF, INF, e.start_ms), "crater_m": num(d, "craterKm", where, 0.0, 1e5, 0.0) * KM, "aurora_lat": angle(d, "auroraLatDeg", where, -90.0, 90.0, 60.0)}


func universes(body: Variant) -> Array:
	var out: Array = []
	for raw in _list(body, "universes").slice(0, MAX_UNIVERSES):
		var d := _dict(raw)
		var where := "/multiverse/universes[%d]" % out.size()
		var before := failed
		var kind := text(d, "kind", where)
		if kind != "" and not kind in ["branch", "foreign"]:
			fail(where, "kind", "desconhecido (%s)" % kind)
		var u := {"id": text(d, "id", where), "cosmos": text(d, "cosmosId", where, false), "parent": text(d, "parentId", where, false), "kind": kind, "name": text(d, "name", where, false), "diverge_ms": num(d, "divergeMs", where, -INF, INF, 0.0),
			"now_ms": num(d, "nowMs", where, -INF, INF, 0.0), "seed": seed_of(d, where) if d.get("seed") != null else 0, "current": d.get("isCurrent") == true, "packs": _list(d, "packIds"), "anchors": num(d, "anchors", where, -INF, INF, 0.0) if not d.get("anchors") is Array else float(d.anchors.size()),
			"stability": num(d, "stability", where, 0.0, 1.0, 1.0), "position": point(d, "position", where)}
		if failed == before:
			out.append(u)
	return out


## Só as que ainda acontecem: a lista do motor guarda também as encerradas (`stage` "ended", com `endedMs`), e o outro planeta não fica
## no céu depois do fim.
func incursions(body: Variant) -> Array:
	var out: Array = []
	var live := _list(body, "incursions").filter(func(raw: Variant) -> bool: return _dict(raw).get("stage") != "ended" and _dict(raw).get("endedMs") == null)
	for raw in live.slice(0, 32):
		var d := _dict(raw)
		var where := "/multiverse/incursions[%d]" % out.size()
		var before := failed
		var pair: Variant = d.get("universes")
		if not (pair is Array and pair.size() == 2):
			fail(where, "universes", "não são dois")
			continue
		var i := {"id": text(d, "id", where), "a": str(pair[0]), "b": str(pair[1]), "cause": text(d, "causeId", where, false), "stage": text(d, "stage", where, false), "progress": num(d, "progress", where, 0.0, 1.0, 0.0),
			"contact": [], "start_ms": num(d, "startMs", where, -INF, INF, 0.0), "deadline_ms": num(d, "deadlineMs", where, -INF, INF, 0.0)}
		for c in _list(d, "contact").slice(0, 32):
			if c is Dictionary and c.has("lat") and c.has("lon"):
				i.contact.append({"lat": angle(c, "lat", where + ".contact", -90.0, 90.0), "lon": angle(c, "lon", where + ".contact", -360.0, 360.0)})
		if failed == before:
			out.append(i)
	return out


## Grade do planeta pronta para `cosmos_textures.surface_images`: km, °C, 0..1. Roda fora do quadro (só bytes).
func surface(body: Variant, where: String) -> Dictionary:
	var d := _dict(body)
	var w := int(num(d, "w", where, 4, 8192)) if d.has("w") else 0
	var h := int(num(d, "h", where, 2, 4096)) if d.has("h") else 0
	if w <= 0 or h <= 0 or w * h > MAX_GRID:
		fail(where, "w/h", "inválidos")
		return {}
	var n := w * h
	var height := _bytes(d, "height", n * 2, where)
	var temp := _bytes(d, "temperature", n * 2, where)
	var rain := _bytes(d, "rain", n * 2, where)
	var water := _bytes(d, "water", n, where)
	if height.is_empty() or temp.is_empty() or rain.is_empty() or water.is_empty():
		return {}
	var out := {"w": w, "h": h, "version": str(d.get("version", ""))}
	var ha := PackedFloat32Array()
	var ta := PackedFloat32Array()
	var ra := PackedFloat32Array()
	var wa := PackedFloat32Array()
	for a in [ha, ta, ra, wa]:
		a.resize(n)
	for i in n:
		ha[i] = height.decode_s16(i * 2) * 0.001
		ta[i] = temp.decode_s16(i * 2) * 0.1
		ra[i] = rain.decode_u16(i * 2) / 2600.0
		wa[i] = 1.0 if water[i] > 0 else 0.0
	out.merge({"height": ha, "temp": ta, "rain": ra, "water": wa})
	return out


func _bytes(d: Dictionary, field: String, size: int, where: String) -> PackedByteArray:
	var raw: Variant = d.get(field)
	if not raw is String:
		fail(where, field, "ausente")
		return PackedByteArray()
	var bytes := Marshalls.base64_to_raw(raw)
	if bytes.size() != size:
		fail(where, field, "tem %d bytes (esperado %d)" % [bytes.size(), size])
		return PackedByteArray()
	return bytes


## Nuvem, vento (cm/s na rota, m/s aqui) e tempestades. Cada parte vale por si: a que vier ruim é dita em `errors` e sai, sem levar as outras.
func weather(body: Variant, where: String) -> Dictionary:
	var d := _dict(body)
	var storms := _storms(d, where)
	var w := int(num(d, "w", where, 2, 1024)) if d.has("w") else 0
	var h := int(num(d, "h", where, 2, 512)) if d.has("h") else 0
	if w <= 0 or h <= 0:
		fail(where, "w/h", "inválidos")
		w = 0
		h = 0
	var n := w * h
	var cloud := _bytes(d, "cloud", n, where) if n > 0 else PackedByteArray()
	var east := _bytes(d, "windEast", n * 2, where) if n > 0 else PackedByteArray()
	var north := _bytes(d, "windNorth", n * 2, where) if n > 0 else PackedByteArray()
	if cloud.is_empty() and storms.is_empty():
		return {}
	var blows := not east.is_empty() and not north.is_empty()
	var ca := PackedFloat32Array()
	var ea := PackedFloat32Array()
	var na := PackedFloat32Array()
	for i in cloud.size():
		ca.append(cloud[i] / 255.0)
		ea.append(east.decode_s16(i * 2) * 0.01 if blows else 0.0)
		na.append(north.decode_s16(i * 2) * 0.01 if blows else 0.0)
	return {"w": w, "h": h, "cloud": ca, "east": ea, "north": na, "storms": storms}


## As mais importantes primeiro (furacão, tempestade tropical, depressão, ciclone; no tipo, a mais forte), até onde o desenho vai.
func _storms(d: Dictionary, where: String) -> Array:
	var out: Array = []
	for raw in _list(d, "storms").slice(0, 256):
		var s := _dict(raw)
		var at := "%s.storms[%d]" % [where, out.size()]
		var before := failed
		var storm := {"id": text(s, "id", at), "kind": text(s, "kind", at), "lat": angle(s, "lat", at, -90.0, 90.0), "lon": angle(s, "lon", at, -360.0, 360.0),
			"radius_km": num(s, "radiusKm", at, 1.0, 20000.0), "intensity": num(s, "intensity", at, 0.0, 1.0, 1.0), "heading": angle(s, "headingDeg", at, -360.0, 720.0, 0.0)}
		if storm.kind != "" and not storm.kind in STORM_KINDS:
			fail(at, "kind", "desconhecido (%s)" % storm.kind)
		if failed == before:
			storm["rank"] = STORM_KINDS.find(storm.kind)
			out.append(storm)
	out.sort_custom(func(a: Dictionary, b: Dictionary) -> bool:
		if a.rank != b.rank:
			return a.rank > b.rank
		return a.intensity > b.intensity if a.intensity != b.intensity else a.id < b.id)
	return out.slice(0, MAX_STORMS)
