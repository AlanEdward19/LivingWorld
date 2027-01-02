extends PanelContainer
## HUD do jogador encarnado (`/players/*`): o NPC controlado, a barra de ações que o motor aceita e a saída.
## O motor decide se a ação cabe: aqui só se pede. Sair não congela o personagem: ele desaparece do mundo.
const PersonaRow := preload("res://Scenes/persona_row.gd")
const Registry := preload("res://Store/entity_registry.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd") ## #574: as teclas do jogador (Opções > Controles)
const TimeRuler := preload("res://Scenes/time_ruler.gd") ## #535: a régua do tempo (o −1 é o pulo)
const ClockState := preload("res://Scenes/clock_state.gd") ## #634: um estado do relógio só (pausa, janela, pulo, tempo correndo)
const Toasts := preload("res://Scenes/toasts.gd")
const PlayerBody := preload("res://Scenes/player_body.gd")
const StairClimb := preload("res://Scenes/stairs/stair_climb.gd")
const CombatView := preload("res://Scenes/combat_view.gd")
const CombatStance := preload("res://Scenes/combat_stance.gd") ## #1446
const BodyBusy := preload("res://Scenes/body_busy.gd")
const GenderText := preload("res://Scenes/gender_text.gd") ## #593: o texto ao jogador no gênero do corpo conduzido (AD-402)
const GrowthRowScript := preload("res://Scenes/growth_row.gd") ## #220: a linha da criança pequena
const CareerPanel := preload("res://Scenes/career_panel.gd")
const LiftMenu := preload("res://Scenes/lift_menu.gd")
const SuspicionView := preload("res://Scenes/suspicion_view.gd")
const SocialMenu := preload("res://Scenes/social_menu.gd")
const GroundGrid := preload("res://Scenes/ground_grid.gd")
const Grid := preload("res://Scenes/grid.gd")

signal released()
signal return_requested(id: int) ## #63: o jogador pediu para voltar ao personagem próprio que saiu do mundo (o app encarna e a câmera segue)
signal came_back(report: Dictionary) ## #63 (AD-366): o personagem próprio voltou; `report` é o `returned` do motor (o que mudou enquanto esteve fora)
signal body_away(away: bool, id: int) ## #263: o corpo conduzido saiu para o turno de trabalho (fora do mapa) ou voltou: o app esconde ou mostra a figura
signal switched(old_id: int, new_id: int) ## #252: trocou de corpo (o motor soltou o de antes sem sumir): o app solta a figura e a câmera desliza
signal warning(text: String)
## AD-197d: previsão e correção do passo (o cliente anda já e corrige pela posição do motor), a conversa aberta pelo motor.
signal predicted(delta: Vector2i)
signal confirmed(x: int, y: int)
signal rejected()
signal held_warning(text: String) ## #270: aviso que o jogador precisa ler (desfecho da entrevista, falta ao turno): fica mais tempo na tela (o dado `holdKinds` do motor)
signal warning_gone(prefix: String) ## #270: o aviso que começa assim perdeu o sentido ("Indo: …" ao chegar)
signal conversation_opened(npc_id: int, name: String, session_id: int)
signal struck(target: int) ## AD-197j: o golpe saiu (o app anima o braço)
## AD-197k: passo solto: o corpo anda já na tela pelo rumo e pela velocidade do motor e corrige pela posição fina que ele responde.
signal glided(position: Vector2) ## posição fina prevista (células, absoluta)
signal settled(position: Vector2) ## posição fina do motor
signal menu_toggled(open: bool) ## o menu de interações abriu ou fechou (o app solta e prende o cursor)
signal speed_changed(speed: int) ## #260: o motor aceitou a velocidade (0 pausa, 1, 2, 3): o app relê o relógio
signal both_away_changed(on: bool, text: String) ## #267: todos da casa estão no trabalho: o app mostra a cena clara ("Os dois estão fora — Rafael volta às 17:40") com a opção de pular
signal buy_requested() ## #264: B pede o modo comprar e construir (o app sobe a câmera sobre a casa)
signal walls_cycled() ## #260: V pede outro modo das paredes (cortadas, inteiras, baixas)
signal passage_wanted(means: Dictionary) ## #1167: concentrou-se num poder ou objeto que atravessa {id, name, jump, cross}: o app abre a régua dele
signal acted(verb: String) ## #224: o motor aceitou o verbo (o app toca o gesto no corpo)
signal target_changed(kind: String, id: int, cell: Vector2) ## #233: o alvo do E sob a mira (cell = INF: nenhum); o app realça
signal offered(offers: Array) ## #1451: a oferta nova do motor (o app desenha o saco de comida que não vem na planta)
signal arrival_facing(direction: Vector2) ## #225: na primeira posse, o rumo da porta para fora que o motor diz (`start.facing`, grade x,y): o app vira o olhar para a rua
signal doorbell_rang() ## #272: o motor avisou que alguém toca a campainha (o app toca o som discreto)
signal refused() ## #232: o motor recusou uma ação (o app toca só o som discreto de recusa)
signal struck_hit(target: int) ## #232: o motor aceitou o golpe
signal struck_result(target: int, body: Dictionary) ## #234: o que o motor devolveu ao golpe (outcome, damage, lethal, reaction)
signal defended(kind: String) ## #234: o motor aceitou a defesa ("Dodge" ou "Block")
signal guard_changed(kind: String) ## #234: a guarda do corpo mudou ("" = baixou)
signal strike_wanted() ## #1361: o gatilho direito: golpear quem está na mira
signal turned(relative: Vector2) ## #1361: o analógico direito gira a vista
signal incoming(outcome: String, damage: int, by: int) ## #234: golpe recebido pelo corpo (Hit, Dodged, Blocked, Missed)
signal carried(text: String) ## #956: o motor já tinha levado o corpo, sem ordem do jogador, para longe demais de andar na tela
signal placed(building_id: int, floor: int) ## #227: onde o motor diz que o corpo está: prédio (-1 = fora) e andar; o app entra e sai da casa em foco
signal sheet_read(body: Dictionary) ## #232: ficha do corpo lida do motor (números subindo pelo que mudou)
signal busy_changed(action: String, seconds: float) ## #241: o motor diz que o corpo ocupou-se de `action` por `seconds` reais ("" = acabou ou parou); o app anima em laço
signal pause_noticed() ## #942: o motor recusou por pausa e a tela ainda não sabia: o app relê o relógio
signal mind_requested() ## #207: abrir a mente da pessoa possuída
signal unclaimed(button: InputEventJoypadButton) ## #1308: o gatilho do controle que não era do corpo
signal jumped(air_s: float) ## #222: o corpo pulou e deve ficar `air_s` segundos reais no ar (o app anima o salto)
signal jump_told(air_s: float) ## #1361: o que o motor disse desse pulo; 0 = não deixou

const CHOICES := [["Eat", 0], ["Sleep", 1], ["Work", 2], ["Socialize", 3], ["Idle", 5], ["Buy", 6]] ## PlayerCommands.Choosable
const VACANCIES_PAUSED_NOTE := "Tempo pausado enquanto você escolhe a vaga (Esc fecha e o tempo volta)."
const PAUSED_NOTE := "Mundo pausado: suas ações só andam quando o tempo voltar."
const HELD_SPEED_NOTE := "Tempo pausado enquanto a janela está aberta: ele volta a correr quando você a fechar." ## #634

var api
var labels
var player_id := ""
var npc_id := -1
var npc_name := ""
var is_active := false
var stale_session := false ## o servidor ainda liga este playerId a um NPC (cliente reiniciado): só dá para sair
var current_action := ""
var body_asleep := false ## #289: o corpo conduzido dorme (a ficha do motor): o E não oferece nada (o "E Sair · Porta" com a Marina na cama)
const SLEEP_ACTION := 1 ## `ActionType.Sleep` no contrato do motor
var paused := false
var pausing := false ## #1361: a pausa foi pedida e o motor ainda não respondeu
var action_buttons: Dictionary = {} ## "Eat" -> Button
var power_buttons: Dictionary = {} ## powerId -> Button (AD-196: os poderes que o NPC porta, segundo o servidor)
var _powers_row: HFlowContainer
var auto_button: Button
var logout_button: Button
var return_button: Button ## #63: "Voltar como Ana": o personagem próprio saiu do mundo e espera o jogador onde estava
var away_body: Dictionary = {} ## #63: {id, name} do personagem próprio fora do mundo (vazio: nenhum)
var last_return: Dictionary = {} ## #63: o último relatório de volta (o painel e os testes leem)
var days_per_year := 365 ## #63: o ano do calendário do mundo (o app lê do motor)
var switch_button: Button ## #252: "Trocar para Rafael (G)": só com outra pessoa na casa de quem se conduz
var housemates: Array = [] ## #252: [{id, name}] as outras pessoas da casa do corpo, para onde a troca pode ir
var _switching := false
var status_text := ""
var _time_note := false ## #634: o aviso de baixo é do pulo do tempo ("Tempo acelerado…", "Dormindo."): só vale enquanto o tempo pula
var _clock_note := "" ## #634: o aviso de tempo real à espera do tempo correr (a 1ª posse abre o guia, que pausa)
var _clock_note_said := ""
var _clock_note_ms := 0
## #633: sem personagem o painel vira um aviso compacto no canto (título, "Voltar como" e ×). O texto da saída fica NOTICE_SECONDS e recolhe,
## e recolhe antes se a cena muda (câmera, seguir alguém) ou se uma janela de informação toma a área; o × fecha e fica fechado até a próxima posse.
const NOTICE_SECONDS := 8.0
var notice_seconds := NOTICE_SECONDS
var notice_closed := false
var close_button: Button
var _notice_until_ms := 0
var _wide: Dictionary = {} ## #633: o encaixe largo que o app deu ao HUD, guardado enquanto o aviso compacto ocupa só o canto
var _title: Label
var _status: Label
var _pause: Label
var _busy := false
## AD-197c: o tempo como o motor o diz (`GET /players/{id}/time`) e os controles de dormir e acelerar, que só aparecem quando o motor
## diz que valem (quem joga sozinho, mundo andando). O que acorda (golpe, fogo, fome, sede, chamado) vem do motor.
const RHYTHM_TEXT := {"Fast": "Tempo rápido", "Accelerated": "Tempo acelerado", "Manual": "Tempo fixado pelo admin"}
## #593: sem pronome que suponha o gênero ("A fome acordou você"); a única palavra que concorda tem as duas formas ([homem, mulher]).
const WAKE_TEXT := {"doenca": "Você acordou doente e mais fraco.", "golpe": "Você acordou com um golpe.", "fogo": "Você acordou com o calor do fogo.", "fome": "A fome acordou você.",
	"sede": "A sede acordou você.", "chamado": "Alguém chamou você.", "hora": "Chegou a hora marcada.",
	"descansado": ["Você acordou descansado.", "Você acordou descansada."], "outro jogador": "Outro jogador chegou: o tempo voltou ao normal.",
	"aviso": "Seu personagem começa a precisar de cuidado: o tempo voltou ao normal.", "perigo": "Seu personagem está em perigo e acordou."}
const TASK_WAKE_TEXT := {"doenca": "Você está doente e mais fraco: o tempo voltou ao normal.", "golpe": "Um golpe interrompeu o tempo acelerado.", "fogo": "O calor do fogo trouxe o tempo ao normal.",
	"fome": "A fome trouxe o tempo ao normal.", "sede": "A sede trouxe o tempo ao normal.", "chamado": "Alguém chamou você: o tempo voltou ao normal.",
	"outro jogador": "Outro jogador chegou: o tempo voltou ao normal.", "aviso": "Seu personagem começa a precisar de cuidado: o tempo voltou ao normal.",
	"perigo": "Seu personagem está em perigo: o tempo parou."}
var body_sex: Variant = null ## #593: o sexo do corpo conduzido, como a ficha do motor o diz (0 mulher, 1 homem); nulo até a primeira leitura
const LifeMenu := preload("res://Scenes/life_menu.gd")
const OWN_WAITS := "Seu personagem só faz o que você manda. %s liga o cuidado automático."
const LIFE_EMPTY := "Agora não há proposta para responder nem nada para pedir. Quando houver, aparece aqui."
const HELD_TEXT := "O tempo parou: "
const HELD_WHY := "seu personagem precisa de você."
const HELD_THEN := " Dê uma ordem ou solte o tempo."
var own_character := {} ## #1442: {id, name} do personagem do jogador neste mundo, como o servidor diz; vale também possuindo outra pessoa
var own_body := false ## #1442: o corpo é o personagem do jogador, não alguém possuído: não há para quem trocar nem mente a visitar
var own_care: Variant = null ## #1187: o cuidado automático do personagem próprio (nulo: corpo possuído ou sem corpo)
var proposal_count := 0
var _proposals: Dictionary = {}
var _held_for_care := false
var _wake_shown := "" ## #593: o aviso de despertar em tela (some sozinho)
var time_view: Dictionary = {}
var world_scale := 1.0 ## #1163: quanto do tempo de todos o mundo anda agora (o poder de quem corre)
var run_fed := 1.0 ## #1361: 0..1: quanto da corrida por poder o corpo rende agora
var run_kept := 0.0 ## #1456: parado, a velocidade (m/s) que ele segura
var run_held := "" ## #1361: o que a segura: `hunger`, `tired`, `cold`, `weakness` ou `energy`
var run_grip := 1.0 ## #1361: 0..1: quanto o chão segura o pé
var stop_m := 0.0 ## #1361: metros que o corpo desliza se soltar agora, como o motor disse
var coast := SpeedCoast.new()
var facing := Vector2.INF ## #1361: para onde o corpo olha: o rumo pedido; ZERO = como está (a correção não o vira); INF = para onde ele se move
var run_skid := 0.0 ## #1361: 0..1: quanto o corpo derrapa na curva (1 = mais um puxão e cai)
var snares_heard := Callable() ## #1361: `(armadilhas à vista)`: o que alguém armou no chão contra quem corre
var run_ceiling := 0.0 ## #1361: 0..1 do próprio teto (0 = não corre por poder)
var run_breath := -1.0 ## #1361: o fôlego da corrida por poder (0..1); -1 = o corpo não tem um
const RunIntent := preload("res://Scenes/speed/run_intent.gd")
const SpeedCoast := preload("res://Scenes/speed/speed_coast.gd")
const PadPlay := preload("res://Scenes/pad_play.gd")
const WheelTurn := preload("res://Scenes/wheel_turn.gd")
const AimPick := preload("res://Scenes/aim_pick.gd")
const Hotbar := preload("res://Scenes/hotbar.gd")
var run := RunIntent.new() ## #1361: corrida comum ou por poder, do que a pessoa segura
var pad := PadPlay.new() ## #1361: o controle conduzindo o corpo
var run_left_s := INF ## #1361: segundos de quem joga até a fome derrubar
var run_mps := 0.0 ## #1164: m/s de mundo da corrida que o motor deu (0 andando)
var scale_heard := Callable() ## (escala, instante do motor em ms)
var world_rate := 0.0 ## #241: ms de mundo por ms real do ritmo em vigor, como o motor o diz no relógio (0 = ainda não sei)
var hours_per_day := 24
var rhythm_label: Label
var sleep_hour: SpinBox
var sleep_until_button: Button
var sleep_fast_button: Button
var accelerate_button: Button
var growth_row: GrowthRowScript ## #220
var wake_button: Button
var _last_wake := ""
var _lodging_id := -1 ## #908: a pensão onde o corpo mora e que já foi dita (-1 = nenhuma)
var _dangers := {} ## #908: id -> texto dos perigos de vida já avisados e que seguem (sede, fome, frio)
## AD-197p: no modo jogador (3ª/1ª pessoa) o topo é compacto: nome, ritmo, menu e sair. As ordens (ações, poderes, dormir e
## acelerar) ficam num menu que solta o cursor (Tab ou o botão); a mira mostra só o nome curto do que o E alcançaria, da oferta do motor.
var rpg := false
var orders: VBoxContainer
var orders_button: Button
var reach_hint: Label
var _orders_open := false
var _reach_pending := false
var reach_clock := 0.0 ## segundos desde a última oferta pedida para a dica da mira
var _reach_at := Vector2.INF ## onde o corpo estava na última oferta da dica
const REACH_HINT_EVERY := 1.0 ## no máximo uma oferta por segundo, e só depois de o corpo andar
var frame: Control: ## #222: a moldura de jogo (PlayerFrame) do modo jogador; o app liga
	set(value):
		frame = value
		if frame != null and frame.has_signal("blocked_changed") and not frame.is_connected("blocked_changed", sync_clock):
			frame.connect("blocked_changed", sync_clock) # #634: abriu ou fechou uma janela: o aviso do pulo e o de tempo real se acertam
var header: HFlowContainer
var _body_clock := 0.0
var _body_pending := false
var _career_seen := 0 ## #263: o último aviso do emprego já mostrado (o motor numera); a primeira leitura só aprende
var _career_primed := false
var follow_home_requests := 0 ## quantas vezes a volta de outra pessoa da casa pediu a troca da câmera (o teste lê)
var _career_can_go := false ## #246: a janela do turno já estava aberta na última leitura (o aviso `shift-soon` só sai na hora exata: quem assume o corpo depois não o recebe)
var _career_away := false
var stop_kinds: Array = [] ## #267: os tipos de aviso que pedem tempo normal (hora do trabalho, conta vencendo, alguém chegando), do dado do motor
var both_away := false ## #267: este corpo e todos da casa com emprego estão no turno
var both_away_text := ""
var career_job: Dictionary = {} ## #267: o `job` da última leitura (o botão "Ir agora" e a volta do turno)
var career_errand: Dictionary = {} ## #298: a ida fora do mapa do corpo (`career.errand`: mercado, posto, remédio, loja de roupa) com a volta; vazio em casa
var wallet := -1 ## #298: o dinheiro do corpo na última ficha (a lista do mercado diz quanto a carteira paga); -1 sem leitura
var home_building := -1 ## #267: o prédio da casa de quem se conduz (do domicílio lido do motor), para a câmera da casa vazia
var _go_then: Dictionary = {} ## #267: o que abrir ao chegar do "ir até": {kind, id}
const BODY_EVERY := 2.0 ## s entre leituras da ficha do corpo para as barras (só no modo jogador)
const BODY_BUSY_EVERY := 1.0 ## #243: com uma ação rendendo item, a ficha é lida mais vezes: "+1 Madeira" aparece quando a unidade sai
var _paused_note_clock := 0.0
var full_possession := false ## #222: o app liga com o token de admin (posse plena, AD-197e)
var session_enabled := false ## AD-197a: pede sessão (token) e abre o canal persistente antes de encarnar; o app liga
var has_session := false


func _init() -> void:
	visible = false
	var box := VBoxContainer.new()
	add_child(box)
	header = HFlowContainer.new() # AD-197p: nome, ritmo, menu e sair; o resto fica nas ordens
	box.add_child(header)
	_title = Label.new()
	_title.add_theme_font_size_override("font_size", 18)
	_title.custom_minimum_size.x = 150
	header.add_child(_title)
	rhythm_label = Label.new()
	rhythm_label.custom_minimum_size.x = 120
	header.add_child(rhythm_label)
	orders_button = Button.new()
	orders_button.text = "Ordens"
	orders_button.visible = false
	orders_button.pressed.connect(func(): toggle_orders())
	header.add_child(orders_button)
	orders = VBoxContainer.new()
	box.add_child(orders)
	var row := HFlowContainer.new() # faixa sob a barra do topo; quebra de linha se faltar largura
	orders.add_child(row)
	_pause = Label.new()
	_pause.text = PAUSED_NOTE
	_pause.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_pause.custom_minimum_size.x = 560
	_pause.add_theme_color_override("font_color", Color("ffcf4a"))
	_pause.visible = false
	box.add_child(_pause)
	for choice in CHOICES:
		var button := Button.new()
		button.toggle_mode = true
		button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		var name: String = choice[0]
		button.pressed.connect(func(): act(name))
		row.add_child(button)
		action_buttons[name] = button
	auto_button = Button.new()
	auto_button.text = "Deixar o motor decidir"
	auto_button.pressed.connect(func(): act(""))
	row.add_child(auto_button)
	logout_button = Button.new()
	logout_button.text = "Sair do personagem"
	logout_button.pressed.connect(func(): logout())
	header.add_child(logout_button)
	return_button = Button.new()
	return_button.visible = false
	return_button.pressed.connect(func(): go_back())
	header.add_child(return_button)
	switch_button = Button.new()
	switch_button.visible = false
	switch_button.pressed.connect(func(): switch_body())
	header.add_child(switch_button)
	close_button = Button.new() # #633: fecha o aviso de "Sem personagem" (não volta até a próxima posse)
	close_button.text = "×"
	close_button.tooltip_text = "Fechar o aviso"
	close_button.visible = false
	close_button.pressed.connect(func(): close_notice())
	header.add_child(close_button)
	_powers_row = HFlowContainer.new()
	orders.add_child(_powers_row)
	_build_time_row(orders)
	reach_hint = Label.new()
	reach_hint.visible = false
	reach_hint.mouse_filter = Control.MOUSE_FILTER_IGNORE
	reach_hint.add_theme_font_size_override("font_size", 14)
	reach_hint.add_theme_color_override("font_color", Color(1, 1, 1, 0.85))
	_status = Label.new()
	_status.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_status.custom_minimum_size.x = 560
	_status.modulate = Color(1, 1, 1, 0.8)
	_status.visible = false
	box.add_child(_status)
	refresh_labels()


func _build_time_row(box: VBoxContainer) -> void:
	var row := HFlowContainer.new()
	box.add_child(row)
	sleep_hour = SpinBox.new()
	sleep_hour.min_value = 0
	sleep_hour.max_value = hours_per_day - 1
	sleep_hour.value = 6
	sleep_hour.tooltip_text = "Hora do dia para acordar"
	row.add_child(sleep_hour)
	sleep_until_button = _time_button(row, "Dormir até a hora", func(): sleep(int(sleep_hour.value)))
	sleep_fast_button = _time_button(row, "Dormir acelerando", func(): sleep(-1))
	accelerate_button = _time_button(row, "Acelerar o tempo", func(): accelerate())
	wake_button = _time_button(row, "Acordar", func(): wake())
	growth_row = GrowthRowScript.new() # #220: a criança pequena cresce com o tempo acelerado
	growth_row.grow_requested.connect(func(until: String): grow(until))
	box.add_child(growth_row)
	apply_time({})


func _time_button(row: HFlowContainer, text: String, action: Callable) -> Button:
	var button := Button.new()
	button.text = text
	button.pressed.connect(action)
	row.add_child(button)
	return button


## O tempo visto pelo motor: o ritmo, e os controles só quando valem agora (dormir e acelerar: só quem joga sozinho; acordar: só
## com o pulo em curso). O motivo de ter acordado vira aviso uma vez.
func apply_time(view: Dictionary) -> void:
	time_view = view
	if frame != null:
		frame.set_speed(view) # #260: pausa/1×/2×/3× só quando o motor deixa
	var rhythm := String(view.get("rhythm", ""))
	if rhythm == "RealTime":
		rhythm_label.text = "Tempo real 1:%s" % _scale_text(float(view.get("timeScale", 1.0)))
	else:
		rhythm_label.text = RHYTHM_TEXT.get(rhythm, "")
	var skipping := bool(view.get("skipping", false))
	if not skipping and not view.is_empty() and _time_note: # #246 (5º teste): o aviso do salto sai quando o salto acaba (ficava às 18:02, já em casa);
		_set_status("") # #634: qualquer aviso do pulo ("Tempo acelerado…" ficava com o 1× aceso e a roda aberta)
	var can_skip := bool(view.get("canSkip", false)) and not skipping and is_active
	sleep_hour.max_value = hours_per_day - 1
	sleep_hour.visible = can_skip
	sleep_until_button.visible = can_skip
	sleep_fast_button.visible = can_skip
	accelerate_button.visible = can_skip
	wake_button.visible = skipping and is_active
	wake_button.text = "Acordar" if bool(view.get("sleeping", false)) else ("Parar de crescer" if bool(view.get("growing", false)) else "Parar de acelerar")
	growth_row.apply(view, is_active)
	_note_dangers(view.get("danger"))
	_note_proposals(view.get("proposals"))
	_note_own_care(view.get("selfCare"), bool(view.get("heldForCare", false)))
	_note_lodging(view.get("lodging"))
	_note_home(view.get("homeNotice"))
	_note_engagement(view.get("engagement"))
	var reason := String(view.get("lastWakeReason", "")) if view.get("lastWakeReason") != null else ""
	if _wake_status_until_ms > 0 and Time.get_ticks_msec() >= _wake_status_until_ms:
		_wake_status_until_ms = 0
		if status_text == _wake_shown:
			_set_status("")
	if reason != _last_wake:
		_last_wake = reason
		var said := wake_text(reason, busy.active(), body_sex_now())
		if said != "":
			_wake_shown = said
			_set_status_for_a_while(said)
	sync_clock() # #634: começou ou acabou o pulo, a pausa do jogador: o que o HUD diz do tempo acompanha


## #593: o que acordou o corpo (o motivo do motor), no gênero dele; "" para motivo sem texto. `task`: o salto era de uma ação longa (#241).
static func wake_text(reason: String, task: bool, sex: Variant) -> String:
	var said: Variant = TASK_WAKE_TEXT.get(reason) if task and TASK_WAKE_TEXT.has(reason) else WAKE_TEXT.get(reason, "")
	return GenderText.pick(sex, String(said[0]), String(said[1])) if said is Array else String(said)


## O motor está pulando o tempo do jogador (pulo, sono ou crescimento acelerados), pela última leitura do tempo.
func skipping_time() -> bool:
	return bool(time_view.get("skipping", false))


func _scale_text(scale: float) -> String:
	return str(int(scale)) if is_equal_approx(scale, roundf(scale)) else preload("res://Scenes/num_text.gd").decimal(scale, 2) # #534: vírgula


var _asking_time := false


## Pede ao motor o tempo do jogador (o app chama junto com o relógio); inativo, não pede nada.
func refresh_time() -> void:
	if not is_active or _busy or _asking_time:
		return
	_asking_time = true # #548: um por vez, por mais que o servidor demore
	var response: Dictionary = await api.player_time(player_id)
	_asking_time = false
	if response.status == 401 and is_active and has_session:
		server_forgot()
		return
	if response.ok and response.body is Dictionary and is_active:
		var died := loss_text(response.body, npc_id, npc_name)
		if died != "":
			_lost(died, true) # #908: o corpo morreu: a tela diz de quê
			return
		apply_time(response.body)


## #908: um aviso por perigo que começa (o motor diz qual e a frase), segurado na tela; o que passou sai dela e volta a avisar se recomeçar.
func _note_dangers(list: Variant) -> void:
	var now := {}
	if list is Array and is_active:
		for entry in list:
			now[String(entry.id)] = String(entry.text)
	for id in _dangers:
		if not now.has(id):
			warning_gone.emit(_dangers[id])
	for id in now:
		if not _dangers.has(id):
			held_warning.emit(now[id])
	_dangers = now


