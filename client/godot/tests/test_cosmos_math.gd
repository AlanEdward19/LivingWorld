extends "res://tests/test_base.gd"
## #689: a mesma conta do motor (`docs/domain/cosmos-api.md`). Os valores esperados saem da fórmula do documento, feita à parte.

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
