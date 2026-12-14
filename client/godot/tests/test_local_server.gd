extends "res://tests/test_base.gd"
## #432: o jogo exportado liga o servidor self-contained que vem ao lado do executável (`server/<rid>/`), antes do binário de
## desenvolvimento do repositório; e o texto do jogo baixado não manda abrir um lançador que o zip não tem.

const LocalServer := preload("res://Contract/local_server.gd")
const LauncherText := preload("res://Scenes/menu/launcher_text.gd")
const HttpTransport := preload("res://Contract/http_transport.gd")

const ROOT := "user://test-exported-game"


## Pasta de jogo falsa com um servidor vazio em <ROOT>/<server_dir>/LivingWorld.Api[.exe]; devolve a raiz.
func _fake_game(server_dir: String, file: String) -> String:
	var dir := ProjectSettings.globalize_path(ROOT)
	DirAccess.make_dir_recursive_absolute(dir.path_join(server_dir))
	FileAccess.open(dir.path_join(server_dir).path_join(file), FileAccess.WRITE).close()
	return dir


func _remove(dir: String) -> void:
	for sub in DirAccess.get_directories_at(dir):
		_remove(dir.path_join(sub))
	for file in DirAccess.get_files_at(dir):
		DirAccess.remove_absolute(dir.path_join(file))
	DirAccess.remove_absolute(dir)


func test_the_server_next_to_the_exported_executable_comes_first() -> void:
	var dir := _fake_game("server/win-x64", "LivingWorld.Api.exe")
	var exe := dir.path_join("LivingWorld.exe")
	var bundled := dir.path_join("server/win-x64/LivingWorld.Api.exe")
	eq(LocalServer.bundled_server(exe, "Windows", "x86_64"), bundled, "acha o servidor em server/win-x64 ao lado do .exe")
	eq(LocalServer.server_command(exe, "Windows", "x86_64"), PackedStringArray([bundled, "--contentRoot", bundled.get_base_dir()]),
		"liga o servidor embutido direto (sem dotnet), com o conteúdo lido da pasta dele")
	_remove(dir)
	eq(LocalServer.bundled_server(exe, "Windows", "x86_64"), "", "sem a pasta server, nada embutido")
	var fallback := LocalServer.server_command(exe, "Windows", "x86_64")
	check(fallback.is_empty() or fallback[fallback.size() - 1] == LocalServer.dll_path(), "sem o embutido, o binário do repositório (ou nada)")


func test_each_system_and_processor_picks_its_own_server() -> void:
	eq(LocalServer.server_rid("Windows", "x86_64"), "win-x64", "Windows x64")
	eq(LocalServer.server_rid("macOS", "arm64"), "osx-arm64", "Mac com Apple Silicon")
	eq(LocalServer.server_rid("macOS", "x86_64"), "osx-x64", "Mac Intel")
	eq(LocalServer.server_rid("Linux", "x86_64"), "linux-x64", "Linux x64")
	var dir := _fake_game("Contents/Resources/server/osx-arm64", "LivingWorld.Api") # <dir> faz o papel de LivingWorld.app
	var exe := dir.path_join("Contents/MacOS/LivingWorld")
	eq(LocalServer.bundled_server(exe, "macOS", "arm64"), dir.path_join("Contents/Resources/server/osx-arm64/LivingWorld.Api"),
		"macOS: dentro do .app (Contents/Resources/server), sem .exe")
	eq(LocalServer.bundled_server(exe, "macOS", "x86_64"), "", "o Mac Intel não liga o servidor de arm64")
	_remove(dir)


func test_the_downloaded_game_never_points_to_a_launcher_it_does_not_have() -> void:
	for os_name in ["Windows", "macOS", "Linux"]:
		var offline := LauncherText.offline_instructions(os_name, true)
		check("zip" in offline and not ("Jogar" in offline) and not ("play.sh" in offline), "%s: extraia o zip de novo" % os_name)
		check(not ("Jogar" in LauncherText.failed_instructions(os_name, true)), "%s: falha sem citar lançador" % os_name)
	check("Jogar.cmd" in LauncherText.offline_instructions("Windows", false), "no repositório segue o lançador")


func test_the_server_probe_gives_up_instead_of_hanging_on_a_silent_port() -> void:
	# Um servidor que aceita a conexão e nunca responde faz o papel da porta sem servidor do Windows (SYN_SENT sem fim).
	var listener := TCPServer.new()
	var port := 0
	for candidate in range(5330, 5360):
		if listener.listen(candidate, "127.0.0.1") == OK:
			port = candidate
			break
	check(port > 0, "porta livre para o servidor mudo")
	var transport = HttpTransport.new()
	tree.root.add_child(transport)
	transport.base_url = "http://127.0.0.1:%d" % port
	var started := Time.get_ticks_msec()
	var response: Dictionary = await transport.request("GET", HttpTransport.PROBE_PATH)
	var waited := Time.get_ticks_msec() - started
	eq(response.status, 0, "sem resposta, a sonda falha")
	check(waited < int(HttpTransport.PROBE_TIMEOUT_S * 1000) + 2000, "e desiste em segundos (%d ms), para o jogo ligar o próprio servidor" % waited)
	listener.stop()
	transport.queue_free()