## #955: cada proposta nova é dita uma vez, com o prazo; a respondida ou vencida sai da tela.
func _note_proposals(list: Variant) -> void:
	proposal_count = list.size() if list is Array and is_active else 0
	var now := LifeMenu.notices(list if is_active else null, PlayPrefs.label("person_menu"))
	for id in _proposals:
		if not now.has(id):
			warning_gone.emit(_proposals[id])
	for id in now:
		if not _proposals.has(id):
			held_warning.emit(now[id])
		elif _proposals[id] != now[id]:
			now[id] = _proposals[id] # o prazo anda; o aviso que está na tela é o mesmo
	_proposals = now


## #1187: o personagem próprio espera a ordem: diz isso ao tomar o corpo, e por que o tempo parou.
func _note_own_care(care: Variant, held: bool) -> void:
	if care is bool:
		if own_care == null and not care:
			warning.emit(OWN_WAITS % PlayPrefs.label("free_will"))
		care = _will_now(care)
		free_will = care
		if frame != null:
			frame.set_free_will(care, true)
	own_care = care if care is bool else null
	if care is bool and not own_body: # o Continuar devolveu o personagem: é o motor quem diz que ele é do jogador
		note_own({"npcId": npc_id, "name": npc_name})
	if held != _held_for_care:
		_held_for_care = held
		if held:
			held_warning.emit(HELD_TEXT + _worst_danger() + HELD_THEN)
		else:
			warning_gone.emit(HELD_TEXT)


## O perigo que parou o tempo, na frase do motor: antes o que já é perigo, depois o aviso cedo.
func _worst_danger() -> String:
	for text in _dangers.values():
		if String(text).begins_with("Perigo"):
			return text
	return HELD_WHY if _dangers.is_empty() else String(_dangers.values()[0])


## #955: a aba Vida, com as propostas e o que dá para pedir à própria vida (menu do personagem).
func open_life() -> void:
	if frame != null:
		toggle_tab("life")
	elif (await life_entry()).is_empty() and is_active:
		warning.emit(LIFE_EMPTY)


## A linha "Sua vida" da oferta do motor (propostas e o que dá para pedir), lida agora; {} se não há nada.
func life_entry() -> Dictionary:
	while _busy and is_inside_tree():
		await get_tree().process_frame # outro pedido ainda sem resposta: não dá para dizer que não há nada
	await _reach_entries()
	for entry in LifeMenu.root_entries(offers):
		if String(entry.verb) == "life_menu":
			return entry
	return {}


## #908: a pensão que acolheu o corpo, dita uma vez ao mudar para lá (ou ao tomar o corpo): onde mora e quanto paga. Depois fica nas metas (J).
func _note_lodging(lodging: Variant) -> void:
	var id := int(lodging.get("buildingId", -1)) if lodging is Dictionary and is_active else -1
	if id != _lodging_id and id != -1:
		held_warning.emit(String(lodging.get("text", "")))
	_lodging_id = id


## #171: a família tem de sair da casa: o aviso é dito quando chega e na última semana, e o prazo fica na barra enquanto o corpo está livre.
func _note_home(notice: Variant) -> void:
	home_notice = notice if notice is Dictionary and is_active else {}
	var stage := -1
	if not home_notice.is_empty():
		stage = 0 if float(home_notice.get("remainingMs", 0)) > HOME_LAST_WEEK_MS else 1
	if stage > _home_stage:
		held_warning.emit(String(home_notice.get("text", "")))
	_home_stage = stage
	_show_busy(float(Time.get_ticks_msec()))


## #1186: quem espera o casamento pergunta, cobra, se magoa, dá o ultimato e desiste: cada degrau é dito uma vez, quando chega.
func _note_engagement(notice: Variant) -> void:
	var said := "%s %s" % [notice.get("npcId", 0), notice.get("stage", "")] if notice is Dictionary and is_active else ""
	if said != "" and said != _engagement_said:
		held_warning.emit(String(notice.get("text", "")))
	_engagement_said = said


## #908: "Ana morreu de sede. Você não controla mais Ana.", pela causa que o motor diz; "" se a morte não é deste corpo.
static func loss_text(view: Variant, id: int, name: String) -> String:
	var loss: Variant = view.get("loss") if view is Dictionary else null
	if not loss is Dictionary or int(loss.get("npcId", -1)) != id:
		return ""
	return "%s %s. Você não controla mais %s." % [name, String(loss.get("text", "morreu")), name]


## O motor recusou porque o corpo não é mais deste jogador. #908: se foi a morte, o aviso troca pela causa assim que o motor a diz.
func _lost_control() -> void:
	var id := npc_id
	var name := npc_name
	_lost("Você não controla mais %s." % name, true)
	var response: Dictionary = await api.player_time(player_id)
	if is_active or npc_id != id or not response.ok:
		return
	var died := loss_text(response.body, id, name)
	if died != "":
		if int(own_character.get("id", -1)) == id: # #1442: o personagem morreu: não há a quem voltar
			own_character = {}
			_sync_return()
		_set_status(died)


## #542 (AD-382): o servidor não conhece mais a sessão (a API reiniciou): ao subir ele soltou o corpo pela regra da saída (AD-366), então
## o cliente não finge que ainda o conduz. A sessão velha cai (a próxima entrada pede outra, com a mesma identidade) e o botão traz de
## volta o mesmo corpo: o personagem próprio reaparece onde estava; a vida tomada é encarnada de novo pelas regras da posse.
func server_forgot() -> void:
	var id := npc_id
	var name := npc_name
	has_session = false
	api.close_player_channel()
	api.player_token = ""
	_lost("O mundo reiniciou: você saiu de %s, como ao sair do jogo. Volte quando quiser." % name)
	away_body = {"id": id, "name": name}
	_sync_return()


## Dormir até a hora do dia `hour`, ou, com −1, acelerando até descansar. O motor recusa (409) com outro jogador no mundo.
func sleep(hour: int) -> void:
	await _time_command(func(): return await api.player_sleep(player_id, hour), "Dormindo.")


## #260: pausa (0), 1×, 2× ou 3×: o motor valida (só quem joga sozinho) e devolve o tempo; a resposta vira o desenho (botões, relógio, passada).
## #535: o degrau Pular (−1) é o pulo (acelerar parado, o mesmo do observador); qualquer outro degrau encerra o pulo em curso antes.
func set_speed(speed: int) -> void:
	if not is_active:
		return
	if paused and speed != 0 and can_resume.call(): # #942: com o relógio na mão, pedir velocidade solta a pausa do admin
		await resume_world.call()
		if not is_active:
			return
	if clock_state() == ClockState.HELD and speed > 0 and speed == speed_now() and not skipping_time():
		warning.emit(HELD_SPEED_NOTE) # #634: o 1× não acende com a janela aberta; pedi-lo diz quando o tempo volta
		return
	var skipping := bool(time_view.get("skipping", false))
	if speed == TimeRuler.SKIP:
		if not skipping:
			await accelerate()
			speed_changed.emit(speed)
		return
	if skipping:
		await wake()
		speed_changed.emit(speed)
	if not is_active or speed == int(time_view.get("speed", 1)) and time_view.has("speed"):
		return
	pausing = speed == 0
	var response: Dictionary = await api.player_speed(player_id, speed)
	pausing = false
	if not is_active:
		return
	if response.ok and response.body is Dictionary:
		apply_time(response.body)
		speed_changed.emit(speed)
		warning.emit(speed_note(speed) if clock_state() != ClockState.HELD or speed == 0 else "Velocidade %s quando a janela fechar." % PlayerFrame.speed_text(speed)) # #634
	elif response.status == 409:
		warning.emit("Só quem joga sozinho muda a velocidade do tempo.")
	else:
		var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
		warning.emit(speed_refusal(error, response.status, time_view))


## #436: a recusa da velocidade em frase de jogador. A validação do motor ("speed: 0 ou um de 1, 3, 10…") não vai crua para o aviso:
## vira o que dá para escolher, com as velocidades que o motor declara (`speeds`).
static func speed_refusal(error: String, status: int, view: Dictionary) -> String:
	var raw := error.strip_edges().to_lower()
	if raw.begins_with("speed:") or raw.begins_with("bad_request: speed") or (error == "" and status == 400):
		var options: Array[String] = ["pausa"]
		for value in PlayerFrame.speeds_of(view):
			options.append(PlayerFrame.speed_text(int(value)))
		return "Essa velocidade não existe neste mundo. Dá para escolher: %s." % ", ".join(options)
	if error != "":
		return BodyBusy.human_error(error)
	return "Não deu para mudar a velocidade agora. Tente de novo em instantes."


static func speed_note(speed: int) -> String:
	return "Tempo pausado (%s continua)." % TimeRuler.key_text(1) if speed == 0 else "Velocidade %s." % PlayerFrame.speed_text(speed)


## #535: o aviso de tempo real ("agora o tempo corre em tempo real…") só na 1ª entrada em cada mundo, guardado nas preferências desta
## máquina (`settings.cfg`); sem preferências (testes, medidas) diz sempre.
func first_realtime_notice() -> bool:
	if settings == null or not settings.has_method("has_seen_guide"):
		return true
	var key := "realtime:" + world_key
	if settings.has_seen_guide(key):
		return false
	settings.mark_guide_seen(key)
	return true


## A velocidade que o motor diz estar valendo (0 = pausa); sem leitura, 1.
func speed_now() -> int:
	return int(time_view.get("speed", 1)) if time_view.get("speed") != null else 1


func accelerate() -> void:
	await _time_command(func(): return await api.player_accelerate(player_id), GenderText.pick(body_sex_now(), "Tempo acelerado: você fica parado vendo o mundo.", "Tempo acelerado: você fica parada vendo o mundo."))


## #220: a criança pequena cresce com o tempo acelerado até o aniversário ("birthday") ou até a idade jogável ("playable").
func grow(until: String) -> void:
	await _time_command(func(): return await api.player_grow(player_id, until), "Crescendo: o tempo corre e a casa cuida de você.")


func wake() -> void:
	await _time_command(func(): return await api.player_wake(player_id), "")


func _time_command(request_fn: Callable, note: String) -> void:
	if not is_active or _busy:
		return
	_busy = true
	var response: Dictionary = await request_fn.call()
	_busy = false
	if not is_active:
		return
	if response.ok and response.body is Dictionary:
		apply_time(response.body)
		if note != "":
			_set_status(note, true)
	elif response.status == 409:
		warning.emit("Só quem joga sozinho pode pular o tempo agora.")
	elif response.status == 404:
		_lost_control()
	else:
		warning.emit("Não foi possível mudar o tempo (erro %d)." % response.status)


## AD-197p: liga ou desliga o modo jogador (o app chama na troca de câmera e ao sair). Ligado, as ordens fecham e o topo fica compacto;
## desligado, tudo como antes (o HUD do espectador que encarna pela isométrica).
func set_rpg(on: bool) -> void:
	rpg = on and is_active
	orders_button.visible = rpg and not PLAYER_COMMANDS_ONLY
	refresh_labels()
	header.visible = not rpg # #222: no modo jogador o topo some; nome e barras ficam na moldura, sair fica no menu (Esc)
	if frame != null:
		frame.visible = rpg
		if not rpg:
			frame.close_menu()
		else:
			_body_clock = BODY_EVERY
	if not rpg:
		reach_hint.visible = false
		reach_hint.text = ""
		target_changed.emit("", -1, Vector2.INF)
	if _orders_open and not rpg:
		_orders_open = false
		menu_toggled.emit(false)
	orders.visible = not rpg or _orders_open
	_show_in_rpg()


## #222: no modo jogador o painel só aparece com as ações abertas (Tab), ou com algo a dizer.
func _show_in_rpg() -> void:
	if rpg:
		visible = _orders_open or _status.visible or _pause.visible
	elif is_active or stale_session:
		visible = true
	_sync_observer()


## #633: sem personagem (nem sessão antiga a soltar) o painel é o aviso compacto: o título, "Voltar como" (o corpo próprio espera fora do
## mundo) e o ×; as ordens, "Sair" e "Trocar" pedem um corpo e somem. Recolhido e sem "Voltar como", o painel some. Com corpo, o encaixe largo volta.
func _sync_observer() -> void:
	if _status == null: # ainda montando (o _init lê o tempo antes de criar a linha do aviso)
		return
	var observing := not is_active and not stale_session
	close_button.visible = observing
	logout_button.visible = not observing
	rhythm_label.visible = not observing # o ritmo do tempo é do corpo; sem ele a etiqueta vazia abria um vão de 120 px na barra
	if not observing:
		header.custom_minimum_size.x = 0.0
		_place_compact(false)
		return
	orders.visible = false
	var noticing := notice_open()
	_status.visible = noticing
	header.custom_minimum_size.x = one_line_width(header) # a barra recolhida é uma linha só (a fileira que quebra pedia 3 linhas estreitas)
	_place_compact(true)
	visible = not notice_closed and (noticing or return_button.visible)


## #633: a largura que põe os itens visíveis da fileira lado a lado, numa linha.
static func one_line_width(row: Container) -> float:
	var width := 0.0
	var count := 0
	for child in row.get_children():
		if child is Control and (child as Control).visible:
			width += (child as Control).get_combined_minimum_size().x
			count += 1
	return width + float(row.get_theme_constant("h_separation")) * maxf(count - 1, 0)


## #633: o aviso da saída ainda está aberto (o texto inteiro na tela).
func notice_open() -> bool:
	return not is_active and not stale_session and status_text != "" and Time.get_ticks_msec() < _notice_until_ms


## #633: a cena mudou ou outra janela tomou a área: o texto da saída recolhe (fica a barra de uma linha, se houver "Voltar como").
func collapse_notice() -> void:
	if _notice_until_ms == 0:
		return
	_notice_until_ms = 0
	_sync_observer()


## #633: o × do aviso: fecha e fica fechado entre cenas, até a próxima posse (ou a próxima saída).
func close_notice() -> void:
	notice_closed = true
	_notice_until_ms = 0
	_sync_observer()


## #633: o aviso ocupa só o tamanho do que diz, a partir do canto esquerdo do encaixe; com corpo, o encaixe largo de antes.
func _place_compact(on: bool) -> void:
	if on and (anchor_right != anchor_left or offset_right != offset_left): # largo (o app encaixou depois, ou voltou a ser): guarda e encolhe
		_wide = {"right": anchor_right, "offset": offset_right, "grow": grow_horizontal}
		anchor_right = anchor_left
		offset_right = offset_left
		grow_horizontal = Control.GROW_DIRECTION_END
	elif not on and not _wide.is_empty():
		anchor_right = float(_wide.right)
		offset_right = float(_wide.offset)
		grow_horizontal = int(_wide.grow)
		_wide = {}
	if on:
		reset_size() # do tamanho do que diz (o texto recolhido encolhe a barra)


## Tab ou o botão: abre ou fecha as ordens (abertas, o cursor fica solto para clicar). #222: no modo jogador não há painel de
## ordens: o corpo só recebe comandos (teclas, mouse e o menu do E, onde comer, dormir e comprar vêm da oferta do motor).
func toggle_orders() -> void:
	if not rpg or PLAYER_COMMANDS_ONLY:
		return
	_orders_open = not _orders_open
	orders.visible = _orders_open
	_show_in_rpg()
	menu_toggled.emit(_orders_open)


func orders_open() -> bool:
	return _orders_open


## A dica da mira: o nome curto da primeira coisa que o E alcançaria, tal como o motor a ofereceu (nada inventado aqui).
var _hint_from: Array = [] ## #243: a última oferta da dica, para escolher de novo o alvo quando a câmera gira
var _hint_look := Vector2.ZERO
const HINT_TURN := 0.996 ## cosseno entre o olhar da dica e o de agora (≈5°): girar mais que isso refaz a escolha do alvo


## A câmera girou o bastante desde a escolha do alvo (só com o olhar ligado).
func _look_turned() -> bool:
	var look: Vector2 = aim_look.call()
	return look.length() > 0.001 and (_hint_look.length() < 0.001 or look.normalized().dot(_hint_look.normalized()) < HINT_TURN)


## Playtest 11: com o corpo ocupado (na banheira, no trabalho) o E num móvel põe a ação na fila: o aviso diz isso ("Na fila · Sofá ▸"), em vez de "Sofá" como se fosse agora.
static func hint_line(entry: Dictionary, busy_now: bool) -> String:
	var text := String(entry.text)
	return "Na fila · " + text if busy_now and String(entry.get("kind", "")) == "object" else text


## #1504: o móvel atrás de uma parede (`behind`, do motor) não é alvo: fora do anel, do E, da roda e do clique.
static func in_sight(from: Array) -> Array:
	return from.filter(func(offer): return not bool(offer.get("behind", false)))


## #543: a dica do E nomeia o que está ao alcance, sob a mira; ir a outro lugar ("Ir à loja de móveis", que o motor oferece de qualquer
## ponto da cidade) é escolha da roda, nunca a dica de quem não mira nada.
static func aimed_only(entries: Array) -> Array:
	return entries.filter(func(e): return not String(e.get("verb", "")).begins_with("goto:") and not LifeMenu.is_life(String(e.get("kind", "")))) # #1504: «Sua vida» é do corpo, não um alvo


## #1504: a seleção é manual. `target_screen(oferta)` diz onde ela está na tela em relação à mira (o app liga; sem ligar, vale a ordem de
## sempre); `far_name()` diz o nome do que está sob a mira sem estar ao alcance.
var target_screen: Callable = Callable()
var far_name: Callable = func() -> String: return ""
var manual_aim := AimPick.new()
var _e_aimed := true
var _far_said := ""


static func _key_of(entry: Dictionary) -> String:
	return "%s:%d" % [String(entry.get("kind", "")), int(entry.get("id", -1))]


static func _gap_of(from: Array, screen: Callable) -> Callable:
	return func(key: String) -> Dictionary:
		for offer in from:
			if _key_of(offer) == key:
				return screen.call(offer)
		return {}


## As coisas do mundo que a mira pode escolher. O resto (a vida, o livre-arbítrio, o trabalho, o jornal...) é do corpo de quem joga: nunca
## ganha anel nem dica do E, e fica no Tab e na roda de segurar E.
const AIMABLE := ["person", "object", "door", "stairs", "elevator", "stall", "eatery", "stock", "bed", "field", "workshop", "water", "woods",
	"nature", "item", "leaving", "fire", "fallen", "lone-child", "emergency", "car", "visit", "repair", "rite", "crossing", "rift"]


func _aimable(offer: Dictionary) -> bool:
	var kind := String(offer.get("kind", ""))
	if not kind in AIMABLE or (kind == "person" and int(offer.get("id", -1)) == npc_id):
		return false
	return not (kind == "bed" and String(offer.get("label", "")) == "Chão") # o chão é onde o próprio corpo está


## O que está sob a mira, entre o que o motor ofereceu: "tipo:id", ou "".
func aimed_key(from: Array) -> String:
	if not target_screen.is_valid():
		return ""
	return manual_aim.pick(from.filter(_aimable).map(func(o): return _key_of(o)), _gap_of(from, target_screen))


## #1504: o clique no que está ao alcance o escolhe; falso se não está na oferta da dica.
func choose_target(kind: String, id: int) -> bool:
	var keys := _hint_from.map(func(o): return _key_of(o))
	var key := "%s:%d" % [kind, id]
	if not target_screen.is_valid() or not key in keys:
		return false
	manual_aim.choose(key, keys, _gap_of(_hint_from, target_screen))
	set_reach_hint(_hint_from)
	return true


## As linhas do E: o que está sob a mira vem na frente (a pessoa mirada entra mesmo numa multidão); a roda segue com tudo.
func _game_list(menu: Array, from: Array, key: String) -> Array:
	var focus := {"id": int(key.get_slice(":", 1))} if key.begins_with("person:") else {}
	var out := PlayerFrame.game_entries(menu, from, fine, aim_look.call(), focus)
	if key == "":
		return out
	return out.filter(func(e): return _key_of(e) == key) + out.filter(func(e): return _key_of(e) != key)


func set_reach_hint(from: Array) -> void:
	_hint_from = from
	_hint_look = aim_look.call()
	var key := aimed_key(from)
	var entries := [] if body_asleep or climb.active() else aimed_only(without_sale(without_own_door(_game_list(menu_entries(from, resource_name_of), from, key), building_id), building_id)) # #289: quem dorme não tem o que o E alcance; #182: nem quem está no lance
	if target_screen.is_valid():
		entries = entries.filter(func(e): return _key_of(e) == key) # #1504: nada sob a mira, nada escolhido
	reach_hint.text = hint_line(entries[0], busy.active() or (frame != null and frame.queue_size() > 0)) if not entries.is_empty() else ""
	_far_said = String(far_name.call()) if target_screen.is_valid() and entries.is_empty() and key == "" else ""
	if _far_said != "":
		reach_hint.text = "%s · longe" % _far_said
	_hint_offer = {}
	if not entries.is_empty():
		for offer in from:
			if String(offer.get("kind", "")) == String(entries[0].kind) and int(offer.get("id", -1)) == int(entries[0].id):
				_hint_offer = offer
	reach_hint.visible = rpg and reach_hint.text != "" and frame == null and not popup_open()
	if frame != null:
		frame.set_prompt(reach_hint.text if rpg else "")
		if not frame.menu_open():
			frame.set_relation(_hint_offer if rpg else {}, _world_ms) # #259: a relação com a pessoa sob a mira
	if rpg:
		var target := Vector2.INF
		var kind := ""
		var id := -1
		if not entries.is_empty():
			kind = String(entries[0].kind)
			id = int(entries[0].id)
			for offer in from:
				if String(offer.get("kind", "")) == kind and int(offer.get("id", -1)) == id:
					target = Vector2(float(offer.get("x", 0)), float(offer.get("y", 0)))
					if offer.get("fx") != null and offer.get("fy") != null: # #241: o tronco da árvore (o anel soma meia célula ao centro)
						target = Vector2(float(offer.fx) - 0.5, float(offer.fy) - 0.5)
		target_changed.emit(kind, id, target)
	else:
		target_changed.emit("", -1, Vector2.INF)


## #237: a oferta da dica que o motor diz ter alcance (fonte, mata: `reachCells`, da posição fina à borda da célula) e a folga da
## latência: sai da tela no quadro em que o corpo passa disso, sem esperar a próxima leitura (que pode demorar com o motor carregado).
var _hint_offer: Dictionary = {}
const HINT_SLACK := 0.2 ## células: o motor lê a posição dele, até uma latência atrás da prevista aqui
const REACH_MOVE := 0.25 ## células andadas desde a última leitura para pedir outra
const REACH_REST_S := 0.25 ## parado há isto, um passo menor que `REACH_MOVE` também pede: quem para logo ao chegar ficava sem a dica
var _reach_rest := Vector2.INF ## onde o corpo está parado, e há quantos segundos
var _reach_rested := 0.0
const REACH_HINT_NEAR_EVERY := 0.5 ## com uma dica de alcance na tela a leitura se renova mais depressa


## Da posição fina `at` (células) à borda do quadrado da célula (x, y) da oferta; 0 dentro dela.
static func reach_gap(at: Vector2, x: float, y: float) -> float:
	return Vector2(maxf(maxf(x - at.x, at.x - x - 1.0), 0.0), maxf(maxf(y - at.y, at.y - y - 1.0), 0.0)).length()


## A dica de alcance mostrada já não vale para onde o corpo está agora (só ofertas com `reachCells`).
func hint_out_of_reach() -> bool:
	if reach_hint.text == "" or fine == Vector2.INF or not _hint_offer.has("reachCells"):
		return false
	return reach_gap(fine, float(_hint_offer.get("x", 0)), float(_hint_offer.get("y", 0))) > float(_hint_offer.reachCells) + HINT_SLACK


## Pede a oferta para a dica só depois de o corpo andar (nunca por quadro parado), no máximo uma vez por segundo (meio segundo com
## uma dica de alcance na tela). A leitura que falha não deixa a dica velha: sem resposta do motor, a tela não afirma nada.
func _refresh_reach_hint(delta: float) -> void:
	reach_clock += delta
	_reach_rested = _reach_rested + delta if fine.distance_to(_reach_rest) < 0.01 else 0.0
	if _reach_rested == 0.0:
		_reach_rest = fine
	if rpg and not _hint_from.is_empty() and not _busy and _look_turned():
		set_reach_hint(_hint_from) # #243: a câmera girou: o alvo do E é o que está sob a mira agora, sem nova leitura do motor
	elif rpg and not _busy and target_screen.is_valid() and reach_clock >= 0.1:
		var was := manual_aim.who
		if aimed_key(_hint_from) != was or (was == "" and String(far_name.call()) != _far_said):
			set_reach_hint(_hint_from) # #1504: a mira (ou o alvo) andou na tela
	if rpg and hint_out_of_reach():
		set_reach_hint([]) # #237: saiu do alcance: a dica some agora, e a próxima leitura já pode vir
		_reach_at = Vector2.INF
		reach_clock = REACH_HINT_EVERY
	var every := REACH_HINT_NEAR_EVERY if _hint_offer.has("reachCells") else REACH_HINT_EVERY
	var rising := _aloft and reach_hint.text != "" # #1368: subindo, a mesma célula deixa de alcançar
	var walked := fine.distance_to(_reach_at) # parado onde já leu, nunca pede de novo
	if not rpg or _busy or _reach_pending or reach_clock < every or fine == Vector2.INF or (walked < REACH_MOVE and not rising and not (walked > 0.02 and _reach_rested >= REACH_REST_S)):
		return
	reach_clock = 0.0
	_reach_at = fine
	_reach_pending = true
	var asked_aloft := _aloft
	var response: Dictionary = await api.player_reach(player_id)
	_reach_pending = false
	if not rpg or _aloft != asked_aloft: # #1368: saiu do chão ou pousou no meio da pergunta: a resposta é de outra altura
		return
	if response.ok and response.body is Dictionary:
		set_reach_hint(in_sight(response.body.get("offers", [])))
	else:
		set_reach_hint([])
		_reach_at = Vector2.INF


## Rótulos dos botões vêm do catálogo do servidor (o cliente não escreve texto de ação). #222: no modo jogador o botão é uma ordem
## ("Comer"), não o estado ("Comendo").
const PLAYER_COMMANDS_ONLY := true
const ORDER_TEXT := {"Eat": "Comer", "Sleep": "Dormir", "Work": "Trabalhar", "Socialize": "Conversar", "Idle": "Descansar", "Buy": "Comprar"}


func refresh_labels() -> void:
	for choice in CHOICES:
		var name: String = choice[0]
		var label: String = labels.label_for(int(choice[1])) if labels != null else ""
		action_buttons[name].text = ORDER_TEXT[name] if rpg else (label if label != "" else name)


