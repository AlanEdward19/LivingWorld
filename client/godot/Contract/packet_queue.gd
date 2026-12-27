extends RefCounted
## #1092: os pacotes do canal na ordem em que chegaram, com o grande lido FORA do quadro. A primeira atualização depois de trocar de cidade
## traz a cidade quase inteira: ler, conferir e interpretar isso no fio principal parava o jogo por 0,3 s. O pequeno é lido na hora; se há
## um grande na frente, espera por ele: a ordem das atualizações nunca muda.

const Cost := preload("res://Contract/frame_cost.gd")
const CursorStream := preload("res://Contract/cursor_stream.gd")

const BIG_BYTES := 40000 ## abaixo disto a leitura custa menos que ~1 ms: a tarefa e o quadro de espera não compensam

var read_ahead: Callable = Callable() ## (dado já lido) -> void, na tarefa: o que mais o dono do canal quer pronto; só função estática
var _slots: Array = [] ## [caixa com o dado, tarefa (-1 = já lido)]


func push(bytes: PackedByteArray) -> void:
	if bytes.size() < BIG_BYTES:
		var started := Time.get_ticks_usec()
		_slots.append([[JSON.parse_string(bytes.get_string_from_utf8())], -1])
		Cost.add("parse", started)
		return
	var box: Array = [null]
	var task := WorkerThreadPool.add_task(_read.bind(box, bytes, read_ahead))
	CursorStream.track(Engine.get_main_loop(), task)
	_slots.append([box, task])


static func _read(box: Array, bytes: PackedByteArray, more: Callable) -> void:
	var data: Variant = JSON.parse_string(bytes.get_string_from_utf8())
	if data != null and more.is_valid():
		more.call(data)
	box[0] = data


## O próximo já lido, na ordem, em [dado]; [] = nada pronto. O que não é JSON é descartado aqui.
func take() -> Array:
	while not _slots.is_empty():
		var slot: Array = _slots[0]
		if slot[1] >= 0 and not CursorStream.finished(slot[1]):
			return []
		_slots.pop_front()
		if slot[0][0] != null:
			return [slot[0][0]]
	return []


func waiting() -> bool:
	return not _slots.is_empty()


func clear() -> void:
	_slots.clear() # a tarefa em curso é unida pelo recolhedor do `CursorStream`
