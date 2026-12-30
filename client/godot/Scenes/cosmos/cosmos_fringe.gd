extends Node3D
## #689: a mata não acaba na borda do mapa. Na subida, as árvores do jogo (mesma malha, mesma estação, mesmo sorteio) continuam para fora numa
## faixa que rareia até sumir; dali em diante são as do planeta, do mesmo tamanho. Montada fora do quadro e só enquanto a passagem se vê.

const Scenery := preload("res://Scenes/scenery.gd")
const Land := preload("res://Scenes/cosmos/cosmos_land.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

var trees: Scenery
var wide_m := 0.0
var _task := -1
var _made: Array = [null]


## `stage`: o de `cosmos_host.stage()`.
func setup(stage: Dictionary) -> void:
	var size := Vector2i(stage.size)
	var cell_m: float = stage.cell_m
	var climate: Dictionary = stage.get("climate", {}).duplicate(true)
	var mouths := Land.river_mouths(stage.get("rivers", {}), size, cell_m)
	wide_m = Land.fringe_m(size, cell_m)
	var made := _made
	var build := func() -> void:
		var forest := Scenery.new()
		forest.build(Land.fringe_cells(size, cell_m, mouths), {}, [])
		forest.apply_season(climate)
		made[0] = forest
	if not FrameCost.render_off_thread(): # sem placa: nós e malhas só no fio principal
		build.call()
		return
	Detail.begin()
	_task = WorkerThreadPool.add_task(build)


func ready_now() -> bool:
	return trees != null


## `shown` 0..1: a mata cresce da borda para fora. Falso `drawn` = o mapa não se vê, nada se desenha.
func follow(shown: float, drawn: bool) -> void:
	if trees == null:
		if _task >= 0 and not WorkerThreadPool.is_task_completed(_task):
			return
		_join()
		if _made[0] == null:
			return
		trees = _made[0]
		_made[0] = null
		add_child(trees)
	visible = drawn and shown > 0.0
	if not visible:
		return
	for part in trees.get_children():
		var many := part as MultiMeshInstance3D
		if many != null and many.multimesh != null:
			var count := int(ceil(many.multimesh.instance_count * clampf(shown, 0.0, 1.0)))
			if many.multimesh.visible_instance_count != count:
				many.multimesh.visible_instance_count = count


func _join() -> void:
	if _task >= 0:
		WorkerThreadPool.wait_for_task_completion(_task)
		_task = -1
		Detail.finish()


func _exit_tree() -> void:
	_join()
	if _made[0] != null:
		_made[0].free()
		_made[0] = null
