extends RefCounted
## #1320: o relevo miúdo de cada material, feito por código (nenhum arquivo): uma textura em camadas, uma por material, com a normal (RG), o
## tom (B, média 0,5 = a cor do jogo fica como é) e a rugosidade (A). Um pixel lê UMA camada: chão, rua, parede, telhado, madeira, metal
## e pano ganham relevo pelo preço de uma leitura. As camadas nascem numa tarefa de fundo (a abertura não espera) e até lá tudo segue liso.
## Os pedaços de shader (`CHUNK`) são os mesmos do terreno, da rua, dos prédios e da mata: a neve e o molhado do motor valem igual em todos.

const Shared := preload("res://Scenes/render/shared_make.gd")
const PLAIN := 0
const STONE := 1
const PLANKS := 2
const PLASTER := 3
const TILES := 4
const THATCH := 5
const GRASS := 6
const SOIL := 7
const ROCK := 8
const GRAVEL := 9
const METAL := 10
const FABRIC := 11
const SAND := 12
const SNOW := 13
const BOARDS := 14 ## tábuas em pé, sem emenda: porta e veneziana
const BARK := 15 ## casca: sulcos em pé, quebrados
const LAYERS := 16
const N := 128
const SEED := 1320
## Voltas da camada por unidade do mundo, na ordem das camadas (a pedra tem fiadas de ~18 cm; a palha é miúda).
const SCALES: Array[float] = [0.9, 1.05, 1.15, 0.6, 1.15, 1.6, 0.8, 0.8, 0.6, 0.9, 1.4, 3.0, 0.6, 0.35, 1.3, 1.0]
## O quanto a altura inclina a normal de cada camada.
const DEPTHS: Array[float] = [0.3, 0.55, 0.45, 0.3, 0.8, 0.7, 0.6, 0.55, 0.7, 0.7, 0.3, 0.6, 0.35, 0.3, 0.45, 0.8]
const Clouds := preload("res://Scenes/render/cloud_shade.gd")
const NEAR := 0.4 ## no padrão o relevo fica no primeiro plano (uns 10 m); além dele ninguém lê textura (#1320: 0,18 ms na rua inteira)
const WET := &"lw_wet"
const SNOW_NOW := &"lw_snow"

const CHUNK := """
uniform sampler2DArray detail : filter_linear_mipmap, repeat_enable;
uniform float detail_reach = 1.0; // até onde o relevo vai: 1 no nível Alto, NEAR no de perto
uniform float detail_on = 0.0; // 0 até a textura ficar pronta (ou desligado nas Opções)
global uniform float lw_wet; // 0 seco, 1 chão e paredes molhados (o tempo do motor)
global uniform float lw_snow; // 0..1, a neve que o motor diz no chão
const float SCALES[LAYER_COUNT] = float[](SCALE_LIST);
const float ROUGHS[LAYER_COUNT] = float[](ROUGH_LIST);
const float GRAIN = 5.3; // o grão da pedra vista de perto, em voltas a mais que a própria camada
// quanto do detalhe se vê com `spread` voltas da textura por ponto da tela: cheio até um ponto por ponto, nada a partir de quatro. Quem
// recebe 0 não lê a textura: na cidade vista de cima o relevo não custa nada
float detail_seen(vec3 per_x, vec3 per_y, float scale) {
	return 1.0 - smoothstep(0.007, 0.032, max(length(per_x), length(per_y)) * scale / detail_reach);
}
vec4 calm(vec4 d, float seen, float rough) {
	return mix(vec4(0.5, 0.5, 0.5, rough), d, seen);
}
// a base da superfície: `side` na horizontal, `rise` subindo a parede ou a água do telhado
void surface_axes(vec3 n, out vec3 side, out vec3 rise) {
	side = abs(n.y) > 0.98 ? vec3(1.0, 0.0, 0.0) : normalize(vec3(n.z, 0.0, -n.x));
	rise = cross(side, n);
}
"""

static var _array: Texture2DArray
static var _task := -1
static var _users: Array[WeakRef] = [] ## só o fio principal mexe
static var _gate := Mutex.new() ## `_waiting` e `_array`
static var _waiting: Array[WeakRef] = [] ## os que nasceram em outro fio, até o terreno deles entrar na cena
static var _images: Array[Image] = []


## O pedaço de shader com os números daqui.
static func chunk() -> String:
	return Clouds.chunk() + CHUNK.replace("LAYER_COUNT", str(LAYERS)).replace("SCALE_LIST", _numbers(SCALES)).replace("ROUGH_LIST", _numbers(ROUGH.map(func(v: Vector2) -> float: return (v.x + v.y) * 0.5)))


