extends Control
## Primeiros passos dentro do mundo: na primeira vez, 6 dicas curtas, uma por vez, presas perto da parte da tela de que
## falam (Enter: próxima · Esc: pular todas). Ficam lembradas nas preferências locais; a Ajuda («?») reabre. Também
## guarda o painel de Ajuda com todos os atalhos.

signal finished()

const Kit := preload("res://Scenes/menu/menu_kit.gd")

## Cada dica: texto e de qual controle do App ela fala ("" = meio da tela).
const TIPS: Array[Dictionary] = [
	{"text": "Arraste com o botão direito do mouse para andar pelo mundo ({move} também). A rodinha aproxima e afasta, e {watch_rotate} gira.", "anchor": ""},
	{"text": "Clique numa pessoa para saber quem ela é: nome, família e o que está fazendo agora.", "anchor": "inspector"},
	{"text": "{watch_act} faz a ação principal da ficha; segurando, mostra todas. {watch_follow} segue a pessoa com a câmera.", "anchor": "inspector"},
	{"text": "Aqui fica o tempo: pausar e acelerar.", "anchor": "clock_panel"},
	{"text": "{watch_next} leva ao próximo acontecimento. Segure para só assistir o mundo acontecer.", "anchor": "minimap"},
	{"text": "{watch_window} abre o mundo (pessoas, histórias, cidade e tempo) e {watch_layers}, as camadas do mapa. Tudo está também neste botão.", "anchor": "menu_button"},
]
## #222: com um personagem, a ajuda mostra os comandos do jogo (o resto é do observador).
const PLAYER_SHORTCUTS: Array[Array] = [
	["Andar e olhar", "{move} · {look}"],
	["Correr · pular ou parar a ação", "{run} · {jump}"],
	["Velocidade do tempo (só com um jogador no mundo)", ""], # #436: montada das velocidades que o motor declara (speed_cell)
	["O que está na sua frente · tudo o que dá para fazer", "{interact} · segure {interact}"],
	["Usar o que está na mão: o poder, a comida, o que serve para algo agora", "{click}"],
	["Barra de atalhos: escolher · arrumar", "{slots} · {person_menu}, na mochila"],
	["Você: mochila, metas, carreira, vida e ficha", "{person_menu}"], # #1189
	["Câmera de perto ou de longe · outro ombro", "{camera} · segure {camera}"],
	["Aproximar e afastar · soltar o cursor", "{zoom} · {cursor}"],
	["Esforço da corrida por poder", "{run} + roda do mouse"],
	["Mapa", "{map}"],
	["Celular", "{phone}", "phone"],
	["Construir e mobiliar a sua casa", "{buy}, dentro dela"],
	["Viajar no tempo · ver as linhas do tempo", "{person_menu} e escolha Viajar no tempo · Esc e Linhas do tempo", "lines"],
	["Guarda · golpe · esquiva", "{block} · {strike} · {dodge}"],
	["Poder na mão: usar · os que agem segurando", "{click} · segure o {click}", "powers"], # só quem tem
	["Roda dos poderes", "{power}", "powers"],
	["Concentrar", "segure {charge}", "charge"],
	["Voar: decolar · subir · descer até pousar", "dois toques em {jump} · segure {jump} · segure {descend}", "fly"],
	["Pausa e opções · esta ajuda", "Esc · {help}"],
]
## #238: "O que dá para fazer": os tipos de oferta que o motor tem (`/reach`), onde cada um acontece e a tecla. A oferta só aparece
## com o corpo ao lado do alvo; esta lista diz o que procurar e onde.
const PLAYER_ACTIONS: Array[Array] = [
	["Conversar", "perto de alguém: {interact}, ou segure {interact} e escolha Conversar"],
	["Comer e guardar", "na despensa de casa: {interact} (pegar), {interact} de novo com a carga (guardar)"],
	["Dormir", "na cama de casa: {interact} e escolha Dormir"],
	["Comprar e vender", "junto à banca de uma oficina: {interact} e o número da opção"],
	["Trabalhar", "no posto do seu emprego (oficina ou lavoura): segure {interact} e escolha Trabalhar"],
	["Beber e encher o cântaro", "colado na água (rio, lago, fonte): {interact}"],
	["Cortar madeira", "junto de uma árvore, fora da cidade: segure {interact} e escolha Cortar madeira"],
	["Catar lenha", "no mesmo lugar: a lenha guardada na despensa mantém o fogo de casa aceso no frio"],
	["Comprar móveis e mudar as paredes", "dentro de casa: segure {interact} e escolha"],
	["Usar a mobília", "dentro da sua casa ou do seu posto, junto ao objeto: {interact}"],
	["Entrar, sair e subir", "na porta ou na escada do prédio: {interact}"],
	["Recolher espólio", "onde alguém deixou coisas no chão: {interact}"],
	["Furtar", "banca ou casa alheia: segure {interact} e escolha Furtar (tem consequência)"],
	["Entrar na mente", "{person_menu}, no alto da janela (só com posse plena): fale com a pessoa presa e leia o que ela pensa das suas ordens", "mind"],
	["Bater e se defender", "{block} é a guarda; com ela, clique na pessoa; na briga, só o clique; {dodge} esquiva"],
	["Tela na luta", "a interface se recolhe sozinha e volta depois; {person_menu} mostra tudo (Opções > Geral desliga)"], # #929
]
var spectator_grid: GridContainer
var player_grid: GridContainer
var actions_grid: GridContainer
var _actions_button: Button
var _showing_actions := false
var _guide_button: Button
var _title_label: Label
var speed_cell: Label ## #436: a linha das velocidades da ajuda: vem de `speeds` do tempo do jogador, nunca fixa
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd") ## #574: a ajuda diz as teclas trocadas nas Opções
const SPEED_ROW := 2 ## a linha "Velocidade do tempo" em PLAYER_SHORTCUTS
const WATCH_SPEED_ROW := 10 ## a linha "Tempo" em SHORTCUTS
var watch_speed_cell: Label
const SHORTCUTS: Array[Array] = [
	["Andar pelo mundo", "arraste com o botão direito · {move} ou setas"],
	["Aproximar e afastar", "roda do mouse"],
	["Girar a vista", "{watch_rotate} · arraste com a roda apertada"],
	["Ver quem é, ou o que é", "clique (de novo no mesmo ponto: o que está atrás)"],
	["Entrar num prédio · trocar o andar", "duplo clique · {watch_floor} + roda do mouse"],
	["Ação principal da ficha · todas", "{watch_act} · segure {watch_act}"],
	["Seguir quem está na ficha (no espaço: voltar)", "{watch_follow}"],
	["Próximo acontecimento · só assistir", "{watch_next} · segure {watch_next}"],
	["Camadas: por dentro, planta, passos, minimapa, chão", "{watch_layers}"],
	["Mundo: pessoas, histórias, cidade e tempo", "{watch_window}"],
	["Tempo", ""], # #1466: montada dos degraus que o motor declara (watch_speed_cell)
	["Linhas do tempo (quem criou o mundo troca de linha)", "Esc e escolha Linhas do tempo", "lines"],
	["Fechar, e o menu · esta ajuda", "Esc · {help}"],
]

