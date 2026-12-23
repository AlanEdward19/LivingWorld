extends "res://tests/test_base.gd"
## #546: a partida até o título só lê o menu. Os scripts do jogo e dos roteiros vêm depois do título na tela, e
## entrar no mundo nunca depende de a leitura em segundo plano ter acabado. Tempo de verdade: `bash scripts/client-open.sh`.

const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const Sandbox := preload("res://tests/test_menu_wizard_539.gd")
const WarmReader := preload("res://Scenes/menu/warm_reader.gd")
const BOOT := "res://Scenes/boot.gd"
const LATE := ["res://Scenes/app.gd", "res://Scenes/world_view.gd", "res://Scenes/dev_steps.gd", "res://Scenes/dev/reel_steps.gd",
	"res://Scenes/menu/menu_steps.gd", "res://Scenes/render/building_renderer.gd", "res://Scenes/render/terrain_renderer.gd",
	"res://Scenes/render/ground_renderer.gd", "res://Store/world_store.gd", "res://Scenes/family_builder.gd", "res://Scenes/menu/menu_stage.gd"]


## Tudo o que `path` lê para existir: o `extends` por caminho e os `preload`, de um em um.
static func graph(path: String) -> Dictionary:
	var seen := {}
	var queue: Array[String] = [path]
	var regex := RegEx.create_from_string("(?m)^[^#\\n]*?(?:preload\\(|^extends )\"(res://[^\"]+\\.gd)\"")
	while not queue.is_empty():
		var at: String = queue.pop_back()
		if seen.has(at):
			continue
		seen[at] = true
		for hit in regex.search_all(FileAccess.get_file_as_string(at)):
			queue.append(hit.get_string(1))
	return seen


func test_the_title_does_not_wait_for_the_scripts_of_the_game() -> void:
	var read := graph(BOOT)
	check(read.has("res://Scenes/main_menu.gd") and read.has("res://Scenes/menu/title_screen.gd"), "o título está no grafo: %d scripts" % read.size())
	for path in LATE:
		check(not read.has(path), "%s é lido antes do título: a partida paga a compilação dele" % path)


## #1093: os roteiros de gravação e medida só são lidos por quem os pede com `--steps`.
func test_the_game_does_not_read_the_recording_scripts() -> void:
	var read := graph("res://Scenes/app.gd")
	check(read.size() > 100, "o jogo está no grafo: %d scripts" % read.size())
	for path in ["res://Scenes/dev_steps.gd", "res://Scenes/dev/reel_steps.gd"]:
		check(not read.has(path), "%s é lido por quem só joga" % path)
	var reel = load("res://Scenes/dev/reel_steps.gd")
	reel.pace = 0.25
	eq(preload("res://Scenes/dev/step_args.gd").ReelSteps.pace, 0.25, "o jogo divide pelo ritmo que a gravação pôs")
	reel.pace = 1.0


func test_the_game_is_read_after_the_title_and_opens_the_world() -> void:
	var boot = load(BOOT).new()
	boot.quit_fn = func(): pass
	tree.root.add_child(boot)
	check(await wait_until(func() -> bool: return WarmReader.pending(boot.APP) or WarmReader._kept.has(boot.APP), 60),
		"com o título na tela, a leitura do jogo começa sozinha")
	check(boot.menu != null and boot.menu.title.visible, "com o jogador ainda no título")
	var script: GDScript = boot._app_script() # clicou antes de acabar: espera só o que falta
	eq(script.resource_path, boot.APP, "os scripts do jogo")
	eq(boot._app_script(), script, "guardados: voltar ao mundo não os lê de novo")
	boot.free()


func test_entering_at_once_does_not_need_the_background_read() -> void:
	var boot = load(BOOT).new()
	eq(boot._app_script().resource_path, boot.APP, "sem leitura em segundo plano, lê na hora")
	boot.free()


## Quem escolhe o mundo com a leitura ainda em curso vê "Entrando no mundo", com os quadros andando, e só entra quando ela acaba.
func test_entering_during_the_background_read_keeps_the_loading_screen_alive() -> void:
	var boot = load(BOOT).new()
	boot.quit_fn = func(): pass
	var reading: Array = [true]
	boot.app_reading = func() -> bool: return reading[0]
	tree.root.add_child(boot)
	boot.settings.path = "user://teste_546.cfg"
	boot.menu._enter_world()
	boot.menu._enter_world() # dois cliques não abrem dois mundos
	for _i in 3:
		await tree.process_frame
	check(boot.app == null and boot.menu != null, "o jogo espera a leitura sem prender o quadro")
	if boot.menu != null:
		check(boot.menu.loading.is_visible_in_tree() and not boot.menu.title.visible, "com a tela de entrada à vista")
	reading[0] = false
	check(await wait_until(func() -> bool: return boot.app != null, 10), "acabou a leitura: entra")
	eq(boot.menu, null, "e o menu sai")
	DirAccess.remove_absolute(ProjectSettings.globalize_path("user://teste_546.cfg"))
	boot.free()


