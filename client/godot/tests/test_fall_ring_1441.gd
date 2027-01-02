extends "res://tests/test_base.gd"
## #1441: o anel de quanto falta para se levantar: o instante é o do motor, contado no tempo de quem joga; parado, não anda; e acaba quando o corpo volta a obedecer.

const Ring := preload("res://Scenes/loose/fall_ring.gd")
const Path := preload("res://Scenes/loose/loose_path.gd")
const People := preload("res://Scenes/loose/loose_people.gd")
const Wire := preload("res://Scenes/loose/loose_wire.gd")


func _fall(opts := {}) -> Dictionary:
	var raw := {"how": "fall", "cause": "batida", "startMs": 1000, "landMs": 1500, "upMs": 6000, "legs": []}
	raw.merge(opts, true)
	return Path.parse(raw)


func test_it_counts_in_the_seconds_the_player_feels() -> void:
	eq(Ring.reading(_fall(), 2000.0, 1.0, false).left, 4.0, "no ritmo de sempre")
	eq(Ring.reading(_fall(), 2000.0, 0.5, false).left, 8.0, "com o mundo na metade, quem joga espera o dobro")
	eq(Ring.reading(_fall(), 2000.0, 0.5, false).share, 0.2, "o anel é do tempo de mundo")


func test_it_ends_at_the_very_instant_the_engine_lets_the_body_go() -> void:
	check(not Ring.reading(_fall(), 5999.0, 1.0, false).is_empty(), "um milésimo antes ainda há anel")
	check(Ring.reading(_fall(), 6000.0, 1.0, false).is_empty(), "no instante do motor, acabou")
	check(Ring.reading(_fall({"how": "step"}), 2000.0, 1.0, false).is_empty(), "quem só freia não caiu")


## #1426: preso no gelo: o que falta encurta quando o motor diz que ele forçou.
func test_it_counts_the_ice_that_holds_the_body() -> void:
	var ice := _fall({"how": "hold", "cause": "gelo"})
	eq(Ring.reading(ice, 2000.0, 1.0, false).left, 4.0)
	eq(Ring.reading(ice, 2000.0, 1.0, false).said, "Preso no gelo: force andando")
	eq(Ring.reading(_fall({"how": "hold", "cause": "gelo", "upMs": 4000}), 2000.0, 1.0, false).left, 2.0)


func test_it_says_why_in_a_word_or_two() -> void:
	eq(Ring.word_of(_fall({"out": true})), "Desmaiou")
	eq(Ring.word_of(_fall({"cause": "derrapagem"})), "Derrapou")
	eq(Ring.word_of(_fall({"cause": "corda"})), "Tropeçou")
	eq(Ring.word_of(_fall({"cause": "disparo", "said": "Levou gelo"})), "Levou gelo", "#1426: o que o atingiu, do dado")
	eq(Ring.word_of(_fall({"cause": "disparo"})), "Foi atingido", "tipo sem dado")
	eq(Ring.word_of(_fall({"out": true, "said": "Levou gelo"})), "Desmaiou")
	eq(Ring.word_of(_fall({"cause": "novidade"})), "Caiu", "causa que o cliente não conhece")
	eq([Ring.left_text(44.2), Ring.left_text(0.84)], ["45", "0,8"])


func test_paused_it_says_so_and_does_not_count() -> void:
	var ring := Ring.new()
	var camera := Camera3D.new()
	var body := Node3D.new()
	tree.root.add_child(camera)
	tree.root.add_child(body)
	tree.root.add_child(ring)
	camera.position = Vector3(0, 1, 5)
	camera.make_current()
	ring.now_ms = func() -> float: return 2000.0
	var was: Callable = Ring.Clock.halted
	Ring.Clock.halted = func() -> bool: return true
	ring.follow(body, _fall())
	ring._process(0.1)
	check(ring.visible, "à vista")
	check(ring.said.ends_with("pausado"), ring.said)
	Ring.Clock.halted = was
	ring.now_ms = func() -> float: return 6000.0
	ring._process(0.1)
	check(not ring.visible and not ring.is_processing(), "de pé, some e para de contar")
	for node: Node in [ring, body, camera]:
		node.free()


class Fallen:
	extends Node3D
	var driven := true


func test_it_leaves_with_the_body_the_player_left_or_that_died() -> void:
	var ring := Ring.new()
	var mine := Fallen.new()
	var other := Fallen.new()
	for node: Node in [mine, other, ring]:
		tree.root.add_child(node)
	ring.now_ms = func() -> float: return 2000.0
	var people := People.new()
	people.ring = ring
	people.fell = func(actor, path: Dictionary) -> void: Wire._ring(null, people, actor, path)
	people._tell_fall(mine, _fall())
	check(ring.is_processing(), "caiu: conta")
	people._tell_fall(other, {})
	check(ring.actor == mine, "outro que se levanta não apaga o meu")
	mine.driven = false # o app solta o corpo antes de o esquecer
	people._tell_fall(mine, {})
	check(ring.actor == null and not ring.is_processing(), "trocou de corpo: o anel sai")
	mine.driven = true
	ring.follow(mine, _fall())
	mine.driven = false
	ring._process(0.1)
	check(ring.actor == null and not ring.visible, "nem que ninguém avise")
	for node: Node in [ring, mine, other]:
		node.free()
