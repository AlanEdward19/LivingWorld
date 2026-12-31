extends RefCounted
## #692: o som de um poder, sintetizado do dado (`Presentation.effects[].sound`: {wave, baseHz, sweep, noise, gain}) em camadas: a carga que
## sobe, o disparo (estalo, tom que varre e corpo grave), o impacto (golpe surdo, estrondo e estilhaço), o eco dos dois e a sustentação que
## dá a volta sem emenda. Sorteio fixo: o mesmo dado dá sempre o mesmo som. Mono, 16 bits. Nenhum arquivo de som.

const MIX_RATE := 22050
const SECONDS := {"charge": 1.1, "fire": 1.15, "impact": 1.9, "loop": 1.5}
const ECHO := [[0.097, 0.40], [0.211, 0.28], [0.383, 0.19], [0.617, 0.12]] ## s de atraso, quanto volta
const PEAK := 0.86


static func stream(sound: Dictionary, stage: String) -> AudioStreamWAV:
	var data := samples(sound, stage)
	var bytes := PackedByteArray()
	bytes.resize(data.size() * 2)
	for i in data.size():
		bytes.encode_s16(i * 2, int(clampf(data[i], -1.0, 1.0) * 32000.0))
	var wav := AudioStreamWAV.new()
	wav.format = AudioStreamWAV.FORMAT_16_BITS
	wav.mix_rate = MIX_RATE
	wav.data = bytes
	if stage == "loop":
		wav.loop_mode = AudioStreamWAV.LOOP_FORWARD
		wav.loop_end = data.size()
	return wav


## As amostras (−1..1) da camada `stage` ("charge", "fire", "impact", "loop"), já com eco e no mesmo pico para qualquer dado.
static func samples(sound: Dictionary, stage: String) -> PackedFloat32Array:
	var out: PackedFloat32Array
	match stage:
		"charge":
			out = _charge(sound)
		"fire":
			out = _echo(_fire(sound))
		"impact":
			out = _echo(_impact(sound))
		_:
			out = _loop(sound)
	var peak := 0.001
	for v in out:
		peak = maxf(peak, absf(v))
	var k := PEAK / peak
	for i in out.size():
		out[i] *= k
	return out


## Uma volta da onda (fase em voltas). "noise" é ruído que troca de valor na altura do tom.
static func _wave(kind: String, phase: float) -> float:
	var p := phase - floorf(phase)
	match kind:
		"triangle":
			return 1.0 - 4.0 * absf(p - 0.5)
		"saw":
			return (2.0 * p - 1.0) * 0.8
		"square":
			return 0.62 if p < 0.5 else -0.62
		"noise":
			return _hash(int(phase * 8.0)) * 0.9
	return sin(TAU * p)


static func _hash(n: int) -> float:
	var x := (n * 1103515245 + 12345) & 0x7fffffff
	x = ((x ^ (x >> 13)) * 1274126177) & 0x7fffffff
	return float((x >> 8) & 0xffff) / 32768.0 - 1.0


static func _empty(stage: String) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	out.resize(int(float(SECONDS[stage]) * MIX_RATE))
	return out


## A carga: dois tons desafinados que sobem, um tremor que acelera e o ar sendo puxado.
static func _charge(sound: Dictionary) -> PackedFloat32Array:
	var out := _empty("charge")
	var n := out.size()
	var base: float = sound.baseHz
	var climb := 1.0 + 0.6 * absf(float(sound.sweep))
	var a := 0.0
	var b := 0.0
	var beat := 0.0
	var air := 0.0
	for i in n:
		var k := float(i) / n
		var hz := base * 0.5 * pow(2.0, k * climb)
		a += hz / MIX_RATE
		b += hz * 1.507 / MIX_RATE
		beat += lerpf(6.0, 26.0, k * k) / MIX_RATE
		air += (_hash(i + 77) - air) * lerpf(0.03, 0.42, k * k)
		var tone := _wave(sound.wave, a) * 0.55 + _wave("sine", b) * 0.3 + _wave("sine", a * 0.5) * 0.35
		var env := smoothstep(0.0, 0.12, k) * (0.25 + 0.75 * k * k) * smoothstep(1.0, 0.985, k)
		out[i] = (tone * (0.72 + 0.28 * sin(TAU * beat)) + air * float(sound.noise) * 1.5) * env
	return out


