extends "res://tests/test_base.gd"
## #692: o som nasce do dado: cada camada é diferente, dado diferente soa diferente, a sustentação não estala na emenda e o que toca vem do
## lugar do efeito. Nenhum arquivo de som.

const Synth := preload("res://Scenes/power/power_synth.gd")
const PowerSound := preload("res://Scenes/power/power_sound.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const SAMPLE := "res://tests/fixtures/power_presentation.json"

const DEEP := {"id": "a", "wave": "sine", "baseHz": 80.0, "sweep": 0.5, "noise": 0.6, "gain": 0.7}
const SHARP := {"id": "b", "wave": "square", "baseHz": 900.0, "sweep": -1.0, "noise": 0.0, "gain": 0.7}


func _rms(data: PackedFloat32Array, from: float, to: float) -> float:
	var sum := 0.0
	var a := int(from * data.size())
	var b := int(to * data.size())
	for i in range(a, b):
		sum += data[i] * data[i]
	return sqrt(sum / maxf(b - a, 1))


## Trocas de sinal por segundo: o quanto o som é agudo.
func _brightness(data: PackedFloat32Array) -> float:
	var turns := 0
	for i in range(1, data.size()):
		if (data[i] >= 0.0) != (data[i - 1] >= 0.0):
			turns += 1
	return float(turns) * Synth.MIX_RATE / data.size()


func test_each_layer_is_its_own_sound_and_never_clips() -> void:
	for sound in [DEEP, SHARP]:
		for stage in Synth.SECONDS:
			var data := Synth.samples(sound, stage)
			eq(data.size(), int(float(Synth.SECONDS[stage]) * Synth.MIX_RATE), "%s: duração" % stage)
			var peak := 0.0
			for v in data:
				peak = maxf(peak, absf(v))
			check(peak > 0.8 and peak <= 0.87, "%s: pico %.2f" % [stage, peak])
			eq(data, Synth.samples(sound, stage), "%s: o mesmo dado dá o mesmo som" % stage)
	var charge := Synth.samples(DEEP, "charge")
	check(_rms(charge, 0.7, 0.95) > _rms(charge, 0.05, 0.3) * 1.5, "a carga cresce")
	var impact := Synth.samples(DEEP, "impact")
	check(_rms(impact, 0.0, 0.15) > _rms(impact, 0.6, 0.9) * 2.0, "o impacto bate e morre")
	check(_rms(impact, 0.8, 0.9) > 0.001, "e o eco ainda se ouve")
	var clean := DEEP.duplicate()
	clean.noise = 0.0 # sem o chiado, que é agudo por si
	check(_brightness(Synth.samples(SHARP, "loop")) > _brightness(Synth.samples(clean, "loop")) * 3.0, "o dado agudo soa agudo")


func test_the_sustain_loops_without_a_click() -> void:
	for sound in [DEEP, SHARP]:
		var data := Synth.samples(sound, "loop")
		var step := 0.0
		for i in range(1, data.size()):
			step = maxf(step, absf(data[i] - data[i - 1]))
		check(absf(data[0] - data[data.size() - 1]) <= step * 1.05, "a emenda não é maior que o maior passo do próprio som")


func test_effects_ask_for_their_layers_where_they_happen() -> void:
	var layer = PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	tree.root.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	var sound := PowerSound.new()
	sound.setup(layer)
	layer.add_child(sound)
	layer.play("orbe-brasa", {"from": Vector3(2, 1, 0), "to": Vector3(8, 1, 0), "ms": 500})
	for i in 60:
		layer.advance(1.0 / 60.0)
	var stages: Array = sound.played.map(func(p: Array) -> String: return p[1])
	check("fire" in stages and "impact" in stages, "dispara e bate (%s)" % [stages])
	for p in sound.played:
		if p[1] == "impact":
			check((p[2] as Vector3).x > 6.0, "o impacto soa onde bateu (%s)" % p[2])
	layer.play("egide", {"from": Vector3.ZERO, "loop": true})
	eq(sound._drones.filter(func(s: Array) -> bool: return s[1] != null).size(), 1, "o que dura tem voz própria")
	layer.clear()
	sound._process(0.016)
	eq(sound._drones.filter(func(s: Array) -> bool: return s[1] != null).size(), 0, "e se cala com ele")
	eq(sound.find_children("*", "AudioStreamPlayer3D", true, false).size(), PowerSound.VOICES + PowerSound.DRONES, "as vozes são fixas")
	layer.free()


## Revisão do #698, item 8: as vozes que se sustentam são das mais perto de quem ouve, e a do corpo do jogador nunca fica sem.
func test_the_sustained_voices_go_to_the_nearest_and_always_to_the_player() -> void:
	var layer = PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	tree.root.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	var ear := [Vector3.ZERO]
	layer.eye = func() -> Vector3: return ear[0]
	var sound := PowerSound.new()
	sound.setup(layer)
	layer.add_child(sound)
	var body := FakeBody.new()
	tree.root.add_child(body)
	body.position = Vector3(40, 0, 0)
	var ids: Array = []
	for i in 10: # as mais longe primeiro: pela ordem de chegada elas ficariam com as vozes
		ids.append(layer.play("egide", {"from": Vector3(30.0 - i * 3.0, 0, 0), "to": Vector3(30.0 - i * 3.0, 0, 1), "loop": true}))
	var mine: int = layer.play("egide", {"actor": body, "loop": true})
	for i in 60:
		layer.advance(1.0 / 60.0)
		sound._process(1.0 / 60.0)
	var heard := func() -> Array:
		var out: Array = sound._drones.map(func(slot: Array) -> int: return slot[1].id if slot[1] != null else 0)
		out.sort()
		return out
	eq(heard.call(), [ids[6], ids[7], ids[8], ids[9], mine], "as quatro mais perto e a do jogador")
	ear[0] = Vector3(30, 0, 0)
	for i in 60:
		layer.advance(1.0 / 60.0)
		sound._process(1.0 / 60.0)
	eq(heard.call(), [ids[0], ids[1], ids[2], ids[3], mine], "quem ouve andou: as vozes trocam de dono")
	layer.stop(ids[0])
	for i in 60:
		layer.advance(1.0 / 60.0)
		sound._process(1.0 / 60.0)
	eq(heard.call(), [ids[1], ids[2], ids[3], ids[4], mine], "a que acaba dá lugar à próxima")
	body.free()
	layer.free()


class FakeBody extends Node3D:
	var driven := true
