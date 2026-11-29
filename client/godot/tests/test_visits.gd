extends "res://tests/test_base.gd"
## #272 (rodada 10): vizinhos que visitam e a casa que cresce. O cliente só mostra o que o motor diz: o visitante à porta é a primeira linha da roda (receber, mandar embora), a porta de
## outra casa oferece a campainha em vez de entrar, o aviso da campainha toca um som discreto e o anexo da ampliação sai no verbo do motor.

const PlayerHud := preload("res://Scenes/player_hud.gd")
const Synth := preload("res://Scenes/feedback_synth.gd")
const Feedback := preload("res://Scenes/feedback.gd")

const VISIT_OFFER := {"kind": "visit", "id": 6, "label": "Dona Lúcia", "verbs": ["receive", "send"], "x": 9, "y": 11, "resources": [],
	"uses": [{"id": "receive", "name": "Receber Dona Lúcia", "minutes": 0, "busy": false}, {"id": "send", "name": "Mandar Dona Lúcia embora", "minutes": 0, "busy": false}]}
const RING_OFFER := {"kind": "door", "id": 8, "label": "", "verbs": ["ring"], "x": 20, "y": 18, "resources": [],
	"uses": [{"id": "ring", "name": "Tocar a campainha", "minutes": 0, "busy": false}]}
const DOOR_OFFER := {"kind": "door", "id": 4, "label": "", "verbs": ["enter"], "x": 8, "y": 10, "resources": []}


func test_the_visitor_at_the_door_and_the_bell_come_as_lines_with_the_text_of_the_data() -> void:
	var entries := PlayerHud.menu_entries([VISIT_OFFER, RING_OFFER, DOOR_OFFER])
	var texts: Array = entries.map(func(e): return String(e.text))
	eq(texts, ["Receber Dona Lúcia", "Mandar Dona Lúcia embora", "Tocar a campainha", "Porta: Entrar"], "o texto do dado vale; a porta própria segue como era")
	eq(String(entries[0].verb), "receive", "o verbo é o do motor")
	eq(int(entries[0].id), 6, "o id é o do visitante")
	eq(String(entries[2].kind), "door", "a campainha é um verbo da porta")


func test_the_doorbell_notice_adds_the_hint_rings_a_bell_and_is_not_repeated() -> void:
	var hud := PlayerHud.new()
	hud.npc_id = 0
	var said: Array = []
	var bells: Array = []
	hud.warning.connect(func(text): said.append(text))
	hud.doorbell_rang.connect(func(): bells.append(true))
	hud._note_career({"notices": [], "stopKinds": ["doorbell"]}) # a primeira leitura aprende sem repetir o passado
	hud._note_career({"notices": [{"id": 5, "kind": "doorbell", "text": "Campainha: Dona Lúcia está à porta", "amount": 0, "ms": 1}], "stopKinds": ["doorbell"]})
	eq(said.size(), 1, "um aviso")
	check(String(said[0]).begins_with("Campainha: Dona Lúcia está à porta"), "a frase é do motor: %s" % said[0])
	check(String(said[0]).ends_with("E: Atender a porta"), "diz como atender")
	eq(bells.size(), 1, "a campainha toca uma vez")
	hud._note_career({"notices": [{"id": 5, "kind": "doorbell", "text": "Campainha: Dona Lúcia está à porta", "amount": 0, "ms": 1}], "stopKinds": ["doorbell"]})
	eq(bells.size(), 1, "o mesmo aviso não toca de novo")
	hud.free()


func test_the_bell_is_a_soft_two_note_sound_that_fades_and_the_feedback_plays_it() -> void:
	var samples := Synth.samples("bell")
	check(samples.size() > Synth.MIX_RATE / 2, "dura mais de meio segundo")
	var peak := 0.0
	for value in samples:
		peak = maxf(peak, absf(value))
	check(peak > 0.05 and peak < 0.45, "discreta: pico %f" % peak)
	var tail := 0.0
	for i in range(samples.size() - 400, samples.size()):
		tail = maxf(tail, absf(samples[i]))
	check(tail < 0.02, "termina em silêncio: %f" % tail)
	check(Synth.KINDS.has("bell"), "está na lista de sons")
	var fb := Feedback.new()
	tree.root.add_child(fb)
	fb.on_doorbell()
	check(fb.played.has("bell"), "o retorno toca a campainha perto do corpo")
	fb.queue_free()