## O disparo: estalo seco, tom que varre de cima até a nota e um soco grave por baixo.
static func _fire(sound: Dictionary) -> PackedFloat32Array:
	var out := _empty("fire")
	var base: float = sound.baseHz
	var sweep: float = sound.sweep if absf(float(sound.sweep)) > 0.05 else 0.6
	var a := 0.0
	var sub := 0.0
	var low := 0.0
	for i in out.size():
		var t := float(i) / MIX_RATE
		if t > 0.8:
			break # o resto é do eco
		a += base * pow(2.0, sweep * exp(-t * 9.0) * 1.4) / MIX_RATE
		sub += (38.0 + 90.0 * exp(-t * 22.0)) / MIX_RATE
		var raw := _hash(i + 1301)
		low += (raw - low) * lerpf(0.75, 0.10, minf(t * 5.0, 1.0))
		var crack := raw * exp(-t * 130.0) * 0.9
		var tone := (_wave(sound.wave, a) + 0.45 * _wave(sound.wave, a * 1.006 + 0.3)) * exp(-t * 6.5) * 0.62
		var wind := low * exp(-t * 7.0) * float(sound.noise) * 1.7
		out[i] = (crack + tone + wind + sin(TAU * sub) * exp(-t * 9.0) * 0.75) * minf(1.0, t * 1400.0)
	return out


## O impacto: o golpe surdo que desce, o estrondo que rola e os estilhaços que caem depois.
static func _impact(sound: Dictionary) -> PackedFloat32Array:
	var out := _empty("impact")
	var base: float = sound.baseHz
	var sub := 0.0
	var a := 0.0
	var low := 0.0
	var rumble := 0.0
	for i in out.size():
		var t := float(i) / MIX_RATE
		if t > 1.45:
			break
		sub += (30.0 + 105.0 * exp(-t * 15.0)) / MIX_RATE
		a += base * 0.5 * (0.45 + exp(-t * 7.0)) / MIX_RATE
		var raw := _hash(i + 5003)
		low += (raw - low) * (0.05 + 0.55 * exp(-t * 11.0))
		rumble += (low - rumble) * 0.09
		var body := sin(TAU * sub) * exp(-t * 4.6) * 1.05
		var blast := low * exp(-t * 5.5) * (0.9 + float(sound.noise))
		var roll := rumble * exp(-t * 2.2) * 2.6 * (0.7 + 0.3 * sin(TAU * 7.0 * t))
		var chip := 0.0
		if _hash(i / 90 + 311) > 0.90 - 0.16 * float(sound.noise): # estilhaços: grãos curtos e espaçados
			chip = raw * exp(-float(i % 90) / 14.0) * exp(-absf(t - 0.42) * 4.2) * 0.42
		out[i] = (body + blast + roll + chip + _wave(sound.wave, a) * exp(-t * 6.0) * 0.4) * minf(1.0, t * 2200.0)
	return out


## A sustentação: um número inteiro de voltas em cada tom (a emenda não estala) e um chiado que se cruza consigo mesmo.
static func _loop(sound: Dictionary) -> PackedFloat32Array:
	var out := _empty("loop")
	var n := out.size()
	var span := float(SECONDS.loop)
	var turns := roundf(float(sound.baseHz) * 0.5 * span)
	var off := turns + 2.0 # desafina por um batimento inteiro
	var air := PackedFloat32Array()
	air.resize(n + n / 4)
	var low := 0.0
	for i in air.size():
		low += (_hash(i + 9001) - low) * 0.16
		air[i] = low
	for i in n:
		var k := float(i) / n
		var tone := _wave(sound.wave, k * turns) * 0.34 + _wave("sine", k * off) * 0.4 + _wave("sine", k * roundf(turns * 1.5)) * 0.16
		var w := clampf(float(i) / (n / 4), 0.0, 1.0)
		var hiss := air[i] * w + air[n + i] * (1.0 - w) if i < n / 4 else air[i]
		out[i] = tone * (0.84 + 0.16 * sin(TAU * k * 9.0)) + hiss * float(sound.noise) * 1.5 * (0.75 + 0.25 * sin(TAU * k * 4.0))
	return out


## O eco: três voltas cada vez mais baixas e abafadas (a rua devolve o som).
static func _echo(dry: PackedFloat32Array) -> PackedFloat32Array:
	var out := dry.duplicate()
	for tap in ECHO:
		var late := int(float(tap[0]) * MIX_RATE)
		var soft := 0.0
		for i in range(late, dry.size()):
			soft += (dry[i - late] - soft) * 0.22
			out[i] += soft * float(tap[1])
	var fade := dry.size() / 8
	for i in fade:
		out[dry.size() - 1 - i] *= float(i) / fade
	return out
