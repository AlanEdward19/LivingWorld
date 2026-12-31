extends "res://tests/test_base.gd"
## #593/#599/#602 (AD-402): o texto ao jogador concorda com o sexo do corpo (as duas formas escritas, `gender_text.gd`), nunca mostra o
## nome interno de um comando ("Go: o corpo está ocupado") e nunca cita um prédio pelo id ("Indo: prédio 0").

const GenderText := preload("res://Scenes/gender_text.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const BodyBusy := preload("res://Scenes/body_busy.gd")
const CombatView := preload("res://Scenes/combat_view.gd")
const BuildingLabels := preload("res://Scenes/render/building_labels.gd")
const PlayerGuide := preload("res://Scenes/player_guide.gd")
const Designer := preload("res://Scenes/character_designer.gd")
const BrainPanel := preload("res://Scenes/brain_panel.gd")

## Os prefixos de comando que o motor escreve antes do motivo (`"{Conflict} go: ..."`, `PlayerCommands`), como saem do servidor hoje.
const COMMANDS := ["go", "use", "interact", "social", "visita", "candidatura", "fala", "carry", "goal", "gather", "gather_fuel", "walk", "move", "aluguel",
	"strike", "start", "fila", "crop", "contas", "action", "interrupt", "jump", "trabalho", "loja", "altura", "ajuda", "dodge", "block"]


class FakeApi extends RefCounted:
	var sent: Array = []

	func player_go(_player_id: String, target: Dictionary, label: String = "") -> Dictionary:
		sent.append([target, label])
		return {"ok": true, "status": 200, "body": {}}


func test_the_sex_comes_from_the_engine_as_text_or_number_and_unknown_keeps_the_usual_form() -> void:
	eq([GenderText.female("Female"), GenderText.female(0), GenderText.female(0.0)], [true, true, true], "mulher: \"Female\" no observável, 0 na ficha")
	eq([GenderText.female("Male"), GenderText.female(1), GenderText.female(null), GenderText.female("")], [false, false, false, false], "homem ou desconhecido")
	eq(GenderText.pick(0, "cansado", "cansada"), "cansada")
	eq(GenderText.pick("Male", "cansado", "cansada"), "cansado")


func test_waking_up_agrees_with_the_body_and_no_wake_text_assumes_a_man() -> void:
	eq(PlayerHud.wake_text("descansado", false, 0), "Você acordou descansada.", "Helena acorda descansada")
	eq(PlayerHud.wake_text("descansado", false, 1), "Você acordou descansado.")
	eq(PlayerHud.wake_text("sede", false, 0), "A sede acordou você.", "a sede da issue: sem \"o acordou\"")
	eq(PlayerHud.wake_text("chamado", true, 0), "Alguém chamou você: o tempo voltou ao normal.", "o salto de uma ação longa (#241)")
	eq(PlayerHud.wake_text("desconhecido", false, 0), "", "motivo sem texto: nada")
	for table in [PlayerHud.WAKE_TEXT, PlayerHud.TASK_WAKE_TEXT]:
		for reason in table:
			for sex in [0, 1]:
				var text := PlayerHud.wake_text(reason, table == PlayerHud.TASK_WAKE_TEXT, sex)
				check(not (" o acordou" in text or " o chamou" in text), "pronome masculino no despertar: " + text)


func test_leaving_the_world_speaks_of_her_as_her_and_never_shows_a_tick() -> void:
	var her := PlayerHud.logout_text("Helena", {"away": true}, 0)
	check("Para ela o tempo parou" in her and "quem gosta dela" in her and "ela reaparece" in her, "a saída dela: " + her)
	check(not (" ele " in her or "dele" in her), "nada no masculino: " + her)
	var him := PlayerHud.logout_text("Rafa", {"away": true}, 1)
	check("Para ele o tempo parou" in him and "quem gosta dele" in him, "a saída dele: " + him)
	check("atordoada" in PlayerHud.logout_text("Ana", {"away": false, "dazed": true, "disappearedAtMs": null}, "Female"), "a possuída fica atordoada")
	var gone := PlayerHud.logout_text("Ana", {"disappearedAtMs": 3 * 3600000}, 0)
	check("congelada" in gone and not "tick" in gone and not "3" in gone, "o sumiço sem número interno: " + gone)


func test_the_hud_learns_the_body_sex_from_the_sheet_and_the_busy_note_agrees() -> void:
	var hud := PlayerHud.new()
	hud._set_body_sex(0)
	eq(hud.busy.sex, 0, "a barra de ocupado sabe o sexo do corpo")
	check(hud.busy.blocked_note().begins_with("Ocupada:"), "ocupada: " + hud.busy.blocked_note())
	hud._set_body_sex(1)
	check(hud.busy.blocked_note().begins_with("Ocupado:"), "ocupado: " + hud.busy.blocked_note())
	hud.free()


func test_before_the_sheet_the_hud_takes_the_sex_from_the_observable_without_a_request() -> void:
	var hud := PlayerHud.new()
	hud.npc_id = 7
	hud.sex_of = func(id: int) -> Variant: return "Female" if id == 7 else null
	eq(hud.body_sex_now(), "Female", "o observável que o cliente já tem")
	check(PlayerHud.logout_text("Helena", {"away": true}, hud.body_sex_now()).contains("Para ela"), "a saída da Helena")
	check(hud.busy.blocked_note().begins_with("Ocupada:"), "e a barra de ocupado")
	hud.free()


func test_no_refusal_shows_the_internal_command_name() -> void:
	eq(BodyBusy.human_error("conflict: go: o corpo está ocupado"), "O corpo está ocupado.", "o \"Go:\" da gravação")
	eq(BodyBusy.human_error("conflict: recusa: use: Ana está usando"), "Ana está usando.")
	for command in COMMANDS:
		var said := BodyBusy.human_error("conflict: %s: o motivo" % command)
		eq(said, "O motivo.", "o prefixo %s: some" % command)
		eq(CombatView.refusal_text(409, {"error": "conflict: %s: longe demais" % command}, ""), "longe demais", "combate sem %s:" % command)
		eq(Designer._strip("conflict: recusa: %s: não aceita" % command), "não aceita", "criador sem %s:" % command)
	eq(BodyBusy.human_error("bad request: go: informe o alvo"), "Informe o alvo.")
	eq(BodyBusy.human_error("Ocupado: comendo"), "Ocupado: comendo.", "o texto humano com dois-pontos fica")


## #1244: todo código de conversa recusada do motor (lido do enum dele) tem frase própria; o alvo cru da recusa não chega à tela.
func test_no_refusal_shows_an_internal_code_or_the_raw_target() -> void:
	var source := FileAccess.get_file_as_string("res://../../src/LivingWorld.Domain/Llm/LlmRules.cs")
	var body := source.substr(source.find("enum ConversationStartDecision"))
	var codes := RegEx.create_from_string("Rejected\\w+").search_all(body.substr(0, body.find("}")))
	check(codes.size() >= 3, "os códigos do motor")
	var said := {}
	for code in codes:
		check(BodyBusy.TALK_REFUSALS.has(code.get_string()), "%s tem frase" % code.get_string())
		said[BodyBusy.human_error("conflict: conversa recusada: " + code.get_string())] = true
	eq(said.size(), codes.size(), "uma frase para cada um: %s" % [said.keys()])
	eq(BodyBusy.human_error("conflict: conversa recusada: RejectedHostile"), "Essa pessoa não quer falar com você.")
	eq(BodyBusy.human_error("conflict: conversa recusada: RejectedHostile: tem medo de você"), "Essa pessoa não quer falar com você: tem medo de você.", "#1295: o motivo aparece")
	eq(BodyBusy.human_error("conflict: conversa recusada: RejectedAmanha"), "Essa pessoa não pode conversar agora.", "código novo não aparece cru")
	eq(BodyBusy.human_error("conflict: interact: person 12 talk fora do alcance ou indisponível agora"), "Fora do alcance ou indisponível agora.")
	eq(BodyBusy.human_error("conflict: interact: person 12 social:bate-papo fora do alcance ou indisponível agora"), "Fora do alcance ou indisponível agora.")
	eq(BodyBusy.human_error("conflict: interact: career quit indisponível agora"), "Indisponível agora.")


func test_going_to_a_building_without_a_label_says_the_place_name_never_the_id() -> void:
	var hud := PlayerHud.new()
	var api := FakeApi.new()
	hud.api = api
	hud.is_active = true
	hud.place_name_of = func(id: int) -> String: return "Lavoura" if id == 0 else "?"
	var said: Array = []
	hud.warning.connect(func(text: String): said.append(text))
	await hud.click_target({"kind": "building", "id": 0})
	eq(api.sent.size(), 1, "pediu o ir até")
	eq(String(api.sent[0][1]) if api.sent.size() > 0 else "", "Lavoura", "o rótulo mandado ao motor (a barra e a ficha leem dele)")
	check(said.size() == 1 and String(said[0]).begins_with("Indo: Lavoura"), "o aviso: %s" % str(said))
	hud.free()


func test_the_place_label_never_falls_back_to_the_internal_id() -> void:
	var text := BuildingLabels.text_for({"id": 0, "type": 7}, {}, null)
	check(not "0" in text, "sem nome conhecido, o rótulo não leva o id: " + text)
	eq(BuildingLabels.place_name(0, null, null), "o prédio", "sem mundo carregado")


func test_housemates_relation_agrees_with_their_sex() -> void:
	eq(PlayerGuide._relation("child", 0), "filha")
	eq(PlayerGuide._relation("parent", 0), "mãe")
	eq(PlayerGuide._relation("parent", 1), "pai")
	eq(PlayerGuide._relation("child"), "filho ou filha", "servidor sem o sexo")


func test_the_brain_reading_and_the_character_review_agree_with_the_person() -> void:
	var panel := BrainPanel.new()
	check(panel.brain_summary({"sex": 0, "value": {"body": 1}}).begins_with("Vale para ela agora"), "a leitura dela")
	panel.free()
	eq(Designer._role_text({"sex": "Female", "role": {"kind": "newcomer"}, "cityName": "Alfa"}), "Recém-chegada a Alfa")