var app
var settings
var index := -1 ## dica aberta (-1: nenhuma)
var bubble: PanelContainer
var bubble_text: Label
var counter: Label
var next_button: Button
var help: Control


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	bubble = PanelContainer.new()
	bubble.visible = false
	bubble.custom_minimum_size.x = 380
	add_child(bubble)
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 8)
	bubble.add_child(box)
	counter = Kit.text("", box, 13, Kit.GOLD)
	counter.autowrap_mode = TextServer.AUTOWRAP_OFF
	bubble_text = Kit.text("", box, 17, Color.WHITE)
	bubble_text.custom_minimum_size.x = 360
	var row := Kit.row(box)
	Kit.button("Pular dicas", row, finish)
	next_button = Kit.button("Próxima ▶", row, next_tip)
	help = _build_help()


## Dicas da primeira vez: só se ainda não foram vistas (ou se `force`).
func start(force: bool = false) -> void:
	if not force and settings != null and settings.tips_done:
		return
	index = -1
	help.visible = false
	next_tip()


func active() -> bool:
	return index >= 0


func next_tip() -> void:
	index += 1
	if index >= TIPS.size():
		finish()
		return
	var tip: Dictionary = TIPS[index]
	counter.text = "Dica %d de %d" % [index + 1, TIPS.size()]
	bubble_text.text = PlayPrefs.fill(tip.text)
	next_button.text = "Entendi ✔" if index == TIPS.size() - 1 else "Próxima ▶"
	bubble.visible = true
	bubble_text.size = Vector2(360, 0) # texto quebrado: a altura mínima depende da largura já valer
	bubble.size = Vector2.ZERO
	bubble.reset_size()
	_place(String(tip.anchor))
	next_button.grab_focus()
	_reflow.call_deferred(String(tip.anchor))


