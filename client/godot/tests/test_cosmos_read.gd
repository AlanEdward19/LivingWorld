extends "res://tests/test_base.gd"
## #689: a borda. Dado bom vira metros e radianos; dado ruim sai da tela com um erro que diz a rota e o campo, sem derrubar o resto.

const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const Data := preload("res://Scenes/cosmos/cosmos_data.gd")
const Sample := preload("res://Scenes/cosmos/cosmos_sample.gd")
const Tones := preload("res://Scenes/cosmos/cosmos_tones.gd")
const Kit := preload("res://tests/cosmos_kit.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")


func _says(read, route: String, field: String) -> void:
	check(read.errors.any(func(e: String) -> bool: return e.contains(route) and e.contains("'" + field + "'")), "o erro cita %s e '%s' (%s)" % [route, field, read.errors])


func test_the_sample_is_valid_in_every_route() -> void:
	var d = Kit.data()
	await d.open()
	await d._load_neighbours()
	await d._load_multiverse()
	await d._load_events(1.0e10)
	for s in d.neighbours.slice(0, 40):
		await d.system(s.id)
	eq(d.errors, [] as Array[String], "o exemplo segue o contrato")
	check(d.neighbours.size() > 100 and d.universes.size() == 7 and d.events.size() == 4 and d.incursions.size() == 1, "e tudo foi lido")
	eq(d.missing.size(), 0)


func test_units_become_metres_radians_and_atmospheres() -> void:
	var read := Read.new()
	var s := read.system(Sample.system("home"))
	var home: Dictionary = s.bodies["home_p3"]
	check(absf(home.a / M.AU - 1.0) < 1e-9, "km -> m")
	check(absf(home.tilt - 0.4091) < 1e-6, "graus -> rad")
	check(absf(home.air.pressure - 1.0) < 1e-6, "kPa -> atm")
	eq(home.parent, s.star, "sem pai na rota = gira em volta da estrela")
	eq(s.bodies["home_p3_moon"].parent, "home_p3")
	check(absf(s.bodies[s.star].radius / M.SUN_RADIUS - 1.0) < 1e-9, "raios solares -> m")


## z da rota é o norte da galáxia; a posição é medida a partir da casa.
func test_star_positions_come_from_the_home_with_north_up() -> void:
	var read := Read.new()
	var row := {"id": "x", "pos": [101.0, 52.0, 13.0], "class": "G", "tempK": 5800, "radius": 1.0, "luminosity": 1.0, "kind": "star"}
	var list := read.systems({"systems": [row]}, PackedFloat64Array([100.0, 50.0, 10.0]))
	var p: PackedFloat64Array = list[0].pos
	check(M.length(M.add(p, M.vec(1.0, 3.0, -2.0), -M.LIGHT_YEAR)) < 1e3, "(1, 2, 3) anos-luz -> (1, 3, -2)")


func test_bad_fields_are_named_and_left_out() -> void:
	var read := Read.new()
	var raw := Sample.system("home").duplicate(true)
	raw.bodies[0].radiusKm = "grande"
	raw.bodies[1].e = 1.7
	raw.bodies[4].kind = "queijo"
	raw.bodies[6].parentId = "ninguem"
	var out := read.system(raw)
	_says(read, "home_p1", "radiusKm")
	_says(read, "home_p2", "e")
	_says(read, "home_p4", "kind")
	_says(read, "home_p5", "parentId")
	check(out.bodies.has("home_p3") and out.bodies.has("home_p6"), "os corpos bons continuam")
	check(not out.bodies.has("home_p1") and not out.bodies.has("home_p5") and not out.bodies.has("home_p5_m1"), "os ruins e as luas deles saem")
	read = Read.new()
	var u := Sample.universe()
	u.galaxy.erase("radiusLy")
	eq(read.universe(u), {}, "universo sem o tamanho da galáxia não abre")
	_says(read, "/cosmos/universe", "radiusLy")


func test_garbage_never_breaks_the_reader() -> void:
	for junk in [null, 3, "x", [], {}, {"systems": 4, "bodies": "x", "events": {}, "universes": [1, null], "w": -3, "h": 0}, [null, 7, {"id": null}]]:
		var read := Read.new()
		eq(read.universe(junk), {})
		eq(read.system(junk), {})
		eq(read.systems(junk, M.vec(0.0, 0.0, 0.0)), [])
		eq(read.surface(junk, "/planet/x/surface"), {})
		eq(read.weather(junk, "/planet/x/weather"), {})
		read.universes(junk)
		read.events(junk)
		read.incursions(junk)


