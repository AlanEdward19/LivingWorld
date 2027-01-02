extends "res://tests/test_base.gd"
## #1369: os cacos no chão, a fraqueza na tela e no corpo, e o aviso da vida dupla.

const Stones := preload("res://Scenes/render/stone_layer.gd")
const WeakView := preload("res://Scenes/power/weak_view.gd")
const SecretView := preload("res://Scenes/secret_view.gd")
const Poses := preload("res://Scenes/power/power_poses.gd")
const Parse := preload("res://Store/observable_parse.gd")

const RAW := {"stones": [{"type": "verde", "colors": ["ffffff", "00ff00", "88ff88"], "sizeM": 1.2, "light": 2.0, "feel": "pain", "at": [[4, 5, 6.0]]},
	{"type": "rubra", "colors": ["ffffff", "ff0000", "ff8888"], "feel": "euphoria"}, {"type": "torta", "colors": ["ffffff"]}]}


func test_stones_come_from_the_engine_with_place_and_colour() -> void:
	var kinds := Stones.parse(RAW)
	eq(kinds.keys(), ["verde", "rubra"])
	eq(kinds.verde.at, [[4, 5, 6.0]])
	eq(kinds.verde.body, Color("00ff00"))
	check(Stones.parse(null).is_empty())
	var mesh := Stones.cluster(1.0, 7)
	check(mesh.get_aabb().size.y > 0.8 and mesh.get_aabb().size.y < 1.4, str(mesh.get_aabb()))


func test_only_what_takes_strength_bends_the_body() -> void:
	Stones.kinds = Stones.parse(RAW)
	eq(WeakView.slumps({"type": "verde", "strength": 80}), 0.8)
	eq(WeakView.slumps({"type": "verde", "strength": 10}), 0.0)
	eq(WeakView.slumps({"type": "rubra", "strength": 100}), 0.0)
	eq(WeakView.slumps({}), 0.0)
	Stones.kinds = {}
	var weak := Poses.target("weak", 0.4, 1.0, 0.0)
	check(weak.hip.y < Poses.target("hover", 0.4, 1.0, 0.0).hip.y, "os joelhos cedem")
	check(weak.body.x > 0.5, "o tronco cai para a frente")


func test_what_is_not_a_stone_has_the_colour_of_the_element() -> void:
	Stones.kinds = Stones.parse(RAW)
	eq(WeakView.kind_of({"type": "frio", "strength": 60, "color": "9fe3ff"}).light, Color("9fe3ff"))
	eq(WeakView.kind_of({"type": "verde", "strength": 60, "color": "ffffff"}), Stones.kinds.verde)
	check(WeakView.kind_of({"type": "outro", "strength": 60, "color": null}).is_empty())
	Stones.kinds = {}


func test_the_engine_says_who_is_weak_and_who_is_masked() -> void:
	eq(Parse.power({"manifested": true, "weak": {"type": "verde", "strength": 55}}).weak.strength, 55)
	check(Parse.power({"manifested": true}).weak.is_empty())


func test_the_secret_line_and_the_news() -> void:
	var secret := {"persona": "o Vulto", "masked": false, "watchers": 2, "nearest": "Ana", "known": [{"id": 3, "name": "Ana", "percent": 40, "keeps": true}, {"id": 5, "name": "Beto", "percent": 100, "keeps": false}]}
	eq(SecretView.status(secret)[0], "Cara limpa · 2 pessoas olhando (Ana)")
	secret.masked = true
	secret.watchers = 0
	eq(SecretView.status(secret)[0], "O Vulto · ninguém olhando")
	eq(SecretView.headlines({}, secret), ["Ana está desconfiando de você (40%)", "Beto descobriu seu segredo e pode contar"])
	eq(SecretView.headlines({3: 40, 5: 100}, secret), [])


func test_the_double_life_is_chosen_with_the_person() -> void:
	var row := preload("res://Scenes/persona_row.gd").new()
	eq(row.value(), {})
	row.side.select(2)
	eq(row.value(), {"side": "outlaw"})
	row.called.text = " Corvo "
	eq(row.value(), {"side": "outlaw", "name": "Corvo"})
	row.free()