## Encarna o NPC; devolve true se o servidor aceitou.
func incarnate(id: int, name: String) -> bool:
	if _busy or is_active:
		return false # outro pedido em andamento ou já encarnado: um clique a mais não vira segundo POST
	_busy = true
	await _ensure_session()
	# #222: quem tem o token de admin (o jogo local) possui em modo pleno (a pessoa não recusa ordens); sem ele, a disputa de vontade
	var response: Dictionary
	if full_possession and has_session:
		response = await api.player_possess(id)
	else:
		response = await api.incarnate(id, player_id)
	_busy = false
	if response.ok:
		var report = response.body.get("returned") if response.body is Dictionary else null
		_became(id, String(report.get("name", name)) if report is Dictionary else name, report is Dictionary) # só o personagem próprio volta de fora
		if report is Dictionary:
			_came_back(report)
		return true
	var message := _incarnate_error(response)
	if response.status == 409 and "outro NPC" in message:
		_offer_release()
	warning.emit(message)
	return false


func _became(id: int, name: String, own := false) -> void:
	_reset_local_body() # #1243: o lugar e o rumo eram do corpo de antes, também para quem saiu e entrou em outra pessoa
	_close_guide()
	if own:
		own_character = {"id": id, "name": name}
	own_body = own or int(own_character.get("id", -1)) == id
	_offer_guide.call_deferred(false)
	stale_session = false
	_set_actions_enabled(true)
	npc_id = id
	npc_name = name
	_set_body_sex(null) # #593: o corpo novo tem o sexo dele (o observável ou a ficha dizem)
	_will_until = 0 # #1442
	_career_seen = 0 # #263: o corpo novo tem os avisos dele
	_dangers = {}
	_lodging_id = -1
	_career_primed = false
	if settings != null and world_id != "" and settings.has_method("remember_world_body"):
		settings.remember_world_body(world_id, id, not own_body and not own_character.is_empty()) # #1442: pelo número do mundo
	elif settings != null and settings.has_method("remember_body"):
		settings.remember_body(world_key, id) # #273: o Continuar devolve este corpo
	_career_can_go = false
	_career_away = false
	_reset_combat()
	is_active = true
	Registry.unnamed.clear() # #209: o que se sabe é de cada corpo
	mind_access = {}
	notice_closed = false # #633: o aviso de "Sem personagem" é de cada saída
	_notice_until_ms = 0
	ground = null # #248: o chão é o do corpo novo
	scale_house({}, false)
	body.ground = null
	_inputs.clear()
	current_action = ""
	visible = true
	orders.visible = not rpg or _orders_open
	_title.text = "Você é %s" % name
	_set_status("")
	_sync_buttons()
	refresh_labels()
	building_id = -1
	housemates = []
	_sync_switch()
	_sync_return()
	refresh_housemates.call_deferred()


## #593: o sexo do corpo conduzido para os textos ao jogador (acordar, sair, ocupado): o da ficha do motor (a leitura do modo jogador)
## ou, antes dela, o do observável que o cliente já tem (`sex_of`, o app liga; sem pedido novo). Nulo se nenhum dos dois sabe.
func body_sex_now() -> Variant:
	if body_sex == null and npc_id >= 0:
		var seen: Variant = sex_of.call(npc_id)
		if seen != null and String(seen) != "":
			_set_body_sex(seen)
	return body_sex


func _set_body_sex(sex: Variant) -> void:
	body_sex = sex
	busy.sex = sex


## #252: as outras pessoas da casa de quem se conduz (vivas, lidas do motor: o domicílio do corpo); alimentam a troca de corpo.
func refresh_housemates() -> void:
	if not api.has_method("entity"):
		return # só o leitor do app (WorldReader) lê fichas de pessoa e de casa
	var mine := npc_id
	var list: Array = []
	var me: Dictionary = await api.entity("npc", mine)
	for _again in 5: # #1442: na chegada de uma travessia o servidor ainda troca de mundo: sem a ficha, a casa não entrava no mapa
		if me.ok or int(me.get("status", 0)) == 404 or not is_inside_tree() or mine != npc_id:
			break
		await get_tree().create_timer(2.0).timeout
		me = await api.entity("npc", mine)
	var state = me.body.get("state") if me.ok and me.body is Dictionary else null
	var home_ref = state.get("npc", {}).get("household") if state is Dictionary and state.get("npc") is Dictionary else null
	if home_ref is Dictionary:
		var home: Dictionary = await api.entity("household", int(home_ref.get("value", -1)))
		var members = home.body.get("state", {}).get("memberIds", []) if home.ok and home.body is Dictionary and home.body.get("state") is Dictionary else []
		var dwelling = home.body.get("state", {}).get("dwellingId") if home.ok and home.body is Dictionary and home.body.get("state") is Dictionary else null
		home_building = int(dwelling) if dwelling != null else -1
		for member in members:
			if int(member) == mine:
				continue
			var other: Dictionary = await api.entity("npc", int(member))
			if other.ok and other.body is Dictionary:
				list.append({"id": int(member), "name": String(other.body.get("name", "Pessoa nº %d" % int(member)))})
	if not is_active or mine != npc_id:
		return # trocou ou saiu enquanto lia
	list.sort_custom(func(a, b): return int(a.id) < int(b.id))
	housemates = list
	_sync_switch()


## #1442: dá para entrar na mente de quem se conduz? Só na de outra pessoa, e com a posse plena.
func can_enter_mind() -> bool:
	return is_active and full_possession and not own_body


## O próximo da casa depois de quem se conduz (em círculo, por id); vazio sem ninguém ou com o personagem próprio (#1442).
func next_housemate() -> Dictionary:
	if own_body:
		return {}
	for other in housemates:
		if int(other.id) > npc_id:
			return other
	return housemates[0] if not housemates.is_empty() else {}


func _sync_switch() -> void:
	var next: Dictionary = next_housemate() if is_active else {}
	switch_button.visible = not next.is_empty()
	switch_button.text = "Trocar para %s" % String(next.get("name", ""))
	if frame != null and frame.person.visible:
		frame.person.refresh_top()


## #252: passa a conduzir a outra pessoa da casa. O motor solta o corpo de antes sem fazê-lo sumir; este corpo recomeça do que o motor diz.
func switch_body() -> bool:
	var next: Dictionary = next_housemate()
	if not is_active or _busy or _switching or next.is_empty():
		return false
	_switching = true
	var response: Dictionary = await api.player_switch(player_id, int(next.id))
	_switching = false
	if not response.ok:
		warning.emit(_incarnate_error(response))
		return false
	var old := npc_id
	_became(int(next.id), String(next.name))
	if frame != null:
		frame.set_body(String(next.name), "", {}) # o cartão já diz quem é; as barras vêm da ficha dele logo em seguida
	_body_clock = BODY_EVERY
	switched.emit(old, int(next.id))
	sync_pose()
	return true


## O controlador local (posição prevista, chão, comandos de andar) era do corpo de antes: o do novo começa da pose do motor.
func _reset_local_body() -> void:
	_off_stairs() # #182: o corpo novo não está no degrau do anterior
	body_asleep = false
	body.pos = Vector2.INF
	body.stop()
	fine = Vector2.INF
	_last_server = Vector2.INF
	_walk_dir = Vector2.ZERO
	_still_responses = 0
	_blocked = false
	_engine_cell = NO_CELL
	_following = false
	_asked_search = false
	_aloft = false


## AD-197t: a prévia validada pelo motor (a sessão vem antes, como ao encarnar).
func character_preview(spec: Dictionary) -> Dictionary:
	await _ensure_session()
	return await api.player_character_preview(player_id, spec)


## AD-197t: cria a pessoa montada e a encarna. Devolve o corpo da resposta (`npcId`, `character`) ou, na recusa, `{error}`.
func create_character(spec: Dictionary) -> Dictionary:
	if _busy or is_active:
		return {"error": "Você já controla outro NPC." if is_active else ""}
	_busy = true
	await _ensure_session()
	var response: Dictionary = await api.player_character(player_id, spec)
	_busy = false
	if response.ok:
		_became(int(response.body.npcId), String(response.body.character.name), true)
		return response.body
	var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
	return {"error": error if error != "" else "Não foi possível criar a pessoa (erro %d)." % response.status}


## AD-197q: amostra do agregado da cidade para o criador de personagem (a sessão vem antes, como ao encarnar).
func candidates(city_id: String, filter: Dictionary) -> Dictionary:
	await _ensure_session()
	return await api.player_candidates(player_id, city_id, filter)


## AD-197q: entra como o candidato escolhido: o motor tira a pessoa do agregado e a encarna. Devolve "" se entrou, senão o motivo.
func enter_as_new(city_id: String, id: int, sample: int, name: String) -> String:
	if _busy or is_active:
		return "Você já controla outro NPC." if is_active else ""
	_busy = true
	await _ensure_session()
	var response: Dictionary = await api.player_create(player_id, city_id, id, sample)
	_busy = false
	if response.ok:
		_became(id, name)
		return ""
	var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
	return BodyBusy.strip_command(error) if error != "" else "Não foi possível entrar (erro %d)." % response.status # #599


## ADR-0048: a identidade vem da sessão do servidor (token), não do id local; depois de conectado os comandos vão pelo canal
## persistente. Servidor sem `/sessions` (antigo): segue no modo local com o id de `user://player.cfg`.
func _ensure_session() -> void:
	if not session_enabled or has_session:
		return
	var session: Dictionary = await api.create_session(player_id)
	if not session.ok:
		return
	has_session = true
	player_id = String(session.body.get("playerId", player_id))
	api.open_player_channel()


## Os poderes do NPC encarnado (`powerIds` da ficha do servidor): um botão por poder. O motor decide se a invocação cabe
## agora; sem oportunidade o personagem fica parado, como qualquer NPC.
func set_powers(power_ids: Array) -> void:
	for id in power_buttons:
		power_buttons[id].queue_free()
	power_buttons.clear()
	for raw in power_ids:
		var id := String(raw)
		var button := Button.new()
		button.toggle_mode = true
		button.text = "Usar poder: %s" % id
		button.pressed.connect(func(): use_power(id))
		_powers_row.add_child(button)
		power_buttons[id] = button
	if powers_changed.is_valid(): # #692: o painel de poderes nasce com o corpo que porta poder e some com ele
		powers_changed.call(not power_ids.is_empty())


var powers_changed := Callable() ## #692: (porta: bool); o app liga
var hotbar: Node = null ## #1452: hotbar.gd: os 9 espaços e o que está na mão
var wheel := WheelTurn.new() ## #1452: de quem é a roda do mouse agora
var power_play = null ## #692: `Scenes/power/power_play.gd` enquanto o corpo porta poder


func use_power(id: String) -> void:
	if body_keys_off(): # #924
		_sync_buttons()
		return
	await act("UsePower", id)


func act(action: String, power_id: String = "") -> void:
	if not is_active or _busy:
		return
	_busy = true
	var response: Dictionary = await api.player_action(player_id, action, power_id)
	_busy = false
	if not is_active:
		return
	if response.ok:
		current_action = "UsePower:" + power_id if action == "UsePower" else action
		_sync_buttons()
		_set_status("Pedido: %s." % (action_text(current_action) if action != "" else "o motor decide"))
	elif response.status == 404:
		_lost_control()
	elif response.status == 400:
		warning.emit("Esta ação não é permitida agora (o servidor recusou).")
		_sync_buttons()
	else:
		warning.emit("Não foi possível pedir a ação (erro %d)." % response.status)
		_sync_buttons()


## AD-197d: WASD/setas andam com o personagem relativo à câmera (W para onde ela olha), uma célula por passo pelo comando `move`
## (intenção, não posição); segurar a tecla anda no passo do corpo. O cliente prevê o passo e corrige pela posição que o motor
## responde; a recusa (parede, porta, alguém no caminho) volta o corpo. A latência de cada comando fica medida.
## #574: as quatro teclas de andar são as das Opções (padrão W A S D); as setas andam sempre.
func step_keys() -> Dictionary:
	return PlayPrefs.step_keys()


const STEP_INTERVAL := 0.35 ## s entre passos com a tecla segurada (andar; o motor ainda não limita a velocidade, ver issue)
var aim_look: Callable = func() -> Vector2: return Vector2.ZERO ## #243: para onde a câmera olha no chão (x, z): a ação principal do E é a do alvo à frente; sem câmera ligada, sem mira (a ordem de sempre)
var heading: Callable = func() -> Vector2: return Vector2(0, -1) ## para onde a câmera olha no chão (x, z); o app liga o rig
var resource_name_of: Callable = func(id: int) -> String: return "recurso %d" % id ## AD-197j: o app liga o catálogo de recursos
var place_name_of: Callable = func(_id: int) -> String: return "o prédio" ## #602: o nome do lugar (o mesmo do clique); o app liga. Nunca o id
var sex_of: Callable = func(_id: int) -> Variant: return null ## #593: o sexo de uma pessoa no observável do cliente ("Female"/"Male"); o app liga
var step_seconds := STEP_INTERVAL ## AD-197j: quanto o último passo durou no corpo (o motor diz `readyInMs`), em segundos reais
var _stepping := false
var _cooldown := 0.0
var latencies: Array[float] = [] ## ms do pedido à resposta do motor, os últimos 64
var offers: Array = []: ## a última oferta do motor (E)
	set(value):
		offers = value
		Registry.learn_names(value) # #209
		offered.emit(value)
var menu: VBoxContainer ## as interações que o motor ofereceu; nada além delas


## Teclas apertadas (W para frente, D para a direita) viram uma direção de grade pelo olhar da câmera, nas 8 direções.
func intent_for(keys: Vector2i) -> Vector2i:
	if keys == Vector2i.ZERO:
		return Vector2i.ZERO
	var forward: Vector2 = heading.call()
	var right := Vector2(-forward.y, forward.x)
	var world := forward * float(-keys.y) + right * float(keys.x)
	var octant := roundi(world.angle() / (PI / 4.0))
	var snapped := Vector2.RIGHT.rotated(octant * PI / 4.0)
	return Vector2i(roundi(snapped.x), roundi(snapped.y))


var crossing: Callable = Callable() ## #1167: o app liga: () -> bool, o corpo está preso a uma passagem (as teclas não são dele, mas o tempo corre)


## #240: há popup central aberto (o registro único do app, via `input_blocked`).
func popup_open() -> bool:
	return input_blocked.is_valid() and input_blocked.call()


## #240: um campo de texto tem o foco (a conversa): as teclas são do texto, não do corpo.
func typing() -> bool:
	if not is_inside_tree():
		return false
	var owner := get_viewport().gui_get_focus_owner()
	return owner is LineEdit or owner is TextEdit


## #924: a regra única das teclas do corpo (andar, correr, pular, golpe, guarda, poder): com uma janela aberta, que segura o jogo, ou com o
## foco num texto, elas não valem. O que se segura é lido a cada quadro: ao fechar, a tecla ainda apertada volta a valer sozinha.
func body_keys_off() -> bool:
	return popup_open() or typing()


func _held_keys() -> Vector2i:
	var keys := Vector2i.ZERO
	var steps := PlayPrefs.step_keys()
	for code in steps:
		if PlayPrefs.is_down(code):
			keys += steps[code]
	return keys.clamp(Vector2i(-1, -1), Vector2i(1, 1))


func _process(delta: float) -> void:
	e_held(delta)
	_cooldown = maxf(0.0, _cooldown - delta)
	if _notice_until_ms > 0 and Time.get_ticks_msec() >= _notice_until_ms: # #633: o texto da saída recolhe sozinho
		collapse_notice()
	if not is_active:
		return
	if _keys_spent and _held_keys() == Vector2i.ZERO and pad.walk == Vector2.ZERO:
		_keys_spent = false
	var keys := Vector2i.ZERO if body_keys_off() or _keys_spent else _held_keys()
	run.poll((PlayPrefs.held("run") or pad.runs) and not body_keys_off() and not _keys_spent, PlayPrefs.run_toggles)
	run.force(run_ceiling > 0.0 and PlayPrefs.held("charge") and not body_keys_off(), delta) # #1456
	var way := walk_direction(keys)
	if keys == Vector2i.ZERO and pad.walk != Vector2.ZERO and not body_keys_off() and not _keys_spent:
		way = _toward(pad.walk)
	if pad.turn != Vector2.ZERO and not body_keys_off():
		if power_play == null or not power_play.aims(pad.look(delta)):
			turned.emit(pad.look(delta))
	if way == Vector2.ZERO:
		run.drop(PlayPrefs.run_toggles)
	_refresh_busy(way != Vector2.ZERO, delta)
	_follow_engine(delta)
	climb.keys = (Vector2(keys) if keys != Vector2i.ZERO else pad.walk) if camera_swings.is_valid() and camera_swings.call() and way != Vector2.ZERO else Vector2.ZERO # #182
	glide(way, delta)
	_refresh_reach_hint(delta)
	_refresh_body(delta)
	_refresh_goals(delta)
	_refresh_goal_where(delta)
	_hold_guard()
	_paused_note_clock = maxf(0.0, _paused_note_clock - delta)
	if frame != null and rpg: # #543: a faixa de teclas diz só o que vale agora: casa (comprar, paredes) e briga (golpe, guarda, esquiva), do motor
		frame.set_hint_context(building_id >= 0, combat.fighting(Time.get_ticks_msec()), "fly" if power_play != null and power_play.view.flying else ("busy" if busy.active() else ("guest" if building_id >= 0 and building_id != home_building else "")))


## #238: o guia da primeira posse neste mundo: abre sozinho uma vez (e lembra); `force` (F1 → "Rever o guia") abre sempre.
var settings: Variant = null ## GameSettings (nulo nos testes e nas medidas: sem guia sozinho)
var guide_delay_s := GUIDE_DELAY_S ## s antes de o guia da 1ª posse abrir (0 nos testes)
var world_id := "" ## #1447: o número do mundo aberto; cada linha do tempo tem o seu
var world_key := "" ## o mundo em que o jogador está (nome); o guia é por mundo


const GUIDE_DELAY_S := 1.2 ## #541: o guia só abre depois da cortina e do 1º olhar: a pessoa vê o corpo e a rua antes da dica

func _offer_guide(force: bool) -> void:
	var key := "guide:" + world_key
	if api == null or not api.has_method("player_goals") or frame == null or not is_active:
		return
	if not force and (settings == null or settings.has_seen_guide(key)):
		return
	if not force and guide_delay_s > 0.0 and is_inside_tree():
		await get_tree().create_timer(guide_delay_s).timeout
		if not is_active:
			return
	var response: Dictionary = await api.player_goals(player_id, true)
	if not is_active or not response.ok or not response.body is Dictionary or not response.body.get("start") is Dictionary:
		return
	if not force and settings != null:
		settings.mark_guide_seen(key)
	var facing: Variant = response.body.start.get("facing")
	if not force and facing is Dictionary: # #225: quem acabou de chegar está à soleira; o olhar vai para a rua, não para a parede
		arrival_facing.emit(Vector2(float(facing.get("x", 0)), float(facing.get("y", 0))))
	frame.guide.open(response.body.start, npc_name, fine, heading.call(), resource_name_of)


func show_guide() -> void:
	await _offer_guide(true)


const GOAL_WHERE_EVERY := 0.5 ## s entre as releituras do lado em que fica o passo da meta (a câmera gira, o corpo anda)
var _where_clock := 0.0


func _refresh_goal_where(delta: float) -> void:
	_where_clock += delta
	if frame == null or _where_clock < GOAL_WHERE_EVERY:
		return
	_where_clock = 0.0
	frame.set_goal_where(fine, heading.call())


## #235: a meta mais urgente do motor na linha do HUD (a cada GOALS_EVERY s) e, com o painel J aberto, a lista e o diário.
const GOALS_EVERY := 5.0
var _goals_clock := GOALS_EVERY
var body_lore := {} ## #1447: {npc, borrowed}: o que falta saber a quem possui o corpo ({} em `borrowed` = é o personagem próprio, sabe tudo)
var _goals_pending := false


func _refresh_goals(delta: float) -> void:
	_goals_clock += delta
	if not rpg or frame == null or _goals_pending or _goals_clock < GOALS_EVERY:
		return
	_goals_clock = 0.0
	await load_goals()


## Pede metas e (com o painel aberto) o diário ao motor; resposta ruim não mexe na tela.
func load_goals() -> void:
	var mine := npc_id
	if api == null or not api.has_method("player_goals"):
		return
	_goals_pending = true
	var goals: Dictionary = await api.player_goals(player_id)
	if goals.ok and goals.body is Dictionary and mine == npc_id:
		var lacks = goals.body.get("borrowed")
		body_lore = {"npc": mine, "borrowed": lacks if lacks is Dictionary else {}}
	if rpg and goals.ok and goals.body is Dictionary:
		mind_access = goals.body.get("mindAccess") if goals.body.get("mindAccess") is Dictionary else {}
		_show_suspicion(goals.body.get("suspicion"))
		Registry.learn_strangers(goals.body.get("strangers") if goals.body.get("strangers") is Array else [])
		frame.set_goals(goals.body)
	if rpg and frame.goals_open():
		var diary: Dictionary = await api.player_diary(player_id)
		if rpg and diary.ok and diary.body is Dictionary:
			frame.set_diary(diary.body)
	_goals_pending = false


var suspicion := SuspicionView.new() ## #1462


## #1462: quem estranhou agora: o aviso diz quem e por quê, e a pessoa fala por cima da cabeça.
func _show_suspicion(value: Variant) -> void:
	var now := Time.get_ticks_msec()
	for text in suspicion.update(npc_id, value, now):
		warning.emit(text)
	for id in suspicion.speakers(now):
		var actor: Node3D = actor_of.call(int(id))
		if actor != null and is_instance_valid(actor) and actor.has_method("set_thought"):
			actor.set_thought(suspicion.said(int(id), now))
			_ballooned[int(id)] = true


var mind_access: Dictionary = {} ## #1462: o acesso à mente da pessoa possuída, do motor {mode, level, name, access, reach, next, nextAt, how}; vazio no personagem próprio


## #1462: vasculha a memória da pessoa possuída: o motor diz o que ela lembrou, e os nomes aprendidos voltam na hora.
func search_memory() -> void:
	if not is_active or api == null:
		return
	var response: Dictionary = await api.player_persuade(player_id)
	if not is_active:
		return
	if not response.ok:
		var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
		warning.emit("A memória não cedeu: %s" % (error.get_slice(": ", error.get_slice_count(": ") - 1) if error != "" else "erro %d" % response.status))
		return
	var told: Variant = response.body.get("told") if response.body is Dictionary else null
	warning.emit(String(told) if told != null else "Nada novo lhe veio à memória, mas a pessoa resiste menos.")
	Registry.unnamed.clear()
	await load_goals()


## #1308: a janela da pessoa (Tab), na aba `id` ou na última usada; o corpo e as metas são lidos na hora ao abrir.
func toggle_tab(id := "") -> void:
	if frame == null:
		return
	frame.person.hud = self
	frame.person.toggle(id)
	if frame.person.visible:
		_body_clock = BODY_EVERY
		_goals_clock = GOALS_EVERY
	menu_toggled.emit(frame.person.visible)


func toggle_career() -> void:
	toggle_tab("career")


## #436: Esc fecha a janela da pessoa antes de abrir a pausa; true se ela estava aberta.
func close_top_panel() -> bool:
	if frame == null or not frame.person.visible:
		return false
	toggle_tab(frame.person.tab)
	return true


func toggle_goals() -> void:
	toggle_tab("goals")


## #262: lê a ficha do corpo agora (captura e teste), sem esperar o intervalo.
func refresh_body_now() -> void:
	_body_clock = BODY_EVERY * 2.0
	await _refresh_body(0.0)


var actor_of: Callable = func(_id: int) -> Node3D: return null ## #271: o app liga: o desenho da pessoa pelo id (na rua ou dentro da casa)
const IDLE_ACTION := 5 ## #271: `ActionType.Idle` no contrato do motor: à toa não leva balão de ação (o humor sim)
const BALLOON_MATES := 3 ## quantas pessoas da casa recebem balão (a ficha de cada uma é lida junto com a do corpo)
const BALLOON_GUESTS := 2 ## e quantos visitantes dentro da casa em foco (playtest 9)
var _mates_pending := false
var _ballooned := {} ## #287: quem este HUD deu balão; quem sai da leitura (saiu da casa, do alcance ou a ficha falhou) tem o balão apagado, não fica com o último texto


## #271: o balão sobre a cabeça: o texto do motor (`thought`: uso, conversa, "ir até"; sem tarefa, o rótulo que o motor serve para a ação, fora o "à toa") e o humor (`mood`:
## nome e cor da emoção dominante do catálogo). O cliente só desenha.
func _balloon_for(id: int, body: Dictionary) -> void:
	var actor: Node3D = actor_of.call(id)
	if actor == null or not is_instance_valid(actor) or not actor.has_method("set_thought"):
		return
	_ballooned[id] = true
	if actor.has_method("apply_outfit"):
		actor.apply_outfit(body.get("outfit")) # #316: a roupa vestida pela ficha (no sandbox a casa é desenhada na rua: o corpo e quem mora com ele não são ocupantes do interior)
	var startled: String = suspicion.said(id, Time.get_ticks_msec())
	if startled != "":
		actor.set_thought(startled)
		return
	var text := String(body.get("thought", "")) if body.get("thought") != null else ""
	if text == "" and labels != null and body.get("currentAction") != null and int(body.currentAction) != IDLE_ACTION:
		text = labels.label_for(int(body.currentAction))
	var mood: Variant = body.get("mood")
	if mood is Dictionary and String(mood.get("emotionName", "")) != "":
		actor.set_thought(text, String(mood.emotionName), String(mood.get("color", "")) if mood.get("color") != null else "")
	else:
		actor.set_thought(text)


var guests_of: Callable = func() -> Array: return [] ## playtest 9: o app liga: os ids desenhados dentro da casa em foco (quem a visita trouxe também fala)


## Quem recebe balão: a casa do corpo (até BALLOON_MATES) e, a cada leitura, quem está dentro da casa em foco sem morar nela (o visitante: sem balão ele era um boneco mudo).
func _balloon_ids() -> Array:
	var ids: Array = []
	for mate in housemates.slice(0, BALLOON_MATES):
		ids.append(int(mate.id))
	for guest in guests_of.call():
		var gid := int(guest)
		if gid != npc_id and not ids.has(gid) and ids.size() < BALLOON_MATES + BALLOON_GUESTS:
			ids.append(gid)
	return ids


## #287: tira o balão de quem este HUD parou de ler: o texto velho nunca fica no ar enquanto o motor diz outra coisa.
func _drop_stale_balloons(keep: Array) -> void:
	for id in _ballooned.keys():
		if not keep.has(id) and suspicion.said(int(id), Time.get_ticks_msec()) == "":
			_clear_balloon(int(id))


