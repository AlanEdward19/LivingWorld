extends RefCounted
## #587 (AD-397): onde ficam as preferências e o progresso locais (`settings.cfg`, `player.cfg`).
## Jogo normal: `user://` (no Windows, `%APPDATA%/Godot/app_userdata/Living World`). Execução de desenvolvimento nunca grava
## ali: `LW_USER_DIR` escolhe a pasta (os scripts `godot-dev.sh`, `client-test.sh` e `client-stress.sh` a apontam para a pasta
## isolada deles); sem ela, `--steps` (capturas, demos, medidas) usa uma pasta própria da execução no temporário do sistema,
## apagada ao sair (`discard`). Só o caminho lido no boot muda: nada por quadro.

const STEPS_PREFIX := "livingworld-steps-"


## A pasta das preferências: LW_USER_DIR, a da execução `--steps` ou `user://`. Argumentos injetáveis para os testes.
static func dir(args: PackedStringArray = OS.get_cmdline_user_args(), env_dir: String = OS.get_environment("LW_USER_DIR"),
		temp: String = OS.get_temp_dir(), pid: int = OS.get_process_id()) -> String:
	if env_dir != "":
		return env_dir.replace("\\", "/")
	if "--steps" in args:
		return temp.replace("\\", "/").path_join(STEPS_PREFIX + str(pid))
	return "user://"


## Caminho de um arquivo de preferências (`settings.cfg`, `player.cfg`); cria a pasta isolada se faltar.
static func file(name: String) -> String:
	var where := dir()
	if where != "user://":
		DirAccess.make_dir_recursive_absolute(where)
	return where.path_join(name)


## A pasta é a descartável de uma execução `--steps` (nunca a do jogador nem a escolhida em LW_USER_DIR)?
static func is_disposable(path: String) -> bool:
	return path.get_file().begins_with(STEPS_PREFIX) and path.get_base_dir() == OS.get_temp_dir().replace("\\", "/")


## Ao sair: apaga a pasta da execução `--steps` (preferências de captura não sobram no temporário).
static func discard() -> void:
	var where := dir()
	if not is_disposable(where) or not DirAccess.dir_exists_absolute(where):
		return
	for name in DirAccess.get_files_at(where):
		DirAccess.remove_absolute(where.path_join(name))
	DirAccess.remove_absolute(where)
