extends Node
## #1369: enquanto os filmes passam, o mundo espera e a cidade atrás deles não é desenhada nem atualizada. A espera é a pausa de popup (#240): o motor só a
## honra a quem joga sozinho (num mundo com mais gente é só a tela), solta se o jogo cair ou não a renovar, e o app que sai a solta aqui.

var _app: Node
var _view: Viewport
var _was := false
var _modes := {} ## nó 3D do app -> o modo de processamento de antes


func _init(app: Node) -> void:
	_app = app
	name = "FilmQuiet"


func _enter_tree() -> void:
	if _app.popup_hold != null:
		_app.popup_hold.set_reason("film", true)
	_view = get_viewport()
	_was = _view.disable_3d
	_view.disable_3d = true # o filme tem a viewport dele
	for child in _app.get_children():
		if child is Node3D:
			_modes[child] = child.process_mode
			child.process_mode = Node.PROCESS_MODE_DISABLED


func _exit_tree() -> void:
	_view.disable_3d = _was
	for child in _modes:
		if is_instance_valid(child):
			child.process_mode = _modes[child]
	_modes.clear()
	if _app.popup_hold != null:
		_app.popup_hold.set_reason("film", false)