static func _numbers(list: Array) -> String:
	return ", ".join(list.map(func(v: float) -> String: return "%d.0 / 1000.0" % roundi(v * 1000.0)))


## `material` passa a usar as camadas (lisas enquanto não há textura) e as recebe quando ficarem prontas.
## Fora do fio principal o material fica à espera: na lista de todos, a textura pronta o mudaria aqui enquanto o outro fio ainda o monta.
static func use(material: ShaderMaterial) -> void:
	Clouds.use(material)
	if not Shared.on_main():
		_give(material)
		_gate.lock()
		_waiting.append(weakref(material))
		_gate.unlock()
		return
	_enlist(material)


static var _building := 0 ## montagens (terreno, mata da borda) em outro fio agora; só o fio principal conta


## Uma montagem que cria materiais vai para outro fio. Quem chama chama `finish` depois de unir a tarefa, também se jogar fora o resultado.
static func begin() -> void:
	_building += 1


## A montagem acabou. Com outra ainda em curso, ninguém entra: os materiais dela também estão na espera.
static func finish() -> void:
	_building -= 1
	if _building == 0:
		settle()


## Os que esperavam entram na lista (fio principal, sem nenhuma montagem em curso).
static func settle() -> void:
	_gate.lock()
	var ready_ones := _waiting
	_waiting = []
	_gate.unlock()
	for ref in ready_ones:
		var material: ShaderMaterial = ref.get_ref()
		if material != null:
			_enlist(material)


static func _enlist(material: ShaderMaterial) -> void:
	_users = _users.filter(func(ref: WeakRef) -> bool: return ref.get_ref() != null)
	if not _users.any(func(ref: WeakRef) -> bool: return ref.get_ref() == material):
		_users.append(weakref(material))
	_give(material)
	if _array == null and _task < 0 and DisplayServer.get_name() != "headless":
		_task = WorkerThreadPool.add_task(_paint, false, "relevo dos materiais")


static func _give(material: ShaderMaterial) -> void:
	_gate.lock()
	var painted := _array
	_gate.unlock()
	material.set_shader_parameter("detail", painted if painted != null else _flat())
	material.set_shader_parameter("detail_reach", 1.0 if Levels.of("surface") > 1 else NEAR)
	material.set_shader_parameter("detail_on", 1.0 if painted != null and Levels.on("surface") else 0.0)


const Levels := preload("res://Scenes/render/visual_levels.gd")
static var _watching := false


static func _refresh(key: String) -> void:
	if key == "surface":
		for ref in _users:
			var material: ShaderMaterial = ref.get_ref()
			if material != null:
				_give(material)


static func _paint() -> void:
	var made: Array[Image] = []
	for layer in LAYERS:
		made.append(image_of(layer))
	_done.call_deferred(made)


static func _done(made: Array[Image]) -> void:
	if _task >= 0:
		WorkerThreadPool.wait_for_task_completion(_task)
	var painted := Texture2DArray.new()
	painted.create_from_images(made)
	_gate.lock()
	_array = painted
	_gate.unlock()
	if not _watching:
		_watching = true
		Levels.watch(_refresh)
	_refresh("surface")


static func ready() -> bool:
	return _array != null


## Uma camada 1×1 sem relevo: o que se vê antes de a textura ficar pronta.
static func _flat() -> Texture2DArray:
	return Shared.once("detail_flat", func() -> Texture2DArray:
		var one := Image.create(1, 1, false, Image.FORMAT_RGBA8)
		one.fill(Color(0.5, 0.5, 0.5, 0.9))
		var all: Array[Image] = []
		for i in LAYERS:
			all.append(one)
		var made := Texture2DArray.new()
		made.create_from_images(all)
		return made)


## O tempo do motor nas superfícies (uma vez por mudança): molhado e nevado.
static var told := Vector2.ZERO ## testável: o molhado e a neve que as superfícies leem agora


static func weather(wet: float, snow: float) -> void:
	told = Vector2(wet, snow)
	RenderingServer.global_shader_parameter_set(WET, wet)
	RenderingServer.global_shader_parameter_set(SNOW_NOW, snow)


## Quanto tudo está molhado (0..1): o chão do motor e o que cai agora. Neve e chão congelado não brilham de molhado. Pura.
static func wetness(state: Dictionary) -> float:
	var ground := String(state.get("ground", "dry"))
	if ground in ["snow", "frozen"]:
		return 0.0
	var falling := String(state.get("precipitation", "none")) == "rain"
	var base := 0.75 if ground in ["wet", "mud", "heavy-mud"] else 0.0
	return clampf(maxf(base, 1.0 if falling else 0.0), 0.0, 1.0)


