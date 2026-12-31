extends RefCounted
## #540: as três músicas do jogo, compostas para ele (melodia, harmonia e arranjo próprios) e tocadas por instrumentos sintetizados aqui:
## corda dedilhada (Karplus-Strong), flauta e cordas de arco (harmônicos com vibrato), numa sala pequena. Uma voz é uma lista de compassos;
## um compasso, uma lista de "nota:tempos" ("-" = pausa). Quem renderiza e grava é `make_audio.gd`.

const LEVEL := -21.0 ## dBFS RMS
const TRACKS := {
	"music_day": { # Manhã na vila: sol maior, valsa lenta; harpa sozinha, a flauta entra, o alaúde responde, os dois voltam juntos
		"bpm": 92.0, "beats": 3, "tail": 5.0,
		"chords": "G C G D Em C D G  G C G D Em C D G  Em Bm C G Am C D D  G C G D Em C D G  C G D G",
		"arp": [[0.0, 0], [0.5, 2], [1.0, 3], [1.5, 4], [2.0, 3], [2.5, 2]],
		"voices": [
			["flute", 0.30, 0.35, 8, "D5:2 B4:1|C5:1 E5:1 D5:1|B4:2 G4:1|A4:3|G5:2 E5:1|E5:1 D5:1 C5:1|A4:1.5 B4:.5 C5:1|B4:3"],
			["lute", 0.55, 0.65, 16, "E5:1 G5:1 B5:1|A5:.5 G5:.5 F#5:2|E5:1 G5:1 E5:1|D5:3|C5:1 E5:1 A5:1|G5:1.5 F#5:.5 E5:1|F#5:2 A5:1|D5:3"],
			["flute", 0.30, 0.35, 24, "D5:2 B4:1|C5:1 E5:1 D5:1|B4:1 D5:1 G5:1|F#5:2 A5:1|G5:2 E5:1|E5:1 D5:1 C5:1|A4:1.5 B4:.5 C5:1|B4:3|E5:2 C5:1|D5:2 B4:1|A4:1 C5:1 A4:1|G4:3"],
			["lute", 0.34, 0.65, 24, "B4:3|G4:3|G4:3|D5:3|B4:3|G4:3|F#4:3|G4:3|G4:3|B4:3|F#4:3|D4:3"],
			["strings", 0.16, 0.5, 16, "G3:3|F#3:3|E3:3|D3:3|A3:3|G3:3|F#3:3|A3:3|G3:3|G3:3|G3:3|F#3:3|E3:3|G3:3|F#3:3|G3:3|G3:3|G3:3|F#3:3|G3:3"],
		],
	},
	"music_night": { # Brasa: lá menor, muito lento; cordas graves, harpa rara e uma flauta baixa
		"bpm": 58.0, "beats": 4, "tail": 6.0,
		"chords": "Am Am F C Dm Am Em Am F G Am Am Dm F E Am",
		"arp": [[0.0, 0], [1.0, 2], [2.0, 4], [3.0, 3]],
		"voices": [
			["strings", 0.26, 0.4, 0, "A3:4|A3:4|A3:4|G3:4|F3:4|E3:4|G3:4|A3:4|A3:4|B3:4|A3:4|C4:4|A3:4|A3:4|G#3:4|A3:4"],
			["strings", 0.18, 0.6, 0, "E4:4|C4:4|C4:4|E4:4|D4:4|C4:4|B3:4|C4:4|C4:4|D4:4|C4:4|E4:4|F4:4|C4:4|B3:4|C4:4"],
			["flute", 0.26, 0.5, 2, "C5:3 A4:1|G4:4|F4:1 A4:1 D5:2|C5:2 A4:2|B4:3 G4:1|A4:4|-:4|B4:2 D5:2|C5:3 B4:1|A4:4|D5:2 F5:2|E5:1 C5:1 A4:2|B4:2 G#4:2|A4:4"],
		],
	},
	"music_rain": { # Chuva na telha: ré menor; dedilhado miúdo que não para, cordas longas e o alaúde no agudo
		"bpm": 76.0, "beats": 4, "tail": 5.0,
		"chords": "Dm Dm Bb Bb F C Dm Dm  Gm Dm Bb C Dm Bb A A  Dm Bb F C Gm A Dm Dm",
		"arp": [[0.0, 0], [0.5, 2], [1.0, 3], [1.5, 2], [2.0, 4], [2.5, 3], [3.0, 2], [3.5, 3]],
		"voices": [
			["lute", 0.5, 0.65, 4, "A4:1.5 C5:.5 F5:2|E5:1 G5:1 E5:2|F5:1 E5:1 D5:2|-:4|D5:1 G5:1 A#5:2|A5:2 F5:2|D5:1 F5:1 A#5:2|G5:2 E5:2|F5:1.5 E5:.5 D5:2|F5:1 D5:1 A#4:2|C#5:2 E5:2|A4:4"],
			["flute", 0.26, 0.35, 16, "D5:3 E5:1|F5:2 D5:2|C5:2 A4:2|G4:1 C5:1 E5:2|D5:2 A#4:2|A4:2 C#5:2|D5:4|-:4"],
			["strings", 0.12, 0.5, 0, "D3:4|D3:4|D3:4|D3:4|C3:4|C3:4|D3:4|D3:4|D3:4|D3:4|D3:4|C3:4|D3:4|D3:4|C#3:4|E3:4|D3:4|D3:4|C3:4|C3:4|D3:4|C#3:4|D3:4|D3:4"],
		],
	},
	"intro": { # #1374, a abertura: o compasso vale 2,43 s: a cidade chega no 3º e a porta no 7º (`Scenes/intro/intro_film.gd`)
		"bpm": 98.63, "beats": 4, "tail": 2.0,
		"chords": "Am F C G F G C C",
		"arp": [[0.0, 0], [0.5, 2], [1.0, 3], [1.5, 4], [2.0, 2], [2.5, 3], [3.0, 4], [3.5, 3]],
		"voices": [
			["strings", 0.26, 0.4, 0, "A3:4|A3:4|C4:4|B3:4|C4:4|D4:4|E4:4|E4:4"],
			["strings", 0.18, 0.6, 0, "E4:4|F4:4|G4:4|G4:4|A4:4|B4:4|C5:4|C5:4"],
			["flute", 0.34, 0.45, 2, "E5:1.5 D5:.5 C5:1 G5:1|D5:1.5 E5:.5 G5:2|A5:1.5 G5:.5 F5:1 E5:1|D5:1 G5:1 B5:2|C6:4|-:4"],
			["lute", 0.5, 0.65, 1, "C5:1 F5:1 A5:2|-:4|B4:1 D5:1 G5:2|C5:1 F5:1 A5:2|G5:1 B5:1 D6:2|E5:1 G5:1 C6:2|-:4"],
		],
	},
}
const NAMES := {"C": 0, "C#": 1, "D": 2, "D#": 3, "E": 4, "F": 5, "F#": 6, "G": 7, "G#": 8, "A": 9, "A#": 10, "Bb": 10, "B": 11}


