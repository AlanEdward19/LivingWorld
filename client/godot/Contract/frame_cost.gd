extends RefCounted
## Custo por etapa do que chega do servidor (AD-188, medida com o mundo rodando): microssegundos somados de ler o JSON,
## conferir o contrato e aplicar o delta. Só contadores estáticos; o `bench` do `dev_steps.gd` zera e imprime.

static var usec: Dictionary = {}
static var count: Dictionary = {}
## #447: o desenho por fatias (NPCs, prédios) corta pelo relógio de parede; o runner de testes liga isto para o que nasce no quadro
## ser o mesmo com a máquina carregada. No jogo fica desligado.
static var unbounded_slices := false


## #536: o servidor de desenho aceita criar malhas e instâncias num fio do WorkerThreadPool? Com placa (Forward+/Mobile/Compatibility)
## sim: os donos de RID deles são seguros entre fios. No `--headless` (servidor de desenho vazio, o dos testes e da CI) não: criar
## malha fora do fio principal corrompia os RIDs e o Godot caía ao sair. Aí só os dados vão para a tarefa; a malha nasce no fio principal.
static func render_off_thread() -> bool:
	return DisplayServer.get_name() != "headless"


static func add(stage: String, since_usec: int, in_frame := true) -> void:
	var spent := Time.get_ticks_usec() - since_usec
	usec[stage] = int(usec.get(stage, 0)) + spent
	count[stage] = int(count.get(stage, 0)) + 1
	if not in_frame:
		return
	var frame := Engine.get_process_frames()
	if frame != _frame:
		_frame = frame
		_frame_usec = 0
	_frame_usec += spent


static var _frame := -1
static var _frame_usec := 0


## #561: µs medidos (somados pelo `add`) no quadro corrente: o trabalho que pode esperar (o pré-aquecimento) usa só quadro folgado.
static func frame_usec() -> int:
	return _frame_usec if _frame == Engine.get_process_frames() else 0


const FRAME_SLICE_MS := 16.0 ## #561: o que as fatias (prédios, pessoas, chão) gastam juntas num quadro; cada uma tinha o seu teto e somavam 50+


## A fatia que cabe neste quadro: a própria (`own_ms`) ou o que sobra das outras etapas medidas, nunca menos que `MIN_SLICE_MS`.
static func slice_ms(own_ms: float) -> float:
	return clampf(FRAME_SLICE_MS - frame_usec() / 1000.0, MIN_SLICE_MS, own_ms)


const MIN_SLICE_MS := 1.0


static func reset() -> void:
	usec = {}
	count = {}


## "apply=12.3ms/400 parse=..." (ms somados no período / quantas vezes).
static func report() -> String:
	var parts: Array[String] = []
	var keys := usec.keys()
	keys.sort()
	for key in keys:
		parts.append("%s=%.1fms/%d" % [key, usec[key] / 1000.0, count[key]])
	return " ".join(parts)