# --- as camadas -------------------------------------------------------------------------------------------------

static func _noise(salt: int, frequency: float, octaves := 3, kind := FastNoiseLite.TYPE_SIMPLEX_SMOOTH) -> PackedByteArray:
	var source := FastNoiseLite.new()
	source.seed = SEED + salt
	source.noise_type = kind
	source.frequency = frequency
	source.fractal_octaves = octaves
	if kind == FastNoiseLite.TYPE_CELLULAR: # a distância entre as duas pedras mais perto: a junta é o vale
		source.cellular_return_type = FastNoiseLite.RETURN_DISTANCE2_SUB
		source.fractal_type = FastNoiseLite.FRACTAL_NONE
	var image := source.get_seamless_image(N, N)
	image.convert(Image.FORMAT_L8)
	return image.get_data()


## A altura (0..1) de cada ponto da camada; todas emendam sem costura.
static func heights(layer: int) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	out.resize(N * N)
	var soft := _noise(layer, 0.03)
	var fine := _noise(layer + 50, 0.16, 2)
	var inv := 1.0 / 255.0
	match layer:
		STONE:
			var rows := 8
			for y in N:
				var row := y * rows / N
				var v := fposmod(float(y) * rows / N, 1.0)
				var cols := 4 + (row * 7) % 2
				for x in N:
					var i := y * N + x
					var u := fposmod(float(x) * cols / N + row * 0.37 + (soft[i] * inv - 0.5) * 0.015, 1.0)
					var joint := minf(minf(u, 1.0 - u) * N / cols, minf(v, 1.0 - v) * N / rows) # pontos até a junta
					out[i] = smoothstep(0.0, 1.8, joint + (fine[i] * inv - 0.5) * 0.6) * 0.5 + soft[i] * inv * 0.38 + fine[i] * inv * 0.12
		PLANKS:
			var boards := 6
			for y in N:
				var board := y * boards / N
				var v := fposmod(float(y) * boards / N, 1.0)
				var seam := (board * 53) % N if board % 3 == 0 else -N # tábua comprida: emenda só em uma de cada três
				for x in N:
					var i := y * N + x
					var edge := minf(v, 1.0 - v) * N / boards
					if seam >= 0:
						edge = minf(edge, float(absi((x - seam + N + N / 2) % N - N / 2)) + 0.9)
					var grain := absf(sin((v * 5.0 + soft[y * N + (x / 3 + board * 17) % N] * inv * 5.0 + board) * PI))
					out[i] = smoothstep(0.0, 1.8, edge) * 0.69 + grain * 0.16 + fine[((y * 3) % N) * N + x / 4] * inv * 0.15
		BOARDS:
			for y in N:
				for x in N:
					var i := y * N + x
					var line := float(x) * 5.0 / N
					var v := line - floorf(line)
					var grain := absf(sin((v * 4.0 + soft[((y / 3 + int(line) * 23) % N) * N + x] * inv * 4.0 + floorf(line)) * PI))
					out[i] = smoothstep(0.0, 1.8, minf(v, 1.0 - v) * N / 5.0) * 0.66 + grain * 0.18 + fine[(y / 4) * N + (x * 3) % N] * inv * 0.16
		BARK:
			for y in N:
				for x in N:
					var i := y * N + x
					var bend := (soft[i] * inv - 0.5) * 0.55
					var ridge := absf(sin((float(x) * 6.0 / N + bend) * PI)) # seis placas por volta da textura, de lado sinuoso
					var crack := smoothstep(0.62, 0.70, fine[((y * 2 + (x * 6 / N) * 41) % N) * N + (x / 6) % N] * inv) # e gretas curtas de través
					out[i] = clampf(smoothstep(0.05, 0.75, ridge) * 0.7 + fine[(y / 3) * N + x] * inv * 0.3 - crack * 0.10, 0.0, 1.0)
		TILES:
			var rows := 5
			var cols := 5
			for y in N:
				var line := float(y) * rows / N
				var row := int(line)
				var v := line - row
				for x in N:
					var i := y * N + x
					var u := fposmod(float(x) * cols / N + (0.5 if row % 2 == 1 else 0.0), 1.0)
					var round_ := sqrt(maxf(0.0, 1.0 - pow(u * 2.0 - 1.0, 2.0))) # a telha é um arco; a de cima cobre a de baixo
					out[i] = clampf(0.25 + round_ * 0.4 + v * 0.3 - (0.35 if v < 0.1 else 0.0) + (soft[i] * inv - 0.5) * 0.1, 0.0, 1.0)
		THATCH:
			for y in N:
				var bundle := fposmod(float(y) * 3.0 / N, 1.0)
				for x in N:
					var i := y * N + x
					out[i] = fine[(y / 8) * N + (x * 3) % N] * inv * 0.55 + soft[(y / 3) * N + x] * inv * 0.25 + (1.0 - bundle) * 0.2
		GRASS:
			for i in N * N:
				var tuft := maxf(fine[i], fine[(i + 37 * N + 19) % (N * N)]) * inv # duas folhagens sobrepostas: moitas, sem risco de direção
				out[i] = tuft * 0.65 + soft[i] * inv * 0.35
		SOIL:
			var pebbles := _noise(90, 0.09, 1, FastNoiseLite.TYPE_CELLULAR)
			for i in N * N:
				out[i] = soft[i] * inv * 0.5 + fine[i] * inv * 0.25 + smoothstep(0.55, 0.95, pebbles[i] * inv) * 0.25
		ROCK:
			var folds := _noise(91, 0.05, 4)
			for i in N * N: # dobras e grão, sem contorno fechado: pedra viva, não calçada
				out[i] = (1.0 - absf(folds[i] * inv * 2.0 - 1.0)) * 0.3 + soft[i] * inv * 0.4 + fine[i] * inv * 0.3
		GRAVEL:
			var stones := _noise(92, 0.075, 1, FastNoiseLite.TYPE_CELLULAR)
			for i in N * N:
				out[i] = smoothstep(0.02, 0.5, stones[i] * inv) * 0.75 + fine[i] * inv * 0.25
		METAL:
			for i in N * N:
				out[i] = 0.5 + (fine[(i / N) * N] * inv - 0.5) * 0.3 + (soft[i] * inv - 0.5) * 0.3
		FABRIC:
			for y in N:
				for x in N:
					var over := ((x / 4) + (y / 4)) % 2 == 0
					out[y * N + x] = 0.35 + 0.5 * absf(sin((x if over else y) * PI / 4.0)) + (soft[y * N + x] * inv - 0.5) * 0.15
		SAND:
			for y in N:
				for x in N:
					var i := y * N + x
					out[i] = 0.5 + 0.3 * sin((float(y) * 7.0 / N + soft[i] * inv * 1.6) * TAU) + (fine[i] * inv - 0.5) * 0.3
		PLASTER, SNOW:
			for i in N * N:
				out[i] = soft[i] * inv * 0.8 + fine[i] * inv * 0.2
		_:
			for i in N * N:
				out[i] = soft[i] * inv * 0.4 + fine[i] * inv * 0.6
	return out