## [esquerda, direita] da música `name`.
static func render(name: String, rate: int, rng: RandomNumberGenerator) -> Array:
	var track: Dictionary = TRACKS[name]
	var beat: float = 60.0 / float(track.bpm)
	var chords: PackedStringArray = String(track.chords).split(" ", false)
	var bar: float = beat * int(track.beats)
	var left := PackedFloat32Array()
	left.resize(int((chords.size() * bar + float(track.tail)) * rate))
	var right := left.duplicate()
	for i in chords.size():
		var tones := chord(chords[i])
		var last := i == chords.size() - 1
		for step: Array in track.arp:
			if last and float(step[0]) >= 2.0:
				continue # o último compasso só assenta
			var at: float = i * bar + float(step[0]) * beat + rng.randf_range(0.0, 0.014) # mão de gente
			var strong := 0.5 if float(step[0]) == 0.0 else rng.randf_range(0.26, 0.36)
			_add(left, right, pluck(tones[step[1]], 2.6, rate, rng, 0.35), at, strong, 0.42 + 0.04 * int(step[1]), rate)
	for voice: Array in track.voices:
		var at: float = int(voice[3]) * bar
		for measure in String(voice[4]).split("|"):
			var spot := at
			for word in measure.split(" ", false):
				var parts := word.split(":")
				var size := float(parts[1]) * beat
				if parts[0] != "-":
					_add(left, right, _play(voice[0], pitch(parts[0]), size, rate, rng), spot + rng.randf_range(0.0, 0.02), voice[1], voice[2], rate)
				spot += size
			at += bar
	return [reverb(left, rate, 0.3, 0), reverb(right, rate, 0.3, 23)]


static func _play(kind: String, freq: float, seconds: float, rate: int, rng: RandomNumberGenerator) -> PackedFloat32Array:
	match kind:
		"flute": return blown(freq, seconds * 1.04, rate, rng)
		"strings": return bowed(freq, seconds * 1.15, rate)
	return pluck(freq, 2.4, rate, rng, 0.62)


static func pitch(note: String) -> float:
	var octave := int(note.right(1))
	return 440.0 * pow(2.0, (NAMES[note.left(-1)] + (octave - 4) * 12 - 9) / 12.0)


## As cinco cordas do dedilhado: baixo, quinta, oitava, terça e quinta de cima.
static func chord(name: String) -> Array[float]:
	var minor := name.ends_with("m")
	var root: int = NAMES[name.trim_suffix("m")]
	var base := 440.0 * pow(2.0, (root + (2 if root >= 7 else 3) * 12 - 57) / 12.0)
	var out: Array[float] = []
	for semitone: int in [0, 7, 12, 15 if minor else 16, 19]:
		out.append(base * pow(2.0, semitone / 12.0))
	return out


static func _add(left: PackedFloat32Array, right: PackedFloat32Array, note: PackedFloat32Array, at: float, amount: float, pan: float, rate: int) -> void:
	var from := int(at * rate)
	var l := amount * cos(pan * PI / 2.0)
	var r := amount * sin(pan * PI / 2.0)
	for i in mini(note.size(), left.size() - from):
		left[from + i] += note[i] * l
		right[from + i] += note[i] * r


