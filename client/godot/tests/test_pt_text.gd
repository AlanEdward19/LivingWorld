extends "res://tests/test_base.gd"
## #534: português do Brasil nas telas: vírgula decimal e ponto de milhar por um helper só (`num_text.gd`), plural pela contagem e
## o gênero da pessoa nos rótulos ("Mulher · Lavradora", "ambiciosa", "Tranquila").

const NumText := preload("res://Scenes/num_text.gd")
const Panels := preload("res://Scenes/panels.gd")
const BuyMode := preload("res://Scenes/buy_mode.gd")
const Designer := preload("res://Scenes/character_designer.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const CareerPanel := preload("res://Scenes/career_panel.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")

## Quem pode formatar número com "%.Nf" sem o helper: chaves de cache, JSON do cenário, logs do modo de passos e o próprio helper.
const RAW_DECIMAL_OK := ["num_text.gd", "dev_steps.gd", "frame_meter.gd", "frame_cost.gd", "furniture_models.gd", "terrain_renderer.gd", "world_editor.gd"]
## Linhas de diagnóstico dentro de arquivos de tela (só impressas com `--steps`, nunca num rótulo): a medida da entrada (#563).
const RAW_DECIMAL_LINES := ["entry_marks.append("]


func test_decimal_uses_comma_and_thousands_dot() -> void:
	eq(NumText.decimal(1.54, 2), "1,54")
	eq(NumText.decimal(0.25, 2), "0,25")
	eq(NumText.decimal(105.0), "105", "zero à direita some")
	eq(NumText.decimal(105.0, 1, false), "105,0", "casas fixas quando pedidas")
	eq(NumText.decimal(-1.5), "-1,5")
	eq(NumText.decimal(-0.04), "0", "arredonda a zero sem sinal")
	eq(NumText.decimal(1234.5), "1.234,5", "ponto de milhar")
	eq(NumText.decimal(0.15, 1), "0,2", "meio para longe do zero, igual em toda plataforma")
	eq(NumText.integer(1234567), "1.234.567")
	eq(NumText.integer(999), "999")
	eq(NumText.integer(-1200), "-1.200")


func test_signed_measure_and_count() -> void:
	eq(NumText.signed(0.5), "+0,5")
	eq(NumText.signed(-1.5), "−1,5")
	eq(NumText.signed(0.0), "0")
	eq(NumText.measure(1.54, "m", 2, false), "1,54 m")
	eq(NumText.count(1, "porção", "porções"), "1 porção")
	eq(NumText.count(0, "porção", "porções"), "0 porções")
	eq(NumText.count(2000, "pessoa", "pessoas"), "2.000 pessoas")


func test_a_fractional_spin_box_shows_a_comma_and_still_reads_what_is_typed() -> void:
	var spin := SpinBox.new()
	spin.step = 1.5
	spin.max_value = 300
	spin.suffix = "m"
	tree.root.add_child(spin)
	NumText.localize_spin(spin)
	spin.value = 106.5
	check(await wait_until(func() -> bool: return spin.get_line_edit().text == "106,5 m", 30), "SpinBox: " + spin.get_line_edit().text)
	spin.get_line_edit().text = "108,0 m"
	spin.apply()
	eq(spin.value, 108.0, "digitado com vírgula, o valor é lido")
	check(await wait_until(func() -> bool: return spin.get_line_edit().text == "108,0 m", 30), "e volta a mostrar vírgula: " + spin.get_line_edit().text)
	spin.queue_free()


func test_buy_mode_beauty_and_designer_height_have_no_decimal_point() -> void:
	eq(BuyMode.beauty_text(0.5), "Beleza +0,5")
	eq(BuyMode.beauty_text(-1.5), "Beleza −1,5")
	eq(BuyMode.beauty_text(3.0), "Beleza +3")
	var designer := Designer.new()
	eq(designer.format_value("heightM", 1.54), "1,54 m", "a altura no criador")
	eq(designer.format_value("money", 1500), "1.500 moedas", "o dinheiro com milhar")
	designer.free()


func test_female_sheet_reads_lavradora_and_ambiciosa() -> void:
	# a ficha de uma NPC como a API a manda (#534: `professionName` no gênero dela; sexo 0 = mulher)
	var panel := Panels.NpcDetailPanel.new()
	var text: String = panel._describe({"sex": 0, "profession": {"id": 1}, "professionName": "Lavradora",
		"personality": {"ambition": 0.9, "loyalty": 0.8, "openness": 0.1}})
	check("Mulher · Lavradora" in text, text)
	check("Traços fortes: ambiciosa, leal" in text, text)
	var his: String = panel._describe({"sex": 1, "profession": {"id": 1}, "professionName": "Lavrador",
		"personality": {"ambition": 0.9, "loyalty": 0.8, "openness": 0.1}})
	check("Homem · Lavrador" in his and "Traços fortes: ambicioso, leal" in his, his)
	panel.free()


func test_mood_line_stands_on_its_own_parts() -> void:
	eq(PlayerFrame.mood_line({"emotionName": "Tranquila", "reason": "Fome é a mais baixa (52%)"}, "Parada"), "Tranquila · Fome é a mais baixa (52%) · Parada")


func test_creator_names_the_trade_in_the_chosen_sex() -> void:
	var trade := {"id": 1, "name": "Lavrador", "nameFemale": "Lavradora"}
	eq(Designer.profession_label(trade, true), "Lavradora")
	eq(Designer.profession_label(trade, false), "Lavrador")
	eq(Designer.profession_label({"id": 2, "name": "Comerciante"}, true), "Comerciante", "sem a forma, a mesma")


func test_pantry_names_what_there_is_without_breaking_the_number() -> void:
	var lines := CareerPanel.pantry_lines({"food": {"items": [{"name": "comida fresca", "units": 20}, {"name": "refeição", "units": 0},
		{"name": "arroz e feijão", "units": 1}]}})
	eq(lines[0], "Despensa: comida fresca 20, arroz e feijão 1", "o que acabou não entra")
	eq(CareerPanel.pantry_lines({"food": {"items": [{"name": "refeição", "units": 0}]}})[0], "Despensa vazia")


func test_hover_hint_agrees_with_the_person() -> void:
	var hint := NpcLook.hint_of({"sex": "Female", "age": 80, "stage": "Elder", "dominant": "loneliness"})
	check("idosa" in hint and "sozinha" in hint, hint)


## O teste que varre os textos: número decimal com ponto só sai do helper. Um "%.1f" novo num rótulo reprova aqui.
func test_no_screen_formats_a_decimal_point_by_hand() -> void:
	var found: Array[String] = []
	var regex := RegEx.create_from_string("%[0-9]*\\.[1-9]f|str\\(snappedf|replace\\(\"\\.\", \",\"\\)")
	for dir in ["res://Scenes", "res://Scenes/render", "res://Scenes/menu", "res://Store", "res://Contract"]:
		for file in DirAccess.get_files_at(dir):
			if not file.ends_with(".gd") or file in RAW_DECIMAL_OK:
				continue
			var lines := FileAccess.get_file_as_string("%s/%s" % [dir, file]).split("\n")
			for i in lines.size():
				var line := lines[i].strip_edges()
				if line.begins_with("#") or RAW_DECIMAL_LINES.any(func(mark: String) -> bool: return mark in line):
					continue
				if regex.search(line) != null:
					found.append("%s:%d" % [file, i + 1])
	eq(found, [] as Array[String], "decimal com ponto fora do helper")
