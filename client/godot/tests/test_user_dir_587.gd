extends "res://tests/test_base.gd"
## #587 (AD-397): preferências e progresso de uma execução de desenvolvimento nunca vão para o `user://` do jogador.
## O processo inteiro (Godot puro e scripts/godot-dev.sh, pasta do jogador intocada) é conferido por scripts/test-isolated-user.sh.

const UserDir := preload("res://Contract/user_dir.gd")
var no_args := PackedStringArray()


func test_the_normal_game_keeps_the_players_user_dir() -> void:
	eq(UserDir.dir(no_args, "", "C:/Temp", 42), "user://", "sem --steps e sem LW_USER_DIR: a pasta do jogador")
	eq(UserDir.dir(PackedStringArray(["--outro"]), "", "C:/Temp", 42), "user://", "outro argumento não isola")


func test_steps_without_configuration_already_isolate_in_a_per_run_folder() -> void:
	var steps := PackedStringArray(["--steps", "menu;quit"])
	eq(UserDir.dir(steps, "", "C:/Temp", 42), "C:/Temp/livingworld-steps-42", "--steps: pasta da execução no temporário")
	eq(UserDir.dir(steps, "", "C:\\Temp", 7), "C:/Temp/livingworld-steps-7", "barra do Windows normalizada; cada processo a sua")


func test_lw_user_dir_wins_in_any_mode() -> void:
	eq(UserDir.dir(no_args, "C:\\dev\\prefs", "C:/Temp", 42), "C:/dev/prefs", "LW_USER_DIR sem --steps")
	eq(UserDir.dir(PackedStringArray(["--steps", "quit"]), "/tmp/lw", "/tmp", 42), "/tmp/lw", "LW_USER_DIR com --steps")


func test_only_the_per_run_folder_is_ever_discarded() -> void:
	var temp := OS.get_temp_dir().replace("\\", "/")
	check(UserDir.is_disposable(temp.path_join("livingworld-steps-9")), "a da execução --steps")
	check(not UserDir.is_disposable("user://"), "nunca a do jogador")
	check(not UserDir.is_disposable(temp.path_join("outra")), "nem outra pasta do temporário")
	check(not UserDir.is_disposable("C:/dev/livingworld-steps-9"), "nem uma escolhida fora do temporário")