## O quanto o tom varia com a altura e a rugosidade da camada (no alto e no fundo).
const TONES: Array[float] = [0.05, 0.10, 0.10, 0.05, 0.13, 0.18, 0.18, 0.13, 0.12, 0.14, 0.05, 0.10, 0.07, 0.03, 0.10, 0.20]
const ROUGH: Array[Vector2] = [Vector2(0.85, 0.95), Vector2(0.8, 0.97), Vector2(0.72, 0.92), Vector2(0.88, 0.96), Vector2(0.68, 0.95),
	Vector2(0.92, 1.0), Vector2(0.86, 1.0), Vector2(0.9, 1.0), Vector2(0.72, 0.95), Vector2(0.78, 1.0), Vector2(0.32, 0.5), Vector2(0.9, 1.0),
	Vector2(0.82, 0.95), Vector2(0.6, 0.8), Vector2(0.72, 0.92), Vector2(0.85, 1.0)]


static func image_of(layer: int) -> Image:
	var h := heights(layer)
	var mean := 0.0
	for v in h:
		mean += v
	mean /= h.size()
	var data := PackedByteArray()
	data.resize(N * N * 4)
	var steep := DEPTHS[layer]
	var tone := TONES[layer]
	var rough := ROUGH[layer]
	for y in N:
		var up := ((y + N - 1) % N) * N
		var down := ((y + 1) % N) * N
		var row := y * N
		for x in N:
			var here := h[row + x]
			var dx := (h[row + (x + N - 1) % N] - h[row + (x + 1) % N]) * steep
			var dy := (h[up + x] - h[down + x]) * steep
			var k := 127.0 / sqrt(dx * dx + dy * dy + 1.0)
			var at := (row + x) * 4
			data[at] = int(128.0 + dx * k)
			data[at + 1] = int(128.0 + dy * k)
			data[at + 2] = clampi(int(127.5 + (here - mean) * tone * 255.0), 0, 255)
			data[at + 3] = int(lerpf(rough.y, rough.x, clampf(here, 0.0, 1.0)) * 255.0)
	var image := Image.create_from_data(N, N, false, Image.FORMAT_RGBA8, data)
	image.generate_mipmaps()
	return image
