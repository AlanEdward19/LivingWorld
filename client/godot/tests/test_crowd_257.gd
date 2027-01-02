extends "res://tests/test_base.gd"
## #257: a rua cheia: o teto de desenho dá a vez aos mais perto, ninguém que é pessoa inteira sai por causa dele, e o carro de passagem só existe enquanto anda.

const CrowdCap := preload("res://Scenes/render/crowd_cap.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const CarBook := preload("res://Store/car_book.gd")


func _walker(x: int) -> Dictionary:
	return {"cell": Vector2i(x, 0), "background": true, "route": [Vector2i(x, 0), Vector2i(x + 10, 0)], "departed": 1.0, "arrival": 2.0}


func test_the_cap_draws_the_nearest_and_never_hides_full_people() -> void:
	var before := Levels.of("crowd")
	Levels.put("crowd", 0)
	var cap := CrowdCap.new()
	var people := {}
	for i in 40:
		people[i] = _walker(i * 20)
	people[99] = {"cell": Vector2i(900, 0)}
	var turn := cap.choose(people, 1.0, Vector3.ZERO, 1.0)
	check(turn[0].size() == CrowdCap.MOST[0], "entram só os que o teto deixa")
	check(turn[0].has(0) and not turn[0].has(39) and not turn[0].has(99), "os mais perto têm a vez, e quem é pessoa inteira não passa por aqui")
	for id in turn[0]:
		cap.took(id, people[id])
	check(not cap.admits(39, people[39]), "sem lugar, espera")
	check(cap.admits(99, people[99]), "pessoa inteira sempre entra")
	turn = cap.choose(people, 1.0, Vector3(780, 0, 0), 1.0)
	check(turn[0].has(39) and turn[1].has(0), "a câmera andou: a vez passa aos de lá")
	check(CrowdCap.spot(people[0], 2.0) == Vector2(10, 0), "o lugar sai da rota e do relógio")
	Levels.put("crowd", before)


func test_a_passing_car_exists_only_while_it_drives() -> void:
	var hour := 3600000
	var car := CarBook.parse({"id": -5, "location": {"x": 0, "y": 0}, "headX": 1, "headY": 0, "color": "ffffff", "sizeM": [4.2, 1.8, 1.5], "passing": true,
		"trip": {"driver": 5, "outMs": hour, "homeMs": 30 * hour, "cellMs": 1000, "off": true, "route": range(20).map(func(x): return {"x": x, "y": 0}), "line": range(20).map(func(x): return {"x": x, "y": 1})}})
	check(CarBook.at(car, 0.999).away, "antes de entrar na cidade, não se vê")
	var mid := CarBook.at(car, 1.0 + 10.0 / 3600.0)
	check(mid.moving and not mid.away and absf(mid.at.x - 5.0) < 0.1, "no meio da rua, anda")
	check(CarBook.at(car, 1.0 + 60.0 / 3600.0).away, "saiu pela outra ponta")
