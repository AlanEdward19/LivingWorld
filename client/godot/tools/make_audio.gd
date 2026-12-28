extends SceneTree
## #540: os sons de ambiente e as músicas do jogo, TUDO síntese e composição próprias (nenhum material de terceiros): este script os
## calcula e grava em `res://audio/*.res` (AudioStreamWAV comprimido em QOA, sem passo de importação). Mesma semente, mesmo arquivo.
## Rodar: `bash scripts/make-audio.sh [nome...]`; com LW_WAV_DIR, grava também um .wav de cada um para ouvir e medir.
## Fica fora do jogo exportado (`tools/*` em `export_presets.cfg`). As músicas estão em `make_audio_music.gd`.

const Music := preload("res://tools/make_audio_music.gd")
const RATE := 22050
const OUT := "res://audio/"

## nome -> [segundos, laço, RMS alvo em dBFS]
const SOUNDS := {
	"wind": [12.0, true, -22.0], "rain": [10.0, true, -22.0], "rain_roof": [10.0, true, -23.0], "stream": [10.0, true, -24.0],
	"crickets": [8.0, true, -27.0], "murmur": [12.0, true, -25.0],
	"bird_1": [1.6, false, -24.0], "bird_2": [2.2, false, -24.0], "bird_3": [2.6, false, -24.0], "owl": [4.6, false, -24.0],
	"thunder_near": [6.5, false, -17.0], "thunder_far": [7.5, false, -21.0], "rift": [12.0, true, -18.0],
	"skyfall_near": [8.0, false, -16.0], "skyfall_far": [9.0, false, -20.0],
	"fire_roar": [9.0, true, -19.0], "fire_crackle": [11.0, true, -24.0],
}

var _rng := RandomNumberGenerator.new()


func _init() -> void:
	var asked := OS.get_cmdline_user_args()
	var names: Array = (SOUNDS.keys() + Music.TRACKS.keys()).filter(func(n): return asked.is_empty() or n in asked)
	DirAccess.make_dir_recursive_absolute(OUT)
	var group := WorkerThreadPool.add_group_task(func(i: int) -> void: make(names[i]), names.size(), 4, true)
	WorkerThreadPool.wait_for_group_task_completion(group)
	quit()


static func make(name: String) -> void:
	var stereo: bool = Music.TRACKS.has(name)
	var rng := RandomNumberGenerator.new()
	rng.seed = 540 + name.hash() % 100000
	var channels: Array = Music.render(name, RATE, rng) if stereo else [_render(name, rng)]
	var spec: Array = [0.0, false, Music.LEVEL] if stereo else SOUNDS[name]
	_level(channels, spec[2])
	var bytes := _wav(channels)
	if OS.has_environment("LW_WAV_DIR"):
		FileAccess.open(OS.get_environment("LW_WAV_DIR").path_join(name + ".wav"), FileAccess.WRITE).store_buffer(bytes)
	var stream := AudioStreamWAV.load_from_buffer(bytes, {"compress/mode": 2}) # 2 = QOA: 3,2 bits por amostra
	if spec[1]:
		stream.loop_mode = AudioStreamWAV.LOOP_FORWARD
		stream.loop_begin = 0
		stream.loop_end = (channels[0] as PackedFloat32Array).size()
	var error := ResourceSaver.save(stream, OUT + name + ".res")
	print("%s: %.1f s, %d KB%s" % [name, stream.get_length(), stream.data.size() / 1024, "" if error == OK else " ERRO %d" % error])


## RMS no alvo, sem passar de -1,5 dBFS de pico (o que passar é dobrado de leve por tanh).
static func _level(channels: Array, rms_db: float) -> void:
	var sum := 0.0
	var count := 0
	for x: PackedFloat32Array in channels:
		for v in x:
			sum += v * v
		count += x.size()
	var gain := db_to_linear(rms_db) / maxf(sqrt(sum / maxi(count, 1)), 1e-9)
	for c in channels.size():
		var x: PackedFloat32Array = channels[c]
		for i in x.size():
			var v := x[i] * gain
			x[i] = v if absf(v) < 0.6 else signf(v) * (0.6 + 0.24 * tanh((absf(v) - 0.6) / 0.24))
		channels[c] = x


