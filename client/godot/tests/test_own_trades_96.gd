extends "res://tests/test_base.gd"
## #96: ofícios e habilidades próprios no "Personalizar": o texto do cenário muda só onde precisa, com ids novos, e a tela o escreve.

const WorldEditor := preload("res://Scenes/world_editor.gd")
const JsonRaw := preload("res://Contract/json_raw.gd")
const NewWorldWizard := preload("res://Scenes/menu/new_world_wizard.gd")
const Editor := preload("res://tests/test_world_editor.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")

const SCENARIO := '{"Width":10,"Height":10,"Seed":1,"InitialPopulation":40,"AnnualConceptionChance":0.25,"MaxLongevityYears":90,"VillageX":5,"VillageY":5,"Settlements":[{"Name":"vila","X":5,"Y":5}],"ProfessionIds":[1, 2],"LocationTypeIds":[1,2],"LocationTypeByProfession":{"1":1,"2":2},"WageByProfession":{"1":90,"2":110},"Dynamics":{"ProfessionBiases":[{"ProfessionId":1,"Weight":2.5,"Name":"Lavrador"}],"SkillBiases":[{"SkillId":0,"Weight":1.0,"Name":"Lavoura"}],"TransformationRules":[]},"Rate":0.10}'
const POTTER := {"id": -1, "name": "Oleiro", "name_female": "Oleira", "location": 2, "wage": 100, "skill": -1, "skill_name": "Olaria", "physical": false, "learn_rate": 1.5}


func test_a_new_trade_gets_its_own_ids_and_leaves_the_rest_alone() -> void:
	eq(WorldEditor.read_trades(SCENARIO), [], "sem ofício próprio")
	var out: String = WorldEditor.with_trade(SCENARIO, POTTER, [0, 7])
	var trades: Array = WorldEditor.read_trades(out)
	eq(trades.size(), 1, "um ofício próprio")
	eq(trades[0], {"id": 3, "name": "Oleiro", "name_female": "Oleira", "location": 2, "wage": 100, "skill": 21, "skill_name": "Olaria", "physical": false, "learn_rate": 1.5}, "volta como foi escrito")
	eq(JsonRaw.member(out, "ProfessionIds"), "[1,2,3]", "ids inteiros")
	check('"Rate":0.10' in out and '"Weight":2.5' in out, "o resto do cenário segue igual")
	check(not ('.0,"Name":"Oleiro"' in out) and '"ProfessionId":3' in out, "o id do ofício é inteiro no texto")
	var second: String = WorldEditor.with_trade(out, POTTER.merged({"name": "Vidreiro", "skill_name": "Vidro"}, true), [0, 7])
	eq(WorldEditor.read_trades(second).map(func(t): return [t.id, t.skill]), [[3, 21], [4, 22]], "cada um com o seu id")


func test_changing_and_removing_a_trade() -> void:
	var out: String = WorldEditor.with_trade(SCENARIO, POTTER)
	out = WorldEditor.with_trade(out, WorldEditor.read_trades(out)[0].merged({"wage": 130, "name_female": ""}, true))
	eq(WorldEditor.read_trades(out).size(), 1, "trocar não duplica")
	eq(WorldEditor.read_trades(out)[0].wage, 130, "salário novo")
	check(not ("NameFemale" in out), "sem a forma feminina o jogo a escreve")
	var gone: String = WorldEditor.without_trade(out, 3)
	eq(WorldEditor.read_trades(gone), [], "saiu")
	eq(JSON.parse_string(gone), JSON.parse_string(SCENARIO), "e o cenário voltou ao que era")
	var shared: String = WorldEditor.with_trade(SCENARIO, POTTER.merged({"skill": 0, "skill_name": ""}, true))
	eq(WorldEditor.read_trades(shared)[0].skill_name, "Lavoura", "um ofício pode praticar a habilidade que o lugar já tem")
	check('"Name":"Lavoura"' in WorldEditor.without_trade(shared, 3), "tirá-lo não leva a habilidade do lugar")


func test_the_switch_for_trades_that_are_born() -> void:
	check(not WorldEditor.trades_emerge(SCENARIO), "ausente = não nascem")
	eq(WorldEditor.with_emergent_trades(SCENARIO, false), SCENARIO, "desligar o que não existe não mexe no texto")
	var on: String = WorldEditor.with_emergent_trades(SCENARIO, true)
	check(WorldEditor.trades_emerge(on), "ligado")
	var tuned: String = JsonRaw.replace_member(on, "EmergentTrades", '{"Enabled":true,"MinMonths":24}')
	eq(JsonRaw.member(WorldEditor.with_emergent_trades(tuned, false), "EmergentTrades"), '{"Enabled":false,"MinMonths":24}', "desligar guarda os outros campos")


