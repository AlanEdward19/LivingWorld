extends "res://tests/test_base.gd"
## #546: a partida até o título só lê o menu. Os scripts do jogo e dos roteiros vêm depois do título na tela, e
## entrar no mundo nunca depende de a leitura em segundo plano ter acabado. Tempo de verdade: `bash scripts/client-open.sh`.

const FakeTransport := preload("res://tests/fake_transport.gd")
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


func test_the_game_is_read_after_the_title_and_opens_the_world() -> void:
	var boot = load(BOOT).new()
	boot.quit_fn = func(): pass
	tree.root.add_child(boot)
	check(await wait_until(func() -> bool: return ResourceLoader.load_threaded_get_status(boot.APP) != ResourceLoader.THREAD_LOAD_INVALID_RESOURCE, 60),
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


func test_steps_are_read_from_the_command_line_without_the_dev_script() -> void:
	var StepArgs := preload("res://Scenes/dev/step_args.gd")
	eq(StepArgs.parse(["--steps", "menu;wait:1"]), ["menu", "wait:1"], "o roteiro")
	eq(StepArgs.parse(["--x"]), [], "sem roteiro")
	eq(preload("res://Scenes/dev_steps.gd").parse(["--steps", "a;b"]), ["a", "b"], "o dev_steps lê o mesmo")