static func _wav(channels: Array) -> PackedByteArray:
	var frames: int = (channels[0] as PackedFloat32Array).size()
	var n := channels.size()
	var out := PackedByteArray()
	out.resize(44 + frames * n * 2)
	for part: Array in [[0, 0x46464952], [4, 36 + frames * n * 2], [8, 0x45564157], [12, 0x20746D66], [16, 16], [24, RATE], [28, RATE * n * 2], [36, 0x61746164], [40, frames * n * 2]]:
		out.encode_u32(part[0], part[1])
	for part: Array in [[20, 1], [22, n], [32, n * 2], [34, 16]]:
		out.encode_u16(part[0], part[1])
	for c in n:
		var x: PackedFloat32Array = channels[c]
		for i in frames:
			out.encode_s16(44 + (i * n + c) * 2, int(clampf(x[i], -1.0, 1.0) * 32767.0))
	return out


static func _render(name: String, rng: RandomNumberGenerator) -> PackedFloat32Array:
	var spec: Array = SOUNDS[name]
	var tail := 1.0 if spec[1] else 0.0
	var x := PackedFloat32Array()
	x.resize(int((float(spec[0]) + tail) * RATE))
	match name:
		"wind": _wind(x, rng)
		"rain": _rain(x, rng)
		"rain_roof": _rain_roof(x, rng)
		"stream": _stream(x, rng)
		"crickets": _crickets(x, rng)
		"rift": _rift(x, rng)
		"murmur": _murmur(x, rng)
		"skyfall_near": _skyfall(x, rng, true)
		"skyfall_far": _skyfall(x, rng, false)
		"fire_roar": _fire_roar(x, rng)
		"fire_crackle": _fire_crackle(x, rng)
		"bird_1": # chapim: duas notas que se repetem
			for i in 4:
				_whistle(x, 0.05 + i * 0.34, 0.11, [5200.0, 5000.0], 0.8)
				_whistle(x, 0.19 + i * 0.34, 0.14, [3900.0, 3750.0], 1.0)
		"bird_2": # trinado que desce e acelera
			var at := 0.05
			for i in 16:
				var f := lerpf(5400.0, 2900.0, i / 15.0)
				_whistle(x, at, 0.07, [f * 1.12, f * 0.9], 0.5 + 0.5 * sin(PI * (i + 1) / 17.0))
				at += lerpf(0.15, 0.085, i / 15.0)
		"bird_3": # frase aflautada, de melro
			for note: Array in [[0.05, 0.26, [2100.0, 2250.0, 2200.0], 1.0], [0.36, 0.2, [2700.0, 2500.0], 0.9], [0.6, 0.34, [1900.0, 2400.0, 2050.0], 1.0],
					[1.05, 0.12, [3100.0, 3600.0], 0.6], [1.2, 0.12, [3500.0, 3000.0], 0.6], [1.42, 0.42, [2350.0, 1800.0, 2150.0], 0.9]]:
				_whistle(x, note[0], note[1], note[2], note[3])
		"owl": # coruja: um chamado, a pausa, o trêmulo e a nota longa
			_hoot(x, 0.1, 0.75, 392.0, 0.9, 0.0)
			_hoot(x, 1.9, 0.16, 372.0, 0.5, 0.0)
			_hoot(x, 2.3, 1.35, 398.0, 1.0, 1.0)
		"thunder_near": _thunder(x, rng, true)
		"thunder_far": _thunder(x, rng, false)
	if name.begins_with("bird") or name == "owl" or name.begins_with("thunder") or name == "murmur":
		x = Music.reverb(x, RATE, 0.32 if name != "owl" else 0.5, 0)
	return _seamless(x, int(tail * RATE)) if spec[1] else _fade_end(x)


## O laço sem emenda: o que sobra depois do fim entra por cima do começo, com a soma das potências constante.
static func _seamless(x: PackedFloat32Array, over: int) -> PackedFloat32Array:
	var size := x.size() - over
	var out := x.slice(0, size)
	for i in over:
		var t := float(i) / over
		out[i] = x[i] * sqrt(t) + x[size + i] * sqrt(1.0 - t)
	return out


static func _fade_end(x: PackedFloat32Array) -> PackedFloat32Array:
	var over := mini(x.size() / 4, RATE / 2)
	for i in over:
		x[x.size() - 1 - i] *= float(i) / over
	return x