## O motor lista também as incursões encerradas: elas não põem planeta no céu nem tomam o lugar da que está em curso.
func test_an_ended_incursion_is_over() -> void:
	var read := Read.new()
	var one := {"universes": ["u-0", "u-5"], "causeId": "ordem", "progress": 1, "startMs": 1, "deadlineMs": 2}
	var all: Array = range(40).map(func(n: int) -> Dictionary: return one.merged({"id": "velha-%d" % n, "stage": "ended", "endedMs": 2}))
	all.append(one.merged({"id": "sem-data", "stage": "ended", "endedMs": null}))
	all.append(one.merged({"id": "agora", "stage": "contact", "endedMs": null}))
	eq(read.incursions(all).map(func(i: Dictionary) -> String: return i.id), ["agora"])


func test_a_truncated_grid_is_refused_with_its_field() -> void:
	var read := Read.new()
	var raw := Sample.surface(16, 8)
	raw.height = String(raw.height).left(40)
	eq(read.surface(raw, "/planet/x/surface"), {}, "grade pela metade não vira relevo")
	_says(read, "/planet/x/surface", "height")


func test_ground_colours_come_from_what_the_body_is() -> void:
	var read := Read.new()
	var s := read.system(Sample.system("home"))
	check(s.bodies["home_p5_m2"].icy, "frio e leve: gelo")
	check(not s.bodies["home_p1"].icy and not s.bodies["home_p3"].icy, "rocha quente não é gelo")
	var red: Color = s.bodies["home_p4"].colors[0]
	check(red.r > red.b * 2.0, "ar fino e avermelhado tinge o chão de poeira")
	eq(Tones.of(s.bodies["home_p1"]), s.bodies["home_p1"].colors, "sempre a mesma cor")


## O universo aberto tem um nome no cosmos e outro no multiverso: `isCurrent` diz que é o mesmo.
func test_the_open_universe_has_one_name_only() -> void:
	var d = Kit.data()
	await d.open()
	await d._load_multiverse()
	check(d.universes.any(func(u): return u.id == d.universe.id), "o universo aberto está na lista com o nome do cosmos")
	check(d.universes.filter(func(u): return u.parent == d.universe.id).size() == 2, "e os ramos dele apontam para ele")
	eq(d.incursions[0].a, d.universe.id, "a incursão também")


## O contrato manda a semente em texto (64 bits não cabem no número do JSON); em número segue valendo.
func test_the_seed_is_read_as_text_and_as_number() -> void:
	var read := Read.new()
	eq(read.seed_of({"seed": "688"}, "t"), read.seed_of({"seed": 688.0}, "t"), "o mesmo valor nos dois jeitos")
	check(read.seed_of({"seed": "18446744073709551615"}, "t") != read.seed_of({"seed": "18446744073709551614"}, "t"), "vizinhas de 64 bits não se confundem")
	check(read.errors.is_empty(), "sem erro")
	for bad in ["", "-3", "12a", "1.5", "999999999999999999999"]:
		read.seed_of({"seed": bad}, "/cosmos/universe")
		check(read.errors.back().contains("/cosmos/universe") and read.errors.back().contains("'seed'"), "'%s' é recusada com o campo" % bad)
	eq(read.failed, 5)


func test_the_sky_tells_the_open_universe_only_when_it_is_the_only_one() -> void:
	for branches in [1, 2]:
		var d = Data.new(func(path: String) -> Dictionary:
			var body: Variant = Kit.answer(path, []).body
			if path == "/multiverse/universes":
				body = body.duplicate(true)
				body.universes = body.universes.slice(0, branches) + body.universes.slice(4)
				for u in body.universes:
					u.erase("isCurrent")
			return {"status": 200, "body": body})
		await d.open()
		await d._load_multiverse()
		eq(d.universes.filter(func(u): return u.id == d.universe.id).size(), 1 if branches == 1 else 0, "com %d no mesmo céu" % branches)
