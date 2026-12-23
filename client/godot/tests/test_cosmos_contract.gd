extends "res://tests/test_base.gd"
## #689: o contrato com o motor de verdade. As respostas em `fixtures/cosmos_*.json` e `planet_*.json` foram gravadas do servidor (mundo com o
## Sistema Solar; #713 e #751), não escritas à mão: se um campo mudar de nome ou de unidade lá, grave de novo e veja aqui o que quebra.

const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const Data := preload("res://Scenes/cosmos/cosmos_data.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const Text := preload("res://Scenes/cosmos/cosmos_text.gd")
const Sample := preload("res://Scenes/cosmos/cosmos_sample.gd")
const Kit := preload("res://tests/cosmos_kit.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const HOME_LY := [26660.0, 10.0, 55.0]
const KINDS := ["solarStorm", "meteorShower", "comet", "impact", "supernova", "solarEclipse", "lunarEclipse", "worldEnd", "arrival"]


static func recorded(name: String) -> Dictionary:
	return JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/%s.json" % name))


## O servidor gravado, com o `/multiverse/*` ausente. O planeta atende pelo id do universo e por `home`; `old` = só por `home`.
static func engine(calls: Array = [], old := false) -> Callable:
	return func(path: String) -> Dictionary:
		calls.append(path)
		var file: String = {"/cosmos/universe": "cosmos_universe", "/cosmos/systems": "cosmos_systems", "/cosmos/systems/home": "cosmos_system", "/cosmos/events": "cosmos_events",
			"/planet/home/surface": "planet_surface", "/planet/home/weather": "planet_weather"}.get(path.get_slice("?", 0), "")
		if not old and path.begins_with("/planet/home_world/"):
			file = "planet_surface" if path.contains("/surface") else "planet_weather"
		if path.contains("fromMs=-"):
			return {"status": 400, "body": {"error": "fromMs: de 0 a 3155760000000000"}}
		return {"status": 200, "body": recorded(file)} if file != "" else {"status": 404, "body": null}


func _events() -> Array:
	var read := Read.new()
	var out := read.events(recorded("cosmos_events"), PackedFloat64Array(HOME_LY))
	eq(read.errors, [] as Array[String], "nenhum acontecimento do motor é recusado")
	return out


func _first(list: Array, kind: String, type := "") -> Dictionary:
	for e in list:
		if e.kind == kind and (type == "" or e.type == type):
			return e
	check(false, "falta %s %s na gravação" % [kind, type])
	return {}


func test_every_event_of_the_engine_is_read_and_has_a_name() -> void:
	var list := _events()
	eq(list.size(), recorded("cosmos_events").events.size(), "todos entram")
	for kind in KINDS:
		check(list.any(func(e: Dictionary) -> bool: return e.kind == kind), "a gravação tem %s" % kind)
	for e in list:
		check(Text.EVENTS.has(e.kind), "%s tem nome em português" % e.kind)
		check(e.type == "" or Text.EVENT_TYPES.has(e.type), "e o tipo %s também" % e.type)
		check(Text.event_name(e).begins_with(Text.EVENTS[e.kind]), Text.event_name(e))
	eq(Text.event_name(_first(list, "solarEclipse")), "Eclipse do sol (%s)" % Text.EVENT_TYPES[_first(list, "solarEclipse").type])


func test_the_fields_that_move_the_drawing_come_from_the_engine() -> void:
	var list := _events()
	var storm := _first(list, "solarStorm")
	check(storm.warning_ms < storm.start_ms, "a tempestade solar é avisada antes de chegar")
	check(absf(rad_to_deg(storm.aurora_lat) - 43.5) < 0.1, "e diz até onde a aurora desce (%.1f)" % rad_to_deg(storm.aurora_lat))
	check(storm.strength > 0.2 and storm.strength < 0.7, "367 nT é uma tempestade média (%.2f)" % storm.strength)
	var rock := _first(list, "impact", "surface")
	check(absf(rock.crater_m - 14400.0) < 100.0, "`craterKm` vira metros (%.0f)" % rock.crater_m)
	check(absf(rock.lat - deg_to_rad(-12.0)) < 1e-6 and absf(rock.lon - deg_to_rad(33.0)) < 1e-6, "no lugar do choque")
	var air := _first(list, "impact", "airburst")
	eq(air.crater_m, 0.0, "o que explode no ar não abre cratera")
	check(air.strength < rock.strength, "e é bem mais fraco")
	check(absf(_first(list, "meteorShower").radiant.length() - 1.0) < 1e-5, "a chuva diz de onde vem")
	var nova := _first(list, "supernova")
	check(absf(M.length(nova.at) / M.LIGHT_YEAR - 40.0) < 0.1, "a supernova fica a 40 anos-luz da casa")
	check(nova.at[1] > 0.0 and absf(nova.at[0]) < 1.0, "no rumo do norte da galáxia")
	check(nova.strength > _first(list, "comet").strength, "magnitude menor = mais brilho")


func _open(calls: Array = [], old := false) -> RefCounted:
	var d := Data.new(engine(calls, old))
	await d.open()
	await d._load_neighbours()
	await d._load_events(1.95e12)
	await d.load_planet(d.universe.body, 1.0)
	return d


func test_the_whole_view_opens_with_the_recorded_answers() -> void:
	var d = await _open()
	eq(d.errors, [] as Array[String], "nada é recusado")
	check(d.neighbours.size() > 5, "%d vizinhas" % d.neighbours.size())
	check(d.surfaces.has("home_world") and not d.surfaces["home_world"].drawn, "a superfície é a do motor, não a ilustrativa")
	check(d.weathers.has("home_world"), "com o tempo dela")
	d.close()


func test_the_planet_answers_by_its_id_or_by_home() -> void:
	var calls: Array = []
	var d = await _open(calls)
	check(calls.has("/planet/home_world/surface") and not calls.has("/planet/home/surface"), "o servidor que conhece o id responde por ele")
	d.close()
	calls.clear()
	d = await _open(calls, true)
	check(calls.any(func(c: String) -> bool: return c.begins_with("/planet/home_world/")), "pede pelo id do cosmos (%s)" % [calls])
	check(calls.has("/planet/home/surface"), "e, se o servidor não o conhece, por `home`")
	calls.clear()
	await d._load_weather("home_world", 5.0)
	eq(calls, ["/planet/home/weather?atMs=5"], "depois já sabe o nome")
	d.close()


## A erupção é na estrela, entre o aviso e a chegada; a aurora é no planeta, depois dela.
func test_the_solar_storm_shows_on_the_star_and_then_on_the_planet() -> void:
	var d = await _open()
	var v = await _view(d)
	var storm := _first(d.events, "solarStorm")
	var flying: float = lerpf(storm.warning_ms, storm.start_ms, 0.3)
	check(v.bodies.flare_of(v.model.system.star, v.model, flying) > 0.1, "a estrela solta a erupção")
	eq(v.bodies.under("solarStorm", "home_world", flying).force, 0.0, "que ainda não chegou")
	var middle: float = (storm.start_ms + storm.end_ms) * 0.5
	eq(v.bodies.flare_of(v.model.system.star, v.model, middle), 0.0)
	v.host.time_ms = middle
	Kit.put(v, 1.0, "home_world")
	var m: ShaderMaterial = v.bodies.nodes["home_world"].material_override
	check(float(m.get_shader_parameter("aurora")) > 0.45, "a aurora acende")
	check(float(m.get_shader_parameter("aurora_at")) < 0.8, "e desce do polo (%.2f)" % float(m.get_shader_parameter("aurora_at")))
	v.host.time_ms = storm.end_ms + 1.0e9
	Kit.put(v, 1.0, "home_world")
	check(absf(float(m.get_shader_parameter("aurora")) - 0.32) < 1e-3, "e volta ao normal")
	await _drop(v)


func test_impacts_leave_a_crater_only_when_the_engine_says_so() -> void:
	var d = await _open()
	var v = await _view(d)
	for type in ["surface", "airburst"]:
		var e := _first(d.events, "impact", type)
		d.events = [e]
		v.host.time_ms = e.start_ms + 1000.0
		Kit.put(v, 1.0, "home_world")
		var m: ShaderMaterial = v.bodies.nodes["home_world"].material_override
		eq(float(m.get_shader_parameter("impact_crater")), 1.0 if type == "surface" else 0.0, type)
		check(float(m.get_shader_parameter("impact_size")) > 0.0, "%s aparece" % type)
		var at: Vector4 = m.get_shader_parameter("impact_pos")
		check(Vector3(at.x, at.y, at.z).distance_to(M.to3(M.surface_dir(e.lat, e.lon))) < 1e-5, "no lugar dele")
		d.events = _events()
	await _drop(v)


## A supernova não está na lista de vizinhas: aparece mesmo assim, no lugar dela, forte no começo e fraca no fim.
func test_the_supernova_shines_where_it_is_and_fades() -> void:
	var d = await _open()
	var v = await _view(d)
	var nova := _first(d.events, "supernova")
	var seen: Array[float] = []
	for k in [0.01, 0.5, 0.95]:
		v.host.time_ms = lerpf(nova.start_ms, nova.end_ms, k)
		Kit.put(v, Scale.STARS)
		eq(float(v.heavens._stars.material_override.get_shader_parameter("burst_of")), float(v.heavens._star_count), "é uma estrela a mais no desenho")
		seen.append(float(v.heavens._stars.material_override.get_shader_parameter("burst")))
	check(seen[0] > seen[1] and seen[1] > seen[2] and seen[2] > 0.0, "apaga aos poucos (%s)" % [seen])
	var spot := M.to3(v.heavens.burst_at, 1.0 / M.LIGHT_YEAR)
	check(spot.distance_to(Model.tilted() * Vector3(0.0, 40.0, 0.0)) < 0.05, "a 40 anos-luz, na direção que o motor deu (%s)" % spot)
	v.host.time_ms = nova.start_ms + 1.0e9
	Kit.put(v, 1.0, "home_world")
	var sky: Vector4 = v.heavens._sky.material_override.get_shader_parameter("nova")
	check(sky.w > 0.5 and Vector3(sky.x, sky.y, sky.z).distance_to(v.model.galaxy_basis.transposed() * spot.normalized()) < 1e-3, "e se vê no céu do planeta (%s)" % sky)
	v.host.time_ms = nova.end_ms + 1.0
	Kit.put(v, Scale.STARS)
	eq(float(v.heavens._stars.material_override.get_shader_parameter("burst_of")), -1.0, "e some")
	await _drop(v)


func _view(d) -> Node:
	var v = Kit.View.new()
	v.setup(d, Kit.Host.new())
	tree.root.add_child(v)
	v.camera.zoom(1.0)
	check(await wait_until(func() -> bool: return v.ready_to_show and d.busy == 0), "a vista abre com as respostas do motor")
	v.set_process(false)
	d.events = _events()
	for e in d.events:
		if not e.at.is_empty():
			e.at = Data._to_ecliptic(e.at, Model.tilted())
	return v


func _drop(v: Node) -> void:
	v.data.close()
	v.queue_free()
	await tree.process_frame


func test_the_first_year_never_asks_for_a_time_before_the_world() -> void:
	var calls: Array = []
	var d := Data.new(engine(calls, old))
	await d.open()
	await d._load_events(3.6e6)
	check(d.events.size() > 0, "os acontecimentos chegam no primeiro dia do mundo (%s)" % [calls])
	d.close()


func test_wind_comes_in_centimetres_per_second() -> void:
	var raw := recorded("planet_weather")
	var read := Read.new()
	var grid := read.weather(raw, "/planet/home/weather")
	eq(read.errors, [] as Array[String], "nada é recusado")
	eq(grid.cloud.size(), 72 * 36)
	eq(grid.east.size(), 72 * 36)
	var bytes := Marshalls.base64_to_raw(raw.windEast)
	var top := 0.0
	for i in grid.east.size():
		top = maxf(top, absf(grid.east[i]))
	check(absf(grid.east[100] - bytes.decode_s16(200) / 100.0) < 1e-4, "dois bytes por célula, com sinal")
	check(top > 3.0 and top < 120.0, "em m/s, vento de planeta (%.1f)" % top)


func test_the_most_important_storms_are_the_ones_drawn() -> void:
	var raw := recorded("planet_weather")
	check(raw.storms.size() > Read.MAX_STORMS, "o motor manda mais do que cabe no desenho (%d)" % raw.storms.size())
	var storms: Array = Read.new().weather(raw, "/planet/home/weather").storms
	eq(storms.size(), Read.MAX_STORMS)
	eq(storms.slice(0, 4).map(func(s): return s.kind), ["hurricane", "tropicalStorm", "tropicalDepression", "cyclone"], "a ordem é a de importância")
	for i in range(4, storms.size()):
		check(storms[i - 1].intensity >= storms[i].intensity, "e, no mesmo tipo, a mais forte antes")


func test_each_storm_kind_reaches_the_shader_as_itself() -> void:
	var d = await _open()
	var v = await _view(d)
	Kit.put(v, 1.0, "home_world")
	var info: PackedVector4Array = v.bodies.nodes["home_world"].material_override.get_shader_parameter("storm_info")
	eq([info[0].z, info[1].z, info[2].z, info[3].z], [3.0, 2.0, 1.0, 0.0], "furacão, tempestade tropical, depressão e ciclone são quatro desenhos")
	await _drop(v)


## Um campo ruim sai sozinho, com aviso: sem vento ainda há nuvem e tempestade; sem nuvem ainda há tempestade.
func test_a_bad_field_does_not_erase_the_rest_of_the_weather() -> void:
	for field in ["windEast", "windNorth", "cloud"]:
		var raw := recorded("planet_weather")
		raw[field] = Marshalls.raw_to_base64(PackedByteArray([1, 2, 3]))
		var read := Read.new()
		var grid := read.weather(raw, "/planet/home/weather")
		check(read.errors.any(func(e: String) -> bool: return e.contains("'" + field + "'")), "o aviso cita %s (%s)" % [field, read.errors])
		eq(grid.storms.size(), Read.MAX_STORMS, "sem %s as tempestades ficam" % field)
		eq(grid.cloud.is_empty(), field == "cloud", "e a nuvem também")
	var raw := recorded("planet_weather")
	raw.storms[3].kind = "redemoinho"
	var read := Read.new()
	eq(read.weather(raw, "x").storms.size(), Read.MAX_STORMS, "uma tempestade desconhecida não leva as outras")
	check(read.errors.any(func(e: String) -> bool: return e.contains("redemoinho")), "e é dita")


## O exemplo da tela sem servidor não pode divergir do motor: mesmos campos, mesmos tipos.
func test_the_sample_speaks_like_the_engine() -> void:
	var kinds := {}
	for e in recorded("cosmos_events").events:
		kinds[e.kind + str(e.data.get("type", "")).replace("supernova", "")] = e
	for e in Sample.events(1.0e10).events + [Sample.impact(1.0e10), Sample.impact(1.0e10, true)]:
		var real: Dictionary = kinds[e.kind + str(e.data.get("type", ""))]
		for key in e:
			check(real.has(key), "%s: o motor não manda '%s'" % [e.kind, key])
		for key in e.data:
			check(real.data.has(key), "%s: o motor não manda 'data.%s'" % [e.kind, key])
		eq(e.lat == null, real.lat == null, "%s: lugar só quando o motor dá" % e.kind)
	var mine := Sample.weather()
	var real := recorded("planet_weather")
	for key in mine:
		check(real.has(key), "tempo: o motor não manda '%s'" % key)
	eq(Marshalls.base64_to_raw(mine.windEast).size(), 2 * int(mine.w) * int(mine.h), "vento em dois bytes, como lá")
	eq(Marshalls.base64_to_raw(real.windEast).size(), 2 * int(real.w) * int(real.h))


func test_the_site_comes_from_the_engine_when_it_says_so() -> void:
	var raw := recorded("cosmos_universe")
	check((await _site_of(raw)).distance_to(Vector2(deg_to_rad(45.0), 0.0)) < 1e-5, "o motor gravado diz: 45° N, 0°")
	raw.home.erase("lat")
	raw.home.erase("lon")
	eq(await _site_of(raw), Model.DEFAULT_SITE, "o servidor que não diz: a latitude de reserva")
	raw.home["lat"] = null
	raw.home["lon"] = null
	eq(await _site_of(raw), Model.DEFAULT_SITE, "nem o que manda vazio")
	raw.home["lat"] = -33.0
	raw.home["lon"] = 151.0
	var there := await _site_of(raw)
	check(there.distance_to(Vector2(deg_to_rad(-33.0), deg_to_rad(151.0))) < 1e-5, "o que diz: o lugar dele (%s)" % there)
	raw.home["lat"] = 0
	raw.home["lon"] = 0
	eq(await _site_of(raw), Vector2.ZERO, "0, 0 também é um lugar")


func _site_of(raw: Dictionary) -> Vector2:
	var d := Data.new(func(path: String) -> Dictionary:
		return {"status": 200, "body": raw} if path == "/cosmos/universe" else engine().call(path))
	await d.open()
	var model := Model.new(d)
	model.anchor(d.universe.id, d.universe.system, d.universe.body)
	d.close()
	return model.site()