func _panel() -> Array:
	var transport = Editor.new()._transport()
	transport.on("GET /periods/medieval/catalog", {"status": 200, "body": {"professionIds": [1, 2], "professionNames": {"1": "Lavrador", "2": "Ferreiro"},
		"skillIds": [0], "skillNames": {"0": "Lavoura"}}})
	transport.on("GET /periods/medieval", {"status": 200, "body": {}, "text": '{"periodDefinition":' + SCENARIO + '}'})
	var wizard := NewWorldWizard.new()
	wizard.api = ApiClient.new(transport)
	tree.root.add_child(wizard)
	await wizard.load_periods()
	await wizard.show_customize()
	return [wizard, wizard.custom.trades, transport]


func test_the_panel_writes_the_draft_and_the_family_builder_sees_the_trade() -> void:
	var made: Array = await _panel()
	var wizard = made[0]
	var panel = made[1]
	panel.add_trade()
	await tree.process_frame
	eq(panel.rows.get_child_count(), 1, "uma linha")
	var trade: Dictionary = WorldEditor.read_trades(wizard.draft)[0]
	eq([trade.id, trade.skill, trade.wage], [3, 21, 110], "id, habilidade e salário do meio dos daqui")
	var name_edit: LineEdit = panel.rows.get_child(0).find_child("name", true, false)
	name_edit.text = "Oleiro"
	name_edit.text_submitted.emit("Oleiro")
	eq(WorldEditor.read_trades(wizard.draft)[0].name, "Oleiro", "o nome foi para o rascunho")
	eq(wizard.professions[3], "Oleiro", "a família feita à mão pode ter este ofício")
	name_edit.text = " "
	name_edit.text_submitted.emit(" ")
	eq(name_edit.text, "Oleiro", "nome vazio não entra")
	check(wizard.message_label.text != "", "e a tela diz por quê")
	panel.emerge_check.button_pressed = true
	check(WorldEditor.trades_emerge(wizard.draft), "a chave liga o nascimento")
	await tree.process_frame # os pedidos do último quadro terminam antes de a tela ir embora
	wizard.free()


func test_a_trade_someone_of_the_family_has_is_not_removed() -> void:
	var made: Array = await _panel()
	var wizard = made[0]
	var panel = made[1]
	panel.add_trade()
	wizard.draft = WorldEditor.with_households(wizard.draft, [{"settlement": "", "members": [{"name": "Ana", "sex": "Female", "age": 30, "profession": 3}]}])
	panel.remove_trade(3)
	eq(WorldEditor.read_trades(wizard.draft).size(), 1, "continua")
	check("Ana" in wizard.message_label.text, "diz quem o tem")
	wizard.draft = WorldEditor.with_households(wizard.draft, [])
	panel.remove_trade(3)
	eq(WorldEditor.read_trades(wizard.draft).size(), 0, "agora saiu")
	check(not wizard.professions.has(3) and not wizard.skills.has(21), "e os nomes dele também")
	await tree.process_frame # os pedidos do último quadro terminam antes de a tela ir embora
	wizard.free()


## #46 e #96 escrevem o mesmo mapa (`LocationTypeByProfession`): o que um painel muda, o outro vê, e a próxima edição não desfaz.
func test_a_trade_moved_to_an_own_building_type_stays_there() -> void:
	var made: Array = await _panel()
	var wizard = made[0]
	var panel = made[1]
	var types = wizard.custom.building_types
	panel.add_trade()
	types.add_type()
	await tree.process_frame
	var row: Node = panel.rows.get_child(0)
	var place: OptionButton = panel._places[0][1]
	check(place.get_item_index(100) >= 0, "o tipo novo entra na lista de lugares do ofício")
	types.move_trade(3, 100)
	eq(place.get_item_id(place.selected), 100, "a linha do ofício mostra o lugar novo")
	var name_edit: LineEdit = row.find_child("name", true, false)
	name_edit.text = "Oleiro"
	name_edit.text_submitted.emit("Oleiro")
	eq(WorldEditor.trade_place(wizard.draft, 3), 100, "trocar o nome depois não o tira de lá")
	await tree.process_frame
	check(Kit.find_button(types.rows, "Oleiro ✕") != null, "e o tipo de prédio mostra o nome novo")
	types.remove_type(100)
	name_edit.text = "Vidreiro"
	name_edit.text_submitted.emit("Vidreiro")
	check(WorldEditor.trade_place(wizard.draft, 3) in WorldEditor.building_types(wizard.draft), "nem o prende a um tipo que saiu: o mundo não nasceria")
	eq(place.get_item_index(100), -1, "que também sai da lista")
	await tree.process_frame
	panel.remove_trade(3)
	await tree.process_frame
	eq(types.rows.get_child_count(), 0, "sem tipo próprio, sem linha")
	wizard.free()