## O menu apaga as marcas do pedido (início rápido, Continuar) assim que ele volta; quem espera a leitura entra com elas assim mesmo.
func test_the_body_of_who_enters_during_the_read_is_not_lost() -> void:
	var worlds: Array = []
	var kinds: Array = []
	for remembered in [false, true]: # o 1º clique cria o mundo; o 2º o retoma, com corpo lembrado
		var boot = load(BOOT).new()
		boot.quit_fn = func(): pass
		var reading: Array = [true]
		boot.app_reading = func() -> bool: return reading[0]
		tree.root.add_child(boot)
		boot.settings.path = "user://teste_546.cfg"
		boot.menu.api = ApiClient.new(Sandbox.new()._creating_transport(worlds))
		boot.menu.api.validate_shapes = false
		boot.menu.wizard.poll_seconds = 0.0
		await boot.menu.refresh_server()
		if remembered:
			boot.settings.remember_body(String(worlds[0].name), 7)
		boot.child_entered_tree.connect(func(node: Node): if node == boot.app: kinds.append([node.quick_start, node.resume_body, node.fresh_world]))
		await boot.menu.quick_start("sandbox-casal")
		check(boot.app == null and boot.menu != null and boot.menu.loading.visible, "espera com a tela de entrada")
		reading[0] = false
		check(await wait_until(func() -> bool: return boot.app != null, 10), "entra")
		boot.free()
	DirAccess.remove_absolute(ProjectSettings.globalize_path("user://teste_546.cfg"))
	eq(kinds, [[true, false, false], [false, true, false]], "[início rápido, corpo da última sessão, mundo novo] de cada entrada")


func test_steps_are_read_from_the_command_line_without_the_dev_script() -> void:
	var StepArgs := preload("res://Scenes/dev/step_args.gd")
	eq(StepArgs.parse(["--steps", "menu;wait:1"]), ["menu", "wait:1"], "o roteiro")
	eq(StepArgs.parse(["--x"]), [], "sem roteiro")
	eq(preload("res://Scenes/dev_steps.gd").parse(["--steps", "a;b"]), ["a", "b"], "o dev_steps lê o mesmo")


class FakeReel extends RefCounted:
	var asked: Array = []

	func run_menu_step(_boot: Node, name: String, _arg: String) -> bool:
		asked.append(name)
		return false


## #1032: `client-open.sh` mede com `menu;opened;quit`: o `menu` não pode ler o roteiro de gravação, que o jogador não lê.
func test_the_menu_step_does_not_read_the_recording_script() -> void:
	var steps = load("res://Scenes/menu/menu_steps.gd")
	var boot = load(BOOT).new()
	var kept: Callable = steps.reel
	var reel := FakeReel.new()
	var reads: Array = [0]
	steps.reel = func():
		reads[0] += 1
		return reel
	await steps.run(boot, ["menu"])
	eq(reads[0], 0, "leituras do roteiro de gravação no passo `menu`")
	await steps.run(boot, ["menu", "cut"])
	eq(reel.asked, ["cut"], "o passo da gravação ainda chega a ele")
	steps.reel = kept
	boot.free()


## #1093: a leitura de mentira: cada parte leva `ms` e deixa o nome em `read`.
func _slow_reader(read: Array, ms: int) -> Callable:
	var kept: Callable = WarmReader.read
	WarmReader.read = func(path: String) -> Resource:
		read.append(path)
		OS.delay_msec(ms)
		return null
	return kept


func test_the_parts_of_the_background_read_exist_and_end_in_the_whole_game() -> void:
	for path in WarmReader.STAGE + WarmReader.GAME:
		check(ResourceLoader.exists(path), "%s não existe mais: tirar ou renomear em warm_reader.gd" % path)
	check(WarmReader.GAME.has("res://Scenes/app.gd"), "o jogo")
	eq(WarmReader.STAGE.back(), "res://Scenes/menu/menu_stage.gd", "o fundo do título")


## Fechar no meio da leitura: a parte em curso acaba, as outras não começam, e só então o jogo sai.
func test_closing_during_the_background_read_waits_only_for_the_part_in_course() -> void:
	WarmReader.finish()
	var read: Array = []
	var kept := _slow_reader(read, 120)
	var boot = load(BOOT).new()
	var quits: Array = []
	boot.quit_fn = func(): quits.append(WarmReader.busy())
	tree.root.add_child(boot)
	WarmReader.want(["a", "b", "c"])
	await wait_until(func() -> bool: return not read.is_empty(), 60)
	var started := Time.get_ticks_msec()
	boot.quit_gracefully()
	WarmReader.want(["c", "d"]) # o retrato do mundo chega enquanto se espera
	await wait_until(func() -> bool: return not quits.is_empty(), 120)
	eq(quits, [false], "sai uma vez, sem leitura em curso")
	check(Time.get_ticks_msec() - started < 1000, "em menos de 1 s: %d ms" % (Time.get_ticks_msec() - started))
	eq(read.size(), 1, "as partes que faltavam não são lidas: %s" % [read])
	check(WarmReader.pending("c") and WarmReader.pending("d") and not WarmReader.busy(), "quem esperava uma delas não a lê na hora de sair")
	boot.free()
	WarmReader.want(["c"]) # um menu novo na mesma sessão retoma
	check(await wait_until(func() -> bool: return not WarmReader.pending("c"), 60), "pedida de novo, é lida")
	WarmReader.finish()
	WarmReader.read = kept
	WarmReader._dropped.clear()
	for name in ["a", "b", "c", "d"]:
		WarmReader._kept.erase(name)


## Máquina muito carregada: a parte em curso passa de 1 s, e o jogo não sai no meio dela.
func test_closing_waits_for_a_part_that_takes_longer_than_usual() -> void:
	WarmReader.finish()
	var read: Array = []
	var kept := _slow_reader(read, 1400)
	var boot = load(BOOT).new()
	var quits: Array = []
	boot.quit_fn = func(): quits.append(WarmReader.busy())
	tree.root.add_child(boot)
	WarmReader.want(["a", "b"])
	await wait_until(func() -> bool: return not read.is_empty(), 60)
	await boot.quit_gracefully()
	eq(quits, [false], "sai uma vez, com a parte acabada")
	eq(read, ["a"], "e só ela")
	boot.free()
	WarmReader.read = kept
	WarmReader._dropped.clear()
	WarmReader._kept.erase("a")
