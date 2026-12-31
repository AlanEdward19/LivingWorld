extends RefCounted
## #1308: uma tecla, dois jeitos: o toque faz uma coisa ao soltar, segurar faz a outra na hora em que passa de HOLD_MS. Vale para tecla, botão do
## mouse e do controle (`PlayPrefs.is_key`).

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const HOLD_MS := 280

var _down := {} ## id -> quando desceu (ms)


## Verdadeiro = o evento era da ação. `node` dá a árvore de onde sai o relógio; fora dela, quem decide é o soltar.
func handle(event: InputEvent, id: String, node: Node, tap: Callable, hold: Callable) -> bool:
	if not PlayPrefs.is_key(event, id):
		return false
	if event.is_echo():
		return true
	if event.is_pressed():
		var at := Time.get_ticks_msec()
		_down[id] = at
		if node.is_inside_tree():
			node.get_tree().create_timer(HOLD_MS / 1000.0, true, false, true).timeout.connect(func():
				if _down.get(id, -1) == at:
					_down.erase(id)
					hold.call())
	elif _down.has(id):
		var held: int = Time.get_ticks_msec() - _down[id]
		_down.erase(id)
		(tap if held < HOLD_MS else hold).call()
	return true


## O que estava apertado deixa de contar (uma janela abriu por cima).
func drop() -> void:
	_down.clear()