func _clear_balloon(id: int) -> void:
	_ballooned.erase(id)
	var actor: Node3D = actor_of.call(id)
	if actor != null and is_instance_valid(actor) and actor.has_method("set_thought"):
		actor.set_thought("")


func _balloon_mates() -> void:
	var ids := _balloon_ids()
	var keep := ids.duplicate()
	keep.append(npc_id)
	_drop_stale_balloons(keep)
	if _mates_pending or ids.is_empty():
		return
	_mates_pending = true
	var mine := npc_id
	for id in ids:
		var response: Dictionary = await api.npc_detail(int(id))
		if not is_active or mine != npc_id:
			break
		if response.ok and response.body is Dictionary:
			_balloon_for(int(id), response.body)
		else:
			_clear_balloon(int(id)) # sem ficha nova não há o que o motor diga: o balão some
	_mates_pending = false


## #222: as barras do corpo (saúde, fome, sede, sono) pela ficha do motor, a cada BODY_EVERY s, só no modo jogador.
func _refresh_body(delta: float) -> void:
	_body_clock += delta
	if rpg and _body_clock >= MOOD_EVERY and _body_clock < BODY_EVERY and _mood_behind():
		_body_clock = BODY_EVERY
	if not rpg or frame == null or _body_pending or _body_clock < (BODY_BUSY_EVERY if busy.units > 0 else BODY_EVERY):
		return
	_body_clock = 0.0
	_body_pending = true
	if api.has_method("invalidate_npc"):
		api.invalidate_npc(npc_id) # #222: o cartão do jogador lê a ficha do motor na hora (dinheiro, fome, sede)
	var response: Dictionary = await api.npc_detail(npc_id)
	_body_pending = false
	if rpg and response.ok and response.body is Dictionary:
		var body: Dictionary = response.body
		if body.get("sex") != null:
			_set_body_sex(body.sex) # #593
		var action := ""
		if labels != null and body.get("currentAction") != null:
			action = labels.label_for(int(body.currentAction))
		frame.set_body(npc_name, action, body)
		_mood_read = String(body.mood.get("emotionName", "")) if body.get("mood") is Dictionary else ""
		if sleeping(body) != body_asleep: # #289: dormiu ou acordou: a dica do E some ou volta já, sem esperar a próxima oferta
			body_asleep = sleeping(body)
			set_reach_hint(_hint_from)
		sheet_read.emit(body)
		_balloon_for(npc_id, body) # #271: o balão do corpo (o que o motor diz que faz e o humor)
		_balloon_mates()
		if not _ended_use.is_empty() and not busy.active(): # #260: o uso acabou sozinho: avisa com o que ficou
			warning.emit(finish_text(String(_ended_use.label), String(_ended_use.need), body))
			_ended_use = {}
		_note_mood(body.get("mood")) # #262: desejo cumprido e marco de aspiração viram aviso
		_note_social(body.get("socialNote")) # #259: o que aconteceu entre este corpo e alguém (a interação que o outro começou inclusive)
		_note_rite(body.get("riteNote")) # #208: quem vem tratar, e como e por que o ritual acabou
		custody = body.custody if body.get("custody") is Dictionary else {} # #165: preso sem ter dado ordem nenhuma: a barra aparece, conta e some por aqui
		_show_busy(float(Time.get_ticks_msec()))
		if bool(body.get("socialBusy", false)) and not busy.active():
			sync_pose() # o motor ocupou este corpo numa interação que a outra pessoa começou: lê a pose para o gesto e a barra
		wallet = int(body.money) if body.get("money") != null else -1
		frame.set_purse(body.get("money"), body.get("carrying"), resource_name_of, body.get("pack")) # #456: a mochila de verdade
		frame.set_inventory(body.get("money"), body.get("carrying"), resource_name_of, body.get("pack"))
		if hotbar != null:
			hotbar.body_read(body) # #1452
		frame.set_career(body.get("career")) # #263: o cargo, o próximo turno e a conta mais urgente
		_note_career(body.get("career"))
		if body.get("currentLocation") is Dictionary: # #956: a ficha também diz onde o motor tem o corpo
			engine_at(Vector2i(int(body.currentLocation.get("x", 0)), int(body.currentLocation.get("y", 0))))


const MOOD_EVERY := 0.4 ## s: a etiqueta sobre a cabeça mudou antes do painel: lê a ficha já, e não de novo a cada quadro
var _mood_read := "" ## a emoção que o painel mostra


## #1426: a etiqueta vem da cena e o painel vem da ficha; quem acabou de apanhar não pode estar «Abalado» numa e «Tranquilo» no outro.
func _mood_behind() -> bool:
	var actor: Variant = actor_of.call(npc_id)
	return actor != null and is_instance_valid(actor) and "mood_text" in actor and actor.mood_text != "" and actor.mood_text != _mood_read


## Lê a ficha já, sem esperar a vez dela: algo mudou no que o corpo leva.
func reread_body() -> void:
	_body_clock = BODY_EVERY


## #289: a ficha do motor diz que o corpo dorme (a ação Sleep).
static func sleeping(body: Dictionary) -> bool:
	return body.get("currentAction") != null and int(body.currentAction) == SLEEP_ACTION


## #263: os avisos do emprego e das contas ("+72 salário", "Hora do trabalho em 1 h", "Promoção!"): o motor numera, aqui só se mostra o que ainda não foi visto (a primeira
## leitura aprende sem repetir o passado). Quando o corpo sai para o turno (fora do mapa), passa a conduzir a outra pessoa da casa, se há; senão o motor recusa os comandos.
func _note_career(view: Variant) -> void:
	if not view is Dictionary:
		return
	var was_primed := _career_primed
	var someone_returned := false
	var read_the_paper := false
	free_will = own_care if own_care is bool else (_will_now(view.get("freeWill")) if view.get("freeWill") is bool else null)
	if frame != null:
		frame.set_free_will(free_will, own_care is bool)
	stop_kinds = view.get("stopKinds", []) if view.get("stopKinds") is Array else []
	var hold_kinds: Array = view.get("holdKinds", []) if view.get("holdKinds") is Array else []
	for notice in CareerPanel.all_notices(view): # #298: os da pessoa e os da casa que caíram para outro morador, pela ordem do motor
		var id := int(notice.get("id", 0))
		if id > _career_seen:
			_career_seen = id
			if _career_primed:
				someone_returned = someone_returned or String(notice.get("kind", "")) == "returned"
				read_the_paper = read_the_paper or String(notice.get("kind", "")) == "search"
				var text := String(notice.get("text", ""))
				if String(notice.get("kind", "")) == "doorbell":
					text += "  ·  E: Atender a porta" # #272: o visitante à porta é a primeira linha da roda (receber ou mandar embora)
					doorbell_rang.emit()
				if String(notice.get("kind", "")) == "shift-soon":
					text += "  ·  E: Ir ao trabalho"
				elif String(notice.get("verb", "")) == "pay":
					text += "  ·  E em casa: Contas"
				if String(notice.get("kind", "")) in stop_kinds:
					_slow_once("n:%d:%d" % [npc_id, id]) # #246/#267: a 300× a hora do turno passava em 12 s e o corpo faltava; o tempo desce à primeira velocidade do motor (também a conta que vence e quem chega)
				if String(notice.get("kind", "")) in hold_kinds:
					held_warning.emit(text) # #270: "Não foi dessa vez", "Faltou ao trabalho": ficam na tela até dar para ler (#271: só o aviso segurado, não também o comum)
				else:
					warning.emit(text)
	_career_primed = true
	if read_the_paper and was_primed:
		_search_over() # #272: o jornal só avisa ao acabar a leitura: a barra "Procurar emprego 74%" não fica parada sob a roda que pausa o mundo
	var asked := _asked_search
	if read_the_paper:
		_asked_search = false
	if read_the_paper and was_primed and asked and view.get("listings") is Array: # #956: só para quem mandou ler; o livre-arbítrio lendo não para o mundo
		if _show_vacancies_hook.is_valid():
			_show_vacancies_hook.call(view.listings)
		else:
			_show_vacancies.call_deferred(view.listings) # #268: ler o jornal abre as vagas na própria roda, com "Candidatar-se"
	var job = view.get("job")
	career_job = job if job is Dictionary else {}
	career_errand = view.get("errand") if view.get("errand") is Dictionary else {} # #298: no mercado, no posto ou na loja: fora do mapa como no turno
	var away: bool = job is Dictionary and bool(job.get("away", false)) or not career_errand.is_empty()
	_note_both_away(away, job, view.get("mates", []), career_errand)
	var can_go: bool = job is Dictionary and bool(job.get("canGo", false)) and not away
	if can_go and not _career_can_go:
		var shift_key := "go:%d:%d" % [npc_id, int(job.get("nextShiftMs", 0))]
		if not was_primed: # corpo assumido já na janela do turno: o aviso da hora exata passou antes; avisa aqui e desce o tempo do mesmo jeito
			if not _slowed.has(shift_key): # #273: só se este turno ainda não foi avisado (reencarnar não repete)
				warning.emit("Hora do trabalho: %s  ·  E: Ir ao trabalho" % String(job.get("title", "")))
		_slow_once(shift_key)
	_career_can_go = can_go
	if someone_returned and away and was_primed:
		follow_home_requests += 1
		switch_body.call_deferred() # #246 (3º teste): este corpo segue no trabalho e a outra pessoa da casa voltou: a câmera vai a quem está em casa (antes ficava no corpo ausente até a noite)
	if away != _career_away:
		body_away.emit(away, npc_id) # o app esconde a figura enquanto o motor a tem fora do mapa (ela volta à soleira)
		if away and was_primed and (career_errand.is_empty() or _someone_home(view.get("mates", []))):
			switch_body.call_deferred() # o corpo saiu do mapa: a câmera segue a outra pessoa da casa (se ela está em casa; #298: na ida curta, só se há alguém em casa)
	_career_away = away


var _show_vacancies_hook: Callable = Callable() ## só os testes trocam: quem mostra as vagas
## #268: o livre-arbítrio do corpo (nulo: o cenário não tem necessidade crítica): sem ordem, ele se cuida sozinho quando uma necessidade fica crítica.
var free_will: Variant = null


## #1442: um toque é uma troca: o clique repetido não desfaz a que acabou de sair, e a leitura pedida antes dela não a desmente.
const WILL_HOLD_MS := 800
var _will_until := 0


## #1442: o motor aceitou a troca: a tela e o menu já dizem o estado novo.
func _will_set(on: bool) -> void:
	_will_until = Time.get_ticks_msec() + WILL_HOLD_MS
	free_will = on
	if own_care is bool:
		own_care = on
	if frame != null:
		frame.set_free_will(on, own_care is bool)


func _will_now(read: Variant) -> Variant:
	return free_will if free_will is bool and Time.get_ticks_msec() < _will_until else read


## #268: ligar ou desligar o livre-arbítrio (U): o motor guarda e diz de volta no `career.freeWill`.
func toggle_free_will() -> void:
	if not is_active or free_will == null or _busy or Time.get_ticks_msec() < _will_until:
		return
	_will_until = Time.get_ticks_msec() + WILL_HOLD_MS
	await interact({"text": "Livre-arbítrio", "kind": "will", "id": npc_id, "verb": "freewill:off" if bool(free_will) else "freewill:on", "resource": -1})


## #268: as vagas que o jornal achou como linhas da roda, "Candidatar-se: Auxiliar administrativo · Escritório, 9/h, 40 min de ida · chance 62%". Tudo vem do motor (`career.listings`).
static func vacancy_entries(listings: Array, who: int) -> Array:
	var list: Array = []
	for item in listings:
		var commute := int(item.get("commuteMin", 0))
		var text := "Candidatar-se: %s · %s, %d/h" % [String(item.get("title", "")), String(item.get("careerName", "")), int(item.get("wagePerHour", 0))]
		if commute > 0:
			text += ", %d min de ida" % commute
		text += " · chance %d%%" % int(round(float(item.get("chance", 0.0)) * 100.0))
		list.append({"text": text, "kind": "job", "id": who, "verb": "apply:%s@%d" % [String(item.get("career", "")), int(item.get("employer", 0))], "resource": -1})
	return list


func _show_vacancies(listings: Array) -> void:
	if not is_active or frame == null or not rpg or popup_open() or frame.menu_open():
		return
	var entries := vacancy_entries(listings, npc_id)
	if entries.is_empty():
		return
	_root_entries = entries
	frame.show_menu(entries)
	menu_toggled.emit(true)
	warning.emit(VACANCIES_PAUSED_NOTE) # #270: a roda das vagas para o mundo: diz isso, para o relógio parado não surpreender


## #267: todos da casa com emprego estão fora (este corpo e os outros): a cena de casa vazia diz quem volta primeiro e quando, e oferece pular até lá. O motor diz quem e quando (`mates`).
func _note_both_away(away: bool, job: Variant, list: Variant, errand: Dictionary = {}) -> void:
	var text := ""
	if away and list is Array and not (list as Array).is_empty() and (list as Array).all(func(m): return bool(m.get("away", false))):
		var first_name := npc_name
		var first_text := String(job.get("returnText", "")) if job is Dictionary and bool(job.get("away", false)) else String(errand.get("backText", ""))
		var first_ms := int(job.get("returnMs", 0)) if job is Dictionary and bool(job.get("away", false)) else int(errand.get("backMs", 0))
		for mate in list:
			var ms := int(mate.get("returnMs", 0))
			if first_ms <= 0 or (ms > 0 and ms < first_ms):
				first_name = String(mate.get("name", ""))
				first_text = String(mate.get("returnText", ""))
				first_ms = ms
		text = both_away_message((list as Array).size() + 1, first_name, first_text)
	elif away and not errand.is_empty() and not _someone_home(list):
		text = errand_message(npc_name, errand) # #298: sozinho em casa (ou ninguém para conduzir): a cena diz onde o corpo foi e quando volta
	if text == both_away_text:
		return
	both_away_text = text
	both_away = text != ""
	both_away_changed.emit(both_away, text)


## #298: há alguém da casa em casa para conduzir (uma pessoa da casa que a lista `mates` do motor não dá como fora)?
func _someone_home(list: Variant) -> bool:
	if own_body:
		return false # #1442
	for other in housemates:
		var out := false
		for mate in list if list is Array else []:
			out = out or (int(mate.get("id", -1)) == int(other.get("id", -2)) and bool(mate.get("away", false)))
		if not out:
			return true
	return false


const ERRAND_WHERE := {"market": "foi ao mercado", "fair": "foi à feira", "stall": "foi vender na feira", "store": "foi às compras", "meal": "foi comer fora", "doctor": "foi ao posto de saúde", "remedy": "foi comprar remédio", "clothes": "foi à loja de roupa", "walk": "foi caminhar pelo bairro", "trip": "foi passear de carro", "shop": "foi olhar a loja", "parts": "foi buscar a peça do conserto", "call": "foi atender um chamado fora do bairro"} ## #298: o `kind` da ida do motor
const ERRAND_AT := {"market": "No mercado", "fair": "Na feira", "stall": "Vendendo na feira", "store": "Nas compras", "meal": "Comendo fora", "doctor": "No posto de saúde", "remedy": "Comprando remédio", "clothes": "Na loja de roupa", "walk": "Caminhando pelo bairro", "trip": "Passeando de carro", "shop": "Olhando a loja", "parts": "Buscando a peça do conserto", "call": "Num chamado fora do bairro"}


## #298: "Marina foi ao mercado — volta às 10:40" (o lugar com nome vem do motor: o posto do dado).
static func errand_message(who: String, errand: Dictionary) -> String:
	var kind := String(errand.get("kind", ""))
	var went := String(ERRAND_WHERE.get(kind, "saiu"))
	if kind == "doctor" and errand.get("place") != null and String(errand.place) != "":
		went = "foi ao " + String(errand.place).to_lower()
	elif kind in ["store", "meal"] and errand.get("place") != null and String(errand.place) != "": # #349: a loja e o lugar de comer com o nome do dado
		went += " (%s)" % String(errand.place).to_lower()
	var back := String(errand.get("backText", ""))
	return "%s %s — volta %s" % [who, went, ("às " + back) if back != "" else "mais tarde"]


## "Os dois estão fora — Rafael volta às 17:40" (com mais de duas pessoas, "Todos estão fora").
static func both_away_message(count: int, who: String, when: String) -> String:
	var lead := "Os dois estão fora" if count == 2 else "Todos estão fora"
	return "%s — %s volta %s" % [lead, who, ("às " + when) if when != "" else "mais tarde"]


## #267: "Ir agora" (o turno já pode começar): é a mesma oferta do E, sem precisar mirar o trabalho.
func go_now() -> void:
	if not is_active or not bool(career_job.get("canGo", false)):
		return
	await interact({"text": "Ir ao trabalho", "kind": "job", "id": npc_id, "verb": "go", "resource": -1})


## #267: "Pular para a volta do turno": o salto de tempo de sempre (só sozinho no mundo) que acaba na volta de quem da casa está no trabalho.
func skip_to_return() -> void:
	await _time_command(func(): return await api.player_accelerate(player_id, true), "Pulando até a volta…")


## O turno chamou (aviso `shift-soon` do corpo conduzido) com o tempo acelerado: volta à primeira velocidade que o motor oferece (a lista é do cenário), como o Sims
## ao soar um evento importante; o jogador pode acelerar de novo pelos botões.
var _slowed := {} ## #273: os avisos que já derrubaram o tempo (por pessoa e número); continuar, trocar de corpo ou reler o aviso não o derruba de novo


func _slow_once(key: String) -> void:
	if _slowed.has(key):
		return
	_slowed[key] = true
	_slow_for_shift()


func _slow_for_shift() -> void:
	var target := shift_speed_target()
	if target >= 0:
		set_speed.call_deferred(target)


## A velocidade para a qual o aviso de turno derruba o tempo (-1: já está na primeira, ou parado).
func shift_speed_target() -> int:
	var base := base_speed()
	return base if speed_now() > base else -1


func base_speed() -> int:
	return int(PlayerFrame.speeds_of(time_view)[0])


var _wish_seen := 0
var _wish_primed := false


## #262: "Desejo cumprido: Abraçar Rafael (+10 pontos)" / "Marco alcançado: Mente curiosa".
static func wish_notice(done: Dictionary) -> String:
	if bool(done.get("milestone", false)):
		return "Marco alcançado: %s" % String(done.get("text", ""))
	return "Desejo cumprido: %s (+%d pontos)" % [String(done.get("text", "")), int(done.get("points", 0))]


## #262: os cumpridos do motor (`mood.recent`, do mais novo): avisa cada um uma vez, do mais antigo ao mais novo; a primeira leitura só aprende.
func _note_mood(mood: Variant) -> void:
	if not mood is Dictionary or not mood.get("recent") is Array:
		return
	var fresh: Array = []
	for done in mood.recent:
		if int(done.get("atMs", 0)) > _wish_seen:
			fresh.push_front(done)
	for done in mood.recent:
		_wish_seen = maxi(_wish_seen, int(done.get("atMs", 0)))
	if not _wish_primed:
		_wish_primed = true
		return
	for done in fresh:
		warning.emit(wish_notice(done))


## #259: o último fato social do corpo (texto do catálogo, "Marina gostou do elogio (+5)"): avisa uma vez por instante; a primeira leitura só aprende.
func _note_social(event: Variant) -> void:
	if not event is Dictionary:
		return
	var at := int(event.get("atMs", 0))
	if not _social_primed:
		_social_primed = true
		_social_seen = at
		return
	if at <= _social_seen:
		return
	_social_seen = at
	warning.emit(String(event.get("text", "")))
	_refresh_relation_soon()


var _rite_seen := -1 ## #208: o instante (ms de mundo) do último aviso de ritual já dado
var _rite_said := "" ## #208: o que a resposta de "Recusar" ou "Chamar quem trate" já disse


## #208: o ritual sobre este corpo, ou o que ele pediu (o texto e o motivo são do motor): avisa uma vez por mudança.
func _note_rite(note: Variant) -> void:
	if not note is Dictionary or int(note.get("atMs", 0)) <= _rite_seen:
		return
	_rite_seen = int(note.get("atMs", 0))
	if String(note.get("text", "")) != _rite_said: # a resposta do próprio pedido já disse isto
		warning.emit(String(note.get("text", "")))
	_rite_said = ""


## A relação da pessoa sob a mira muda com o fato: pede outra leitura da oferta já.
func _refresh_relation_soon() -> void:
	_reach_at = Vector2.INF
	reach_clock = REACH_HINT_EVERY


## #259: a relação da primeira pessoa da lista de linhas (a roda aberta sobre ela).
func _show_relation_of(list: Array) -> void:
	if frame == null:
		return
	for entry in list:
		if String(entry.get("kind", "")) == "person":
			for offer in offers:
				if String(offer.get("kind", "")) == "person" and int(offer.get("id", -1)) == int(entry.id):
					frame.set_relation(offer, _world_ms)
					return


## AD-197k: o passo solto. Teclas apertadas viram um rumo contínuo pelo olhar da câmera (milésimos, sem arredondar a 8 direções).
## #248: o motor anda o corpo a cada tick pelo rumo mantido; o cliente só renova o rumo (WALK_SEND é o "ainda estou aqui") e o manda NA HORA
## que muda. Cada comando tem número; a pose do motor devolve o último aplicado e o cliente reaplica o que o motor ainda não viu.
const PACE_EASE := 12.0 ## 1/s
const WALK_SEND := 0.1 ## s entre rumos renovados com a tecla segurada (o motor para se ficar ~1 s sem notícia)
const TURN_SEND := 0.03 ## rad: mudança de rumo que vale mandar já
const GROUND_RADIUS := 8 ## células de cada lado da janela de chão pedida ao motor
const GROUND_EDGE := 3 ## pede outra janela quando o corpo chega a esta distância da borda
const GROUND_MIN_GAP := 0.4 ## s entre pedidos de janela
const MAX_OWD_MS := 400.0 ## teto da meia ida e volta usada na reaplicação
var _blocked := false
var _last_server := Vector2.INF
var _last_server_at := 0
var body := PlayerBody.new() ## #229: o controlador cinemático local (aceleração, colisão, reconciliação com o motor)
var neighborhood: Callable = Callable() ## #229: o app liga: (centro: Vector2) -> [obstáculos [[Rect2, topo]], pessoas [Vector2]], só ao redor do corpo
const STEER_LEAD := 0.15 ## #538: s de passo à frente que o rumo já desvia do móvel (o rumo novo leva até uma resposta para valer no motor)
const NEIGHBORHOOD_EVERY := 0.25 ## s entre leituras da vizinhança (e ao mudar de célula)
var _near_clock := 0.0
var _near_cell := Vector2i(1 << 30, 1 << 30)
var _still_responses := 0
var fine := Vector2.INF ## posição fina do corpo (células, absoluta): a do motor, mais a previsão desde a última resposta
var _pace_cells := 0.0 ## #1361: a de agora na tela: entre duas poses, a velocidade de quem corre por poder não anda aos degraus
var speed_cells := 0.0 ## células por segundo real (m/s do motor / metros por célula, na escala do relógio)
var _walk_dir := Vector2.ZERO
var _walk_clock := 0.0
var _walk_busy := false
var ground = null ## #248: a máscara de passos que o motor deu (GroundGrid); nula até a primeira resposta
var _ground_busy := false
var _ground_clock := 0.0
var _ground_pace := 0 ## #1427: o degrau de velocidade da janela pedida: perto do mar, o passo que o motor deixa muda com ela
var _cell_meters := 1.5
var _walk_seq := 0 ## #248: número do último comando de andar mandado
var _inputs: Array = [] ## #248: os últimos comandos de andar: {seq, dir, at (ms)}
## #248: medida do passo: quadros, puxões (um quadro que desloca o corpo mais de 0,3 m além do passo), o que a correção absorveu e saltos
var walk_stats := {"frames": 0, "pulls": 0, "pull_m": 0.0, "replies": 0, "snaps": 0, "worst_m": 0.0, "back_m": 0.0, "back_events": 0, "gap_mean_m": 0.0, "gap_worst_m": 0.0}
var _back_run := 0.0


func walk_direction(keys: Vector2i) -> Vector2:
	if keys == Vector2i.ZERO:
		return Vector2.ZERO
	return _toward(Vector2(keys))


func _toward(keys: Vector2) -> Vector2:
	var forward: Vector2 = heading.call()
	var right := Vector2(-forward.y, forward.x)
	return (forward * -keys.y + right * keys.x).normalized()


## #1361: a roda do mouse (ou o direcional) segura um ritmo menor, só em supervelocidade; senão ela é da câmera.
func hold_pace(clicks: int) -> bool:
	return is_active and run_ceiling > 0.0 and not body_keys_off() and run.hold(clicks)


const MOVING_SPEED := 0.05 ## células/s: acima disto o corpo "anda" para o cartão


## Anda a tela já (previsão) e renova o rumo ao motor: na hora se mudou, a cada WALK_SEND se segura, uma vez ao parar.
func glide(direction: Vector2, delta: float) -> void:
	body.saw_frame(delta)
	if busy.active() and busy.action != "social": # #1450: andar encerra a interação a dois, no motor
		direction = Vector2.ZERO # #241: ocupado, o corpo não anda (o motor recusaria); não manda passo
	if speed_now() > int(time_view.get("walkMaxSpeed", 10)) and direction != Vector2.ZERO:
		direction = Vector2.ZERO # #261: em velocidade alta o corpo só anda por ordem do motor (usar móvel, interagir): volta a 1× para andar
		if _busy_note_clock <= 0.0:
			_busy_note_clock = 2.5
			warning.emit("Em velocidade alta o corpo só anda por ordem (use um móvel ou interaja). Aperte %s para voltar ao tempo real." % time_key(-1))
	if speed_now() == 0 and direction != Vector2.ZERO:
		direction = Vector2.ZERO # #260: o tempo está pausado: o corpo não anda (o motor não roda tick); diz como voltar
		if _busy_note_clock <= 0.0:
			_busy_note_clock = 2.5
			warning.emit("Tempo pausado: aperte %s para continuar." % time_key(1))
	if fine != Vector2.INF and not climb.active(): # #182: na escada quem guia é a linha dela. #538: o rumo não entra no móvel (mesa, escrivaninha, cama): desliza pela borda; o motor recebe o mesmo rumo
		var asked := direction
		direction = body.steer(direction, speed_cells * STEER_LEAD)
		pushing = asked if direction == Vector2.ZERO else Vector2.ZERO
	else:
		pushing = Vector2.ZERO
	var run_now := run.on and running
	if direction != _walk_dir:
		_blocked = false # #222: outro rumo: volta a prever
	if fine != Vector2.INF:
		_ensure_ground(delta)
	if fine != Vector2.INF and (speed_cells > 0.0 or body.settling() or climb.active()):
		if body.pos != fine:
			body.place(fine) # a posição fina foi posta de fora (ex.: o app): o corpo parte dela
		_refresh_neighborhood(delta)
		var before := body.pos
		var on_ground: bool = body.ground != null and body.ground.is_valid()
		if _on_stairs(direction, delta): # #182
			if frame != null:
				frame.set_motion("Na escada" if climb.moved > 0.0 else "")
			_tell_engine(climb.lead(_last_server), false, delta)
			return
		var eases := run_ceiling > 0.0 and direction != Vector2.ZERO and _pace_cells > 0.0 and body.velocity != Vector2.ZERO and speed_cells > 0.0 # parado contra a parede é já
		_pace_cells = lerpf(_pace_cells, speed_cells, 1.0 - exp(-PACE_EASE * delta)) if eases else speed_cells
		if coast.glide(self, direction, delta):
			_tell_engine(direction, run.on, delta)
			return
		body.advance(Vector2.ZERO if _walk_refused or (_blocked and not on_ground) else direction, _pace_cells, delta)
		facing = direction if direction != Vector2.ZERO else (Vector2.INF if body.carried() else Vector2.ZERO)
		_note_frame(before, body.pos, delta, direction)
		if body.pos != fine:
			fine = body.pos
			glided.emit(fine)
	if frame != null: # #228: o cartão diz como o corpo se move agora (previsão local); parado, volta à ação do motor
		frame.set_motion(("Correndo" if run_now else "Andando") if body.velocity.length() > MOVING_SPEED else "")
	_tell_engine(direction, run.on, delta)