## Vento: ruído grave cujo corte passeia com a rajada, com um assobio fraco quando ela aperta.
static func _wind(x: PackedFloat32Array, rng: RandomNumberGenerator) -> void:
	var a := 0.0
	var b := 0.0
	var low := 0.0
	var band := 0.0
	for i in x.size():
		var t := float(i) / RATE
		var gust := 0.5 + 0.28 * sin(TAU * t * 0.11 + 0.7) + 0.16 * sin(TAU * t * 0.27 + 2.1) + 0.1 * sin(TAU * t * 0.61)
		var k := 1.0 - exp(-TAU * lerpf(140.0, 620.0, gust) / RATE)
		a += (rng.randf() * 2.0 - 1.0 - a) * k
		b += (a - b) * k
		var f := 2.0 * sin(PI * lerpf(420.0, 760.0, gust) / RATE)
		low += f * band
		band += f * (a - low - 0.09 * band)
		x[i] = b * (0.35 + gust) + band * 0.05 * gust * gust


## Um estalo de gota: seno amortecido (a frequência sobe quando é bolha na poça).
static func _drop(x: PackedFloat32Array, at: int, freq: float, decay: float, amount: float, rise := 0.0) -> void:
	var phase := 0.0
	var step := TAU * freq / RATE
	var fade := exp(-1.0 / (decay * RATE))
	var level := amount
	for i in range(at, mini(at + int(decay * RATE * 5.0), x.size())):
		phase += step
		step *= 1.0 + rise
		x[i] += sin(phase) * level * minf(float(i - at) / 8.0, 1.0)
		level *= fade


static func _rain(x: PackedFloat32Array, rng: RandomNumberGenerator) -> void:
	var low := 0.0
	var body := 0.0
	for i in x.size():
		var n := rng.randf() * 2.0 - 1.0
		low += (n - low) * 0.32 # o chiado sem o grave
		body += (n - body) * 0.09
		x[i] = (n - low) * 0.05 + body * 0.11
	for _d in int(x.size() / float(RATE) * 420.0):
		_drop(x, rng.randi_range(0, x.size() - 1), rng.randf_range(1700.0, 7000.0), rng.randf_range(0.0008, 0.0035), pow(rng.randf(), 3.0) * 0.3)
	for _d in int(x.size() / float(RATE) * 22.0):
		_drop(x, rng.randi_range(0, x.size() - 1), rng.randf_range(700.0, 1900.0), rng.randf_range(0.006, 0.014), pow(rng.randf(), 2.0) * 0.1, 0.0012)


## Chuva ouvida de dentro: o chiado abafado e as batidas no telhado de madeira.
static func _rain_roof(x: PackedFloat32Array, rng: RandomNumberGenerator) -> void:
	var a := 0.0
	var b := 0.0
	for i in x.size():
		a += (rng.randf() * 2.0 - 1.0 - a) * 0.16
		b += (a - b) * 0.16
		x[i] = b * 0.2
	for _d in int(x.size() / float(RATE) * 130.0):
		_drop(x, rng.randi_range(0, x.size() - 1), rng.randf_range(260.0, 1100.0), rng.randf_range(0.003, 0.009), pow(rng.randf(), 2.5) * 0.3)


## Água correndo: bolhas (senos curtos que sobem) sobre um murmúrio grave.
static func _stream(x: PackedFloat32Array, rng: RandomNumberGenerator) -> void:
	var a := 0.0
	var b := 0.0
	for i in x.size():
		var t := float(i) / RATE
		a += (rng.randf() * 2.0 - 1.0 - a) * 0.12
		b += (a - b) * 0.05
		x[i] = a * 0.05 * (1.0 + 0.3 * sin(TAU * t * 0.37)) + b * 0.12
	for _d in int(x.size() / float(RATE) * 95.0):
		var freq := 380.0 * pow(5.5, rng.randf())
		_drop(x, rng.randi_range(0, x.size() - 1), freq, rng.randf_range(0.008, 0.03) * 700.0 / freq + 0.004, pow(rng.randf(), 2.2) * 0.17, rng.randf_range(0.0, 0.0007))


