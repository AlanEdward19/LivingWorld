extends RefCounted
## O jogo aberto sem servidor: acha a API que o lançador (`Jogar.command`/`scripts/play.sh`) já ligou, ou liga ele mesmo
## o servidor e o desliga ao sair. #432 (ADR-0066): no jogo exportado, o servidor self-contained que vem ao lado do executável
## (`server/<rid>/`); no editor, o binário JÁ COMPILADO do projeto (caminho fixo, rodado pelo `dotnet` de um lugar fixo).
## Nunca compila, nunca baixa nada e só encerra o processo que ele mesmo criou.

const API_DLL := "../../src/LivingWorld.Api/bin/Release/net10.0/LivingWorld.Api.dll" ## relativo a res://
const DOTNET_PATHS: Array[String] = ["/usr/local/share/dotnet/dotnet", "/opt/homebrew/bin/dotnet", "/usr/local/bin/dotnet", "/usr/bin/dotnet",
	"C:/Program Files/dotnet/dotnet.exe"]
const SERVER_DIR := "server" ## #432: <pasta do executável exportado>/server/<rid>/LivingWorld.Api[.exe]
const MACOS_SERVER_DIR := "../Resources/server" ## no .app: Contents/MacOS/<jogo> e Contents/Resources/server (o codesign só aceita código em MacOS)
const SAVE_TIMEOUT_MS := 5000
const FIRST_PORT := 5214
const LAST_PORT := 5240

var pid := -1 ## processo que ESTE cliente ligou (-1: nenhum)
var port := 0


## Pasta dos mundos, a mesma do lançador: ~/Library/Application Support/LivingWorld no macOS, %APPDATA%/LivingWorld no
## Windows (aberto pelo Explorer não há HOME) e ~/.local/share/LivingWorld no Linux (LW_DATA_DIR troca).
static func data_dir() -> String:
	if OS.get_environment("LW_DATA_DIR") != "":
		return OS.get_environment("LW_DATA_DIR")
	if OS.get_name() == "Windows" and OS.get_environment("APPDATA") != "":
		return OS.get_environment("APPDATA").replace("\\", "/").path_join("LivingWorld")
	if OS.get_name() == "macOS":
		return OS.get_environment("HOME").path_join("Library/Application Support/LivingWorld")
	var xdg := OS.get_environment("XDG_DATA_HOME")
	return (xdg if xdg != "" else OS.get_environment("HOME").path_join(".local/share")).path_join("LivingWorld")


static func dll_path() -> String:
	return ProjectSettings.globalize_path("res://").path_join(API_DLL).simplify_path()


static func dotnet_path() -> String:
	var home := OS.get_environment("HOME") if OS.get_environment("HOME") != "" else OS.get_environment("USERPROFILE")
	var home_dotnet := home.replace("\\", "/").path_join(".dotnet/dotnet" + (".exe" if OS.get_name() == "Windows" else ""))
	for candidate in DOTNET_PATHS + [home_dotnet]:
		if FileAccess.file_exists(candidate):
			return candidate
	return ""


## RID do .NET do servidor embutido para o sistema e o processador (o pacote do macOS traz os dois, arm64 e x64).
static func server_rid(os_name: String = OS.get_name(), arch: String = Engine.get_architecture_name()) -> String:
	match os_name:
		"Windows":
			return "win-x64"
		"macOS":
			return "osx-arm64" if arch == "arm64" else "osx-x64"
	return "linux-x64"


## #432: o servidor self-contained ao lado do executável exportado; "" se não está lá (no editor, em desenvolvimento).
static func bundled_server(exe_path: String = OS.get_executable_path(), os_name: String = OS.get_name(),
		arch: String = Engine.get_architecture_name()) -> String:
	var file := "LivingWorld.Api" + (".exe" if os_name == "Windows" else "")
	var dir := exe_path.get_base_dir().path_join(MACOS_SERVER_DIR if os_name == "macOS" else SERVER_DIR).simplify_path()
	var path := dir.path_join(server_rid(os_name, arch)).path_join(file)
	return path if FileAccess.file_exists(path) else ""


## Como ligar a API, [programa, argumentos...]: primeiro o servidor que veio com o jogo (conteúdo lido da pasta dele, não de
## onde o jogo foi aberto); senão o binário do projeto pelo `dotnet`; vazio se não há nenhum.
static func server_command(exe_path: String = OS.get_executable_path(), os_name: String = OS.get_name(),
		arch: String = Engine.get_architecture_name()) -> PackedStringArray:
	var bundled := bundled_server(exe_path, os_name, arch)
	if bundled != "":
		return PackedStringArray([bundled, "--contentRoot", bundled.get_base_dir()])
	if FileAccess.file_exists(dll_path()) and dotnet_path() != "":
		return PackedStringArray([dotnet_path(), dll_path()])
	return PackedStringArray()