## O rumo de agora ao motor: na hora se mudou, a cada WALK_SEND se segura, uma vez ao parar.
func _tell_engine(direction: Vector2, run_on: bool, delta: float) -> void:
	_walk_clock += delta
	var keeps := run.full # #1456: parado, segurar a tecla mantém o mundo devagar
	var runs := run_on and (direction != Vector2.ZERO or keeps)
	var pace := run.asked()
	var changed := _turned(direction) or runs != _walk_run or runs and pace != _walk_pace
	var stop_again := _stop_refused and direction == Vector2.ZERO and _walk_clock >= WALK_SEND and not body_keys_off()
	var let_go := _pushed and direction == Vector2.ZERO and pushing == Vector2.ZERO # #1441: no pulo o motor anda com quem empurra: soltar a tecla também é parar
	if (changed or let_go or stop_again or (direction != Vector2.ZERO or keeps or pushing != Vector2.ZERO) and _walk_clock >= WALK_SEND) and not _walk_busy:
		_walk_clock = 0.0
		_walk_dir = direction
		_pushed = pushing != Vector2.ZERO
		_walk_run = runs
		_walk_pace = pace
		send_walk(direction, runs, pace)


signal climbed(height: float) ## #182: a altura do corpo na escada, acima do piso do térreo (unidades); NAN = saiu dela
signal stair_turned(by: float) ## a escada faz a volta: a câmera vai junto (radianos, do eixo x para o z)
var climb := StairClimb.new() ## #182: o corpo na escada da casa
var camera_swings: Callable = Callable() ## o app liga: a câmera gira sozinha em volta do corpo (3ª pessoa)?
var _stairs_house := -1 ## o prédio da escada em que se entrou
var _stair_pace := 0.93 ## células/s: o último passo que o motor deu
var stairs_of: Callable = Callable() ## o app liga: () -> os lances da casa em foco (`stair_plan.gd`)


## #182: o corpo está na escada, ou entra nela agora? Anda pela linha dos degraus e o motor só ouve onde ela começa e acaba.
func _on_stairs(direction: Vector2, delta: float) -> bool:
	if _off_the_ground(): # o golpe, o tombo ou o voo levam o corpo de onde ele está
		_off_stairs()
		return false
	if climb.active() and (busy.active() and busy.action != "social" or building_id != _stairs_house or _following):
		_off_stairs()
		if _last_server != Vector2.INF:
			body.place(_last_server) # o motor leva o corpo a outro lugar: quem manda é a pose dele
			fine = body.pos
		return false
	if not climb.active():
		if not stairs_of.is_valid() or building_id < 0 or direction == Vector2.ZERO or _jumping or body.ground == null or _walk_refused:
			return false
		if not climb.enter(stairs_of.call(), body.pos, direction, floor_level):
			return false
		_stairs_house = building_id
	if speed_cells > 0.0: # parado, a pose do motor diz 0; o degrau seguinte não espera a resposta dele
		_stair_pace = minf(speed_cells, StairClimb.FASTEST)
	var ask := climb.advance(direction, _stair_pace, delta, climb.engine_out(_last_server))
	if climb.turned != 0.0:
		stair_turned.emit(climb.turned)
	if not climb.active():
		climbed.emit(NAN)
		return false
	_place_on_stairs(delta)
	if ask != "":
		_ask_floor(ask)
	return true


func _off_the_ground() -> bool:
	return power_play != null and power_play.view.flying or led_until_ms > _world_ms and led_until_ms < _world_ms + LED_MOST_MS


func _place_on_stairs(delta: float) -> void:
	var on := climb.place(delta)
	var before := body.pos
	body.place(Vector2(on.x, on.z))
	fine = body.pos
	if fine != before:
		glided.emit(fine)
	climbed.emit(on.y)


func _off_stairs() -> void:
	if climb.active():
		climb.leave()
		climbed.emit(NAN)


## O corpo chegou ao patamar: o motor troca o andar, pela mesma interação da tecla E.
func _ask_floor(verb: String) -> void:
	var response: Dictionary = await api.player_interact(player_id, "stairs", building_id, verb, -1, -1)
	if not is_active or not climb.active():
		return
	var pose = response.body.get("pose") if response.ok and response.body is Dictionary else null
	if pose is Dictionary:
		apply_pose(pose)
		climb.asking = false
		acted.emit(verb)
		return
	climb.refused()
	var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
	if error != "":
		warning.emit(_upper_first(BodyBusy.strip_command(error)))


static func _upper_first(text: String) -> String:
	return text.left(1).to_upper() + text.substr(1)


var _pushed := false ## o último comando mandado dizia que ele empurra
var pushing := Vector2.ZERO ## #1448: para onde a pessoa anda quando a cerca, o móvel ou o poste já a seguram: o corpo fica, e o motor sabe que ela tenta


## #248: o relógio (ms) das respostas e dos comandos; os testes põem um relógio simulado.
var clock: Callable = Callable()


func _now() -> int:
	return int(clock.call()) if clock.is_valid() else Time.get_ticks_msec()


## #248: o rumo mudou o bastante para valer mandar já (parar e arrancar sempre valem)?
func _turned(direction: Vector2) -> bool:
	if (direction == Vector2.ZERO) != (_walk_dir == Vector2.ZERO):
		return true
	return direction != Vector2.ZERO and absf(direction.angle_to(_walk_dir)) > TURN_SEND


## #248: mede o quadro: puxão = deslocamento do corpo na tela maior que o passo previsto mais 0,3 m (correção que se vê, ou salto).
func _note_frame(before: Vector2, after: Vector2, delta: float, direction: Vector2) -> void:
	var walking := direction != Vector2.ZERO
	walk_stats.frames += 1
	var cell_m := maxf(float(_cell_meters), 0.01)
	var allowed := (maxf(speed_cells, _pace_cells) * delta * 1.1 if walking else 0.0) + 0.002
	var excess_m := maxf(after.distance_to(before) - allowed, 0.0) * cell_m
	walk_stats.worst_m = maxf(float(walk_stats.worst_m), excess_m)
	if excess_m > 0.3:
		walk_stats.pulls += 1
		walk_stats.pull_m += excess_m
	var along := (after - before).dot(direction) if walking else 0.0 # recuo: o corpo anda contra o rumo que o jogador segura
	if along < -0.0005:
		_back_run += -along
		walk_stats.back_m += -along * cell_m
	elif _back_run > 0.0 and along > 0.0005:
		if _back_run * cell_m > 0.1:
			walk_stats.back_events += 1
		_back_run = 0.0


## #248: pede a janela de chão ao motor quando falta, o corpo chega perto da borda ou o andar/prédio mudou.
func _ensure_ground(delta: float) -> void:
	_ground_clock += delta
	if _ground_busy or not is_active or _ground_clock < GROUND_MIN_GAP:
		return
	var cell := Vector2i(floori(fine.x), floori(fine.y))
	if ground != null and ground.is_valid() and ground.covers(cell, GROUND_EDGE) and ground.floor_level == floor_level and ground.building_id == building_id and _ground_pace == _sea_pace():
		return
	_ground_clock = 0.0
	_fetch_ground()


## #1427: quem corre depressa o bastante passa por cima do mar fundo: num mundo com mar, a janela é pedida de novo quando a velocidade muda de degrau.
func _sea_pace() -> int:
	return 0 if Grid.sea.is_empty() or run_mps < 20.0 else mini(int(run_mps / 4.0), 10)


func _fetch_ground() -> void:
	_ground_busy = true
	_ground_pace = _sea_pace()
	var response: Dictionary = await api.player_ground(player_id, GROUND_RADIUS)
	_ground_busy = false
	if not is_active:
		return
	if response.ok and response.body is Dictionary:
		var grid = GroundGrid.from_body(response.body)
		if grid.is_valid():
			ground = grid
			body.ground = grid
			_near_clock = NEIGHBORHOOD_EVERY # #1441: a cerca que o pulo deixa passar sai do rumo já, e volta quando ele acaba
			scale_house(_house, _on_top)


## #229: a vizinhança do corpo (paredes e gente por perto) só é relida a cada NEIGHBORHOOD_EVERY s ou ao mudar de célula.
func _refresh_neighborhood(delta: float) -> void:
	_near_clock += delta
	var cell := Vector2i(floori(body.pos.x), floori(body.pos.y))
	if not neighborhood.is_valid() or (cell == _near_cell and _near_clock < NEIGHBORHOOD_EVERY):
		return
	_near_cell = cell
	_near_clock = 0.0
	var near: Array = neighborhood.call(body.pos)
	body.set_neighborhood(near[0], near[1])
	body.furniture.assign(near[2] if near.size() > 2 and _house.is_empty() else [])


## #953: a casa que o corpo escala (as células dela) e se está de pé no telhado; {} = nenhuma. Quem chama é a chegada do observável, não o quadro.
func scale_house(cells: Dictionary, on_top: bool) -> void:
	if not cells.is_empty():
		body.furniture.clear() # os móveis são os de dentro, lá embaixo
	_house = cells
	_on_top = on_top
	if ground != null:
		ground.over = cells
		ground.on_top = on_top


var _house: Dictionary = {}
var _on_top := false


var _walk_run := false
var _walk_pace := 0
var _walk_refused := false ## #942: o motor recusou o último passo (mundo pausado pelo admin) ou o relógio diz pausa: a tela não anda sozinha até ele aceitar um
var _stop_refused := false ## #924: o motor recusou o "parei" (o menu de Pausa pausa o mundo e ele recusa tudo): sem repetir ao fechar, ele andaria até 1 s no rumo antigo
var floor_level := 0 ## #227: o andar em que o motor diz que o corpo está
var building_id := -1 ## #227: o prédio em que o motor diz que o corpo está (-1 fora ou ainda sem pose)
var running := false ## #222: o motor disse que o corpo está correndo (Shift); cansado, ele anda


## #227: pergunta ao motor a pose agora (parado): é ela que diz se o corpo está num prédio (o app pede quando o desenho sugere que sim).
func sync_pose() -> void:
	if is_active and not _walk_busy:
		await send_walk(_walk_dir, _walk_run, _walk_pace) # #248: pergunta a pose sem mudar o rumo que o corpo segue


## #956: o motor tem o corpo em `cell` e o jogador não mandou andar (o livre-arbítrio o levou para casa, à compra, à cama). Sem reler a pose a
## figura ficava parada onde o jogador soltou as teclas, e com ela o escopo assinado, a forma e o poder. Uma pergunta por célula nova; dali
## em diante `_follow_engine` acompanha o corpo até ele parar.
func engine_at(cell: Vector2i) -> void:
	if not is_active or _career_away or cell == _engine_cell:
		return
	if fine == Vector2.INF or _walk_dir != Vector2.ZERO or _walk_busy or busy.active() or body.velocity != Vector2.ZERO:
		return
	if fine.distance_to(Vector2(cell) + Vector2(0.5, 0.5)) <= ENGINE_MOVED_CELLS:
		return
	_engine_cell = cell
	var before := fine
	_following = true
	_follow_still = 0
	_follow_poll = 0.0
	_follow_from = Vector2.INF
	var by_power := _moved_by_power()
	while _pose_reading: # a resposta a caminho pode ser de antes do salto
		await get_tree().process_frame
	await _read_pose()
	if is_active and free_will != false and not by_power and not _moved_by_power() and speed_now() <= base_speed() and fine.distance_to(before) > CUT_CELLS:
		carried.emit("%s já não está onde você %s deixou." % [npc_name, GenderText.pick(body_sex_now(), "o", "a")])


const NO_CELL := Vector2i(-2147483648, -2147483648)
const ENGINE_MOVED_CELLS := 1.5 ## diferença entre a célula do motor e o corpo na tela que não é só arredondamento
const CUT_CELLS := 8.0 ## mais longe que isto o corpo não chega andando na tela em poucos segundos: a cena corta
const FOLLOW_STILL := 10 ## leituras seguidas sem o corpo sair do lugar (~1,2 s): ele chegou
var _engine_cell := NO_CELL
var _following := false
var _follow_still := 0
var _follow_poll := 0.0
var _follow_from := Vector2.INF


## #956: enquanto o motor leva o corpo sem ordem, a pose é lida como no caminho até um móvel: a figura anda, não pula.
func _follow_engine(delta: float) -> void:
	if not _following:
		return
	if _walk_dir != Vector2.ZERO or _career_away or fine == Vector2.INF:
		_following = false
		return
	_follow_poll += delta
	if _follow_poll < USE_POLL_S or _walk_busy or _pose_reading or busy.active() or world_stopped(): # ocupado, `_refresh_busy` já lê a pose
		return
	_follow_poll = 0.0
	_follow_still = _follow_still + 1 if _follow_from != Vector2.INF and _last_server.distance_to(_follow_from) < 0.02 else 0
	_follow_from = _last_server
	if _follow_still >= FOLLOW_STILL:
		_following = false
		return
	_read_pose()


## #956: a pose sem comando (o motor não a registra). Se o jogador começou a andar no meio da pergunta, vale a resposta do passo.
var _pose_reading := false


func _read_pose() -> void:
	if _pose_reading or not is_active:
		return
	_pose_reading = true
	var response: Dictionary = await api.player_pose(player_id)
	_pose_reading = false
	if is_active and response.ok and response.body is Dictionary and _walk_dir == Vector2.ZERO and not _walk_busy:
		apply_pose(response.body)


const POWER_MOVE_MS := 3000 ## depois de usar um poder ou de pousar, o deslocamento ainda é do poder (a resposta e o delta chegam em ordem qualquer)
var _aloft := false
var _power_moved_ms := -POWER_MOVE_MS


func note_power(power: Dictionary) -> void:
	var up: bool = not (power.get("air", {}) as Dictionary).is_empty()
	if up or _aloft or not (power.get("casts", []) as Array).is_empty():
		note_power_use()
	if up != _aloft: # #1368: as mãos do chão não alcançam do ar, e quem pousa volta a alcançar: a dica velha sai e outra leitura vem já
		_aloft = up
		if rpg:
			set_reach_hint([])
		_refresh_relation_soon()


func note_power_use() -> void:
	_power_moved_ms = Time.get_ticks_msec()


func _moved_by_power() -> bool:
	return _aloft or Time.get_ticks_msec() - _power_moved_ms < POWER_MOVE_MS


func send_walk(direction: Vector2, runs: bool = false, pace: int = 0) -> void:
	_walk_busy = true
	if direction != Vector2.ZERO:
		_engine_cell = NO_CELL # #956: o jogador voltou a conduzir: a próxima ida sem ordem é lida de novo
	_stop_refused = false
	var started := Time.get_ticks_usec()
	_walk_seq += 1
	var seq := _walk_seq
	_inputs.append({"seq": seq, "dir": direction, "at": _now()})
	while _inputs.size() > 32:
		_inputs.pop_front()
	var pushed := pushing if direction == Vector2.ZERO else Vector2.ZERO
	var sent := direction + pushed
	var response: Dictionary = await api.player_walk(player_id, roundi(sent.x * 1000.0), roundi(sent.y * 1000.0), runs, seq, pace, pushed != Vector2.ZERO)
	_note_latency(started)
	_walk_busy = false
	if not is_active:
		return
	if response.ok and response.body is Dictionary:
		_walk_refused = bool(response.body.get("stuck", false)) # #1426: preso no gelo, o passo só o força: o corpo não sai do lugar
		apply_pose(response.body, true)
		var barred: String = String(response.body.barred) if response.body.get("barred") != null else ""
		_note_barred(barred if barred != "" or pushed == Vector2.ZERO else "Há algo na frente: contorne")
		running = bool(response.body.get("running", false))
	elif response.status == 404:
		_lost_control()
	elif direction != Vector2.ZERO:
		_walk_refused = true
		_halted(response)
		_refused_step(response)
	else:
		_halted(response)
		_stop_refused = true


const BRAKES := "está freando" ## como o motor diz que o corpo ainda está parando


## #1456: soltou o passo com a supervelocidade segura: o corpo só está parando, e volta a atender sozinho.
func _brakes(response: Dictionary) -> bool:
	return run.full and response.status == 409 and response.body is Dictionary and BRAKES in String(response.body.get("error", ""))


## #1361: caído, segurado ou preso, ele não corre mais, e a recusa não traz pose que o diga: sem isto a velocidade de antes do tombo ficava na tela.
func _halted(response: Dictionary) -> void:
	if _brakes(response): # o mundo continua devagar: a roda e o mostrador ainda são da supervelocidade
		run_kept = maxf(run_kept, run_mps)
		run_mps = 0.0
		running = false
		return
	if response.status == 409 and not paused and not "pausa" in String(response.body.get("error", "") if response.body is Dictionary else ""):
		run_mps = 0.0
		run_ceiling = 0.0 # e o mostrador sai
		running = false


## #222: o passo recusado não fica calado: mundo pausado diz como voltar; outra recusa diz o motivo do motor (no máximo a cada 3 s).
func _refused_step(response: Dictionary) -> void:
	if _brakes(response) or _paused_note_clock > 0.0:
		return
	_paused_note_clock = 3.0
	var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
	if response.status == 409 and (paused or "pausa" in error):
		warning.emit("%s: o corpo só anda com o tempo correndo. %s" % [_pause_why.trim_suffix(".") if _pause_why != "" else "O mundo está pausado",
			resume_note() if can_resume.call() else "Só quem administra o mundo solta o tempo."])
		if not paused:
			pause_noticed.emit()
	elif error != "":
		warning.emit(BodyBusy.human_error(error))


## #222: Espaço pula; o motor decide se o corpo consegue (cansaço, ferimento, idade) e por quanto tempo fica no ar.
func jump() -> void:
	if not is_active or _jumping:
		return
	if busy.active():
		interrupt() # #241: ocupado, Espaço para a ação (o motor decide o que ficou feito)
		return
	_jumping = true
	_walk_clock = WALK_SEND # #1441: o rumo de quem já empurrava a cerca vai logo atrás do pulo: o tempo no ar é curto
	var early := _air_s > 0.0 and not clock_stopped() and not _off_the_ground() # #1361: o corpo sai do chão já; a resposta acerta a altura, ou o devolve ao chão. Recusado uma vez, espera por ela
	if early:
		jumped.emit(_air_s)
	var response: Dictionary = await api.player_jump(player_id)
	_jumping = false
	if not is_active:
		return
	if not response.ok:
		_air_s = 0.0
		if early:
			jump_told.emit(0.0)
	if response.ok and response.body is Dictionary:
		var air := float(response.body.get("airMs", 0)) / 1000.0 / maxf(clock_pace(), 0.001) # #1361: o pulo é do relógio do corpo: o mundo devagar não o segura no alto
		_air_s = air
		(jump_told if early else jumped).emit(air)
		_fetch_ground() # #1441: no ar ele passa por cima da cerca; no chão, volta a valer
		get_tree().create_timer(air + VAULT_S / maxf(clock_pace(), 0.001)).timeout.connect(_fetch_ground)
	elif response.status == 404:
		_lost_control()
	else:
		_refused_step(response)


## #1441: encostado numa cerca ele salta parado e as mãos o seguram no alto até passar (s reais); 0 = salto comum.
## #1361: há cerca aqui ou no caminho do pulo?
func fence_near(yards) -> bool:
	var ahead := pushing if pushing != Vector2.ZERO else body.velocity.normalized()
	for k in 4:
		if not yards.fence_rects(Vector2i((fine + ahead * k * 0.7).floor())).is_empty():
			return true
	return false


func vault_hold(yards) -> float:
	return 0.2 / maxf(clock_pace(), 0.001) if pushing != Vector2.ZERO and not yards.fence_rects(Vector2i(fine.floor())).is_empty() else 0.0


const VAULT_S := 0.35 ## o motor segura o corpo por cima da cerca um pouco além do voo (`PlayerJump.VaultMs`): a grade só se relê depois
var _jumping := false
var _air_s := 0.5 ## #1361: quanto durou o último pulo deste corpo (s reais): é o que a tela desenha até o motor responder
var _interrupting := false

## #241: a ação que ocupa o corpo, como o motor diz (`busy` da pose). A barra, o gesto em laço e o bloqueio do WASD saem daqui.
var busy := BodyBusy.new()
var _busy_note_clock := 0.0
var _use_poll := 0.0
const USE_POLL_S := 0.12 ## s entre leituras da pose enquanto o motor leva o corpo até o móvel
const SOCIAL_POLL_S := 0.4 ## #261: s entre leituras da pose durante o gesto social (vê o fim e a soltura dos dois corpos)


## #272: o aviso do jornal é a palavra do motor de que o uso acabou. A barra local (contagem em tempo real) pode ainda dizer 74%; a roda das vagas pausa o mundo e a deixaria parada.
## Solta a barra e pergunta a pose: se o motor ainda a dá como ocupada, ela volta sozinha.
func _search_over() -> void:
	if busy.active() and busy.action == "use" and busy.phase == "do":
		busy.clear()
		busy_changed.emit("", 0.0)
		_show_busy(float(Time.get_ticks_msec()))
		_busy_ended()
		sync_pose()


## #1361: quanto o relógio de quem joga anda por segundo real, fora a escala de quem corre.
func clock_pace() -> float:
	var base := float(time_view.get("timeScale", 1.0)) if time_view.get("timeScale") != null else 1.0
	return base * float(maxi(1, speed_now()))


## #1308: o degrau seguinte (1) ou o anterior (-1) da lista de velocidades do motor, no controle.
func step_speed(way: int) -> bool:
	if way > 0 and paused and can_resume.call() and not popup_open():
		unpause()
		return true
	if frame == null or not frame.speed_box.visible or popup_open():
		return false
	var at: int = frame.speed_values.find(speed_now())
	set_speed(int(frame.speed_values[clampi(at + way, 0, frame.speed_values.size() - 1)]))
	return true


## #1361: o tempo já parou para quem joga? Vale no clique da pausa e com a janela aberta, sem esperar a leitura do relógio.
func clock_stopped() -> bool:
	return is_active and (pausing or ClockState.stopped(clock_state()))


func _time_scale() -> float:
	return clock_pace() * world_scale # #260: com 2× ou 3× o mundo anda mais por segundo real


## O ritmo do relógio do motor (`hours_per_second` do status): quanto do mundo passa por segundo real agora. O mundo acelera para a
## ação longa de quem joga sozinho e volta ao normal ao acabar: a barra segue o ritmo e o rótulo diz "tempo acelerado".
func set_world_rate(hours_per_second: float) -> void:
	world_rate = hours_per_second * 3600.0
	if busy.active() and world_rate > 0.0:
		busy.retime(float(Time.get_ticks_msec()), world_rate, _time_scale())
		if frame != null:
			frame.set_busy(busy.text(float(Time.get_ticks_msec())), busy.fraction(float(Time.get_ticks_msec())))


var _ended_use: Dictionary = {} ## #260: o uso que acabou sozinho, à espera da ficha para dizer o que ficou ("Terminou: Tomar banho · Higiene 92%")
var _use_needs: Dictionary = {} ## nome do uso -> necessidade que ele mais sobe (da oferta do motor)
var _stopping := false


## #260: "Terminou: Tomar banho · Higiene 92%": o aviso de fim do uso, com a necessidade que ele mais sobe lida da ficha do motor.
static func finish_text(label: String, need_id: String, sheet: Dictionary) -> String:
	var text := "Terminou: %s" % label
	var names := {"hunger": "Fome", "thirst": "Sede", "sleep": "Sono", "social": "Social"}
	if need_id == "":
		return text
	for row in sheet.get("catalogNeeds", []) if sheet.get("catalogNeeds") is Array else []:
		if String(row.get("id", "")) == need_id:
			return "%s · %s %d%%" % [text, String(row.get("name", need_id)), int(row.get("value", 0))]
	if names.has(need_id) and sheet.get(need_id) != null:
		return "%s · %s %d%%" % [text, names[need_id], int(sheet[need_id])]
	return text


## #543: o mundo está parado para quem joga: pausa do jogador (velocidade 0), do admin, ou um popup (a roda, a conversa, a mochila) que o
## motor segura (#240: só para quem está sozinho no mundo, o mesmo de quem pode mudar o tempo). A barra da ação não anda com o tempo real
## enquanto isso: o motor também não avança a ação.
func world_stopped() -> bool:
	return ClockState.stopped(clock_state())


## #634 (AD-413): o estado do relógio de quem joga, pela mesma regra da moldura (faixa de pausa e degrau aceso).
func clock_state() -> String:
	return ClockState.of(paused, popup_open() and holds_alone() and not (crossing.is_valid() and crossing.call()), speed_now(), skipping_time())


## #634: o aviso de tempo real ("Agora o tempo corre em tempo real…") só com o tempo correndo: com uma janela aberta (o guia da 1ª
## posse) ou o mundo pausado ele espera; se a janela abre com ele ainda na tela, sai e volta quando o tempo voltar a correr.
func say_when_time_runs(text: String) -> void:
	_clock_note = text
	sync_clock()


## #634: o que o HUD diz do tempo segue o estado do relógio: o aviso do pulo só no pulo, o de tempo real só correndo.
func sync_clock() -> void:
	if _status == null: # ainda montando (o _init lê o tempo antes de criar a linha do aviso)
		return
	var state := clock_state()
	_status.visible = status_text != "" and (not _time_note or state == ClockState.SKIP)
	var now := Time.get_ticks_msec()
	if _clock_note_said != "" and now - _clock_note_ms > int(Toasts.LIFETIME * 1000.0):
		_clock_note_said = ""
	if state == ClockState.RUNNING and _clock_note != "":
		_clock_note_said = _clock_note
		_clock_note_ms = now
		_clock_note = ""
		warning.emit(_clock_note_said)
	elif state != ClockState.RUNNING and _clock_note_said != "":
		warning_gone.emit(_clock_note_said)
		_clock_note = _clock_note_said
		_clock_note_said = ""
	_show_in_rpg()


