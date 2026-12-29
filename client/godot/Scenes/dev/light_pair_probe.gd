extends SceneTree
## #1379: o caso mínimo da luz presa a uma peça solta. Precisa de placa de vídeo (sem tela o Godot não liga luz e peça):
##   godot --path client/godot --resolution 160x90 -s res://Scenes/dev/light_pair_probe.gd
## Conta o aviso "did not unpair geometries from light" em cada jeito de esconder a peça. Sai 1 se a troca do jogo (`draw_piece`) o der,
## ou se `layers = 0` puro deixar de dar: aí o Godot foi consertado e a troca pode sair.

const FarMerge := preload("res://Scenes/render/npc_far_merge.gd")
const FRAMES := 4


class Ear extends Logger:
	var heard := 0

	func _log_error(_function: String, _file: String, _line: int, code: String, rationale: String, _editor: bool, _kind: int, _traces: Array[ScriptBacktrace]) -> void:
		if (code + rationale).contains("did not unpair"):
			heard += 1


func _initialize() -> void:
	_run()


func _run() -> void:
	var ear := Ear.new()
	OS.add_logger(ear)
	var camera := Camera3D.new()
	camera.position.z = 4.0
	root.add_child(camera)
	var raw: int = await _heard(ear, func(piece: MeshInstance3D) -> void: piece.layers = 0)
	var game: int = await _heard(ear, func(piece: MeshInstance3D) -> void: FarMerge.draw_piece(piece, false))
	print("avisos: layers = 0 puro=", raw, " troca do jogo=", game)
	quit(0 if raw > 0 and game == 0 else 1)


func _heard(ear: Ear, hide: Callable) -> int:
	var before := ear.heard
	var light := OmniLight3D.new()
	root.add_child(light)
	var piece := MeshInstance3D.new()
	piece.mesh = BoxMesh.new()
	root.add_child(piece)
	await _frames()
	hide.call(piece)
	await _frames()
	piece.free()
	await _frames()
	light.free()
	await _frames()
	return ear.heard - before


func _frames() -> void:
	for _i in FRAMES:
		await process_frame