## #912: o céu rachado: um ronco grave (notas que batem entre si, com harmônicos que uma caixa pequena alcança) sobre pedra rangendo.
## As frequências são múltiplos de 1/12 Hz: o laço de 12 s fecha sem emenda.
static func _rift(x: PackedFloat32Array, rng: RandomNumberGenerator) -> void:
	var low := 0.0
	var slow := 0.0
	for i in x.size():
		var t := float(i) / RATE
		var swell := 0.7 + 0.3 * sin(TAU * t / 6.0)
		var v := 0.0
		for note: Array in [[36.5, 0.5], [37.0, 0.45], [55.25, 0.3], [73.5, 0.26], [110.25, 0.14], [147.5, 0.07]]:
			v += sin(TAU * float(note[0]) * t) * float(note[1])
		low += (rng.randf() * 2.0 - 1.0 - low) * 0.03
		slow += (low - slow) * 0.08
		x[i] = v * swell * 0.4 + slow * 2.2 * (0.6 + 0.4 * sin(TAU * t / 4.0 + 1.0))
	for _d in 26: # estalos de vidro ao longe
		_drop(x, rng.randi_range(0, x.size() - 1), rng.randf_range(900.0, 2600.0), rng.randf_range(0.02, 0.09), pow(rng.randf(), 2.0) * 0.1)


## Grilos: três bichos, cada um com a sua altura e o seu passo; cada canto são três ou quatro pulsos.
static func _crickets(x: PackedFloat32Array, rng: RandomNumberGenerator) -> void:
	for voice: Array in [[4350.0, 0.46, 4, 1.0], [4720.0, 0.61, 3, 0.45], [4080.0, 0.83, 4, 0.3]]:
		var at := rng.randf() * float(voice[1])
		while at < x.size() / float(RATE):
			for pulse in int(voice[2]):
				var from := int((at + pulse * 0.034) * RATE)
				var size := int(0.021 * RATE)
				for i in range(from, mini(from + size, x.size())):
					var u := float(i - from) / size
					x[i] += sin(TAU * float(voice[0]) * i / RATE) * sin(PI * u) * float(voice[3]) * 0.3 * (0.6 + 0.4 * pulse / float(voice[2]))
			at += float(voice[1]) * rng.randf_range(0.94, 1.08)


## Gente conversando ao longe: vozes sem palavra (fonte com harmônicos, dois formantes por sílaba), abafadas pela distância.
static func _murmur(x: PackedFloat32Array, rng: RandomNumberGenerator) -> void:
	const VOWELS: Array = [[700.0, 1200.0], [420.0, 1900.0], [320.0, 2200.0], [480.0, 900.0], [340.0, 760.0], [560.0, 1500.0]]
	for voice in 9:
		var pitch := rng.randf_range(95.0, 150.0) if voice % 2 == 0 else rng.randf_range(170.0, 235.0)
		var loud := rng.randf_range(0.35, 1.0)
		var at := rng.randf_range(-1.0, 1.5)
		while at < x.size() / float(RATE):
			var syllables := rng.randi_range(4, 11)
			for s in syllables:
				var size := rng.randf_range(0.11, 0.24)
				var vowel: Array = VOWELS[rng.randi_range(0, VOWELS.size() - 1)]
				var tune := pitch * (1.12 - 0.22 * float(s) / syllables) * rng.randf_range(0.95, 1.08)
				_syllable(x, at, size, tune, vowel, loud * rng.randf_range(0.6, 1.0))
				at += size * rng.randf_range(0.85, 1.1)
			at += rng.randf_range(0.5, 2.4)
	var a := 0.0
	var b := 0.0
	for i in x.size():
		a += (x[i] - a) * 0.3
		b += (a - b) * 0.3
		x[i] = b


static func _syllable(x: PackedFloat32Array, at: float, seconds: float, pitch: float, vowel: Array, amount: float) -> void:
	var from := int(at * RATE)
	var size := int(seconds * RATE)
	var phase := 0.0
	var low1 := 0.0
	var band1 := 0.0
	var low2 := 0.0
	var band2 := 0.0
	var f1 := 2.0 * sin(PI * float(vowel[0]) / RATE)
	var f2 := 2.0 * sin(PI * float(vowel[1]) / RATE)
	for i in size:
		phase = fposmod(phase + pitch * (1.0 + 0.02 * sin(i * 0.0016)) / RATE, 1.0)
		var source := (1.0 - phase) * (1.0 - phase) - 0.33
		low1 += f1 * band1
		band1 += f1 * (source - low1 - 0.18 * band1)
		low2 += f2 * band2
		band2 += f2 * (source - low2 - 0.14 * band2)
		var place := from + i
		if place >= 0 and place < x.size():
			x[place] += (band1 + band2 * 0.45) * sin(PI * float(i) / size) * amount * 0.12