## #240: a pausa de popup vale (o motor só a honra para o único jogador conectado: quem pode pular ou mudar o tempo; sem leitura, sim).
func holds_alone() -> bool:
	return time_view.is_empty() or bool(time_view.get("canSkip", false)) or bool(time_view.get("canSetSpeed", false))


func _note_busy(pose: Dictionary) -> void:
	var now := float(Time.get_ticks_msec())
	busy.hold(world_stopped(), now)
	var before := busy.action
	var was_use := busy.label if busy.action == "use" and busy.phase == "do" else ""
	if busy.note_pose(pose, now, world_rate if world_rate > 0.0 else _time_scale()):
		busy_changed.emit(busy.kind(), busy.seconds_left(now))
		if before != "" and busy.action == "":
			if was_use != "" and not _stopping:
				_ended_use = {"label": was_use, "need": String(_use_needs.get(was_use, ""))}
			_busy_ended()
	custody = pose.custody if pose.get("custody") is Dictionary else {}
	_show_busy(now)


## A barra acima do cartão: a ação em andamento ou, sem ela, por que o corpo está preso e quanto falta (#165, o texto é do motor).
func _show_busy(now: float) -> void:
	if frame == null:
		return
	if busy.active():
		frame.set_busy(busy.text(now), busy.fraction(now))
	else:
		var why := custody if not custody.is_empty() else home_notice # #171: preso vem antes do prazo da casa
		frame.set_busy(String(why.get("text", "")), float(why.get("progress", 0.0)))


func _busy_ended() -> void:
	warning_gone.emit("Indo") # #270: o "Indo: …" não fica na tela depois de chegar
	if not _go_then.is_empty() and not _stopping:
		_after_go.call_deferred() # #267: chegou do "ir até": abre a roda daquele alvo
	else:
		_go_then = {}
	_body_clock = BODY_EVERY # o que ficou nas mãos aparece no cartão
	speed_changed.emit(speed_now()) # #261: o relógio da tela é relido ao acabar o uso (não fica parado em 07:00 até a próxima leitura)


var _keys_spent := false ## #1504: a tecla que trouxe o corpo até a cama (ou outro móvel) segue apertada: só vale de novo depois de solta


## Barra e fim da tarefa; WASD durante ela diz por que não anda (frase humana, no máximo a cada 2,5 s).
func _refresh_busy(wants_to_walk: bool, delta: float) -> void:
	_busy_note_clock = maxf(0.0, _busy_note_clock - delta)
	if not busy.active():
		return
	var now := float(Time.get_ticks_msec())
	busy.hold(world_stopped(), now) # #543: pausado, a barra fica onde está (antes andava com "Tempo pausado" na tela)
	if busy.expired(now):
		if busy.action == "use" and busy.phase == "do" and not _stopping:
			_ended_use = {"label": busy.label, "need": String(_use_needs.get(busy.label, ""))}
		busy.clear()
		busy_changed.emit("", 0.0)
		_show_busy(now)
		_busy_ended()
		_read_pose() # confirma com o motor que o corpo voltou a andar; #1504: só pergunta, sem mandar um passo parado a quem deitou
		return
	if frame != null:
		frame.set_busy(busy.text(now), busy.fraction(now))
	if busy.action == "use":
		if wants_to_walk: # #255: WASD interrompe o uso (o que já subiu fica); o resto das ações longas só avisa
			interrupt()
			return
		if busy.phase == "walk": # o motor leva o corpo até a peça: a pose dele manda, lida várias vezes por segundo
			_use_poll += delta
			if _use_poll >= USE_POLL_S and not _walk_busy:
				_use_poll = 0.0
				_read_pose() # #1504
	elif busy.action == "haul-drive": # #265: o motor leva o corpo e o carro até a loja ou a casa: a pose dele manda, lida várias vezes por segundo
		_use_poll += delta
		if _use_poll >= USE_POLL_S and not _walk_busy:
			_use_poll = 0.0
			sync_pose()
	elif busy.action == "social": # #261: o corpo anda até a pessoa pelo motor (a pose dele manda) e o gesto começa e acaba lá: lê a pose enquanto dura
		_use_poll += delta
		if _use_poll >= (USE_POLL_S if busy.phase == "walk" else SOCIAL_POLL_S) and not _walk_busy:
			_use_poll = 0.0
			sync_pose()
	if wants_to_walk and _busy_note_clock <= 0.0 and busy.action != "social":
		_busy_note_clock = 2.5
		body_sex_now() # #593: "Ocupada" para ela
		warning.emit(busy.blocked_note())


## #255: tira a ação `index` da fila (o motor guarda a fila e devolve a pose com ela).
func cancel_queued(index: int) -> void:
	if not is_active or _busy:
		return
	var response: Dictionary = await api.player_interact(player_id, "queue", index, "cancel", -1)
	if response.ok and response.body is Dictionary:
		var pose = response.body.get("pose")
		if pose is Dictionary:
			apply_pose(pose)
		warning.emit("Tirou da fila.")
	else:
		var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
		warning.emit(BodyBusy.human_error(error) if error != "" else "O motor recusou a fila.")


## #241: para a ação em andamento (Espaço); o motor decide o que ficou feito (a parte proporcional) e devolve a pose.
func interrupt() -> void:
	if not is_active or _interrupting or not busy.active():
		return
	_interrupting = true
	_go_then = {} # #267: parou: não abre a roda do alvo
	_stopping = true # #260: parar de propósito não é "terminou"
	_asked_search = false # #956: leitura interrompida não abre as vagas depois
	var stopped := busy.stopped_text()
	var response: Dictionary = await api.player_interrupt(player_id)
	_interrupting = false
	if not is_active:
		_stopping = false
		return
	if response.ok and response.body is Dictionary:
		apply_pose(response.body)
		busy.clear()
		busy_changed.emit("", 0.0)
		warning.emit(stopped)
	elif response.status == 404:
		_lost_control()
	else:
		var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
		warning.emit(BodyBusy.human_error(error))
		if error.find("não há ação") >= 0:
			busy.clear()
			busy_changed.emit("", 0.0)
	_stopping = false

const HOME_LAST_WEEK_MS := 7.0 * 24 * 3600 * 1000
var home_notice := {} ## #171: o aviso de despejo do motor (`text`, `remainingMs`, `progress`); vazio = nenhum
var _home_stage := -1 ## o que já foi dito dele: -1 nada, 0 que chegou, 1 a última semana
var _engagement_said := "" # #1186: o último degrau já dito de quem espera o casamento
var custody := {} ## #165: preso, em asilo ou escondido, como o motor disse na pose (`text`, `remainingMs`, `progress`); vazio = livre
var combat := CombatView.new() ## #234: recarga, guarda, alcance e último golpe recebido, como o motor disse
var _guard_shown := "" ## a guarda que o app já mostra no corpo (para avisar só quando muda)
var _guard_busy := false
const GUARD_RETRY_MS := 120
var _guard_up := false ## #1446: o motor está com a guarda segurada
var _guard_spent := false ## o motor a recusou: não insiste até o próximo aperto
var _guard_renew_at := 0 ## ms do cliente do próximo sinal de que o botão segue apertado
var stance := CombatStance.new() ## #1446
var _block_held := false ## botão direito ou F segurados: renova a guarda quando o motor deixa
var _tap_key := -1 ## duplo toque de direção esquiva: a última direção tocada e quando
var _tap_at := -1_000_000
const DOUBLE_TAP_MS := 260


var in_arms := {} ## #1361: quem leva este corpo nos braços (`by`, `name`, `asked`), como o motor disse na pose; vazio = ninguém


## Nos braços de alguém, andar é pedir para descer: o motor diz se já pediu, e quem joga lê por que ainda não anda.
func _note_arms(told: Variant) -> void:
	var now: Dictionary = told if told is Dictionary else {}
	if now.get("asked") == true and in_arms.get("asked") != true:
		warning.emit("Você pediu para descer. %s ainda não soltou você." % now.name)
	elif now.is_empty() and in_arms.get("asked") == true:
		warning.emit("Você desceu dos braços de %s." % in_arms.name)
	in_arms = now


const BARRED_MS := 500 ## empurrando algo há tanto tempo, a tela diz o que é
var _barred := ""
var _barred_from := 0


## #1448: o que barra o corpo no rumo em que se anda, como o motor diz, uma vez por obstáculo.
func _note_barred(what: String) -> void:
	if what != _barred:
		_barred = what
		_barred_from = Time.get_ticks_msec()
	elif what != "" and _barred_from >= 0 and Time.get_ticks_msec() - _barred_from > BARRED_MS:
		_barred_from = -1
		warning.emit(what)


const LED_MOST_MS := 60000.0 ## ... e nenhum impacto dura mais que isto: a hora de outro mundo não prende o corpo
var led_until_ms := -INF ## #1361: até esta hora do mundo um impacto leva o corpo, e o motor ainda o tem onde ele começou: a pose de antes dela o puxava de volta por um instante


## A posição fina do motor manda: a previsão volta para ela (o motor sabe da parede, da porta e de quem está no caminho).
func apply_pose(pose: Dictionary, from_walk: bool = false) -> void:
	if pose.get("atMs") != null:
		_world_ms = int(pose.atMs)
	note_combat(pose)
	_note_busy(pose)
	if frame != null:
		frame.set_queue(pose.get("queue", [])) # #255: a fila de ações do corpo, como o motor guarda
	_note_arms(pose.get("inArms"))
	building_id = int(pose.buildingId) if pose.get("buildingId") != null else -1
	var floor_was := floor_level
	floor_level = int(pose.get("floor", 0))
	placed.emit(building_id, int(pose.get("floor", 0)))
	if climb.active():
		climb.heard(floor_level)
		if not climb.active():
			climbed.emit(NAN)
	elif floor_level != floor_was and not from_walk and stairs_of.is_valid() and not _following and climb.ride(stairs_of.call(), body.pos, floor_was, floor_level):
		_stairs_house = building_id
		_place_on_stairs(0.0) # #182: a tecla E: o corpo vai pelos degraus
	if frame != null:
		frame.set_ground(pose.get("ground")) # #238: o chão sob o corpo e o que atrasa o passo, como o motor diz
	if pose.has("fx") and pose.get("atMs") != null and float(pose.atMs) < led_until_ms and float(pose.atMs) > led_until_ms - LED_MOST_MS and body.pos != Vector2.INF:
		pose = pose.duplicate()
		pose.fx = body.pos.x
		pose.fy = body.pos.y
	if pose.has("fx"):
		var server := Vector2(float(pose.fx), float(pose.fy))
		var heard := float(pose.worldScale) if pose.get("worldScale") != null else 1.0
		if heard != world_scale:
			world_scale = heard
			if scale_heard.is_valid():
				scale_heard.call(heard, float(pose.get("atMs", 0)))
		run_fed = float(pose.runFed) if pose.get("runFed") != null else 1.0
		run_held = String(pose.runHeldBy) if pose.get("runHeldBy") != null else ""
		run_grip = float(pose.runGrip) if pose.get("runGrip") != null else 1.0
		run_skid = float(pose.runSkid) if pose.get("runSkid") != null else 0.0
		stop_m = float(pose.stopM) if pose.get("stopM") != null else 0.0
		if run.full and (pose.get("breath") != null and float(pose.breath) <= 0.01 or String(pose.get("runHeldBy", "") if pose.get("runHeldBy") != null else "") == "energy" and float(pose.get("runFed", 1.0) if pose.get("runFed") != null else 1.0) <= 0.01):
			run.quit() # acabou o que o sustenta
		run_ceiling = float(pose.runCeiling) if pose.get("runCeiling") != null else 0.0
		run.heard(run_ceiling > 0.0, Time.get_ticks_msec())
		run_kept = float(pose.get("speedMps", 0.0)) if run_ceiling > 0.0 and pose.get("running") != true else 0.0
		run_left_s = float(pose.runLeftS) if pose.get("runLeftS") != null else INF
		run_breath = float(pose.breath) if pose.get("breath") != null else -1.0
		if power_play != null:
			power_play.view.set_breath(run_breath)
		if snares_heard.is_valid(): # #1361
			snares_heard.call(pose.get("snares") if pose.get("snares") is Array else [])
		run_mps = float(pose.get("speedMps", 0.0)) if pose.get("running") == true else 0.0
		var scale := _time_scale()
		_cell_meters = float(pose.get("cellMeters", 1.5))
		speed_cells = float(pose.get("speedMps", 0.0)) / maxf(_cell_meters, 0.01) * scale
		var on_ground: bool = body.ground != null and body.ground.is_valid()
		var now := _now()
		if body.pos != Vector2.INF and from_walk:
			var gap_m := body.pos.distance_to(server) * _cell_meters # medida: o quanto o corpo na tela estava longe da pose crua do motor
			walk_stats.gap_worst_m = maxf(float(walk_stats.gap_worst_m), gap_m)
			walk_stats.gap_mean_m += (gap_m - float(walk_stats.gap_mean_m)) / float(walk_stats.replies + 1)
		walk_stats.replies += 1
		if climb.active(): # #182: na escada o corpo é da linha dela
			_last_server = server
			_last_server_at = now
			return
		if on_ground:
			# #248: o motor anda o corpo sozinho pelo rumo mantido; a pose dele (mais o que ele ainda não viu, reaplicado com as mesmas regras de
			# chão) diz onde ele está agora, e o corpo converge aí. Resposta de outro comando (não de andar) só vale se o corpo está parado.
			if coast.active():
				if from_walk and pose.get("running") != true: # #1361: freando: para onde o motor também para; a pose de quando ele ouviu puxaria o corpo para trás
					coast.hears(server, int(pose.get("seq", 0)))
			elif coast.unsettled: # #1361: freando, o motor ainda diz onde a freada começou; parado, a tela vai andando até ele, e nunca de um salto
				if pose.get("running") != true and stop_m <= 0.0:
					coast.unsettled = not body.settle_to(server)
			elif from_walk:
				var before_pos := body.pos
				body.reconcile_to(_engine_now(server, int(pose.get("seq", 0)), now))
				if body.pos != before_pos:
					walk_stats.snaps += 1
			elif body.pos == Vector2.INF or (_walk_dir == Vector2.ZERO and body.velocity == Vector2.ZERO):
				body.carry_to(server)
		else:
			# o motor não deixou andar (parede, gente, canto): para de prever nesse rumo em vez de entrar e voltar.
			# #229: só vale com duas respostas paradas seguidas (a aceleração suave não é recusa)
			if _last_server != Vector2.INF and _walk_dir != Vector2.ZERO and now > _last_server_at:
				var expected := speed_cells * float(now - _last_server_at) / 1000.0
				var still := expected > 0.05 and server.distance_to(_last_server) < expected * 0.25
				_still_responses = _still_responses + 1 if still else 0
				if _still_responses >= 2 and not _blocked:
					_blocked = true
					body.stop()
			body.reconcile(server)
		_last_server = server
		_last_server_at = now
		fine = body.pos
		settled.emit(fine)


## #248: onde o motor está AGORA: a pose dele (do instante em que aplicou o comando `acked`, a meia ida e volta atrás) andada pelo rumo desse
## comando até o próximo que ele ainda não viu, e assim por diante até agora. Sem o comando na lista, a pose crua.
func _engine_now(server: Vector2, acked: int, now: int) -> Vector2:
	var entry: Dictionary = {}
	for input in _inputs:
		if int(input.seq) == acked:
			entry = input
	if entry.is_empty():
		return server
	var owd := clampf(float(now - int(entry.at)) * 0.5, 0.0, MAX_OWD_MS)
	var t := float(now) - owd
	var heading: Vector2 = entry.dir
	var segments: Array = []
	for later in _inputs:
		if int(later.seq) > acked:
			var applies := maxf(t, float(later.at) + owd)
			segments.append([heading, speed_cells, (applies - t) / 1000.0])
			t = applies
			heading = later.dir
	segments.append([heading, speed_cells, maxf(float(now) - t, 0.0) / 1000.0])
	return body.replay(server, segments)


func _unhandled_input(event: InputEvent) -> void:
	if is_active and _body_input(event) and is_inside_tree():
		get_viewport().set_input_as_handled()


## Verdadeiro = o evento era de quem joga. A ordem é a de quem está por cima: a roda aberta, os poderes, a briga e só então o resto do corpo.
func _body_input(event: InputEvent) -> bool:
	if PlayPrefs.is_key(event, "run") and not event.is_echo() and not body_keys_off(): # #1361: o toque conta aqui; segurar é lido a cada quadro
		if event.is_pressed():
			run.press(Time.get_ticks_msec(), PlayPrefs.tap_ms, PlayPrefs.run_toggles)
		else:
			run.release(PlayPrefs.run_toggles)
	if pad.input(event, self):
		return true
	if frame != null and frame.menu_open() and _wheel_input(event):
		return true
	if power_play != null and rpg and not popup_open() and not typing() and power_play.input(event): # #692: atalhos, carga e roda de formas
		return true
	if rpg and wheel.input(event):
		return true
	if combat_input(event):
		return true
	if event is InputEventKey and PlayPrefs.step_keys().has(event.keycode):
		return true # AD-197k: o passo solto anda pelo `_process` (tecla segurada), não por toque
	if PlayPrefs.is_key(event, "interact") and not event.is_echo():
		return _interact_key(event.is_pressed())
	if not rpg:
		return false
	if PlayPrefs.down(event, "jump") and not body_keys_off():
		jump()
		return true
	return false if typing() else _slot_key(event) or _time_key(event) or _shortcut(event)


## A roda do E aberta: 1–9 escolhem; a tecla de interagir ou Esc fecham.
func _wheel_input(event: InputEvent) -> bool:
	if event is InputEventJoypadButton and event.pressed and (event.button_index == JOY_BUTTON_B or PlayPrefs.is_key(event, "interact")):
		close_menu() # #1308: no controle o direcional anda pela roda e A escolhe (o foco é da interface)
		return true
	if not event is InputEventKey or not event.pressed or event.echo:
		return false
	if event.keycode == KEY_ESCAPE or PlayPrefs.is_key(event, "interact"):
		close_menu()
		return true
	var entry: Dictionary = frame.entry_for_key(event.keycode)
	if entry.is_empty():
		return false
	take(entry)
	return true


## A linha escolhida na roda, por número, clique ou controle.
func take(entry: Dictionary) -> void:
	if String(entry.get("verb", "")) == "more":
		frame.choose(entry)
	else:
		interact(entry)


func _interact_key(pressed: bool) -> bool:
	if pressed and popup_open():
		return false
	if not pressed:
		e_released()
	elif (menu != null and menu.visible) or (frame != null and frame.menu_open()):
		close_menu()
	elif rpg and frame != null:
		e_pressed()
	else:
		open_interactions()
	return true


## #1452: o número escolhe o espaço da barra; de novo, solta. Com a roda do E ou a dos poderes aberta, os números são dela (vêm antes daqui).
func _slot_key(event: InputEvent) -> bool:
	if hotbar == null or popup_open() or event.is_echo() or not event.is_pressed():
		return false
	var slot := Hotbar.slot_of(event)
	if slot < 0:
		return false
	hotbar.choose(slot)
	return true


## #260/#261, #1452: as teclas F: a pausa e, na ordem da régua do motor, as velocidades e o pulo. Com o Shift da corrida é a mesma coisa.
func _time_key(event: InputEvent) -> bool:
	if not event is InputEventKey or not event.pressed or event.echo or popup_open():
		return false
	var rung := -1
	for i in PlayPrefs.RUNGS:
		if PlayPrefs.is_key(event, "speed_%d" % i):
			rung = i
	if rung < 0:
		return false
	if rung == 1 and paused and can_resume.call():
		unpause() # #942: a do tempo real solta a pausa do admin, com ou sem a régua do tempo à vista
		return true
	if frame == null or not frame.speed_box.visible or frame.speed_for_key(rung) == PlayerFrame.NO_KEY:
		return false
	set_speed(frame.speed_for_key(rung))
	return true


## Os atalhos diretos do jogador: só valem se ele pôs uma tecla neles (#1308). Os da janela da pessoa também a fecham.
func _shortcut(event: InputEvent) -> bool:
	var blocked := popup_open()
	for id in ["backpack", "goals", "career"]:
		if PlayPrefs.down(event, id) and (not blocked or frame != null and frame.person.visible):
			[toggle_inventory, toggle_goals, toggle_career][["backpack", "goals", "career"].find(id)].call()
			return true
	if blocked:
		return false
	if PlayPrefs.down(event, "switch_body") and not next_housemate().is_empty():
		switch_body() # #252: passa a conduzir a outra pessoa da casa
	elif PlayPrefs.down(event, "chat") and chat_offer() >= 0:
		start_chat()
	elif PlayPrefs.down(event, "mind") and can_enter_mind():
		mind_requested.emit() # #207: a mente da pessoa possuída
	elif PlayPrefs.down(event, "show_all") and frame != null and frame.focus.toggle():
		pass # #929: na luta, mostra tudo (ou recolhe de novo)
	elif PlayPrefs.down(event, "free_will") and free_will != null:
		toggle_free_will() # #268: livre-arbítrio do corpo sem ordem
	elif PlayPrefs.down(event, "walls") and _indoors():
		walls_cycled.emit() # #260: paredes cortadas / inteiras / baixas
	elif PlayPrefs.down(event, "buy"):
		buy_requested.emit() # #264
	elif PlayPrefs.down(event, "life"):
		open_life()
	else:
		return false
	return true


func _indoors() -> bool:
	return frame == null or frame.is_inside()


## #261: com quem o papo aceito há pouco oferece a conversa por texto; -1 = ninguém.
func chat_offer() -> int:
	return _chat_with if Time.get_ticks_msec() < _chat_until else -1


func start_chat() -> void:
	var with := _chat_with
	_chat_with = -1
	interact(talk_entry(with))


static func talk_entry(id: int) -> Dictionary:
	return {"text": "Conversar", "kind": "person", "id": id, "verb": "talk", "resource": -1}


## Um passo; um pedido por vez (tecla segurada não enfileira passos que o motor ainda não respondeu).
func step(dx: int, dy: int) -> void:
	if not is_active or _stepping or (dx == 0 and dy == 0):
		return
	_stepping = true
	_cooldown = step_seconds
	predicted.emit(Vector2i(dx, dy))
	var started := Time.get_ticks_usec()
	var response: Dictionary = await api.player_move(player_id, dx, dy)
	_note_latency(started)
	_stepping = false
	if not is_active:
		return
	if response.ok and response.body is Dictionary:
		_pace(response.body)
		confirmed.emit(int(response.body.get("x", 0)), int(response.body.get("y", 0)))
		return
	rejected.emit()
	if response.status == 404:
		_lost_control()
	elif response.status == 409:
		warning.emit("Mundo pausado: o passo só anda quando o tempo voltar.")
	elif response.status != 400:
		warning.emit("Não foi possível andar (erro %d)." % response.status)


## AD-197j: o próximo passo só depois do tempo do corpo (`readyInMs` de mundo, na escala do relógio): a tecla segurada anda nesse ritmo.
func _pace(pose: Dictionary) -> void:
	var scale := _time_scale()
	var seconds := float(pose.get("readyInMs", 0)) / 1000.0 / maxf(scale, 0.001)
	if seconds > 0.0:
		step_seconds = seconds
		_cooldown = seconds


func _note_latency(started: int) -> void:
	latencies.append((Time.get_ticks_usec() - started) / 1000.0)
	if latencies.size() > 64:
		latencies.pop_front()


## Mediana da latência dos últimos comandos (ms), 0 sem medida.
func latency_median_ms() -> float:
	if latencies.is_empty():
		return 0.0
	var sorted := latencies.duplicate()
	sorted.sort()
	return sorted[sorted.size() / 2]


const OBJECT_TEXT := {"table": "Mesa", "bench": "Banco", "crate": "Caixote", "barrel": "Barril", "counter": "Balcão", "shelf": "Prateleira",
	"bed": "Cama", "chest": "Baú", "anvil": "Bigorna"}
const KIND_TEXT := {"counter": "Balcão", "door": "Porta", "stock": "Despensa", "stall": "Banca", "bed": "Cama", "person": "", "house": "Sua casa",
	"stairs": "Escada", "elevator": "Elevador", "workshop": "Oficina", "water": "Fonte", "field": "Lavoura", "leaving": "Espólio", "nature": "Árvore", "woods": "Galhos secos", "persona": "Vida dupla", "emergency": "Socorro", "visit": "Visita", "loan": "Empréstimo", "fallen": "Quem caiu do céu", "lone-child": "Criança sozinha", "fire": "Fogo"}
const VERB_TEXT := {"enter": "Entrar", "exit": "Sair", "take": "Pegar", "deposit": "Guardar o que leva", "buy": "Comprar",
	"sell": "Vender", "sleep": "Dormir", "talk": "Conversar", "strike": "Bater", "abandon": "Abandonar", "confess": "Contar seu segredo", "up": "Subir",
	"down": "Descer", "drink": "Beber", "fill": "Encher o cântaro", "work": "Trabalhar", "collect": "Recolher", "carry": "Levar nos braços", "lift": "Levar nos braços", "putdown": "Pôr no chão", "letlift": "Deixar que leve você", "getdown": "Pedir para descer", "gather": "Cortar madeira", "gather_fuel": "Catar lenha", "steal": "Furtar", "handover": "Entregar", "return": "Devolver", "eat": "Comer",
	"socialize": "Conversar", "idle": "Descansar", "home": "Entrar como quem mora aqui", "make": "Fazer", "douse": "Apagar com os outros", "pour": "Jogar o balde de água", "bucket": "Encher o balde", "rescue": "Tirar do fogo", "tear": "Rasgar a fronteira", "mend": "Fechar a fenda"} # #209: a porta e o serviço para quem não sabe a vida da pessoa


## #233: E no jogo: toque faz a ação principal (a primeira linha do motor); segurar (HOLD_S) abre a roda com todas as ofertas.
const HOLD_S := 0.28
var input_blocked: Callable = Callable() ## o app liga: com a conversa aberta o E não pede nada
var _e_down := false
var _e_hold := 0.0
var _e_ready := false
var _e_wheel := false
var _e_quick := false
var _e_entries: Array = []
const CHAT_VERB := "social:chat" ## #261: a interação do catálogo que também abre a conversa por texto
const CHAT_OFFER_MS := 20000
var _chat_with := -1
var _chat_until := 0
var _root_entries: Array = [] ## #259: a roda de baixo do menu social ("‹ Voltar" volta a ela)
var _social_seen := -1 ## #259: o instante (ms de mundo) do último fato social já avisado
var _social_primed := false ## a primeira leitura só aprende o que já havia (não avisa o passado)
var _world_ms := 0 ## o instante de mundo da última pose, para dizer "há 2 min" na relação


