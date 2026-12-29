extends "res://tests/test_base.gd"
## #1384: fechar a vista do espaço antes de o chão dela ficar pintado não derruba o jogo na saída.

const PROBE := "res://Scenes/dev/exit_probe.gd"


## Um Godot de verdade, à parte: abre a pintura, larga a vista e sai. O código de saída é o do sistema (139 = caiu).
func test_leaving_the_space_view_half_open_exits_clean() -> void:
	var said := []
	var code := OS.execute(OS.get_executable_path(), ["--headless", "--path", ProjectSettings.globalize_path("res://"), "--script", PROBE], said, true)
	eq(code, 0, "saiu sem erro: %s" % ["".join(said).right(400)])
	check(not "".join(said).contains("SCRIPT ERROR"), "e a prova rodou até o fim: %s" % ["".join(said).right(400)])
