extends SceneTree
## #1384: uma tarefa de fundo que ninguém recolhe derruba o jogo na saída (o Godot a solta depois de desligar o GDScript). Aqui a vista do espaço
## pede a pintura do chão, fecha no quadro seguinte, e o processo sai. O código de saída tem de ser 0; `test_exit_1384.gd` o confere.
## Uso: bash scripts/godot-dev.sh --headless --path client/godot --script res://Scenes/dev/exit_probe.gd [-- solta]
## `solta` = uma tarefa largada de propósito, para saber se este Godot ainda cai com ela.

const Host := preload("res://Scenes/cosmos/cosmos_host.gd")
const LateFree := preload("res://Contract/late_free.gd")


class Store:
	extends RefCounted
	var map_size := Vector2i(200, 200)
	var terrain := {}
	var rivers := {}
	var climate := {}


class App:
	extends RefCounted
	var store := Store.new()
	var rig = null


func _initialize() -> void:
	_leave.call_deferred()


func _leave() -> void:
	if OS.get_cmdline_user_args().has("solta"):
		var box: Array = [null]
		WorkerThreadPool.add_task(func() -> void: box[0] = 1)
	else:
		var app := App.new()
		for x in 200:
			for y in 200:
				app.store.terrain[Vector2i(x, y)] = 0
		var host = Host.new(app)
		host.paint_ground(func(_painted: Dictionary) -> void: pass)
		await process_frame
		host.release_map()
		host = null
	await create_timer(0.5).timeout
	LateFree.join() # como o transporte do jogo, ao sair da árvore
	quit()