func e_pressed() -> void:
	if not is_active or _e_down:
		return
	_e_down = true
	_e_hold = 0.0
	_e_ready = false
	_e_wheel = false
	_e_quick = false
	_e_entries = await _reach_entries()
	_e_ready = true
	_e_step()


func e_released() -> void:
	if not _e_down:
		return
	_e_down = false
	if _e_wheel:
		return # a roda aberta fica até escolher (1–9, clique) ou Esc
	_e_quick = true
	_e_step()


## Uma janela abriu: o E apertado antes dela não age nem abre a roda por baixo.
func e_dropped() -> void:
	_e_down = false
	_e_quick = false


func e_held(delta: float) -> void:
	if _e_down:
		_e_hold += delta
		_e_step()


func _e_step() -> void:
	if not is_active:
		return
	if _e_down and _e_ready and _e_hold >= HOLD_S and not _e_wheel:
		_e_wheel = true
		_root_entries = place_entries(_e_entries)
		frame.show_menu(_root_entries)
		_show_relation_of(_e_entries)
		menu_toggled.emit(true)
	elif _e_quick and _e_ready:
		_e_quick = false
		if _e_entries.is_empty():
			warning.emit("Nada ao alcance.")
		elif not _e_aimed:
			warning.emit(PlayPrefs.fill("Mire no que quer usar; segure {interact} para ver tudo ao alcance.")) # #1504
		else:
			interact(_e_entries[0])


# --- #267: ir até / interagir de longe (#1446: não é mais o clique de quem anda com o corpo) ---------------------------------------------------------------------------------------------------

## Leva o corpo a uma pessoa, a um móvel ou a um prédio. Ao alcance, abre a roda daquele alvo (a pessoa: o menu social e a
## conversa; o móvel: os usos dele, e o motor leva o corpo até a peça); longe ou atrás de parede, o corpo anda até lá pela rota do motor (`POST /players/{id}/go`) e a roda abre ao chegar.
## WASD, Espaço ou outra ordem interrompem. O golpe é guarda + clique, e o clique em quem já está na briga (`click_strikes`).
func click_target(hit: Dictionary, label: String = "", arrived: bool = false) -> void:
	if not is_active or _busy or popup_open() or hit.is_empty() or (frame != null and frame.menu_open()):
		return
	var kind := String(hit.get("kind", ""))
	if kind not in ["person", "object", "building"]:
		return
	if kind == "building":
		if label == "":
			label = String(place_name_of.call(int(hit.id))) # #602: "Indo: Lavoura", nunca "prédio 0"
		await _go({"buildingId": int(hit.id)}, label, hit)
		return
	_busy = true
	var response: Dictionary = await api.player_reach(player_id)
	_busy = false
	if not is_active or not response.ok or not (response.body is Dictionary):
		return
	offers = in_sight(response.body.get("offers", []))
	var offer := offer_for_hit(offers, hit)
	if offer.is_empty():
		if kind == "person" and not arrived:
			await _go({"npcId": int(hit.id)}, label, hit)
		elif arrived:
			warning.emit("Não deu para chegar perto de %s." % (label if label != "" else "lá"))
		else:
			warning.emit("Isso não está ao alcance.")
		return
	var entries := without_sale(PlayerFrame.game_entries(menu_entries([offer], resource_name_of), [offer], fine, aim_look.call()), building_id)
	if entries.is_empty():
		return
	_root_entries = entries
	if entries.size() == 1 and String(entries[0].get("verb", "")) == "menu":
		await interact(entries[0]) # o móvel abre os usos dele direto
	elif frame != null:
		frame.show_menu(entries)
		_show_relation_of(entries)
	menu_toggled.emit(true)


## A oferta do motor que o clique acertou: a pessoa pelo id; o móvel pela célula mais próxima da que o clique deu (o id da peça no cliente é do catálogo, o da oferta é da casa).
static func offer_for_hit(list: Array, hit: Dictionary) -> Dictionary:
	var kind := String(hit.get("kind", ""))
	if kind == "person":
		for offer in list:
			if String(offer.get("kind", "")) == "person" and int(offer.get("id", -1)) == int(hit.id):
				return offer
		return {}
	var best: Dictionary = {}
	var best_d := INF
	for offer in list:
		if String(offer.get("kind", "")) != "object":
			continue
		if not hit.has("cell"):
			if String(offer.get("label", "")).to_lower() == String(hit.get("id", "")).to_lower():
				return offer
			continue
		var d := Vector2(float(offer.get("x", 0)), float(offer.get("y", 0))).distance_squared_to(Vector2(hit.cell))
		if d < best_d:
			best_d = d
			best = offer
	return best if best_d <= 2.25 else {} # no máximo ~1,5 célula do ponto clicado


## Pede ao motor que leve o corpo até o alvo; `then` é o que abrir ao chegar.
func _go(target: Dictionary, label: String, then: Dictionary) -> void:
	if not is_active or _busy:
		return
	if busy.active(): # outro clique no meio do caminho: para o que o corpo faz e vai para o novo alvo (o motor recusa um "ir até" com o corpo ocupado)
		await interrupt()
		if not is_active or busy.active():
			return
	_busy = true
	var response: Dictionary = await api.player_go(player_id, target, label)
	_busy = false
	if not is_active:
		return
	if response.ok and response.body is Dictionary:
		_go_then = then.duplicate()
		_go_then["label"] = label
		apply_pose(response.body)
		var stop := "(%s ou %s para)" % [PlayPrefs.move_label(), PlayPrefs.label("jump")] # #574: as teclas das Opções
		warning.emit("Indo: %s…  %s" % [label, stop] if label != "" else "Indo…  %s" % stop)
	elif response.status == 404:
		_lost_control()
	else:
		var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
		refused.emit()
		warning.emit(BodyBusy.human_error(error) if error != "" else "O motor recusou o caminho (erro %d)." % response.status)


## Chegou: a roda do alvo (a pessoa, o prédio) abre sozinha.
func _after_go() -> void:
	var then := _go_then
	_go_then = {}
	if then.is_empty() or not is_active or skipping_time(): # #618: o pulo pôs o corpo à toa (o motor cancela o "ir até"): não chegou, e a roda (popup) pausaria o pulo
		return
	if String(then.get("kind", "")) == "building":
		if int(then.get("id", -2)) == home_building: # #269: a própria casa: o motor entra sozinho ao chegar à soleira (a roda não abre sobre a porta)
			warning.emit("Entrando em casa…")
			return
		if is_inside_tree(): # o passo para dentro leva um instante: se o corpo entrou nesse prédio, a roda de fora não abre
			await get_tree().create_timer(0.5).timeout
			if building_id == int(then.get("id", -2)) or skipping_time():
				return
		warning.emit("Chegou: %s." % String(then.get("label", "o prédio")))
		await open_interactions()
	else:
		await click_target(then, String(then.get("label", "")), true)


## O que o corpo alcança agora, no formato do jogo (coisas primeiro, só as pessoas mais perto); guarda `offers`.
func _reach_entries() -> Array:
	if _busy:
		return []
	_busy = true
	var started := Time.get_ticks_usec()
	var response: Dictionary = await api.player_reach(player_id)
	_note_latency(started)
	_busy = false
	if not is_active or not response.ok or not (response.body is Dictionary):
		if response.status == 404 and is_active:
			_lost_control()
		return []
	offers = in_sight(response.body.get("offers", []))
	var key := aimed_key(offers)
	var out := without_sale(without_own_door(_game_list(menu_entries(offers, resource_name_of), offers, key), building_id), building_id)
	var with := chat_offer()
	if with >= 0 and offers.any(func(offer: Dictionary) -> bool: return String(offer.get("kind", "")) == "person" and int(offer.get("id", -1)) == with):
		out.push_front(talk_entry(with)) # #1308: acabou de bater papo com ela e ela segue ali: a mesma tecla abre a conversa por texto
	_e_aimed = not target_screen.is_valid() or (key != "" and not out.is_empty() and _key_of(out[0]) == key)
	return out


## #1308: a roda do lugar: o que está ao alcance e, dentro de casa, comprar e as paredes. Só na roda: um toque nunca abre a compra.
func place_entries(list: Array) -> Array:
	if not _indoors() or building_id < 0:
		return list
	var home: Array = []
	if building_id == home_building:
		home.append({"text": "Comprar para a casa", "kind": PLACE_KIND, "id": building_id, "verb": "shop", "resource": -1})
	home.append({"text": "Mudar as paredes", "kind": PLACE_KIND, "id": building_id, "verb": "walls", "resource": -1})
	var at := mini(PLACE_AT, list.size())
	return list.slice(0, at) + home + list.slice(at)


const PLACE_AT := 5 ## depois do que está mais perto, mas ainda na primeira página da roda (sete linhas e "Mais")
const PLACE_KIND := "place" ## do cliente: a vista e a compra, nada disso vai ao motor como interação


func toggle_inventory() -> void:
	toggle_tab("backpack")


## E: pede ao motor o que o corpo alcança e mostra só isso (uma linha por coisa e verbo; por recurso, na despensa e na banca).
func open_interactions() -> void:
	if not is_active or _busy:
		return
	_busy = true
	var started := Time.get_ticks_usec()
	var response: Dictionary = await api.player_reach(player_id)
	_note_latency(started)
	_busy = false
	if not is_active:
		return
	if not response.ok or not (response.body is Dictionary):
		if response.status == 404:
			_lost_control()
		return
	offers = in_sight(response.body.get("offers", []))
	if rpg and frame != null:
		_root_entries = without_sale(_game_list(menu_entries(offers, resource_name_of), offers, aimed_key(offers)), building_id)
		_root_entries = place_entries(_root_entries)
		frame.show_menu(_root_entries)
		_show_relation_of(_root_entries)
		menu_toggled.emit(true)
		return
	show_menu(menu_entries(offers, resource_name_of))


## As linhas do menu, todas tiradas da oferta: {text, kind, id, verb, resource}; o nome do recurso vem do catálogo do servidor.
## #227: dentro de um prédio a porta dele não oferece "Entrar" (já está dentro).
static func without_own_door(entries: Array, inside: int) -> Array:
	return entries if inside < 0 else entries.filter(func(e): return not (String(e.kind) == "door" and String(e.verb) == "enter" and int(e.id) == inside))


## #260: vender a própria casa não é coisa do dia a dia dentro dela: de dentro a roda não mostra a venda (o motor a deixa por último e de fora, na porta,
## ela vem ao mirar a casa).
static func without_sale(entries: Array, inside: int) -> Array:
	return entries if inside < 0 else entries.filter(func(e): return String(e.kind) != "house")


static func menu_entries(from: Array, name_of: Callable = Callable()) -> Array:
	var entries: Array = []
	var leave: Array = [] ## #298: "Sair ▸" vai por último: sair de casa é escolha, nunca a ação principal do E
	for offer in from:
		var kind := String(offer.get("kind", ""))
		if LifeMenu.is_life(kind): # #955: no fim da roda, num item só
			continue
		if kind == ERRANDS_KIND and offer.get("uses") is Array and not (offer.uses as Array).is_empty():
			leave.append({"text": "%s ▸" % (String(offer.get("label", "")) if String(offer.get("label", "")) != "" else "Sair"), "kind": kind, "id": int(offer.id), "verb": "errands_menu",
				"resource": -1, "uses": offer.uses, "shelf": (offer.resources as Array)[0] if offer.get("resources") is Array and not (offer.resources as Array).is_empty() else {}})
			continue
		var named := String(offer.get("label", ""))
		var has_social := kind == "person" and not SocialMenu.main_entry(offer, named).is_empty() # #261: com o menu social, "Conversar" (talk) é o "Bater papo" dele: uma entrada só
		var title := named if kind in ["person", "item", "object"] or named != "" else String(KIND_TEXT.get(kind, kind)) # o nome vem do motor (#260: a despensa tem o nome do móvel do catálogo)
		title = String(OBJECT_TEXT.get(title, title)) # #222: os móveis do catálogo padrão têm id em inglês ("counter")
		if kind == "object" and offer.get("uses") != null and not (offer.uses as Array).is_empty():
			# #255: um item por objeto (os usos vão num submenu), para cadeira, mesa e sofá não sumirem da roda
			entries.append({"text": "%s ▸" % title, "kind": kind, "id": int(offer.id), "verb": "menu", "resource": -1, "uses": offer.uses, "title": title})
			continue
		if (kind in ["job", "bills", "freight", "visit", "loan", "repair", "custody", "rite", "car", "persona", "emergency", "organization", "eatery"] or kind == "door" and "ring" in offer.get("verbs", [])) and offer.get("uses") != null: # #427: consertar a peça quebrada (o texto da peça e da peça nova vem do motor). #360: o pedido de empréstimo (emprestar, não emprestar). #272: visita à porta e campainha também trazem o texto do dado. #263: o texto de cada verbo (ir ao trabalho, candidatar-se, pagar a conta) é do dado, o motor o manda
			for use in offer.uses:
				entries.append({"text": String(use.name), "kind": kind, "id": int(offer.id), "verb": String(use.id), "resource": -1})
			continue
		if kind == LIFT_KIND: # #1369: um item só; os andares vão na lista ao lado
			entries.append({"text": "Elevador ▸", "kind": kind, "id": int(offer.id), "verb": "lift_menu", "resource": -1, "floors": (offer.get("resources", []) as Array).map(func(item) -> int: return int(item.resourceId))})
			continue
		if kind == PASSAGE_KIND: # #1167: o objeto que atravessa: o destino se escolhe na régua
			var held: String = name_of.call(int(offer.id)) if name_of.is_valid() else "o que leva nas mãos"
			entries.append({"text": "Concentrar-se em %s" % held, "kind": kind, "id": int(offer.id), "verb": "concentrate", "resource": -1, "name": held,
				"jump": "jump" in offer.verbs, "cross": "cross" in offer.verbs})
			continue
		if kind == RIFT_KIND: # #695: rasga a fronteira, ou fecha a fenda, com o que leva nas mãos
			var tool: String = name_of.call(int(offer.id)) if name_of.is_valid() else "o que leva nas mãos"
			for verb in offer.verbs:
				entries.append({"text": "%s com %s" % [VERB_TEXT[verb], tool], "kind": kind, "id": int(offer.id), "verb": String(verb), "resource": -1, "grave": true})
			continue
		for verb in offer.get("verbs", []):
			if has_social and String(verb) == "talk":
				continue
			var resources: Array = offer.get("resources", [])
			if String(verb) in ["buy", "take", "steal", "gather", "make"] and not resources.is_empty():
				for item in resources:
					if int(item.get("quantity", 0)) <= 0:
						continue
					var price := int(item.get("price", 0))
					var resource_text: String = name_of.call(int(item.resourceId)) if name_of.is_valid() else "recurso %d" % int(item.resourceId)
					var line := "%s: %s%s" % [title, VERB_TEXT[verb], BodyBusy.cut_note(offer.get("cut"))] if String(verb) == "gather" else "%s: %s %s%s" % [title, VERB_TEXT[verb], resource_text,
						" (%d)" % price if price > 0 else ""] # #241: "Cortar madeira · Árvore" (a madeira é implícita)
					entries.append({"text": line, "kind": kind, "id": int(offer.id), "verb": String(verb), "resource": int(item.resourceId)})
			else:
				var act := String(VERB_TEXT.get(String(verb), String(verb)))
				if String(verb) == "strike":
					act = SuspicionView.marked(act, offer.get("oddStrike"))
				entries.append({"text": act if String(verb) == "handover" else "%s: %s" % [title, act], "kind": kind, # #201: quem ela é, ele já sabe: está nos braços dele
					"id": int(offer.id), "verb": String(verb), "resource": -1})
		if kind == "person": # #259: o menu social da pessoa ("Interagir ▸"), junto do Conversar de sempre
			var social := SocialMenu.main_entry(offer, title)
			if not social.is_empty():
				entries.append(social)
	return LifeMenu.here_entries(from) + entries + leave + LifeMenu.root_entries(from)


const PASSAGE_KIND := "crossing"
const RIFT_KIND := "rift"
const LIFT_KIND := "elevator" ## #1369: o elevador (o motor: `PlayerInteractions.Ride`), um recurso por andar
const ERRANDS_KIND := "errands" ## #298: a oferta de sair de casa (o motor: `PlayerInteractions.Errands`)
const MARKET_VERB := "market"
const CRAVING_VERB := "craving" ## #420: a ida ao mercado só pelo desejo da gestante ("Comprar sorvete para Marina (desejo)"): vai direto, sem a lista
const STORE_PREFIX := "store:" ## #349: "store:<tipo>": a feira ou a outra loja, com a lista da casa
const EAT_OUT_PREFIX := "eatout:" ## #349: "eatout:<tipo>": comer fora
const MARKET_STEPS := [6, 12, 24] ## #298: quantidades prontas na lista do jogador, além da lista da casa (unidades de comida)


## #298: as idas do "Sair ▸", com o texto do dado que o motor manda ("Ir ao mercado (lista: 18)", "Ir ao Posto de saúde (consulta: 50)"). O mercado abre a lista;
## o posto vai direto. A última linha volta à roda.
static func errand_entries(entry: Dictionary) -> Array:
	var list: Array = []
	for use in entry.get("uses", []):
		var verb := String(use.get("id", ""))
		if verb == MARKET_VERB:
			list.append({"text": "%s ▸" % String(use.name), "kind": ERRANDS_KIND, "id": int(entry.id), "verb": "market_menu", "resource": -1,
				"list": int(use.quantity) if use.get("quantity") != null else 0, "shelf": entry.get("shelf", {}), "parent": entry})
		else:
			list.append({"text": String(use.name), "kind": ERRANDS_KIND, "id": int(entry.id), "verb": verb, "resource": -1})
	list.append({"text": "◂ Voltar", "kind": ERRANDS_KIND, "id": int(entry.id), "verb": "errands_root", "resource": -1})
	return list


## #298: a lista do jogador para o mercado, do que o motor diz: a lista da casa (o que falta e cabe frio), a metade dela e as quantidades prontas, até o que o
## mercado tem (`shelf`: estoque e preço do balcão). Cada linha diz quanto custa e, se a carteira (`wallet`, -1 sem leitura) não paga tudo, quanto ela paga: no
## balcão o motor compra só o que o dinheiro paga. Sem comida no mercado, uma linha só, esmaecida, com o motivo.
static func market_entries(entry: Dictionary, wallet: int) -> Array:
	var shelf: Dictionary = entry.get("shelf", {}) if entry.get("shelf") is Dictionary else {}
	var stock := int(shelf.get("quantity", -1)) if not shelf.is_empty() else -1
	var price := int(shelf.get("price", 0)) if not shelf.is_empty() else 0
	var house := int(entry.get("list", 0))
	var list: Array = []
	var back := {"text": "◂ Voltar", "kind": ERRANDS_KIND, "id": int(entry.id), "verb": "errands_back", "resource": -1, "parent": entry.get("parent", {})}
	if stock == 0:
		list.append({"text": "O mercado está sem comida", "kind": ERRANDS_KIND, "id": int(entry.id), "verb": MARKET_VERB, "resource": -1, "disabled": true,
			"reason": "O mercado está sem comida agora: o fornecedor repõe."})
		list.append(back)
		return list
	var amounts: Array = []
	if house > 0:
		amounts.append(house)
		if house >= 4:
			amounts.append(ceili(house / 2.0))
	for step in MARKET_STEPS:
		if not int(step) in amounts:
			amounts.append(int(step))
	amounts.sort()
	for units in amounts:
		if stock > 0 and int(units) > stock:
			continue
		var text := "Comprar %d un." % int(units)
		if price > 0:
			text += " · %d moedas" % (int(units) * price)
		if int(units) == house:
			text = "Lista da casa: " + text.substr(8)
		if price > 0 and wallet >= 0 and int(units) * price > wallet:
			text += " (a carteira paga %d)" % (wallet / price)
		list.append({"text": text, "kind": ERRANDS_KIND, "id": int(entry.id), "verb": MARKET_VERB, "resource": -1, "quantity": int(units)})
	if stock > 0 and (amounts.is_empty() or int(amounts[0]) > stock): # o mercado tem menos que a menor: leva o que há
		list.append({"text": "Comprar o que houver: %d un." % stock + (" · %d moedas" % (stock * price) if price > 0 else ""), "kind": ERRANDS_KIND, "id": int(entry.id),
			"verb": MARKET_VERB, "resource": -1, "quantity": stock})
	list.append(back)
	return list


## #298: a recusa da ida, com o motivo do motor ("conflict: mercado: o mercado está fechado na chegada" → "Não deu para ir ao mercado: o mercado está fechado na chegada.").
static func errand_refusal(verb: String, error: String) -> String:
	var text := BodyBusy.strip_command(error) # #599: "mercado:", "posto:" e qualquer outro prefixo de comando saem
	text = text if text.ends_with(".") or text == "" else text + "."
	var what := "ir ao mercado" if verb in [MARKET_VERB, CRAVING_VERB] else "ir ao posto de saúde"
	if verb.begins_with(STORE_PREFIX):
		what = "ir às compras"
	elif verb.begins_with(EAT_OUT_PREFIX):
		what = "comer fora"
	return "Não deu para %s: %s" % [what, text]


## #255: os usos de um objeto como linhas da roda: "Tomar banho · 15 min" (ou "Fila: …" com o corpo ocupado); o ocupado por outra pessoa vem marcado.
static func use_entries(object_entry: Dictionary, queueing: bool) -> Array:
	var list: Array = []
	for use in object_entry.get("uses", []):
		var text := "%s · %d min" % [String(use.name), int(use.minutes)]
		if bool(use.get("busy", false)):
			text += " (ocupado)"
		var verb := ("queue:" if queueing else "use:") + String(use.id)
		list.append({"text": ("Fila: " if queueing else "") + text, "kind": String(object_entry.kind), "id": int(object_entry.id), "verb": verb, "resource": -1,
			"name": String(use.name), "need": String(use.get("need", "")) if use.get("need") != null else ""})
	return list


func show_menu(entries: Array) -> void:
	if menu == null:
		menu = VBoxContainer.new()
		add_child(menu)
	for child in menu.get_children():
		child.queue_free()
	if entries.is_empty():
		var none := Label.new()
		none.text = "Nada ao alcance."
		menu.add_child(none)
	for entry in entries:
		var button := Button.new()
		button.text = entry.text
		button.pressed.connect(func(): interact(entry))
		menu.add_child(button)
	menu.visible = true
	menu_toggled.emit(true)


func close_menu() -> void:
	if frame != null and frame.menu_open():
		frame.close_menu()
		menu_toggled.emit(false)
	if menu != null and menu.visible:
		menu.visible = false
		menu_toggled.emit(false)


## Pede a interação ao motor; a recusa da pessoa possuída (409 com o motivo) vira aviso, e a conversa aceita abre o chat.
var rides_open := Callable() ## #1426: () -> bool: o veículo da casa é moto ou bicicleta (`home_freight_layer.gd`)