## Assobio de pássaro: seno que passa pelas alturas dadas, com ataque macio e um segundo harmônico leve.
static func _whistle(x: PackedFloat32Array, at: float, seconds: float, path: Array, amount: float) -> void:
	var from := int(at * RATE)
	var size := int(seconds * RATE)
	var phase := 0.0
	for i in size:
		var u := float(i) / size
		var spot := u * (path.size() - 1)
		var k := mini(int(spot), path.size() - 2)
		phase += TAU * lerpf(path[k], path[k + 1], smoothstep(0.0, 1.0, spot - k)) / RATE
		if from + i < x.size():
			x[from + i] += (sin(phase) + 0.12 * sin(phase * 2.0)) * pow(sin(PI * pow(u, 0.7)), 1.3) * amount * 0.4


static func _hoot(x: PackedFloat32Array, at: float, seconds: float, freq: float, amount: float, shake: float) -> void:
	var from := int(at * RATE)
	var size := int(seconds * RATE)
	var phase := 0.0
	for i in size:
		var u := float(i) / size
		var early := clampf(1.0 - u * 2.2, 0.0, 1.0) * shake
		phase += TAU * freq * (1.0 + 0.03 * sin(PI * u) - 0.04 * u) / RATE
		var tone := sin(phase) + 0.22 * sin(phase * 2.0) + 0.06 * sin(phase * 3.0)
		if from + i < x.size():
			x[from + i] += tone * pow(sin(PI * pow(u, 0.6)), 0.9) * (1.0 - early * (0.5 + 0.5 * sin(TAU * 13.0 * i / RATE)) * 0.8) * amount * 0.4


## Trovão: estrondos sobrepostos de ruído cada vez mais grave; o de perto começa num estalo.
## #904: o que cai do céu: o estalo duplo da onda de choque (a frente e a cauda), a pancada no chão e o ronco que rola e volta dos morros. De
## perto, ainda a terra que chove de volta; de longe só passa o grave, sem estalo.
static func _skyfall(x: PackedFloat32Array, rng: RandomNumberGenerator, near: bool) -> void:
	var a := 0.0
	var b := 0.0
	var c := 0.0
	var deep := 0.0
	var hiss := 0.0
	var echoes: Array = []
	var at := 0.55
	for i in 6:
		echoes.append([at, 0.62 * pow(0.72, i) * rng.randf_range(0.7, 1.2), rng.randf_range(0.5, 1.1)])
		at += rng.randf_range(0.35, 0.9)
	for i in x.size():
		var t := float(i) / RATE
		var level := minf(t / (0.004 if near else 0.10), 1.0) * exp(-t / (0.55 if near else 1.1))
		level += (0.9 * minf((t - 0.13) / 0.004, 1.0) * exp(-(t - 0.13) / 0.5)) if near and t > 0.13 else 0.0
		for echo: Array in echoes:
			var since := t - float(echo[0])
			if since > 0.0:
				level += float(echo[1]) * minf(since / 0.18, 1.0) * exp(-since / float(echo[2]))
		var n := rng.randf() * 2.0 - 1.0
		var k := 1.0 - exp(-TAU * ((170.0 + 2600.0 * exp(-t * 7.0)) if near else (120.0 + 60.0 * exp(-t))) / RATE)
		a += (n - a) * k
		b += (a - b) * k
		c += (b - c) * k
		deep += (b * 0.5 + c - deep) * (1.0 - exp(-TAU * 42.0 / RATE))
		var thump := sin(TAU * (62.0 * t + 38.0 * (1.0 - exp(-t * 9.0)) / 9.0)) * exp(-t * 5.0) * minf(t / 0.004, 1.0)
		x[i] = (b * 0.5 + c - deep) * level + thump * (0.10 if near else 0.03)
		if near and t > 0.5:
			hiss += (n - hiss) * 0.35
			var grain := 1.0 if rng.randf() < 0.004 * exp(-(t - 0.5) * 0.9) else 0.0
			x[i] += (n - hiss) * 0.010 * exp(-(t - 0.5) * 1.1) + grain * (rng.randf() - 0.5) * 0.10