func _reflow(anchor: String) -> void:
	if not active():
		return
	bubble.size = Vector2.ZERO
	bubble.reset_size()
	_place(anchor)


## Põe a dica ao lado do controle de que fala, sem sair da tela (vale em qualquer resolução).
func _place(anchor: String) -> void:
	var view := get_viewport_rect().size if is_inside_tree() else Vector2(1600, 900)
	var box_size := bubble.get_combined_minimum_size()
	var at := (view - box_size) / 2.0
	var target: Control = app.get(anchor) if app != null and anchor != "" and anchor in app else null
	if target != null and target.is_visible_in_tree():
		var rect := target.get_global_rect()
		at = Vector2(rect.position.x - box_size.x - 16, rect.position.y)
		if at.x < 8:
			at = Vector2(rect.position.x, rect.end.y + 12)
		if at.y + box_size.y > view.y - 8:
			at.y = rect.position.y - box_size.y - 12
	bubble.position = Vector2(clampf(at.x, 8, maxf(view.x - box_size.x - 8, 8)), clampf(at.y, 8, maxf(view.y - box_size.y - 8, 8)))


func finish() -> void:
	index = -1
	bubble.visible = false
	if settings != null:
		settings.tips_done = true
		settings.save()
	finished.emit()


func _build_help() -> Control:
	var layer := Control.new()
	layer.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	layer.visible = false
	add_child(layer)
	var dim := ColorRect.new() # #222: fundo escuro: nada da cena vaza por trás do texto
	dim.color = Color(0.02, 0.03, 0.06, 0.82)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	layer.add_child(dim)
	var box := Kit.screen(layer, 640)
	_title_label = Kit.title("Ajuda e atalhos", 30, box, Kit.GOLD)
	spectator_grid = _shortcut_grid(box, SHORTCUTS)
	player_grid = _shortcut_grid(box, PLAYER_SHORTCUTS)
	watch_speed_cell = spectator_grid.get_child(WATCH_SPEED_ROW * 2 + 1)
	speed_cell = player_grid.get_child(SPEED_ROW * 2 + 1)
	actions_grid = _shortcut_grid(box, PLAYER_ACTIONS)
	actions_grid.visible = false
	var row := Kit.row(box)
	row.alignment = BoxContainer.ALIGNMENT_CENTER
	_actions_button = Kit.button("O que dá para fazer", row, toggle_actions)
	_actions_button.visible = false
	Kit.button("Rever o guia", row, review_guide).visible = false
	_guide_button = row.get_child(row.get_child_count() - 1)
	Kit.button("Ver as dicas de novo", row, func(): start(true))
	Kit.button("Fechar", row, close_help)
	return layer


