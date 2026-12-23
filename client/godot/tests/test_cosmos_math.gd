extends "res://tests/test_base.gd"
## #689: a mesma conta do motor (`docs/domain/cosmos-api.md`). Os valores esperados saem da fórmula do documento, feita à parte.

const Tone := preload("res://Scenes/cosmos/cosmos_tone.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const ORBITS := {
	"lua": {"a": 384400, "e": 0.0549, "i": 5.145, "node": 125.07083, "peri": 318.22652, "m0": 134.96, "period_ms": 2360591510, "node_ms": -586995638400, "apsis_ms": 279349430400},
	"mercurio": {"a": 57909226.5, "e": 0.20563593, "i": 7.00497902, "node": 48.330766, "peri": 29.12703, "m0": 172.74636, "period_ms": 7600521600, "node_ms": 0, "apsis_ms": 0},
	"halley": {"a": 2667928426.1, "e": 0.96714, "i": 162.26, "node": 58.42, "peri": 111.33, "m0": 66.394423, "period_ms": 2376000000000.0, "node_ms": 0, "apsis_ms": 0},
}
## [corpo, instante (ms), x, y, z] em km, com z para o norte da eclíptica.
const EXPECTED := [
	["lua", 0.0, -293505.408011, -269217.264018, 35557.112104],
	["lua", 1234000000.0, 271148.935006, 247161.670596, -32710.414170],
	["lua", 987654321000.0, 380064.591707, 40196.065742, 27594.937983],
	["mercurio", 0.0, -21051868.981365, -66407350.534600, -3492524.384503],
	["mercurio", 1234000000.0, 25727453.229428, -60988124.573273, -7343488.857732],
	["mercurio", 987654321000.0, -35330926.692191, -59156458.013940, -1589594.397633],
	["halley", 0.0, -2599964588.314754, 2535985823.547821, -1133442206.176556],
	["halley", 1234000000.0, -2602522726.912259, 2540644340.678905, -1134919843.966724],
	["halley", 987654321000.0, -2720916443.620573, 4089759229.777580, -1426714507.528124],
]


func test_positions_match_the_formula_of_the_engine() -> void:
	for row in EXPECTED:
		var o: Dictionary = ORBITS[row[0]].duplicate()
		for field in ["i", "node", "peri", "m0"]:
			o[field] = deg_to_rad(o[field])
		var p := M.orbit_position(o, row[1])
		var want := M.vec(row[2], row[4], -row[3]) # z do motor para cima -> Y do cliente
		var off := M.length(M.add(p, want, -1.0)) / float(o.a)
		check(off < 1e-9, "%s em t=%s: erro de %s do semieixo" % [row[0], row[1], off])


func test_the_axis_leans_where_the_engine_says() -> void:
	var b := {"tilt": deg_to_rad(30.0), "azimuth": deg_to_rad(40.0), "azimuth_ms": 0.0}
	var axis := M.axis_basis(b, 0.0)
	var north := Vector3(sin(deg_to_rad(30.0)) * cos(deg_to_rad(40.0)), cos(deg_to_rad(30.0)), -sin(deg_to_rad(30.0)) * sin(deg_to_rad(40.0)))
	check(axis.y.distance_to(north) < 1e-6, "polo norte = (sin e cos az, sin e sin az, cos e)")
	check(axis.x.distance_to(Vector3(cos(deg_to_rad(-50.0)), 0.0, -sin(deg_to_rad(-50.0)))) < 1e-6, "o nodo do equador fica a az - 90 graus")
	check(absf(axis.determinant() - 1.0) < 1e-6, "sem espelho")


func test_latitude_and_longitude_survive_the_round_trip() -> void:
	for lat in [-1.2, 0.0, 0.7]:
		for lon in [-3.0, 0.0, 1.5]:
			var back := M.lat_lon(M.to3(M.surface_dir(lat, lon)))
			check(back.distance_to(Vector2(lat, lon)) < 1e-5, "%s, %s" % [lat, lon])
			var ground := M.ground_basis(lat, lon)
			check(ground.y.dot(M.to3(M.surface_dir(lat, lon))) > 0.99999 and absf(ground.determinant() - 1.0) < 1e-5, "o chão aponta para cima")
	check(M.ground_basis(0.3, 0.0).z.y < 0.0, "o sul do mapa desce para o sul do planeta")


func test_hot_stars_are_blue_and_cold_ones_are_red() -> void:
	var cold := M.star_color(3000.0)
	var hot := M.star_color(20000.0)
	check(cold.r > cold.b * 2.0 and hot.b > hot.r, "a cor vem da temperatura")


func test_names_that_differ_by_one_letter_are_scattered() -> void:
	var values: Array[float] = []
	for i in 40:
		values.append(M.seed01("corpo%d" % i))
	eq(values[7], M.seed01("corpo7"), "o mesmo nome dá sempre o mesmo número")
	var mean: float = values.reduce(func(a, b): return a + b) / values.size()
	check(mean > 0.35 and mean < 0.65, "a média fica no meio (%.2f)" % mean)
	var steps := 0.0
	for i in range(1, values.size()):
		steps += absf(values[i] - values[i - 1])
	check(steps / (values.size() - 1) > 0.2, "e nomes vizinhos não caem juntos (%.2f)" % (steps / (values.size() - 1)))


## A névoa em volta do mapa tem de sair na tela com a cor que o mapa mostra, apesar de cada cena ter a própria exposição.
func test_a_map_colour_keeps_its_look_in_the_view() -> void:
	var map := Environment.new()
	map.tonemap_mode = Environment.TONE_MAPPER_ACES
	for exposure in [0.6, 0.9, 1.1]:
		map.tonemap_exposure = exposure
		for color in [Color("a8bcc4"), Color("1a2440"), Color("e9a56d")]:
			var here := Tone.carried(color.srgb_to_linear(), map)
			for i in 3:
				var on_map := Tone.curve(color.srgb_to_linear()[i] * Tone.BIAS * exposure) / Tone.curve(Tone.BIAS * map.tonemap_white)
				var on_view := Tone.curve(here[i] * Tone.BIAS * Tone.EXPOSURE) / Tone.curve(Tone.BIAS * Tone.WHITE)
				check(absf(on_map - on_view) < 0.002, "%s a %.1f: %.3f no mapa, %.3f na visão" % [color, exposure, on_map, on_view])