static func _thunder(x: PackedFloat32Array, rng: RandomNumberGenerator, near: bool) -> void:
	var claps: Array = []
	var at := 0.05
	for i in (7 if near else 6):
		claps.append([at, rng.randf_range(0.5, 1.0) * (1.0 if i < 2 else 0.6), rng.randf_range(0.5, 1.5)])
		at += rng.randf_range(0.12, 0.75)
	var a := 0.0
	var b := 0.0
	var c := 0.0
	var deep := 0.0 # o que caixa de som nenhuma toca (abaixo de ~50 Hz) sai: gastava o volume todo
	var deeper := 0.0
	var cut := 1.0 - exp(-TAU * 55.0 / RATE)
	for i in x.size():
		var t := float(i) / RATE
		var level := 0.0
		for clap: Array in claps:
			var since := t - float(clap[0])
			if since > 0.0:
				level += float(clap[1]) * minf(since / (0.012 if near else 0.12), 1.0) * exp(-since / float(clap[2]))
		var k := 1.0 - exp(-TAU * ((190.0 if near else 150.0) + (900.0 if near else 90.0) * exp(-t * 1.5)) / RATE)
		var n := rng.randf() * 2.0 - 1.0
		a += (n - a) * k
		b += (a - b) * k
		c += (b - c) * k
		deep += (b * 0.4 + c - deep) * cut
		deeper += (b * 0.4 + c - deep - deeper) * cut
		x[i] = (b * 0.4 + c - deep - deeper) * level + ((n - a) * 0.05 * exp(-t * 9.0) * minf(t / 0.05, 1.0) if near else 0.0)


## #869: o ronco do fogo: ruído grave que bate depressa e sem compasso (a chama puxando ar), com um sopro por cima.
static func _fire_roar(x: PackedFloat32Array, rng: RandomNumberGenerator) -> void:
	var a := 0.0
	var b := 0.0
	var deep := 0.0
	var beat := 0.0
	var goal := 0.5
	var slow := 0.5
	var next := 0
	var cut := 1.0 - exp(-TAU * 45.0 / RATE)
	for i in x.size():
		if i >= next: # a língua de fogo muda de tamanho de 40 a 180 ms
			next = i + int(rng.randf_range(0.04, 0.18) * RATE)
			goal = pow(rng.randf(), 1.5)
		beat += (goal - beat) * 0.0016
		slow += (goal - slow) * 0.00006
		var k := 1.0 - exp(-TAU * (150.0 + 420.0 * beat) / RATE)
		var n := rng.randf() * 2.0 - 1.0
		a += (n - a) * k
		b += (a - b) * k
		deep += (b - deep) * cut # abaixo de ~45 Hz só gastaria o volume
		x[i] = (b - deep) * (0.45 + 0.9 * beat + 0.5 * slow) + (n - a) * 0.012 * beat


## #869: a madeira estalando: estalidos secos em rajadas, alguns estouros com corpo, um chiado de seiva. Quase nada de grave: é a parte do
## fogo que uma parede segura.
static func _fire_crackle(x: PackedFloat32Array, rng: RandomNumberGenerator) -> void:
	var a := 0.0
	var hiss := 0.4
	for i in x.size():
		var n := rng.randf() * 2.0 - 1.0
		a += (n - a) * 0.5
		hiss += (rng.randf() - hiss) * 0.0002
		x[i] = (n - a) * 0.012 * hiss
	var at := 0.0
	var seconds := x.size() / float(RATE)
	while at < seconds:
		for snap in rng.randi_range(1, 9): # uma rajada
			_snap(x, rng, int((at + rng.randf() * 0.35) * RATE), rng.randf_range(0.0006, 0.003), pow(rng.randf(), 2.0) * 0.5 + 0.05)
		if rng.randf() < 0.16:
			var pop := int(at * RATE)
			_snap(x, rng, pop, rng.randf_range(0.006, 0.014), rng.randf_range(0.5, 0.9))
			_drop(x, pop, rng.randf_range(320.0, 900.0), rng.randf_range(0.004, 0.011), 0.35)
		at += rng.randf_range(0.05, 0.5)


## Um estalo: ruído de ataque seco que morre em `decay` segundos.
static func _snap(x: PackedFloat32Array, rng: RandomNumberGenerator, at: int, decay: float, amount: float) -> void:
	var fade := exp(-1.0 / (decay * RATE))
	var level := amount
	var last := 0.0
	for i in range(at, mini(at + int(decay * RATE * 6.0), x.size())):
		var n := rng.randf() * 2.0 - 1.0
		x[i] += (n - last * 0.6) * level
		last = n
		level *= fade
