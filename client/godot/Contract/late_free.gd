extends RefCounted
## #536: soltar um retrato grande (o JSON lido do mundo da metrópole: 4 MB, centenas de milhares de dicionários e textos) custava 100–250 ms
## no fio principal, no fim do quadro em que ele foi aplicado, sem aparecer em medida nenhuma. `drop` guarda a referência e, no quadro
## seguinte (quando quem o usou já o soltou), a última referência cai numa tarefa do WorkerThreadPool: o que só o retrato segurava é
## liberado lá. Só dados (Dictionary/Array/String/números; nada de Object): a contagem de referências deles é atômica. Nos testes (fatias
## sem limite) não guarda nada: solta na hora, como antes.

const FrameCost := preload("res://Contract/frame_cost.gd")

static var _bag: Array = []
static var _tasks: Array[int] = []
static var _armed := false
static var dropped := 0 ## testável: quantos pacotes foram soltos fora do fio principal


static func drop(value: Variant) -> void:
	var tree := Engine.get_main_loop() as SceneTree
	if FrameCost.unbounded_slices or tree == null:
		return
	_bag.append(value)
	_arm(tree)


static func _arm(tree: SceneTree) -> void:
	if not _armed and tree != null:
		_armed = true
		tree.process_frame.connect(_flush, CONNECT_ONE_SHOT)


static func _flush() -> void:
	_armed = false
	for id in _tasks.duplicate():
		if WorkerThreadPool.is_task_completed(id):
			WorkerThreadPool.wait_for_task_completion(id)
			_tasks.erase(id)
	if not _bag.is_empty():
		var bag := _bag
		_bag = []
		dropped += 1
		_tasks.append(WorkerThreadPool.add_task(func(): bag.clear()))
	if not _tasks.is_empty():
		_arm(Engine.get_main_loop() as SceneTree) # volta no próximo quadro para recolher a tarefa


## #575: recolhe uma tarefa que ninguém mais espera (uma leitura cancelada): o dono sai na hora e ela é unida quando acabar.
static func adopt(task: int) -> void:
	_tasks.append(task)
	_arm(Engine.get_main_loop() as SceneTree)


## #536/#542: ao fechar (o transporte sai da árvore), une as solturas em andamento: nenhum fio segue soltando enquanto o Godot desliga.
static func join() -> void:
	for id in _tasks:
		WorkerThreadPool.wait_for_task_completion(id)
	_tasks.clear()