## Só liga sozinho num jogo de verdade: com janela, sem endereço fixado por fora e com um servidor para ligar.
static func can_start() -> bool:
	return DisplayServer.get_name() != "headless" and OS.get_environment("LW_API_URL") == "" \
		and not server_command().is_empty()


## Estado escrito pelo lançador (`api.state`): {port, token}; vazio se não houver.
static func launcher_state(dir: String = data_dir()) -> Dictionary:
	var file := FileAccess.open(dir.path_join("api.state"), FileAccess.READ)
	if file == null:
		return {}
	var values := {}
	for line in file.get_as_text().split("\n", false):
		if "=" in line:
			values[line.get_slice("=", 0)] = line.get_slice("=", 1)
	if not values.has("PORT"):
		return {}
	return {"port": int(values.PORT), "token": String(values.get("TOKEN", ""))}


## Aponta este processo (e todo transporte criado depois) para a API: endereço e token de admin da sessão.
static func use(p_port: int, token: String) -> void:
	OS.set_environment("LW_API_URL", "http://localhost:%d" % p_port)
	if token != "":
		OS.set_environment("LW_ADMIN_TOKEN", token)


static func port_free(candidate: int) -> bool:
	var server := TCPServer.new()
	var free := server.listen(candidate, "127.0.0.1") == OK
	server.stop()
	return free


## Liga a API em segundo plano numa porta livre. O token de admin é desta sessão: o jogador controla o tempo sem saber dele.
func start() -> bool:
	if pid > 0 or not can_start():
		return false
	port = 0
	for candidate in range(FIRST_PORT, LAST_PORT + 1):
		if port_free(candidate):
			port = candidate
			break
	if port == 0:
		return false
	DirAccess.make_dir_recursive_absolute(data_dir())
	var token := Crypto.new().generate_random_bytes(16).hex_encode()
	OS.set_environment("ADMIN_TOKEN", token)
	OS.set_environment("TICK_LOOP_ENABLED", "true")
	OS.set_environment("LW_WAITS_AT_MENU", "true") # ADR-0050: no menu, tempo nenhum passa
	OS.set_environment("ConnectionStrings__World", "Data Source=" + data_dir().path_join("mundo.db"))
	OS.set_environment("LW_OWNER_PID", str(OS.get_process_id())) # #432: o jogo sumiu sem desligar (travou)? a API para sozinha
	var command := server_command()
	var args: Array = Array(command.slice(1)) + ["--urls", "http://localhost:%d" % port]
	pid = OS.create_process(command[0], args)
	if pid <= 0:
		pid = -1
		return false
	use(port, token)
	return true


func running() -> bool:
	return pid > 0 and OS.is_process_running(pid)


## Ao sair do jogo: encerra só o processo que este cliente criou (SIGTERM: a API fecha o banco direito). No Windows não há
## SIGTERM para um processo de console (OS.kill encerra na hora), então grava o mundo antes.
func stop() -> void:
	if running():
		if OS.get_name() != "Windows" and FileAccess.file_exists("/bin/kill"):
			OS.execute("/bin/kill", ["-TERM", str(pid)])
		else:
			save_now(port)
			OS.kill(pid)
	pid = -1


## `POST /world/save` síncrono (o jogo está fechando: não há frame para esperar uma HTTPRequest). Falha = segue fechando.
static func save_now(p_port: int) -> bool:
	if p_port <= 0:
		return false
	var http := HTTPClient.new()
	if http.connect_to_host("127.0.0.1", p_port) != OK:
		return false
	var deadline := Time.get_ticks_msec() + SAVE_TIMEOUT_MS
	var requested := false
	while Time.get_ticks_msec() < deadline:
		http.poll()
		var status := http.get_status()
		if status == HTTPClient.STATUS_CONNECTED and not requested:
			if http.request(HTTPClient.METHOD_POST, "/world/save", ["Content-Length: 0"]) != OK:
				return false
			requested = true
		elif status == HTTPClient.STATUS_BODY or (requested and status == HTTPClient.STATUS_CONNECTED):
			return http.get_response_code() == 200
		elif status not in [HTTPClient.STATUS_RESOLVING, HTTPClient.STATUS_CONNECTING, HTTPClient.STATUS_REQUESTING, HTTPClient.STATUS_CONNECTED]:
			return false
		OS.delay_msec(10)
	return false