func interact(entry: Dictionary) -> void:
	if not is_active or _busy:
		return
	if String(entry.get("verb", "")) == "menu": # #255: o objeto abre os usos dele numa segunda roda
		if frame != null:
			frame.show_menu(use_entries(entry, busy.active() or frame.queue_size() > 0))
		return
	if String(entry.get("kind", "")) == PLACE_KIND: # #1308: a casa: comprar e as paredes, só da tela
		close_menu()
		if frame != null and frame.lessons != null:
			frame.learn(frame.lessons.used("interact_hold"))
		if String(entry.verb) == "shop":
			buy_requested.emit()
		else:
			walls_cycled.emit()
		return
	if LifeMenu.opens(entry): # #955
		if frame != null:
			frame.show_menu(LifeMenu.entries(entry))
		return
	if String(entry.get("verb", "")) == "leave_it": # #1446: não quis
		close_menu()
		return
	if bool(entry.get("grave", false)): # #1446: o que mexe no mundo e não se desfaz pergunta antes
		if frame != null:
			frame.show_menu(sure_entries(entry))
		else:
			show_menu(sure_entries(entry))
		return
	if (String(entry.get("verb", "")).begins_with("use:") or String(entry.get("verb", "")).begins_with("queue:")) and String(entry.get("name", "")) != "":
		_use_needs[String(entry.name)] = String(entry.get("need", "")) # #260: para o aviso de fim
	match String(entry.get("verb", "")): # #298: "Sair ▸": as idas, a lista do mercado e a volta
		"errands_menu", "errands_back":
			var errands := errand_entries(entry.get("parent", entry) if String(entry.verb) == "errands_back" else entry)
			if frame != null:
				frame.show_menu(errands)
			else:
				show_menu(errands)
			return
		"lift_menu": # #1369
			var stops := LiftMenu.entries(entry, floor_level, int(entry.get("from", -1)))
			if frame != null:
				frame.show_menu(stops)
			else:
				show_menu(stops)
			return
		"market_menu":
			var shopping := market_entries(entry, wallet)
			if frame != null:
				frame.show_menu(shopping)
			else:
				show_menu(shopping)
			return
		"errands_root":
			if frame != null and not _root_entries.is_empty():
				frame.show_menu(_root_entries)
			else:
				close_menu()
			return
	match String(entry.get("verb", "")): # #259: o menu social: categorias, interações (as que não valem esmaecidas) e a volta
		"social_menu", "social_back":
			if frame != null:
				frame.show_menu(SocialMenu.category_entries(entry))
				_show_relation_of([entry])
			return
		"social_cat":
			if frame != null:
				frame.show_menu(SocialMenu.interaction_entries(entry))
			return
		"social_root":
			if frame != null:
				frame.show_menu(_root_entries)
			return
	if String(entry.get("verb", "")) in ["drive:shop", "drive:home"] and rides_open.is_valid() and rides_open.call(): # #1426
		close_menu()
		held_warning.emit("Nesta versão, moto e bicicleta só levam você ao trabalho e aos passeios.")
		refused.emit()
		return
	if String(entry.get("verb", "")) == "wait_use": # #268: esperar o outro terminar com o móvel: o corpo vai até ele e fica por perto (a hora vem do motor)
		close_menu()
		warning.emit(String(entry.get("text", "Esperando…")))
		await _go({"npcId": int(entry.id)}, String(entry.get("title", "")), {})
		return
	if String(entry.get("kind", "")) == PASSAGE_KIND:
		close_menu()
		passage_wanted.emit({"id": "object:%d" % int(entry.id), "name": entry.name, "jump": entry.jump, "cross": entry.cross})
		return
	if bool(entry.get("disabled", false)): # #259: a interação que não vale agora diz por quê (o motivo é do motor) e não pede nada
		refused.emit()
		warning.emit(String(entry.get("reason", "Isso não vale agora.")))
		return
	if busy.active() and String(entry.get("verb", "")).begins_with("use:"):
		entry = entry.duplicate()
		entry["verb"] = "queue:" + String(entry.verb).substr(4) # o corpo está ocupado: a ação entra na fila
	if String(entry.kind) == "persona" and String(entry.verb) in ["vigilant", "outlaw"]: # #1369: a máscara nasce com um nome
		close_menu()
		PersonaRow.ask_name(self, String(entry.verb), func(called: String) -> void:
			var named := entry.duplicate()
			named["verb"] = "%s:%s" % [entry.verb, called]
			interact(named))
		return
	if String(entry.kind) == "car" and String(entry.verb) == "throw" and aim_look.is_valid(): # #1369: arremessa para onde se olha
		var way: Vector2 = aim_look.call()
		if way.length() > 0.001:
			entry = entry.duplicate()
			entry["resource"] = posmod(roundi(rad_to_deg(atan2(way.x, -way.y))), 360)
	close_menu()
	_busy = true
	var started := Time.get_ticks_usec()
	var response: Dictionary = await api.player_interact(player_id, entry.kind, entry.id, entry.verb, entry.get("resource", -1), int(entry.get("quantity", -1)))
	_note_latency(started)
	_busy = false
	if not is_active:
		return
	if response.ok and response.body is Dictionary:
		acted.emit(String(entry.verb))
		if String(entry.kind) == "will":
			_will_set(String(entry.verb) == "freewill:on")
		_keys_spent = _keys_spent or String(entry.verb).begins_with("use:")
		if String(entry.verb).get_slice(":", 1).begins_with(SEARCH_USE):
			_asked_search = true
		_body_clock = BODY_EVERY # #222: o dinheiro e a carga mudam na hora no cartão
		if String(entry.verb) == RING_VERB:
			_watch_entry.call_deferred() # playtest 9: recebido, quem põe o corpo dentro é o motor, sem comando do cliente: a pose é relida até ele estar dentro
		var pose = response.body.get("pose")
		if pose is Dictionary:
			_pace(pose)
			if changes_place(pose, building_id, floor_level):
				apply_pose(pose) # #630: a porta (E na soleira) e a escada mudam o prédio ou o andar na hora: a pose do motor põe o desenho dentro já
			else:
				_note_busy(pose)
				if frame != null:
					frame.set_queue(pose.get("queue", [])) # #255
			confirmed.emit(int(pose.get("x", 0)), int(pose.get("y", 0)))
		if response.body.get("sessionId") != null:
			conversation_opened.emit(int(entry.id), _offer_label(entry), int(response.body.sessionId))
		if response.body.get("outcome") is String and String(response.body.outcome) == "refused": # #259: a pessoa recusou: a frase e o motivo vêm do motor
			if pose is Dictionary and pose.get("social") is Dictionary:
				_social_primed = true
				_social_seen = maxi(_social_seen, int(pose.social.get("atMs", 0))) # o fato já foi dito aqui; a leitura da ficha não o repete
			refused.emit()
			warning.emit(String(response.body.get("note", "Recusou.")))
			_refresh_relation_soon()
		elif rpg: # #222: o que aconteceu, num aviso curto (quanto levou e por quanto), sem abrir painel
			var said := done_text(entry, response.body)
			if String(entry.kind) == "rite":
				_rite_said = String(response.body.get("note", ""))
			if String(entry.get("verb", "")) == CHAT_VERB and response.body.get("outcome") is String and String(response.body.outcome) == "done":
				_chat_with = int(entry.id) # #261: o "Bater papo" do catálogo oferece abrir a conversa por texto por um tempo
				_chat_until = Time.get_ticks_msec() + CHAT_OFFER_MS
				said += "  ·  %s para escrever" % PlayPrefs.label("interact")
			warning.emit(said)
		else:
			_set_status(String(entry.get("text", "")))
	elif response.status == 404:
		_lost_control()
	else:
		var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
		refused.emit()
		if String(entry.kind) == ERRANDS_KIND and error != "": # #298: a recusa da ida com o motivo do motor (fechado na chegada, sem tempo antes do turno, a consulta que não dá para pagar)
			held_warning.emit(errand_refusal(String(entry.verb), error))
			return
		warning.emit(BodyBusy.human_error(error) if error != "" else "O motor recusou (erro %d)." % response.status)


## #630: a pose da resposta põe o corpo noutro prédio (ou na rua) ou noutro andar. Antes só a pose do andar (WASD) dizia isso: o "Entrar"
## pelo E com o corpo parado na soleira deixava a câmera na fachada até o jogador andar (a resposta trazia o prédio e ninguém a lia).
static func changes_place(pose: Dictionary, building: int, floor_now: int) -> bool:
	if not pose.has("buildingId"):
		return false # o motor sempre manda a chave (nula na rua); sem ela a resposta não diz onde o corpo está
	var there := int(pose.buildingId) if pose.get("buildingId") != null else -1
	return there != building or int(pose.get("floor", 0)) != floor_now


const SEARCH_USE := "search-job" ## o uso do dado que lê as vagas (`careers.json`)
var _asked_search := false ## #956: foi o jogador quem mandou ler as vagas (só então a roda delas abre ao fim)
const RING_VERB := "ring" ## o verbo do dado da porta alheia ("Tocar a campainha")
const ENTRY_WATCH_S := 40.0 ## quanto tempo (real) se relê a pose depois de tocar a campainha
var _watching_entry := false


## Playtest 9: depois de tocar a campainha o corpo é recebido e entra por conta do motor (anda até a soleira e passa a porta); o cliente só sabia do prédio pelas respostas aos próprios comandos
## e ficava com a câmera de rua dentro da passagem estreita. Relê a pose (1,2 s) até o corpo estar dentro ou o tempo acabar.
func _watch_entry() -> void:
	if _watching_entry:
		return
	_watching_entry = true
	var waited := 0.0
	var before := building_id
	while is_active and waited < ENTRY_WATCH_S and building_id == before:
		await get_tree().create_timer(1.2).timeout
		waited += 1.2
		sync_pose()
	_watching_entry = false


## #258: o texto de um campo que pode vir nulo do motor ("" se nulo).
static func _text_of(value: Variant) -> String:
	return "" if value == null else String(value)


## #222: o retorno de uma interação aceita, com o que o motor respondeu (quantidade e valor quando houver).
static func done_text(entry: Dictionary, body: Dictionary) -> String:
	if body.get("outcome") is String and String(body.outcome) in ["going", "later"] and body.get("note") != null: # #268: o corpo vai até o empregador / a entrevista marcada: a frase é do motor
		return String(body.note)
	if body.get("outcome") is String and String(body.outcome) == "done" and body.get("note") != null: # #259: a interação social aceita: o nome dela, do catálogo
		return "✓ " + String(body.note)
	var text := String(entry.get("text", "")).get_slice(" (", 0)
	var quantity := int(body.get("quantity", 0)) if body.get("quantity") != null else 0
	var value := int(body.get("value", 0)) if body.get("value") != null else 0
	if quantity > 0:
		text += " · %d un." % quantity + (" por %d" % value if value > 0 else "")
	return "✓ " + text


func _offer_label(entry: Dictionary) -> String:
	for offer in offers:
		if String(offer.get("kind", "")) == entry.kind and int(offer.get("id", -1)) == int(entry.id):
			return String(offer.get("label", ""))
	return ""


## Clique: golpe no NPC sob a mira; o motor decide alcance, recarga e vontade. O braço sobe já só se o corpo está pronto
## (recarga lida do motor); o que acertou, o dano e a reação do alvo vêm na resposta.
func strike(target: int) -> void:
	if not is_active or _busy or target < 0 or target == npc_id:
		return
	_busy = true
	var started := Time.get_ticks_usec()
	var swung := combat.strike_ready(Time.get_ticks_msec())
	if swung:
		struck.emit(target) # o braço sobe já (previsão); o motor diz se acertou
	var response: Dictionary = await api.player_strike(player_id, target)
	_note_latency(started)
	_busy = false
	if not is_active:
		return
	if response.ok:
		_foes[target] = Time.get_ticks_msec()
		stance.fight(Time.get_ticks_msec())
	if response.ok and response.body is Dictionary:
		var body: Dictionary = response.body
		if not swung:
			struck.emit(target) # sem previsão: o braço sobe quando o motor aceita
		combat.note_strike(int(body.get("readyInMs", 0)), Time.get_ticks_msec())
		note_fight()
		if body.get("pose") is Dictionary:
			note_combat(body.pose)
		struck_hit.emit(target)
		struck_result.emit(target, body)
		_body_clock = BODY_EVERY
		return
	if response.ok:
		struck_hit.emit(target)
		_body_clock = BODY_EVERY
		return
	refused.emit()
	warning.emit(CombatView.refusal_text(response.status, response.body, "O golpe não saiu"))


## #1446: armado e sem ninguém na mira: o braço vai no ar, e nada mais acontece.
func swing() -> void:
	if is_active and not _busy and combat.strike_ready(Time.get_ticks_msec()) and stance.swing(Time.get_ticks_msec()):
		struck.emit(-1)


## #234: lê o `pose.combat` (de qualquer resposta com pose): recarga, guarda, alcance e golpes recebidos novos.
func note_combat(pose: Dictionary) -> void:
	for event in combat.note_pose(pose, Time.get_ticks_msec()):
		incoming.emit(String(event.outcome), int(event.damage), int(event.by))
		_foes[int(event.by)] = Time.get_ticks_msec()
		stance.fight(Time.get_ticks_msec())
		note_fight()
		if event.outcome == "Hit":
			_body_clock = BODY_EVERY # a saúde mudou: a barra lê já
	_sync_guard()


## #929: o motor disse que o corpo está lutando: a interface se recolhe (`fight_focus.gd`).
func note_fight() -> void:
	if frame != null and is_active:
		frame.focus.note()


## A guarda que vale agora no corpo ("" quando a janela do motor acabou); avisa o app só quando muda.
func _sync_guard() -> void:
	var now := combat.guard if combat.guarding(Time.get_ticks_msec()) else ("Stance" if stance.armed else "")
	if now != _guard_shown:
		_guard_shown = now
		guard_changed.emit(now)
	if frame != null:
		frame.set_combat(combat.strike_wait_ms(Time.get_ticks_msec()), now, combat.guard_wait_ms(Time.get_ticks_msec()))


## #1361: quem está nesta briga: os que o corpo golpeou e os que o golpearam. Aliado, criança e quem só passa ficam de fora.
var _foes := {} ## id -> ms do último golpe entre os dois
var guard_told := false ## a dica de guarda + clique já apareceu


func fights_with(id: int) -> bool:
	return Time.get_ticks_msec() - int(_foes.get(id, -CombatView.FIGHT_MS)) < CombatView.FIGHT_MS


## #1446: está numa briga agora, com quem for.
func fighting() -> bool:
	return _foes.keys().any(fights_with)


## #1361: clicar numa pessoa golpeia? Com a guarda erguida, sempre; sem ela, só quem está na briga. Correr nunca vira golpe.
func click_strikes(id: int) -> bool:
	return is_active and rpg and not body_keys_off() and id != npc_id and (_block_held or stance.armed or fights_with(id))


## #1446: a guarda está erguida (segurada) agora.
func guard_up() -> bool:
	return _block_held


const HAND_KINDS := [PASSAGE_KIND, RIFT_KIND] ## as ofertas do motor que são do objeto nas mãos, não do que está em volta


## #1446: "tem certeza?" do que mexe no mundo e não se desfaz (`grave`): não fazer vem primeiro, para um toque distraído não valer.
static func sure_entries(entry: Dictionary) -> Array:
	var yes := entry.duplicate()
	yes.erase("grave")
	yes["text"] = "Sim: %s" % entry.text
	return [{"text": "Não fazer", "kind": "", "id": -1, "verb": "leave_it", "resource": -1}, yes]


## #1446: usa o que o corpo leva nas mãos, se o motor disse, na última leitura do alcance, que ele serve para algo agora. Verdadeiro = havia o que usar.
## O que mexe no mundo e não se desfaz (`grave`) não sai de um clique solto: só com `chosen` (a coisa foi escolhida para usar), e pergunta antes.
func use_in_hand(chosen := false) -> bool:
	if not is_active or body_asleep:
		return false
	var entries := menu_entries(_hint_from.filter(func(offer): return String(offer.get("kind", "")) in HAND_KINDS), resource_name_of)
	if not chosen:
		entries = entries.filter(func(entry): return not entry.get("grave", false))
	if entries.is_empty():
		return false
	interact(entries[0])
	return true


func _raise_guard() -> void:
	_block_held = true
	_guard_spent = false
	if combat.guard_ready(Time.get_ticks_msec()): # #1446: senão o `_hold_guard` a ergue assim que o motor deixa
		block()
	if not guard_told and (settings == null or int(settings.lessons.get("strike", 0)) == 0):
		guard_told = true
		warning.emit("Guarda erguida: clique numa pessoa para golpear.")


## #234: bloquear (botão direito, segure: o motor decide a janela e a recarga; recusa mostra o motivo dele.
func block() -> void:
	await _defend("block")


## #234: esquivar.
func dodge() -> void:
	await _defend("dodge")


func _defend(kind: String) -> void:
	if not is_active or _guard_busy:
		return
	_guard_busy = true
	var response: Dictionary
	var held := kind == "block" and _block_held # #1446
	if kind == "block": # #250: cada chamada com o seu await (um `await (a() if x else b())` chama a corrotina sem await e a engine acusa o erro)
		response = await api.player_block(player_id, true if held else null)
	else:
		response = await api.player_dodge(player_id)
	_guard_busy = false
	if not is_active:
		return
	if response.ok and response.body is Dictionary:
		var body: Dictionary = response.body
		note_combat(body.get("pose", body) if body.get("pose", body) is Dictionary else body)
		if held:
			_guard_renew_at = Time.get_ticks_msec() + maxi(GUARD_RETRY_MS, int(combat.guard_left_ms(Time.get_ticks_msec()) / 2.0 / maxf(1.0, _time_scale())))
			if _guard_up:
				return # só renovou: o corpo já está de guarda
			_guard_up = true
		defended.emit("Block" if kind == "block" else "Dodge")
		note_fight()
	elif response.status == 404:
		_lost_control()
	else:
		if held and response.status == 409 and "recupera" in str(response.body):
			combat.guard_wait(Time.get_ticks_msec(), GUARD_RETRY_MS) # a recarga acaba já: o botão segue apertado, ela sobe sozinha
			return
		if held:
			_guard_spent = true # o corpo não a sustenta (ou o motor não deixa): ela cai, e quem joga aperta de novo
		refused.emit()
		warning.emit(CombatView.refusal_text(response.status, response.body, "A defesa não saiu"))


## #234: teclas e botões de combate; devolve se tratou o evento. Botão direito (ou a tecla das Opções) segura a guarda; a esquiva tem uma tecla só, e
## os dois toques numa direção só valem para quem os liga nas Opções (#1308: andando, davam esquiva sem querer).
func combat_input(event: InputEvent) -> bool:
	if not is_active or not rpg or body_keys_off() or event.is_echo():
		return false
	if event is InputEventMouseButton and event.button_index == MOUSE_BUTTON_RIGHT or PlayPrefs.is_key(event, "block"):
		if event.is_pressed():
			_raise_guard()
		else:
			_block_held = false
		return true
	if PlayPrefs.down(event, "dodge"):
		dodge()
		return true
	if PlayPrefs.down(event, "stance"):
		stance.toggle()
		return true
	if PlayPrefs.tap_dodge and event is InputEventKey and event.pressed and PlayPrefs.step_keys().has(event.keycode):
		var now := Time.get_ticks_msec()
		if event.keycode == _tap_key and now - _tap_at <= DOUBLE_TAP_MS:
			_tap_key = -1
			dodge() # duplo toque na mesma direção
		else:
			_tap_key = event.keycode
			_tap_at = now
	return false # o passo segue pelo `_process` (o toque não é consumido)


func _reset_combat() -> void:
	combat.reset()
	_foes.clear()
	run = RunIntent.new()
	pad = PadPlay.new()
	_block_held = false
	_guard_up = false
	stance.drop()
	_tap_key = -1
	if _guard_shown != "":
		_guard_shown = ""
		guard_changed.emit("")
	if frame != null:
		frame.set_combat(0, "", 0)
		frame.focus.reset()


## #1446: segurando, a guarda fica de pé sem buraco: o motor a mantém, e o cliente só lhe diz de tempos em tempos que o botão segue apertado. Soltou, baixa na hora.
func _hold_guard() -> void:
	stance.tick(Time.get_ticks_msec(), body_keys_off() or body_asleep or busy.active())
	_sync_guard()
	if _guard_up and (_guard_spent or not _block_held) and not _guard_busy:
		_lower_guard()
	if body_keys_off(): # #924: a guarda não se renova; solta com a janela aberta (que come o aviso da tecla), não volta ao fechar
		_guard_renew_at = 0 # #1446: fechou a janela com o botão ainda apertado: renova já
		_block_held = _block_held and (PlayPrefs.held("block") or Input.is_mouse_button_pressed(MOUSE_BUTTON_RIGHT) or pad.guards)
		return
	if _block_held and not _guard_spent and not _guard_busy and combat.guard_ready(Time.get_ticks_msec()) and (not _guard_up or Time.get_ticks_msec() >= _guard_renew_at):
		block()


func _lower_guard() -> void:
	_guard_up = false
	_guard_busy = true
	var response: Dictionary = await api.player_block(player_id, false)
	_guard_busy = false
	if is_active and response.ok and response.body is Dictionary:
		note_combat(response.body.get("pose", response.body) if response.body.get("pose", response.body) is Dictionary else response.body)


func logout() -> void:
	if (not is_active and not stale_session) or _busy:
		return
	_busy = true
	var response: Dictionary = await api.player_logout(player_id)
	_busy = false
	if stale_session and not is_active:
		if response.ok or response.status == 404:
			stale_session = false
			logout_button.text = "Sair do personagem"
			_set_actions_enabled(true)
			visible = false
			warning.emit("Personagem anterior liberado. Pode encarnar de novo.")
		else:
			warning.emit("Não foi possível sair do personagem anterior (erro %d)." % response.status)
		return
	if response.ok and response.body is Dictionary:
		var away := bool(response.body.get("away", false))
		_lost(logout_text(npc_name, response.body, body_sex_now()))
		if away: # #63: o personagem próprio espera o jogador fora do mundo; o botão o traz de volta
			away_body = {"id": npc_id, "name": npc_name}
			own_character = away_body.duplicate()
			_sync_return()
			_sync_observer()
	elif response.status == 404:
		_lost_control()
	else:
		warning.emit("Não foi possível sair (erro %d)." % response.status)


## #1442: o servidor diz qual é o personagem de quem joga neste mundo ({} = nenhum).
func note_own(own: Dictionary) -> void:
	own_character = {"id": int(own.npcId), "name": String(own.get("name", ""))} if own.has("npcId") else {}
	if is_active and int(own_character.get("id", -1)) == npc_id:
		own_body = true
		_sync_switch()
	_sync_return()


## #1442: a quem o jogador pode voltar agora: o personagem próprio enquanto não está nele, ou o corpo que o servidor soltou ao reiniciar.
func way_back() -> Dictionary:
	if not is_active and not away_body.is_empty():
		return away_body
	return {} if is_active and int(own_character.get("id", -1)) == npc_id else own_character


func _sync_return() -> void:
	var back := way_back()
	return_button.visible = not back.is_empty()
	return_button.text = "Voltar como %s" % String(back.get("name", ""))
	if frame != null and frame.has_method("set_way_back"):
		frame.set_way_back(String(back.get("name", "")))


## «Voltar como»: quem possui outra pessoa sai dela antes.
func go_back() -> void:
	var back := way_back()
	if back.is_empty() or _busy:
		return
	if is_active:
		await logout()
	if not is_active:
		return_requested.emit(int(back.id))


## #63 (AD-366): o personagem próprio voltou ao mundo: o botão de volta some e o painel diz o que mudou enquanto ele esteve fora.
func _came_back(report: Dictionary) -> void:
	away_body = {}
	_sync_return()
	last_return = report
	if frame != null and frame.get("return_panel") != null:
		frame.return_panel.open(report, days_per_year)
	came_back.emit(report)


## #63: o texto da saída pelo que o motor fez com o corpo: o personagem próprio sai do mundo (o tempo para para ele); a pessoa possuída
## retoma a própria vida, ou fica atordoada até a vontade voltar; fora do subsistema, o desaparecimento de antes.
## #593: no gênero de quem sai (`sex`, da ficha do motor); sem número interno (o "tick" de antes).
static func logout_text(name: String, body: Dictionary, sex: Variant = null) -> String:
	if bool(body.get("away", false)):
		var p := GenderText.pick(sex, "ele", "ela")
		return "%s saiu do mundo. Para %s o tempo parou; para os outros, %s sumiu: quem gosta d%s vai dar falta e procurar. Volte quando quiser: %s reaparece onde estava." % [name, p, p, p, p]
	if body.get("disappearedAtMs", body.get("disappearedAtTick")) == null:
		if bool(body.get("dazed", false)):
			return "Você saiu. %s fica %s, sem rumo, até a própria vontade voltar." % [name, GenderText.pick(sex, "atordoado", "atordoada")]
		return "Você saiu. %s volta à rotina, em casa e no trabalho." % name # #246 (AD-237): sair não faz sumir
	return "%s desapareceu do mundo. Não %s: o mundo seguiu." % [name, GenderText.pick(sex, "ficou congelado", "ficou congelada")]


## O servidor lembra deste `playerId` num NPC (o cliente reiniciou sem sair): oferece só "Sair do personagem anterior".
func _offer_release() -> void:
	stale_session = true
	visible = true
	_title.text = "Sessão anterior ativa"
	logout_button.text = "Sair do personagem anterior"
	_set_actions_enabled(false)
	_set_status("Este jogador ainda controla outro NPC no servidor. Saia dele para encarnar de novo.")


func _set_actions_enabled(enabled: bool) -> void:
	for name in action_buttons:
		action_buttons[name].disabled = not enabled
	for id in power_buttons:
		power_buttons[id].disabled = not enabled
	auto_button.disabled = not enabled


var can_resume: Callable = func() -> bool: return false ## #942: o app liga: quem joga tem o relógio (o jogo local)?
var resume_world: Callable = func() -> void: pass ## #942: o app liga: solta a pausa do admin
var _pause_why := ""


## O que faz o tempo andar mais (+1) ou menos (-1): as teclas F no teclado, o direcional no controle.
static func time_key(way: int) -> String:
	return PlayPrefs.label("time_up" if way > 0 else "time_down") if PlayPrefs.on_pad else TimeRuler.key_text(1)


## #942: só para quem tem o relógio (`can_resume`).
static func resume_note() -> String:
	return "Aperte %s para o tempo voltar a correr." % time_key(1)


func unpause() -> void:
	await resume_world.call()
	if is_active and speed_now() == 0: # o jogador também tinha pausado: um toque só solta as duas
		set_speed(base_speed())


## `why`: quem pausou e por quê (a pausa do admin, ADR-0015); vazio diz só que o mundo parou.
func set_paused(value: bool, why: String = "") -> void:
	if value != paused:
		_walk_refused = value
	paused = value
	_pause_why = why if value else ""
	_pause.text = PAUSED_NOTE if why == "" else "%s. Suas ações só andam quando o tempo voltar." % why.trim_suffix(".")
	if can_resume.call():
		_pause.text += " " + resume_note()
	_pause.visible = value and is_active
	if frame != null and frame.has_method("set_admin_paused"):
		frame.set_admin_paused(value) # #634: a pausa do admin vence a faixa de janela e acende a pausa na régua
	sync_clock()


func action_text(action: String) -> String:
	if action.begins_with("UsePower:") and power_buttons.has(action.substr(9)):
		return power_buttons[action.substr(9)].text
	return action_buttons[action].text if action_buttons.has(action) else action


var fell := false ## #1361: a última perda foi do corpo (a morte, ou o motor o tirou do jogador), e não a saída por vontade


## #1450: o guia é de um corpo; aberto depois da troca, dizia o nome do outro e segurava o tempo do novo.
func _close_guide() -> void:
	if frame != null and frame.guide != null:
		frame.guide.close()


func _lost(text: String, by_body := false) -> void:
	is_active = false
	_close_guide()
	fell = by_body
	Registry.unnamed.clear() # #209: sem corpo, os nomes voltam a ser os do mundo
	_drop_stale_balloons([])
	_reset_combat()
	set_rpg(false)
	apply_time({})
	current_action = ""
	set_powers([])
	_pause.visible = false
	_title.text = "Sem personagem"
	_sync_return()
	_sync_switch() # sem corpo não há para quem trocar ("Trocar para Rafael (G)" ficava no aviso)
	released.emit() # o app volta à isométrica (a própria saída não recolhe o aviso que vem a seguir)
	notice_closed = false # #633: a saída abre o aviso por NOTICE_SECONDS; depois ele recolhe (a cena muda, outra janela, o ×)
	_notice_until_ms = Time.get_ticks_msec() + int(notice_seconds * 1000.0)
	_set_status(text)


func _sync_buttons() -> void:
	for name in action_buttons:
		action_buttons[name].set_pressed_no_signal(name == current_action)
	for id in power_buttons:
		power_buttons[id].set_pressed_no_signal("UsePower:" + id == current_action)
	_pause.visible = paused and is_active


## Playtest 10: o motivo do despertar fica no motor para sempre; o aviso na tela não (ficava "Chegou a hora marcada." 8 h de mundo depois). Sai na leitura do tempo seguinte ao prazo.
var wake_status_seconds := 8.0
var _wake_status_until_ms := 0


func _set_status_for_a_while(text: String) -> void:
	_set_status(text)
	_wake_status_until_ms = Time.get_ticks_msec() + int(wake_status_seconds * 1000.0)


func _set_status(text: String, time_note: bool = false) -> void:
	status_text = text
	_status.text = text
	_time_note = time_note and text != ""
	sync_clock() # AD-197p: sem linha vazia no HUD compacto; #634: o aviso do pulo só aparece com o tempo pulando


func _incarnate_error(response: Dictionary) -> String:
	var error := String(response.body.get("error", "")) if response.body is Dictionary else ""
	match response.status:
		404:
			return "Este NPC morreu ou não existe: não dá para encarná-lo."
		409:
			if "outro NPC" in error:
				return "Você já controla outro NPC."
			if "pausa" in error or paused:
				return "O mundo está pausado: aperte ▶ na barra do topo para o tempo correr e encarne de novo."
			if "controlador" in error:
				return "Este NPC já é controlado por outro jogador."
			return BodyBusy.strip_command(error) if error != "" else "O motor recusou a posse." # #599
	return "Não foi possível encarnar (erro %d)." % response.status