## Corda dedilhada (Karplus-Strong): um sopro de ruído que gira na linha de atraso e perde o agudo a cada volta.
static func pluck(freq: float, seconds: float, rate: int, rng: RandomNumberGenerator, bright: float) -> PackedFloat32Array:
	var period := rate / freq + 0.5 # a média com o vizinho mais novo adianta meia amostra
	var size := int(period)
	var part := period - size
	var line := PackedFloat32Array()
	line.resize(size + 1)
	var low := 0.0
	for i in line.size():
		low += (rng.randf() * 2.0 - 1.0 - low) * bright
		line[i] = low
	var pick := maxi(1, int(size * 0.22)) # onde o dedo puxa: tira alguns harmônicos
	var shaped := line.duplicate()
	for i in line.size():
		shaped[i] = line[i] - line[posmod(i - pick, line.size())] * 0.7
	var mean := 0.0 # sem o valor médio: ele ficaria girando na linha como um degrau
	for v in shaped:
		mean += v / shaped.size()
	for i in line.size():
		line[i] = shaped[i] - mean
	var out := PackedFloat32Array()
	out.resize(int(seconds * rate))
	var keep := pow(0.001, 1.0 / (freq * clampf(5.0 - freq / 300.0, 1.6, 5.0)))
	var at := 0
	var count := line.size()
	for i in out.size():
		var a := line[at]
		var b := line[(at + 1) % count]
		var c := line[(at + 2) % count]
		var here := lerpf(b, a, part)
		var next := lerpf(c, b, part)
		var v := (here + next) * 0.5 * keep
		line[at] = v
		at = (at + 1) % count
		out[i] = v * minf(i / 20.0, 1.0)
	var fade := out.size() / 5
	for i in fade:
		out[out.size() - 1 - i] *= float(i) / fade
	return out


## Flauta: poucos harmônicos, o ar no ataque e o vibrato que chega depois.
static func blown(freq: float, seconds: float, rate: int, rng: RandomNumberGenerator) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	out.resize(int((seconds + 0.12) * rate))
	var phase := 0.0
	var air := 0.0
	for i in out.size():
		var t := float(i) / rate
		var level := smoothstep(0.0, 0.09, t) * (1.0 - smoothstep(seconds - 0.06, seconds + 0.12, t)) * (0.86 + 0.14 * sin(PI * minf(t / seconds, 1.0)))
		var shake := smoothstep(0.25, 0.8, t)
		phase += TAU * freq * (1.0 + 0.0045 * shake * sin(TAU * 4.9 * t)) / rate
		air += (rng.randf() * 2.0 - 1.0 - air) * 0.25
		out[i] = (sin(phase) + 0.26 * sin(phase * 2.0) + 0.09 * sin(phase * 3.0) + air * (0.05 + 0.18 * exp(-t * 18.0))) * level * (1.0 + 0.06 * shake * sin(TAU * 4.9 * t)) * 0.5
	return out


## Cordas de arco: harmônicos que entram devagar, em dois instrumentos quase afinados.
static func bowed(freq: float, seconds: float, rate: int) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	out.resize(int((seconds + 0.35) * rate))
	var one := 0.0
	var two := 0.0
	for i in out.size():
		var t := float(i) / rate
		var level := smoothstep(0.0, 0.45, t) * (1.0 - smoothstep(seconds - 0.25, seconds + 0.35, t))
		one += TAU * freq * (1.0 + 0.002 * sin(TAU * 5.1 * t)) / rate
		two += TAU * freq * 1.0028 * (1.0 + 0.002 * sin(TAU * 4.6 * t + 1.0)) / rate
		var v := 0.0
		for h in range(1, 6):
			v += (sin(one * h) + sin(two * h)) / (h * h * 0.8 + 0.2)
		out[i] = v * level * 0.4
	return out


## Sala: quatro ecos com realimentação e dois difusores; `spread` afasta os atrasos do outro ouvido.
static func reverb(x: PackedFloat32Array, rate: int, wet: float, spread: int) -> PackedFloat32Array:
	var sum := PackedFloat32Array()
	sum.resize(x.size())
	var scale := rate / 44100.0
	for delay: int in [1557, 1617, 1491, 1422]:
		var size := int((delay + spread) * scale)
		var line := PackedFloat32Array()
		line.resize(size)
		var low := 0.0
		var at := 0
		for i in x.size():
			var v := line[at]
			low = v * 0.7 + low * 0.3
			line[at] = x[i] + low * 0.82
			sum[i] += v * 0.25
			at = at + 1 if at + 1 < size else 0
	for delay: int in [556, 225]:
		var size := int((delay + spread) * scale)
		var line := PackedFloat32Array()
		line.resize(size)
		var at := 0
		for i in x.size():
			var v := line[at]
			var y := v - sum[i] * 0.5
			line[at] = sum[i] + v * 0.5
			sum[i] = y
			at = at + 1 if at + 1 < size else 0
	for i in x.size():
		sum[i] = x[i] * (1.0 - wet * 0.4) + sum[i] * wet
	return sum