func _shortcut_grid(box: Control, rows: Array) -> GridContainer:
	var grid := GridContainer.new()
	grid.columns = 2
	grid.add_theme_constant_override("h_separation", 24)
	grid.add_theme_constant_override("v_separation", 6)
	box.add_child(grid)
	for entry in rows:
		for i in 2:
			var cell := Kit.text(entry[i], grid, 16, Color.WHITE if i == 0 else Kit.SOFT)
			cell.autowrap_mode = TextServer.AUTOWRAP_OFF
	return grid


func toggle_help() -> void:
	if help.visible:
		close_help()
	else:
		open_help()


func open_help() -> void:
	bubble.visible = false
	index = -1
	help.visible = true
	var playing: bool = app != null and bool(app.get("player_mode"))
	_showing_actions = false
	refresh_speeds()
	refresh_keys()
	_show_player_page()
	spectator_grid.visible = not playing
	_actions_button.visible = playing
	_guide_button.visible = playing
	help.mouse_filter = Control.MOUSE_FILTER_STOP
	Kit.fade_in(help)
	var first := Kit.first_focusable(help)
	if first != null:
		first.grab_focus()


## #436: as velocidades da ajuda são as do motor (`speeds` do tempo do jogador, o mesmo dado dos botões do canto).
func refresh_speeds() -> void:
	var hud = app.get("player_hud") if app != null else null
	var view: Dictionary = hud.time_view if hud != null and hud.get("time_view") is Dictionary else {}
	speed_cell.text = PlayerFrame.speed_keys_text(view)
	var clock = app.get("clock_panel") if app != null else null
	watch_speed_cell.text = PlayerFrame.speed_keys_text(clock.status if clock != null else {}) + "\n0 a 9: o mesmo, até o 9º degrau"


## #574, #1308: cada linha com as teclas de agora, do teclado ou do controle; a de poder, só para o corpo que o tem.
func refresh_keys() -> void:
	var hud = app.get("player_hud") if app != null else null
	var play = hud.get("power_play") if hud != null else null
	var has := {"powers": play != null and not play.view.entries.is_empty(), "charge": play != null and play.view.charges,
		"fly": play != null and play.can_fly(), "mind": hud == null or not hud.own_body, # #1442
		"phone": app != null and app.get("phone_button") != null and app.phone_button.phone.exists,
		"lines": app != null and app.get("multiverse") != null and app.multiverse.offered}
	for pair in [[spectator_grid, SHORTCUTS], [player_grid, PLAYER_SHORTCUTS], [actions_grid, PLAYER_ACTIONS]]:
		for row in pair[1].size():
			var line: Array = pair[1][row]
			if line[1] != "":
				(pair[0].get_child(row * 2 + 1) as Label).text = PlayPrefs.fill(line[1])
			for side in 2:
				pair[0].get_child(row * 2 + side).visible = line.size() < 3 or has[line[2]]


## #238: alterna entre os atalhos e a lista "O que dá para fazer" (só no modo jogador).
func toggle_actions() -> void:
	_showing_actions = not _showing_actions
	_show_player_page()


func _show_player_page() -> void:
	var playing: bool = app != null and bool(app.get("player_mode"))
	player_grid.visible = playing and not _showing_actions
	actions_grid.visible = playing and _showing_actions
	_title_label.text = ("O que dá para fazer" if _showing_actions else "Como jogar") if playing else "Ajuda e atalhos"
	if _actions_button != null:
		_actions_button.text = "Ver os atalhos" if _showing_actions else "O que dá para fazer"


## #238: reabre o guia da primeira posse (a ajuda fecha para ele aparecer).
func review_guide() -> void:
	close_help()
	if app != null and app.get("player_hud") != null:
		app.player_hud.show_guide()


func close_help() -> void:
	help.visible = false


## Esc pula as dicas ou fecha a ajuda; Enter passa para a próxima dica.
func handle_escape() -> bool:
	if help.visible:
		close_help()
		return true
	if active():
		finish()
		return true
	return false
