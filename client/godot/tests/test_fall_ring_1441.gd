extends "res://tests/test_base.gd"
## #1441: o anel de quanto falta para se levantar: o instante é o do motor, contado no tempo de quem joga; parado, não anda; e acaba quando o corpo volta a obedecer.

const Ring := preload("res://Scenes/loose/fall_ring.gd")
const Path := preload("res://Scenes/loose/loose_path.gd")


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


func test_it_says_why_in_a_word_or_two() -> void:
	eq(Ring.word_of(_fall({"out": true})), "Desmaiou")
	eq(Ring.word_of(_fall({"cause": "derrapagem"})), "Derrapou")
	eq(Ring.word_of(_fall({"cause": "corda"})), "Tropeçou")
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
	check(not ring.visible, "de pé, some")
	for node: Node in [ring, body, camera]:
		node.free()
