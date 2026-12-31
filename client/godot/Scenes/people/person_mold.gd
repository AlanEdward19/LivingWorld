extends RefCounted
## #1188: o molde das pessoas (res://people/people.mold, feito por tools/people): peças com os mesmos vértices para qualquer corpo e o
## deslocamento de cada traço. Lido uma vez; depois só leitura (as malhas são montadas fora do quadro).

const IDLE_MS := 3000
const PATH := "res://people/people.mold"

static var path := PATH ## #1420: o molde do estilo escolhido (`person_style.gd`)

static var bones: Array = []
static var rest: PackedVector3Array = []
static var move: Dictionary = {} ## traço -> quanto cada osso muda de lugar
static var pieces: Dictionary = {}
static var _busy := 0
static var _used := 0
static var _gate := Mutex.new() ## as linhas de trabalho pedem o molde ao mesmo tempo; só a primeira lê


static func load_once() -> void:
	_gate.lock()
	if pieces.is_empty():
		_load()
	_gate.unlock()


## Quem monta avisa que começou e que acabou; parado por um tempo, o molde (40 MB) sai da memória e volta do arquivo quando alguém mudar.
static func begin() -> void:
	_gate.lock()
	_busy += 1
	_gate.unlock()


static func end() -> void:
	_gate.lock()
	_busy -= 1
	_used = Time.get_ticks_msec()
	_gate.unlock()


## Chamada na linha principal: se alguém está com a trava (lendo os 40 MB), não espera; quem monta agenda outra vez ao vestir a pessoa.
static func rest_if_idle() -> void:
	if not _gate.try_lock():
		return
	if _busy == 0 and Time.get_ticks_msec() - _used >= IDLE_MS:
		pieces = {}
	_gate.unlock()


## Outro molde a partir de agora: o de antes sai da memória.
static func change(to: String) -> void:
	_gate.lock()
	if to != path:
		path = to
		pieces = {}
	_gate.unlock()


static func _load() -> void:
	var file := FileAccess.open_compressed(path, FileAccess.READ, FileAccess.COMPRESSION_ZSTD)
	var info: Dictionary = JSON.parse_string(file.get_buffer(file.get_32()).get_string_from_utf8())
	var data := file.get_buffer(file.get_length() - file.get_position())
	bones = info.bones
	rest = _points(info.rest)
	for t in info.move:
		move[t] = _points(info.move[t])
	var read := {}
	for e in info.pieces:
		var n := int(e.verts)
		var at := int(e.at)
		var p := {"n": n, "mid": int(e.mid), "far": int(e.far), "last": int(e.last)}
		p.p = data.slice(at, at + n * 12).to_vector3_array(); at += n * 12
		p.nrm = data.slice(at, at + n * 12).to_vector3_array(); at += n * 12
		p.uv = data.slice(at, at + n * 8).to_vector2_array(); at += n * 8
		p.col = data.slice(at, at + n * 16).to_color_array(); at += n * 16
		p.bone = data.slice(at, at + n * 16).to_int32_array(); at += n * 16
		p.weight = data.slice(at, at + n * 16).to_float32_array(); at += n * 16
		p.tris = []
		for c in e.tris:
			p.tris.append(data.slice(at, at + int(c) * 4).to_int32_array()); at += int(c) * 4
		p.traits = {}
		for t in e.traits:
			var m := int(t[1])
			var ix := data.slice(at, at + m * 4).to_int32_array(); at += m * 4
			p.traits[t[0]] = [ix, _half(data, at, m), _half(data, at + m * 6, m)]
			at += m * 12
		read[String(e.name)] = p
	pieces = read


static func _points(a: Array) -> PackedVector3Array:
	var out := PackedVector3Array()
	for v in a:
		out.append(Vector3(v[0], v[1], v[2]))
	return out


static func _half(data: PackedByteArray, at: int, m: int) -> PackedVector3Array:
	var out := PackedVector3Array()
	out.resize(m)
	for i in m:
		out[i] = Vector3(data.decode_half(at), data.decode_half(at + 2), data.decode_half(at + 4))
		at += 6
	return out
