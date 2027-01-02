extends SceneTree
## Runner headless. Uso: godot --headless --path client/godot --script res://tests/run.gd -- [--filter arquivo::teste] [--files arquivo,arquivo]
## Cada tests/test_*.gd define métodos test_* (podem usar await). Sai com 1 se algo falhar.


const FrameCost := preload("res://Contract/frame_cost.gd")
const TEST_TIMEOUT := 60.0 ## segundos por teste


## Erro de script (ex.: chamada em nulo) não derruba o teste sozinho: o motor só imprime e segue. Este Logger o captura
## para o runner marcar o teste como FALHA em vez de `ok` (antes só o grep do client-test.sh barrava).
class ScriptErrorLogger extends Logger:
	var messages: Array[String] = []

	func _log_error(_function: String, _file: String, _line: int, code: String, rationale: String, _editor_notify: bool, error_type: int, _script_backtraces: Array) -> void:
		if error_type == ERROR_TYPE_SCRIPT:
			messages.append(rationale if rationale != "" else code)


func _init() -> void:
	await process_frame # a árvore só existe de verdade após o primeiro frame
	var filter := ""
	var only: PackedStringArray = []
	var args := OS.get_cmdline_user_args()
	for i in args.size():
		if args[i] == "--filter" and i + 1 < args.size():
			filter = args[i + 1]
		if args[i] == "--files" and i + 1 < args.size():
			only = args[i + 1].split(",", false) # #1329: a parte deste runner
	var file_filter := filter.get_slice("::", 0)
	var test_filter := filter.get_slice("::", 1) if "::" in filter else ""

	var script_errors := ScriptErrorLogger.new()
	OS.add_logger(script_errors)
	var passed := 0
	var failed := 0
	var ran := 0
	var files: Array[String] = []
	for file in DirAccess.get_files_at("res://tests"):
		if file.begins_with("test_") and file.ends_with(".gd") and file != "test_base.gd":
			files.append(file)
	files.sort()
	var admin_token := OS.get_environment("LW_ADMIN_TOKEN") # o ambiente é do processo: teste que liga a API o muda
	for file in files:
		var name := file.trim_suffix(".gd")
		if file_filter != "" and name != file_filter:
			continue
		if not only.is_empty() and name not in only:
			continue
		var script: GDScript = load("res://tests/" + file)
		for method in script.get_script_method_list():
			if not String(method.name).begins_with("test_"):
				continue
			if test_filter != "" and method.name != test_filter:
				continue
			if admin_token == "": OS.unset_environment("LW_ADMIN_TOKEN")
			else: OS.set_environment("LW_ADMIN_TOKEN", admin_token)
			load("res://Scenes/npc_actor.gd").frozen = false # #689: é estático; um app pausado do teste anterior, ainda na fila de saída, congelava os bonecos deste
			FrameCost.unbounded_slices = true # #447: o desenho por fatias não corta pelo relógio de parede nos testes
			var scale := _scale()
			var instance = script.new()
			instance.tree = self
			ran += 1
			var errors_before := script_errors.messages.size()
			# Vigia: teste pendurado (await que nunca volta) derruba o runner com falha e nome, em vez de travar o gate.
			var finished := [false]
			var running := "%s::%s" % [name, method.name]
			create_timer(TEST_TIMEOUT).timeout.connect(func():
				if not finished[0]:
					print("  FAIL %s (sem terminar em %d s)" % [running, int(TEST_TIMEOUT)])
					print("client-test: teste pendurado")
					quit(1))
			await instance.call(method.name)
			finished[0] = true
			await _clear("%s::%s" % [name, method.name])
			instance.after()
			if _scale() != scale: # #214: a escala do mundo é estática; o teste que abre um mundo inteiro deixava o andar de 3 m para o seguinte
				print("  escala trocada por %s::%s" % [name, method.name])
				load("res://Scenes/grid.gd").use_scale(scale)
			load("res://Scenes/play_prefs.gd").reset() # #1308: teclas trocadas e "o último foi o controle" são estáticos
			load("res://Scenes/pad_menus.gd").set_on(false)
			load("res://lang/lang.gd").off() # #1373: quem abre o jogo inteiro põe o idioma do sistema
			for message in script_errors.messages.slice(errors_before):
				instance.failures.append("SCRIPT ERROR: " + message)
			if instance.failures.is_empty():
				passed += 1
				print("  ok   %s::%s" % [name, method.name])
			else:
				failed += 1
				print("  FAIL %s::%s" % [name, method.name])
				for message in instance.failures:
					print("       - ", message)
	print("client-test: %d passed, %d failed" % [passed, failed])
	if ran == 0:
		print("client-test: nenhum teste casou com o filtro '%s'" % filter)
	quit(1 if (failed > 0 or ran == 0) else 0)


## #982: o que um teste esquece na raiz não segue vivo no seguinte: um app solto tenta reconectar para sempre e muda a contagem de nós dos
## outros. O que o próprio teste já mandou soltar (`queue_free`) sai antes; o resto sai aqui e diz de quem é.
func _clear(owner: String) -> void:
	await process_frame
	await process_frame
	for left in root.get_children():
		if is_instance_valid(left) and not left.is_queued_for_deletion():
			print("  sobra de %s na raiz: %s" % [owner, left])
			left.free()


func _scale() -> Dictionary:
	var grid = load("res://Scenes/grid.gd")
	return {"cellMeters": grid.cell_meters, "floorMeters": grid.floor_meters, "doorMeters": grid.door_meters, "doorWidthMeters": grid.door_width_meters,
		"windowSillMeters": grid.window_sill_meters, "windowMeters": grid.window_meters, "trees": grid.trees}
