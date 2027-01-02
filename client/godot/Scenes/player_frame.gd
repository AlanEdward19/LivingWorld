extends Control
## #222: a moldura de jogo do modo jogador (3ª/1ª pessoa), no padrão de RPG: o cartão do corpo no canto de baixo (nome, o que faz,
## saúde, fome, sede e sono, como o motor diz), a hora no topo, a dica do que o E alcança sob a mira, a faixa de teclas no rodapé e
## o menu do E (numerado, 1–9 escolhe, Esc fecha). Só desenha: o que vale e o que acontece é do motor (via player_hud).

signal chosen(entry: Dictionary)
signal go_now_requested() ## #267: "Ir agora" (o turno pode começar)
signal skip_requested() ## #267: "Pular para a volta do turno" (salto de tempo, só sozinho)
signal speed_chosen(speed: int) ## #260: o jogador pediu pausa (0), 1×, 2× ou 3× (botão ou tecla F); o motor valida
signal device_changed() ## #1308: teclado ou controle: o último usado mudou
signal f6_pressed() ## #1452: abria as linhas do tempo e agora é do tempo
signal blocked_changed() ## #634: uma janela abriu ou fechou: o estado do relógio pode ter mudado (o HUD reavalia o aviso do pulo)

const BARS := [["health", "Saúde", Color("5fb36b")], ["hunger", "Fome", Color("e0a43a")], ["thirst", "Sede", Color("4aa3df")],
	["sleep", "Sono", Color("9b7fd1")]]
## #1308: a faixa de teclas: no máximo HINTS_MAX, só do que serve agora, cada uma [ação, o que ela faz]. A ordem é a da importância: o que se
## aprende sai e dá lugar à seguinte.
const HINTS_MAX := 4
const HINTS_WALK: Array[Array] = [["move", "andar"], ["interact", "interagir (segure: mais)"], ["person_menu", "você"],
	["run", "correr"], ["jump", "pular"], ["stance", "posição de combate"], ["slots", "escolher na barra"], ["use", "usar"], ["camera", "câmera"], ["zoom", "zoom"], ["help", "ajuda"]]
const HINTS_HOME: Array[Array] = [["move", "andar"], ["interact", "interagir"], ["interact_hold", "mais, comprar e paredes"], ["person_menu", "você"],
	["camera", "câmera"], ["help", "ajuda"]]
const HINTS_GUEST: Array[Array] = [["move", "andar"], ["interact", "interagir (segure: mais)"], ["person_menu", "você"], ["camera", "câmera"], ["help", "ajuda"]] ## na casa dos outros não se compra
const HINTS_FIGHT: Array[Array] = [["block", "bloquear"], ["strike", "golpe"], ["stance", "posição de combate"], ["dodge", "esquivar"], ["move", "andar"]]
const HINTS_FLY: Array[Array] = [["move", "andar"], ["jump", "subir"], ["descend", "descer"], ["help", "ajuda"]]
const HINTS_BUSY: Array[Array] = [["jump", "parar"], ["person_menu", "você"], ["camera", "câmera"], ["help", "ajuda"]]
const HINTS_OF := {"": HINTS_WALK, "home": HINTS_HOME, "guest": HINTS_GUEST, "fight": HINTS_FIGHT, "fly": HINTS_FLY, "busy": HINTS_BUSY}
const GoalsPanel := preload("res://Scenes/goals_panel.gd")
const KeyLessons := preload("res://Scenes/key_lessons.gd") ## #1189
const CareerPanel := preload("res://Scenes/career_panel.gd") ## #263: emprego, desempenho, contas e vagas (tecla O)
const NeedIcon := preload("res://Scenes/need_icon.gd")
const PackView := preload("res://Scenes/pack_view.gd") ## #456: a mochila de verdade (recipiente, capacidade, conteúdos)
const NpcActor := preload("res://Scenes/npc_actor.gd") ## #274: o HUD publica o que cobre (`hud_rects`)
const ClockState := preload("res://Scenes/clock_state.gd") ## #634: um estado do relógio só (faixa de pausa e degrau aceso)
const DEFAULT_SPEEDS := [1, 2, 3] ## #260: sem lista do motor (cenário antigo): 1×, 2×, 3× como no The Sims; #261: a lista é do cenário (`speeds`), com 0 = pausa
const TimeRuler := preload("res://Scenes/time_ruler.gd") ## #535: a mesma régua do observador (rótulos, teclas e o pulo "Pular")
const NO_KEY := -100 ## #535: a tecla sem degrau (o −1 é o pulo)
const BAR_WIDTH := 112.0 ## #260: a barra encolhe para caber o ícone, o número e a seta de tendência na mesma linha
const PULSE_HZ := 1.4 ## a necessidade mais urgente pulsa (ciclos por segundo)
const HotbarView := preload("res://Scenes/hotbar_view.gd") ## #1452
const HotbarShelf := preload("res://Scenes/hotbar_shelf.gd")
const PersonWindow := preload("res://Scenes/person_window.gd")
const PlayerGuide := preload("res://Scenes/player_guide.gd")
const FightFocus := preload("res://Scenes/fight_focus.gd")
const ReturnPanel := preload("res://Scenes/return_panel.gd")
const RelationPanel := preload("res://Scenes/relation_panel.gd")
const NumText := preload("res://Scenes/num_text.gd") ## #534: vírgula decimal, ponto de milhar e plural, num lugar só
const PlayPrefs := preload("res://Scenes/play_prefs.gd") ## #574: as teclas trocadas nas Opções aparecem na faixa e na dica do E
## #574: cada dica de tecla é "<tecla> <palavra>" (o texto acima traz as padrão); trocada nas Opções, a faixa diz a nova.
## #543 (auditoria AAA): o leiaute do HUD do jogador. O cartão tem largura fixa no canto de baixo à esquerda (o texto quebra em vez de alargar
## e invadir a faixa de teclas); a faixa de teclas e os avisos moram à direita dele, embaixo; a dica do E fica logo abaixo do miolo da tela.
## O miolo (40% x 40%) é do corpo e da mira: nada do HUD fica nele.
const CARD_W := 320.0 ## px do cartão do corpo (e da barra da ação e da relação, empilhadas acima dele)
const EDGE := 16.0 ## px da borda da tela
const GAP := 8.0 ## px entre dois painéis empilhados
const HINTS_DIM_ALPHA := 0.8 ## #573: o piso do esmaecimento da faixa de teclas (texto cheio sobre o fundo escuro: >= 4,5:1 de dia e de noite)
const HINTS_BACKING := Color(0, 0, 0, 0.65) ## #573: o fundo que acompanha o alfa; o contraste não depende mais do chão da cena
const HINTS_BOTTOM := 10.0 ## px da faixa de teclas à base da tela
const MIDDLE := 0.4 ## fração da tela (largura e altura) do miolo livre, centrado
const BELOW_MIDDLE := 0.7 ## a âncora da dica do E, da recarga e da guarda: a base do miolo
const PROMPT_BAND := 60.0 ## px abaixo da base do miolo que a dica do E, a recarga e a guarda ocupam (os avisos ficam abaixo disto)
const TOAST_MIN_H := 60.0 ## px: menos altura que isto entre a dica do E e a barra não serve a um aviso de duas linhas
const TOAST_MAX_W := 640.0 ## px: o aviso mais largo quebra em linhas em vez de cruzar a tela
const TEXT_W := CARD_W - 24.0 ## px do texto dentro do cartão (as margens do painel)
const GOAL_W := 560.0 ## px da linha da meta sob o relógio (em 1280 não chega aos botões de tempo)
const COOLDOWN_MAX_MS := 2000.0 ## a barra de recarga enche em até isto
const WHEEL_MIN_RADIUS := 96.0 ## px: a roda nunca fecha mais que isto (o centro, a mira, fica limpo)
const WHEEL_AIM_CLEAR := 30.0 ## px de folga em volta da mira (centro da tela) sem botão
const WHEEL_GAP := 8.0 ## px livres entre dois botões
const WHEEL_BUTTON := Vector2(272, 34) ## #435: larga o bastante para "Comprar comida (4) · Banca" (235 px de texto + margens) sem o botão crescer sobre o vizinho
const LIST_MARGIN := 12.0 ## #435: folga da lista da roda às bordas da tela
const LIST_TITLE_H := 44.0
const MENU_BACK_ALPHA := 0.78 ## #635: o fundo da roda; o título claro fica >= 4,5:1 até sobre o céu branco
const MENU_BACK_PAD := 10.0 ## #635: folga do fundo da roda em volta do texto
const LIST_REASON_H := 54.0
const MENU_MAX := 8 ## #255: linhas por página da roda do E; passando disso a última linha é "Mais ▸" e a roda pagina (nada fica de fora)
const PEOPLE_MAX := 3 ## pessoas no menu do E (numa multidão, só as mais próximas)

var card: PanelContainer
var life: VBoxContainer ## #929: do nome ao livre-arbítrio
var fight_hint: Label ## #929: "Tab mostra tudo", só com a interface recolhida
var focus: FightFocus ## #929: recolhe a interface na luta
var name_label: Label
var action_label: Label
var mood_row: HBoxContainer ## #262: o rosto e o nome da emoção dominante ("Feliz · Tomando banho"), do motor
var mood_icon: Control
var mood_label: Label
var moments_box: VBoxContainer ## #262: os momentos com causa e tempo restante ("Bem descansado +2 · 3 h")
var _mood: Dictionary = {}
var _moments_key := ""
var purse_label: Label ## #222: dinheiro e o que leva, da ficha do motor
var career_label: Label ## #263: cargo e próximo turno (ou "no trabalho até..."), e a conta mais urgente, da ficha do motor
var career_panel: PanelContainer ## #263: a carreira por inteiro (tecla O)
var clock_label: Label
var speed_box: HBoxContainer ## #260: pausa/1×/2×/3× no canto de cima (só quando o motor deixa: sozinho no mundo)
var top_box: HBoxContainer ## #1189: os botões fixos: `speed_box` (pausa e velocidade) e o ☰ da pessoa
var pause_button: Button
var speed_button: Button ## abre a lista das velocidades (player_menu.gd)
var menu_button: Button ## abre o menu da pessoa (tecla P)
var lessons = null ## #1189: key_lessons.gd, as teclas que a pessoa já sabe; nulo = a faixa inteira sempre
var _speed_view: Dictionary = {}
var _running_speed := 1 ## a última velocidade com o tempo andando: o ▶ volta a ela
var speed_values: Array = [] ## #261: o valor que cada degrau pede ao motor (0 = pausa, depois a lista de velocidades do cenário); as teclas do tempo pegam daqui
var speed_now := 1 ## o degrau aceso (#634: com o mundo parado é a pausa, não a velocidade de antes)
var engine_speed := 1 ## #634: a velocidade que o motor diz (0 pausa; a janela aberta não a muda)
var skipping := false ## #634: o motor está pulando o tempo
var admin_paused := false ## #634: o admin pausou o mundo
var alone := true ## #634: o motor honra a pausa de janela (só para quem está sozinho no mundo); sem leitura, sim
var prompt: Label
var hints: Label
var bars: Dictionary = {} ## "health" -> ProgressBar
var menu_panel: Control ## a roda de ações: um Control no centro da tela; as fatias são Buttons em círculo
var menu_box: Control
var menu_back: Panel ## #635: o fundo único da roda (título, dica, opções e motivo): nenhum texto dela fica solto sobre a cena
var menu_viewport := Vector2.ZERO ## #435: tamanho lógico da tela para o layout da roda (0 = o da janela; os testes fixam)
var person: PanelContainer ## #1308: person_window.gd: a mochila, as metas, a carreira, a vida e a ficha numa janela só (Tab)
var queue_names: Array = [] ## #1308: a fila de ações, pelo nome, para a janela da pessoa
var inventory: PanelContainer ## #233: a mochila (tecla I ou Tab)
var inventory_box: VBoxContainer
var goal_label: Label ## #235: a meta mais urgente, numa linha discreta sob o relógio
var goals: PanelContainer ## #235: "Minha história" (e o alto da aba Vida)
var relation: PanelContainer ## #259: a relação com a pessoa sob a mira (afeição, confiança, estado, humor, último fato)
var catalog_box: VBoxContainer ## #255
var catalog_bars: Dictionary = {} ## id da necessidade do catálogo -> {bar, name}
var _rows: Dictionary = {} ## #260: id (as de sempre e as do catálogo) -> {row, bar, name, pct, icon, trend}
var _pulse_id := "" ## a necessidade mais urgente agora: a barra pulsa
var _pulse_clock := 0.0
var _builtin_urgent := ""
var need_hint: Label ## "Você está com a bexiga cheia → Vaso" (o alerta é do cenário; o objeto, do catálogo)
var turn_box: HBoxContainer ## #267: os botões do turno: "Ir agora" e "Pular para a volta do turno"
var go_now_button: Button
var skip_button: Button
var away_panel: PanelContainer ## #267: a cena de casa vazia ("Os dois estão fora — Rafael volta às 17:40") com a opção de pular
var away_label: Label
var away_skip: Button
var queue_label: Label ## #255: a fila de ações ("1 Tomar banho · 2 Assistir TV")
var _queue_size := 0
var entries: Array = []
var reason_label: Label ## #259: o motivo de a linha esmaecida não valer, sob a roda
var _all_entries: Array = [] ## a lista inteira da roda; `entries` é a página mostrada
var _page := 0
var busy_panel: PanelContainer ## #252: a troca de corpo disponível ("" = ninguém para quem trocar): uma linha discreta sob o nome.
var will_label: Label ## #268: "Livre-arbítrio: ligado" (some sem necessidade crítica no cenário)


var back_label: Label ## #1442: possuindo outra pessoa: o personagem próprio espera, e onde voltar a ele


func set_way_back(name: String) -> void:
	back_label.visible = name != ""
	back_label.text = "Voltar como %s: %s" % [name, PlayPrefs.label("person_menu")]


## #268: o motor diz se o corpo se cuida sozinho sem ordem (`career.freeWill`); nulo esconde a linha.
func set_free_will(on: Variant, own := false) -> void:
	will_label.visible = on is bool
	if on is bool:
		will_label.text = "%s: %s" % ["Cuidado automático" if own else "Livre-arbítrio", ("ligado (seu personagem se cuida sem ordem)" if own else "ligado (cuida de si sem precisar de ordem)") if on
			else ("desligado (ele espera a sua ordem)" if own else "desligado (só o que você manda)")] # #1187


## #268: a faixa de pausa: "⏸ Tempo pausado (menu aberto)" com a roda do E; "(janela aberta)" com qualquer outro popup.
static func pause_text(wheel: bool) -> String:
	return "⏸ Tempo pausado (%s)" % ("menu aberto" if wheel else "janela aberta")


## #436: a faixa de pausa mora em PAUSE_BAND_TOP, mas desce para baixo de qualquer janela aberta que a cobriria (o guia, as metas):
## nada dela vaza por trás do título de uma janela.
const PAUSE_BAND_TOP := 104.0
const PAUSE_BAND_GAP := 8.0
const TURN_TOP := 66.0


## #1435: o meio do alto da tela, de cima para baixo: os avisos, os botões do turno, os de STACK (a espera da colisão, a vida dupla e os
## pedidos de socorro), a faixa de pausa e o painel da volta. Cada um começa onde o de cima acaba. Aqui, o fim dos dois primeiros (px da tela).
const STACK: Array[String] = ["IncursionWait", "SecretView", "EmergencyView"]


func top_end() -> float:
	var end: float = toasts.bottom() if toasts != null and is_instance_valid(toasts) else 0.0
	return maxf(end, turn_box.get_global_rect().end.y) if turn_box.is_visible_in_tree() else end


## Os de STACK à vista acima de `who` (nulo: todos).
func _stacked(who: Control = null) -> Array:
	var out: Array = []
	for key in STACK if get_parent() != null else []:
		if who != null and who.name == key:
			break
		var one: Control = get_parent().get_node_or_null(key)
		if one != null and one.visible and one.size.y > 0.0:
			out.append(one)
	return out


func end_above(who: Control = null) -> float:
	var end := top_end()
	for one: Control in _stacked(who):
		end = maxf(end, one.get_global_rect().end.y)
	return end


## O painel da volta desce até caber abaixo de tudo isso, sem sair da tela.
func place_return_panel() -> void:
	var end := maxf(end_above(), pause_band.get_global_rect().end.y if pause_band.is_visible_in_tree() else 0.0)
	return_panel.offset_top = maxf(ReturnPanel.TOP, minf(end + PAUSE_BAND_GAP, size.y - EDGE - return_panel.get_combined_minimum_size().y))


func place_turn_box() -> void:
	var above: float = toasts.bottom() if toasts != null and is_instance_valid(toasts) else 0.0
	turn_box.offset_top = maxf(TURN_TOP, above + 6.0)
	turn_box.offset_bottom = turn_box.offset_top + turn_box.get_combined_minimum_size().y


func place_pause_band() -> void:
	if pause_band == null or not is_instance_valid(pause_band):
		return
	var band_size := pause_band.get_combined_minimum_size()
	var left := global_position.x + (size.x - band_size.x) / 2.0
	var top := PAUSE_BAND_TOP
	var above: Array = [turn_box] + _stacked()
	for _pass in 2: # uma janela empurra a faixa para baixo de outra: duas passadas bastam para as que existem
		for popup in above + [guide, person]:
			if popup == null or not popup.visible:
				continue
			if popup.get_global_rect().intersects(Rect2(left, top, band_size.x, band_size.y)):
				top = popup.get_global_rect().end.y + PAUSE_BAND_GAP
	pause_band.offset_top = top
	pause_band.offset_bottom = top + band_size.y


## #241: a ação em andamento (barra discreta acima do cartão do jogador)
var busy_label: Label
var busy_bar: ProgressBar
var cooldown: ProgressBar ## #234
var guard_label: Label ## #234
var pause_band: PanelContainer
var pause_label: Label
var blocked := false: ## #240: popup aberto: a dica do E some (volta ao fechar, se ainda houver alvo)
	set(value):
		blocked = value
		if pause_band != null: # #268: o mundo está pausado enquanto houver popup (hold do motor); #634: pelo estado do relógio
			show_clock()
			blocked_changed.emit()
		if focus != null:
			focus.refresh() # #929: a opção pode ter mudado no menu
		sync_prompt()
		if blocked: # #543: com um popup aberto o mundo espera: a recarga e a guarda saem do meio da tela junto com a dica do E
			cooldown.visible = false
			guard_label.visible = false
var _engine_action := ""
var _doing := "" ## #246: a ação do corpo (uso, interação) como a barra a diz; vence o "Parado" do motor no cartão
var guide: PanelContainer ## #238: o guia da primeira posse
var return_panel: PanelContainer ## #63 (AD-366): o que mudou enquanto o personagem próprio esteve fora
var _goal_body: Dictionary = {}
var _goal_where := "" ## #238: para que lado fica o passo da meta mais urgente ("a 12 m, à frente e à direita")
var _ground := "" ## #238: o chão sob o corpo e o quanto atrasa, dito pelo motor ("Chão pesado −40%")
var _ground_slow := 0
var _motion := "" ## #228: "Andando"/"Correndo" enquanto o próprio corpo se move pela previsão local; vazio: vale a ação do motor


func _init() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	visible = false
	card = PanelContainer.new()
	card.add_theme_stylebox_override("panel", _style(Color(0.05, 0.06, 0.09, 0.72), 10))
	card.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_LEFT)
	card.offset_left = EDGE
	card.offset_bottom = -EDGE # #543: a faixa de teclas mora à direita do cartão, não embaixo dele
	card.offset_top = -EDGE
	card.grow_vertical = Control.GROW_DIRECTION_BEGIN
	card.custom_minimum_size.x = CARD_W
	card.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(card)
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 4)
	card.add_child(box)
	life = VBoxContainer.new() # #929: quem é e como vai a vida, tudo num bloco que a luta recolhe
	life.add_theme_constant_override("separation", 4)
	box.add_child(life)
	name_label = _label(20, Color.WHITE)
	life.add_child(name_label)
	action_label = _wrap(_label(14, Color(1, 1, 1, 0.7)), TEXT_W)
	life.add_child(action_label)
	mood_row = HBoxContainer.new()
	mood_row.add_theme_constant_override("separation", 6)
	mood_row.visible = false
	life.add_child(mood_row)
	mood_icon = NeedIcon.new("calm", Color("9fc9a2"))
	mood_icon.set_zoom(1.4)
	mood_row.add_child(mood_icon)
	mood_label = _wrap(_label(16, Color("9fc9a2")), TEXT_W - 30.0) # #543: "Tranquila · Fome é a mais baixa (53%) · Indo: Beber água" quebra a linha em vez de alargar o cartão
	mood_label.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	mood_row.add_child(mood_label)
	moments_box = VBoxContainer.new()
	moments_box.add_theme_constant_override("separation", 1)
	moments_box.visible = false
	life.add_child(moments_box)
	purse_label = _wrap(_label(15, Color("ffe9a6")), TEXT_W)
	purse_label.visible = false
	life.add_child(purse_label)
	career_label = _label(13, Color("9ad0ff")) # #263: só a linha do emprego e da conta; o resto mora no painel da carreira (O)
	career_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	career_label.custom_minimum_size.x = TEXT_W
	career_label.visible = false
	life.add_child(career_label)
	will_label = _wrap(_label(12, Color(1, 1, 1, 0.55)), TEXT_W) # #268: o livre-arbítrio do corpo sem ordem (U liga e desliga), como no Sims
	will_label.visible = false
	life.add_child(will_label)
	back_label = _wrap(_label(13, Color("ffe9a6")), TEXT_W) # #1442
	back_label.visible = false
	life.add_child(back_label)
	for spec in BARS:
		var made := _make_bar_row(String(spec[0]), String(spec[1]), spec[2], String(NeedIcon.DEFAULT_ICONS.get(spec[0], "")), box)
		bars[spec[0]] = made.bar
		_rows[spec[0]] = made
	catalog_box = VBoxContainer.new() # #255: as barras das necessidades do catálogo do cenário (higiene, diversão, bexiga...), criadas pelo que o motor diz
	catalog_box.add_theme_constant_override("separation", 4)
	box.add_child(catalog_box)
	need_hint = _label(13, Color("ffd27a"))
	need_hint.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	need_hint.custom_minimum_size.x = TEXT_W
	need_hint.visible = false
	box.add_child(need_hint)
	queue_label = _label(13, Color("9ad0ff"))
	queue_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	queue_label.custom_minimum_size.x = TEXT_W
	queue_label.visible = false
	box.add_child(queue_label)
	fight_hint = _label(12, Color(1, 1, 1, 0.55)) # #929
	fight_hint.visible = false
	box.add_child(fight_hint)
	focus = FightFocus.new()
	focus.setup(self)
	add_child(focus)
	relation = RelationPanel.new()
	relation.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_LEFT) # #267: empilhado acima do cartão (antes ficava no meio e cobria o cartão do corpo)
	relation.offset_left = EDGE
	relation.grow_vertical = Control.GROW_DIRECTION_BEGIN
	add_child(relation)
	turn_box = HBoxContainer.new() # #267: o turno sem armadilha: o botão de ir agora e o de pular até a volta
	turn_box.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	turn_box.offset_top = TURN_TOP
	turn_box.grow_horizontal = Control.GROW_DIRECTION_BOTH
	turn_box.add_theme_constant_override("separation", 8)
	turn_box.visible = false
	add_child(turn_box)
	go_now_button = _turn_button("Ir agora", func(): go_now_requested.emit())
	skip_button = _turn_button("Pular para a volta", func(): skip_requested.emit()) # #298: a volta do turno, do mercado ou do posto
	away_panel = PanelContainer.new()
	away_panel.add_theme_stylebox_override("panel", _style(Color(0.05, 0.06, 0.09, 0.82), 12))
	away_panel.set_anchors_and_offsets_preset(Control.PRESET_CENTER)
	away_panel.anchor_top = (1.0 - MIDDLE) / 2.0 # #543: a base do aviso encosta no alto do miolo (antes metade dele caía no miolo, sobre o corpo)
	away_panel.anchor_bottom = away_panel.anchor_top
	away_panel.offset_top = -GAP
	away_panel.offset_bottom = -GAP
	away_panel.grow_horizontal = Control.GROW_DIRECTION_BOTH
	away_panel.grow_vertical = Control.GROW_DIRECTION_BEGIN
	away_panel.visible = false
	add_child(away_panel)
	var away_box := VBoxContainer.new()
	away_box.add_theme_constant_override("separation", 8)
	away_panel.add_child(away_box)
	away_label = _label(22, Color("ffe9a6"))
	away_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	away_box.add_child(away_label)
	away_skip = Button.new()
	away_skip.text = "Pular para a volta"
	away_skip.add_theme_font_size_override("font_size", 16)
	away_skip.pressed.connect(func(): skip_requested.emit())
	away_box.add_child(away_skip)
	busy_panel = PanelContainer.new() # #241: "Cortando madeira — 40%" e a barra, acima do cartão; só enquanto o motor diz que o corpo está ocupado
	busy_panel.add_theme_stylebox_override("panel", _style(Color(0.05, 0.06, 0.09, 0.72), 8))
	busy_panel.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_LEFT)
	busy_panel.offset_left = EDGE
	busy_panel.grow_vertical = Control.GROW_DIRECTION_BEGIN
	busy_panel.custom_minimum_size.x = CARD_W
	busy_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	busy_panel.visible = false
	add_child(busy_panel)
	var busy_box := VBoxContainer.new()
	busy_box.add_theme_constant_override("separation", 3)
	busy_panel.add_child(busy_box)
	busy_label = _wrap(_label(14, Color("ffe9a6")), TEXT_W)
	busy_box.add_child(busy_label)
	busy_bar = ProgressBar.new()
	busy_bar.show_percentage = false
	busy_bar.max_value = 1.0
	busy_bar.custom_minimum_size = Vector2(TEXT_W, 6)
	busy_bar.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	busy_bar.add_theme_stylebox_override("background", _style(Color(1, 1, 1, 0.12), 3))
	busy_bar.add_theme_stylebox_override("fill", _style(Color("e0a43a"), 3))
	busy_bar.mouse_filter = Control.MOUSE_FILTER_IGNORE
	busy_box.add_child(busy_bar)
	clock_label = _label(17, Color("ffe9a6"))
	clock_label.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	clock_label.offset_top = 14
	clock_label.grow_horizontal = Control.GROW_DIRECTION_BOTH
	clock_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	clock_label.add_theme_constant_override("outline_size", 6)
	clock_label.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.7))
	add_child(clock_label)
	pause_band = PanelContainer.new() # #268: o mundo parou porque a roda (ou uma janela) está aberta: uma faixa discreta no topo diz isso e por quê
	pause_band.add_theme_stylebox_override("panel", _style(Color(0.05, 0.06, 0.09, 0.62), 8))
	pause_band.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	pause_band.offset_top = PAUSE_BAND_TOP # #270: abaixo do aviso de turno (66) e da dica do topo, sem sobrepor
	pause_band.grow_horizontal = Control.GROW_DIRECTION_BOTH
	pause_band.mouse_filter = Control.MOUSE_FILTER_IGNORE
	pause_band.visible = false
	pause_label = _label(14, Color("ffe9a6"))
	pause_band.add_child(pause_label)
	add_child(pause_band)
	top_box = HBoxContainer.new() # #1189: os três botões fixos de quem joga: pausa, velocidade e o menu da pessoa
	top_box.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT)
	top_box.offset_top = 12
	top_box.offset_right = -16
	top_box.offset_left = -16
	top_box.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	top_box.add_theme_constant_override("separation", 4)
	add_child(top_box)
	speed_box = HBoxContainer.new()
	speed_box.add_theme_constant_override("separation", 4)
	speed_box.visible = false
	top_box.add_child(speed_box)
	pause_button = _clock_button(speed_box, "", func(): show_clock(); speed_chosen.emit(_running_speed if speed_now == 0 else 0))
	speed_button = _clock_button(speed_box, "", Callable()) # #1189: a lista das velocidades (player_menu.gd)
	speed_button.tooltip_text = "Velocidade do tempo e dormir"
	menu_button = _clock_button(top_box, "☰", Callable())
	menu_button.tooltip_text = "Você: mochila, metas, carreira, vida e ficha (%s)" % PlayPrefs.label("person_menu")
	speed_values = [0] + DEFAULT_SPEEDS
	show_clock()
	goal_label = _label(14, Color(1, 1, 1, 0.9)) # #543: mais claro (a meta é lida de dia, sobre o céu claro)
	goal_label.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	goal_label.offset_top = 40
	goal_label.offset_left = -GOAL_W / 2.0 # #543: largura fixa; a meta longa termina em "…" em vez de correr até os botões de tempo
	goal_label.offset_right = GOAL_W / 2.0
	goal_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	goal_label.grow_horizontal = Control.GROW_DIRECTION_BOTH
	goal_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	goal_label.add_theme_constant_override("outline_size", 5)
	goal_label.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.7))
	add_child(goal_label)
	goals = GoalsPanel.new()
	goals.pin_changed.connect(_refresh_goal_label)
	career_panel = CareerPanel.new()
	guide = PlayerGuide.new()
	add_child(guide)
	return_panel = ReturnPanel.new() # #63: a volta do personagem próprio (o que mudou enquanto esteve fora)
	add_child(return_panel)
	prompt = _label(17, Color.WHITE)
	prompt.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	prompt.anchor_top = BELOW_MIDDLE # #543: logo abaixo do miolo (antes a 34 px da mira, sobre o corpo em 3ª pessoa)
	prompt.anchor_bottom = BELOW_MIDDLE
	prompt.offset_top = 4
	prompt.offset_bottom = 4
	prompt.grow_horizontal = Control.GROW_DIRECTION_BOTH
	prompt.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	prompt.add_theme_constant_override("outline_size", 6)
	prompt.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.8))
	prompt.visible = false
	add_child(prompt)
	hints = _label(13, Color(1, 1, 1, 1.0))
	hints.text = hint_text()
	hints.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_WIDE) # #543: à direita do cartão, nunca por cima dele (antes centrada, cruzava o cartão)
	hints.offset_left = EDGE + CARD_W + EDGE
	hints.offset_right = -EDGE
	hints.offset_top = -HINTS_BOTTOM
	hints.offset_bottom = -HINTS_BOTTOM
	hints.grow_vertical = Control.GROW_DIRECTION_BEGIN
	hints.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	hints.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	hints.add_theme_constant_override("outline_size", 6) # #543: contorno mais forte: legível sobre o chão claro do dia
	hints.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.9))
	var backing := StyleBoxFlat.new()
	backing.bg_color = HINTS_BACKING
	backing.set_corner_radius_all(4)
	backing.content_margin_left = 8.0
	backing.content_margin_right = 8.0
	backing.content_margin_top = 2.0
	backing.content_margin_bottom = 2.0
	_hints_back = backing
	hints.add_theme_stylebox_override("normal", backing)
	add_child(hints)
	cooldown = ProgressBar.new() # #234: recarga discreta sob a mira (só enquanto o corpo se recupera do golpe)
	cooldown.show_percentage = false
	cooldown.max_value = 1.0
	cooldown.custom_minimum_size = Vector2(64, 4)
	cooldown.set_anchors_and_offsets_preset(Control.PRESET_CENTER)
	cooldown.anchor_top = BELOW_MIDDLE # #543: com a dica do E, abaixo do miolo
	cooldown.anchor_bottom = BELOW_MIDDLE
	cooldown.offset_left = -32
	cooldown.offset_right = 32
	cooldown.offset_top = 32 # sob a dica do E
	cooldown.offset_bottom = 36
	cooldown.add_theme_stylebox_override("background", _thin(_style(Color(1, 1, 1, 0.1), 2)))
	cooldown.add_theme_stylebox_override("fill", _thin(_style(Color(1, 0.8, 0.45, 0.7), 2)))
	cooldown.mouse_filter = Control.MOUSE_FILTER_IGNORE
	cooldown.visible = false
	add_child(cooldown)
	guard_label = _label(13, Color("9ad0ff"))
	guard_label.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	guard_label.anchor_top = BELOW_MIDDLE
	guard_label.anchor_bottom = BELOW_MIDDLE
	guard_label.offset_top = 40
	guard_label.offset_bottom = 40
	guard_label.grow_horizontal = Control.GROW_DIRECTION_BOTH
	guard_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	guard_label.add_theme_constant_override("outline_size", 5)
	guard_label.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.8))
	guard_label.visible = false
	add_child(guard_label)
	menu_panel = Control.new()
	menu_panel.set_anchors_and_offsets_preset(Control.PRESET_CENTER)
	menu_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	menu_panel.visible = false
	add_child(menu_panel)
	menu_back = Panel.new()
	menu_back.mouse_filter = Control.MOUSE_FILTER_IGNORE
	menu_back.add_theme_stylebox_override("panel", _style(Color(0.05, 0.06, 0.09, MENU_BACK_ALPHA), 14))
	menu_panel.add_child(menu_back)
	menu_box = Control.new()
	menu_box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	menu_panel.add_child(menu_box)
	inventory = PanelContainer.new()
	inventory.add_theme_stylebox_override("panel", _style(Color(0.05, 0.06, 0.09, 0.88), 10))
	inventory.set_anchors_and_offsets_preset(Control.PRESET_CENTER_RIGHT)
	inventory.offset_right = -24
	inventory.offset_left = -300
	inventory.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	inventory.grow_vertical = Control.GROW_DIRECTION_BOTH
	inventory.visible = false
	inventory_box = VBoxContainer.new()
	inventory_box.add_theme_constant_override("separation", 4)
	var bag := VBoxContainer.new() # #1452: a mochila e, embaixo, a barra de atalhos (que não se refaz a cada leitura)
	bag.add_theme_constant_override("separation", 14)
	bag.add_child(inventory_box)
	inventory.add_child(bag)
	set_inventory(null, null, Callable())
	person = PersonWindow.new(self)
	add_child(person)
	for popup in [guide, person]: # #436: a faixa de pausa foge da janela que abriu ou cresceu
		popup.visibility_changed.connect(func(): place_pause_band.call_deferred())
		popup.resized.connect(func(): place_pause_band.call_deferred())


func _turn_button(text: String, action: Callable) -> Button:
	var button := Button.new()
	button.text = text
	button.add_theme_font_size_override("font_size", 15)
	button.focus_mode = Control.FOCUS_NONE
	button.visible = false
	button.pressed.connect(action)
	turn_box.add_child(button)
	return button


## Sem margem: a barra fina (a recarga do golpe) fica com a altura que se pede, não a da margem do painel.
static func _thin(style: StyleBoxFlat) -> StyleBoxFlat:
	style.set_content_margin_all(0)
	return style


static func _style(color: Color, radius: int) -> StyleBoxFlat:
	var style := StyleBoxFlat.new()
	style.bg_color = color
	style.set_corner_radius_all(radius)
	style.content_margin_left = 12
	style.content_margin_right = 12
	style.content_margin_top = 8
	style.content_margin_bottom = 8
	return style


## #1308: as dicas de agora: [ação, palavra]. O tempo só quando o motor já disse quantas velocidades há (`speed_count`) e nada mais urge.
static func hint_list(speed_count: int = 0, place: String = "") -> Array:
	var out: Array = HINTS_OF[place].duplicate()
	if speed_count > 0 and place in ["", "home", "guest"]:
		out.append(["time", "tempo"])
	return out.filter(func(hint: Array) -> bool: return key_of(hint, speed_count) != "")


## O que se aperta para a dica, no aparelho usado por último; "" = nele não existe.
static func key_of(hint: Array, speed_count: int = 0) -> String:
	match String(hint[0]):
		"move":
			return PlayPrefs.move_label()
		"zoom":
			return "" if PlayPrefs.on_pad else PlayPrefs.zoom_label()
		"slots":
			return "Direcional ← →" if PlayPrefs.on_pad else ("1–9" if PlayPrefs.code("slot_1") == KEY_1 and PlayPrefs.code("slot_9") == KEY_9 else PlayPrefs.fill("{slot_1} a {slot_9}"))
		"use":
			return PlayPrefs.label("strike") if PlayPrefs.on_pad else "Clique"
		"time":
			return "Direcional ↑ ↓" if PlayPrefs.on_pad else "%s–%s" % [TimeRuler.key_text(0), TimeRuler.key_text(mini(speed_count, PlayPrefs.RUNGS - 1))]
		"help":
			return "Start" if PlayPrefs.on_pad else PlayPrefs.label("help")
		"interact_hold":
			return "%s segurado" % PlayPrefs.label("interact")
	return PlayPrefs.label(hint[0])


static func hint_text(speed_count: int = 0, combat: bool = false, inside: bool = false) -> String:
	return join_hints(hint_list(speed_count, "fight" if combat else ("home" if inside else "")), speed_count)


static func join_hints(list: Array, speed_count: int = 0) -> String:
	return "   ".join(list.slice(0, HINTS_MAX).map(func(hint: Array) -> String: return "%s %s" % [key_of(hint, speed_count), hint[1]]))


var _hint_speeds := 0
var _hint_combat := false
var _hint_inside := false
var _hint_doing := "" ## #1308: "fly", "busy" ou "guest": o que muda as teclas


## #543: o contexto da faixa de teclas, do motor: o corpo está dentro de um prédio (`placed`) e numa briga (golpe, guarda ou golpe recebido
## há pouco). Só reescreve o texto quando algo muda.
func set_hint_context(inside: bool, combat: bool, doing := "") -> void:
	if inside == _hint_inside and combat == _hint_combat and doing == _hint_doing:
		return
	_hint_inside = inside
	_hint_combat = combat
	_hint_doing = doing
	_refresh_hints()


## #574: as teclas mudaram nas Opções: a faixa as diz já.
func refresh_keys() -> void:
	menu_button.tooltip_text = "Você: mochila, metas, carreira, vida e ficha (%s)" % PlayPrefs.label("person_menu")
	go_now_button.text = "Ir agora (%s)" % PlayPrefs.label("interact")
	fight_hint.text = fight_text()
	if _queue_size > 0:
		queue_label.text = queue_text(queue_names.map(func(text: String) -> Dictionary: return {"label": text}))
	if _prompt_line != "":
		set_prompt(_prompt_line)
	_refresh_hints()


func _refresh_hints() -> void:
	if hints != null:
		var list := hint_list(_hint_speeds, "fight" if _hint_combat else (_hint_doing if _hint_doing != "" else ("home" if _hint_inside else "")))
		if lessons != null:
			list = lessons.missing(list)
		var text := join_hints(list, _hint_speeds)
		hints.add_theme_stylebox_override("normal", _hints_back if text != "" else StyleBoxEmpty.new()) # aprendidas todas, não sobra nem o fundo
		if text != hints.text:
			wake_hints() # #573: o contexto mudou: a faixa volta a 100%
		hints.text = text


var _hints_rest := 0.0 ## #573: depois de quantos segundos parada a faixa recua (0 = não recua)
var _hints_duration := 1.5
var _hints_token := 0
var _hints_tween: Tween


## #573: a faixa recua para HINTS_DIM_ALPHA (não some) depois de `after` s sem tecla nem mudança de contexto.
func rest_hints(after: float, duration: float = 1.5) -> void:
	_hints_rest = after
	_hints_duration = duration
	wake_hints()


## #573: volta a 100% (tecla usada ou contexto novo) e rearma o recuo.
func wake_hints() -> void:
	if hints == null:
		return
	if _hints_tween != null:
		_hints_tween.kill()
	hints.modulate.a = 1.0
	_hints_token += 1
	if _hints_rest > 0.0 and is_inside_tree():
		_dim_hints_later(_hints_token)


func _dim_hints_later(token: int) -> void:
	await get_tree().create_timer(_hints_rest).timeout
	if token == _hints_token and is_instance_valid(hints) and hints.is_inside_tree():
		_hints_tween = hints.create_tween()
		_hints_tween.tween_property(hints, "modulate:a", HINTS_DIM_ALPHA, _hints_duration)


func _input(event: InputEvent) -> void:
	if PlayPrefs.note_device(event):
		device_changed.emit()
		refresh_keys() # #1308: teclado ou controle: as dicas falam do último usado
	if event is InputEventKey and event.keycode == KEY_F6 and event.pressed and not event.echo:
		f6_pressed.emit()
	if _hints_rest > 0.0 and event is InputEventKey and event.pressed and not event.echo:
		wake_hints()
	if lessons == null or blocked or not is_visible_in_tree():
		return
	if (event is InputEventKey or event is InputEventJoypadButton) and event.pressed and not event.is_echo() and not _typing():
		learn(lessons.pressed(event))
	elif event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_RIGHT:
		learn(lessons.used("block"))


func _typing() -> bool:
	var owner := get_viewport().gui_get_focus_owner()
	return owner is LineEdit or owner is TextEdit


## #1189: a faixa mudou: aprendeu uma tecla (a dica dela sai) ou apertou uma que não faz nada (a faixa inteira volta por uns segundos).
func learn(changed: bool) -> void:
	if not changed:
		return
	_refresh_hints()
	if lessons.recalling():
		_recall_token += 1
		_forget_later(_recall_token)


var _recall_token := 0
var _hints_back: StyleBoxFlat


func _forget_later(token: int) -> void:
	await get_tree().create_timer(KeyLessons.RECALL_S + 0.05).timeout
	if token == _recall_token and is_inside_tree():
		_refresh_hints()


## #1308: a ficha em linhas, para a aba dela: o que faz, o humor e o que o move, o dinheiro e o emprego.
func card_lines() -> Array[String]:
	var out: Array[String] = []
	var labels: Array = [action_label, mood_label] + moments_box.get_children() + [need_hint, purse_label, career_label, will_label]
	for label in labels:
		if label is Label and label.text != "" and (label.visible or label == mood_label) and not out.has(label.text):
			out.append(label.text)
	return out


## Cada necessidade: [nome, 0 a 100], com a saúde à frente.
func need_levels() -> Array:
	return _rows.values().map(func(row: Dictionary) -> Array: return [String(row.name.text).trim_prefix("▶ "), row.bar.value])


## O corpo está dentro de um prédio (comprar e paredes valem).
func is_inside() -> bool:
	return _hint_inside


static func _wrap(label: Label, width: float) -> Label:
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.custom_minimum_size.x = width
	return label


## #436: a linha das velocidades da ajuda, montada da lista que o motor declara (`speeds` do tempo do jogador):
## "F1 pausa · F2: 1× · F3: 3× · F4: 10× · F5: 60× · F6: 300× · F7: pular" (#535: a régua do observador, com o pulo). Nada fixo no cliente.
static func speed_keys_text(view: Dictionary) -> String:
	return TimeRuler.keys_text(view)


static func _label(size: int, color: Color) -> Label:
	var label := Label.new()
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_color", color)
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	return label


## O corpo como o motor o diz (ficha `/npcs/{id}`): nome, o que faz e as quatro barras.
func set_body(name: String, action: String, needs: Dictionary) -> void:
	if name != name_label.text:
		focus.greet() # #1189: corpo novo: a ficha inteira por uns segundos
	name_label.auto_translate_mode = Node.AUTO_TRANSLATE_MODE_DISABLED
	name_label.text = name
	_engine_action = action
	_show_action()
	var rates: Variant = needs.get("needRates")
	var lowest := ""
	var lowest_value := 25.0
	for key in bars:
		if needs.has(key) and needs[key] != null:
			var value := float(needs[key])
			bars[key].value = value
			bars[key].modulate = Color.WHITE if value >= 25.0 else Color(1.0, 0.55, 0.55)
			_note_row(key, value, rates.get(key) if rates is Dictionary else null)
			_rows[key].critical = value < 25.0
			if value < lowest_value and key != "health":
				lowest = key
				lowest_value = value
	_builtin_urgent = lowest
	set_catalog_needs(needs.get("catalogNeeds", []), needs.get("needHint"), rates)
	set_mood(needs.get("mood"))


## #255: as barras do catálogo do cenário (`catalogNeeds` da ficha: id, name, value, urgent, color), uma por necessidade na ordem do motor, com a mais
## urgente destacada (nome com seta e cor de alerta), e a dica `needHint` ("Você está com a bexiga cheia → Vaso"). Sem catálogo, nada aparece.
func set_catalog_needs(list: Variant, hint: Variant, rates: Variant = null) -> void:
	var rows: Array = list if list is Array else []
	var worst := most_urgent(rows)
	_pulse_id = worst if worst != "" else _builtin_urgent
	if _pulse_id == "":
		_pulse_clock = 0.0
	for row in rows:
		var id := String(row.id)
		if not catalog_bars.has(id):
			catalog_bars[id] = _make_catalog_row(row)
		var entry: Dictionary = catalog_bars[id]
		var value := float(row.value)
		entry.bar.value = value
		var urgent := bool(row.get("urgent", false))
		entry.bar.modulate = Color(1.0, 0.55, 0.55) if urgent else Color.WHITE
		entry.name.text = ("▶ " if id == worst else "") + String(row.name)
		_note_row(id, value, rates.get(id) if rates is Dictionary else null)
		_rows[id].critical = urgent
		entry.name.add_theme_color_override("font_color", Color("ffd27a") if id == worst else Color(1, 1, 1, 0.8))
	for id in catalog_bars.keys():
		if rows.filter(func(r): return String(r.id) == id).is_empty():
			catalog_bars[id].row.queue_free()
			catalog_bars.erase(id)
			_rows.erase(id)
	need_hint.text = hint_line(hint)
	need_hint.visible = need_hint.text != ""
	focus.sync()


## A necessidade do catálogo mais urgente: entre as que o motor marca `urgent`, a de menor nível ("" se nenhuma pede atenção).
static func most_urgent(rows: Array) -> String:
	var best := ""
	var low := 101.0
	for row in rows:
		if bool(row.get("urgent", false)) and float(row.value) < low:
			low = float(row.value)
			best = String(row.id)
	return best


## "Você está com a bexiga cheia → Vaso": o alerta do cenário e, se a casa tem, o objeto que atende; vazio sem dica.
static func hint_line(hint: Variant) -> String:
	if not hint is Dictionary:
		return ""
	var alert := String(hint.get("alert", ""))
	var thing: Variant = hint.get("object")
	return alert if thing == null or String(thing) == "" else "%s → %s" % [alert, String(thing)]


func _make_catalog_row(row: Dictionary) -> Dictionary:
	var tint := Color(String(row.get("color", "9aa5b1")) if row.get("color") != null else "9aa5b1")
	var made := _make_bar_row(String(row.id), String(row.name), tint, String(row.get("icon", "")) if row.get("icon") != null else "", catalog_box)
	_rows[String(row.id)] = made
	return made


## #260: uma linha de necessidade: ícone, nome, barra, número (%) e seta de tendência. `parent` recebe a linha.
func _make_bar_row(id: String, text_name: String, tint: Color, icon: String, parent: Control) -> Dictionary:
	var line := HBoxContainer.new()
	line.add_theme_constant_override("separation", 4)
	var glyph := NeedIcon.new(icon, tint)
	glyph.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	line.add_child(glyph)
	var text := _label(13, Color(1, 1, 1, 0.8))
	text.custom_minimum_size.x = 52
	text.text = text_name
	line.add_child(text)
	var bar := ProgressBar.new()
	bar.show_percentage = false
	bar.max_value = 100.0
	bar.custom_minimum_size = Vector2(BAR_WIDTH, 10)
	bar.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	bar.add_theme_stylebox_override("background", _style(Color(1, 1, 1, 0.12), 4))
	bar.add_theme_stylebox_override("fill", _style(tint, 4))
	bar.mouse_filter = Control.MOUSE_FILTER_IGNORE
	line.add_child(bar)
	var pct := _label(12, Color(1, 1, 1, 0.85))
	pct.custom_minimum_size.x = 34
	pct.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	line.add_child(pct)
	var arrow := NeedIcon.new("", Color.WHITE, true)
	arrow.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	line.add_child(arrow)
	parent.add_child(line)
	return {"row": line, "bar": bar, "name": text, "pct": pct, "icon": glyph, "trend": arrow, "id": id, "tint": tint, "critical": false}


## #260: o número e a seta de uma linha: `value` 0..100 e `per_hour` o ritmo que o motor diz (nulo = sem seta).
func _note_row(id: String, value: float, per_hour: Variant) -> void:
	if not _rows.has(id):
		return
	var row: Dictionary = _rows[id]
	row.pct.text = "%d%%" % roundi(value)
	var level := NeedIcon.level_for(float(per_hour)) if per_hour != null else 0
	row.trend.visible = per_hour != null
	row.trend.set_trend(level)
	row.trend.tooltip_text = NeedIcon.trend_text(level)
	row.row.tooltip_text = "%s %d%% · %s" % [String(row.name.text).trim_prefix("▶ "), roundi(value), NeedIcon.trend_text(level)]


## #267: o painel da relação fica acima do cartão do corpo (e da barra de ação): nunca o cobre. `card_height` e `busy_height` (0 sem barra) vêm do layout.
static func stack_offset(card_height: float, busy_height: float) -> float:
	return -(EDGE + card_height + GAP + (busy_height + GAP if busy_height > 0.0 else 0.0))


func _process(delta: float) -> void:
	_publish_hud_rects()
	if visible:
		place_toasts()
		if turn_box.visible:
			place_turn_box()
		if pause_band.visible: # #1435: o que está acima dela aparece, cresce e some com a janela aberta
			place_pause_band()
		if return_panel.visible:
			place_return_panel()
	if busy_panel.visible: # #543: a barra da ação acompanha a altura do cartão (que muda com o texto que quebra)
		busy_panel.offset_bottom = -EDGE - card.size.y - GAP
	if relation != null and relation.visible:
		relation.offset_bottom = stack_offset(card.size.y, busy_panel.size.y if busy_panel.visible else 0.0)
	if _pulse_id == "" or not _rows.has(_pulse_id):
		return
	_pulse_clock += delta
	var wave := 0.5 + 0.5 * sin(_pulse_clock * TAU * PULSE_HZ)
	var bar: ProgressBar = _rows[_pulse_id].bar
	bar.modulate = Color(1.0, 0.55 + 0.4 * wave, 0.55 + 0.4 * wave)


## #929: do cartão, o que a luta recolhe: o bloco da vida, a fila e as barras que não são a saúde nem estão na linha vermelha.
## `every` traz também o que agora está vazio ou crítico: na volta nada pode ficar transparente.
## #1189: em repouso (`rest`) a fila de ações fica: ela é do que se está fazendo agora.
func life_parts(every := false, rest := false) -> Array[Control]:
	var parts: Array[Control] = [life]
	if every or _queue_size > 0 and not rest:
		parts.append(queue_label)
	for id in _rows:
		if id != "health" and (every or not _rows[id].critical):
			parts.append(_rows[id].row)
	return parts


## #929: fora do cartão: a faixa de teclas (pelo `self_modulate`; o outro é do recuo da #573), a meta, a relação e os botões do turno.
func fight_sides() -> Array:
	return [[hints, "self_modulate:a"], [goal_label, "modulate:a"], [relation, "modulate:a"], [turn_box, "modulate:a"]]


## Como abrir a ficha inteira: o atalho direto, se o jogador pôs um; senão, a janela da pessoa.
static func fight_text() -> String:
	return "%s mostra tudo" % PlayPrefs.label("show_all" if PlayPrefs.code("show_all") != KEY_NONE else "person_menu")


func place_fight(folded: bool, rest := false) -> void:
	life.visible = not folded
	queue_label.visible = _queue_size > 0 and (rest or not folded)
	_show_turn_box()
	fight_hint.text = fight_text()
	fight_hint.visible = folded and not (rest and lessons != null and lessons.knows("show_all"))
	for id in _rows:
		var kept: bool = id == "health" or _rows[id].critical
		_rows[id].row.visible = kept or not folded
		if kept or folded:
			_rows[id].row.modulate.a = 1.0 if kept else 0.0
	if folded:
		life.modulate.a = 0.0
		queue_label.modulate.a = 1.0 if rest else 0.0


var floor_label: Label = null ## #595: o "Andar 1 de 2" da casa (é da cena da casa; o HUD só o põe na pilha, acima da faixa de teclas)


var hotbar: Control = null ## #1452: hotbar_view.gd, a barra de atalhos, sempre à vista no modo jogador


## #1452: a barra embaixo, no meio, e a mesma na aba da mochila, para arrumar.
func set_hotbar(bar: Node) -> void:
	hotbar = HotbarView.new(bar)
	add_child(hotbar)
	move_child(hotbar, hints.get_index() + 1)
	inventory_box.get_parent().add_child(HotbarShelf.new(bar))
	device_changed.connect(hotbar.queue_redraw)


## Entre o cartão e o painel dos poderes, o mais no meio que couber, logo acima da faixa de teclas.
func _place_hotbar() -> void:
	var wide: Vector2 = hotbar.custom_minimum_size
	var right: float = size.x - EDGE if power_panel == null or not power_panel.visible else power_panel.panel_rect().position.x - GAP
	var x := clampf((size.x - wide.x) / 2.0, EDGE + CARD_W + GAP, maxf(EDGE + CARD_W + GAP, right - wide.x))
	var at := Vector2(x, size.y - HINTS_BOTTOM - _hints_height() - GAP - wide.y).round()
	if hotbar.position != at or hotbar.size != wide:
		hotbar.size = wide
		hotbar.position = at


func _hotbar_band() -> float:
	return hotbar.custom_minimum_size.y + GAP if hotbar != null and hotbar.visible else 0.0


## #595: onde o rótulo do andar fica: centrado sobre a faixa de teclas, logo acima dela (offsets da base da tela). Os avisos terminam acima dele.
func floor_slot() -> Dictionary:
	return {"left": EDGE + CARD_W + EDGE, "right": -EDGE, "bottom": -(HINTS_BOTTOM + _hints_height() + GAP + _hotbar_band())}


func _hints_height() -> float:
	return maxf(hints.size.y, hints.get_combined_minimum_size().y)


func _floor_band() -> float:
	if floor_label == null or not is_instance_valid(floor_label) or not floor_label.visible:
		return 0.0
	return maxf(floor_label.size.y, floor_label.get_combined_minimum_size().y) + GAP


var power_panel: Control = null ## #692: energia, forma e atalhos (`Scenes/power/power_hud.gd`); nulo sem poder no corpo
var toasts: Control = null ## #543: os avisos do app (toasts.gd); no modo jogador moram à direita do cartão, logo acima da faixa de teclas
var _toast_view := Vector2.ZERO


## #543: a área dos avisos no modo jogador: à direita do cartão (nunca sobre ele), acima da faixa de teclas (nunca sobre ela) e abaixo da
## dica do E (nunca no miolo da tela). Só mexe quando a tela, a altura da faixa ou o lugar (o app o troca ao sair do modo jogador) mudam.
func place_toasts() -> void:
	if power_panel != null: # #692: o painel de poderes mora no canto de baixo à direita, acima da faixa de teclas
		power_panel.bottom_right = Vector2(size.x - EDGE, size.y - HINTS_BOTTOM - _hints_height() - GAP)
	if hotbar != null:
		_place_hotbar()
	if toasts == null or not is_instance_valid(toasts):
		return
	var view := size
	var hints_h := _hints_height()
	var left := EDGE + CARD_W + EDGE
	var right := view.x - EDGE
	var bottom := view.y - HINTS_BOTTOM - hints_h - GAP - _hotbar_band() - _floor_band() # #595: e acima do rótulo do andar, quando a casa tem mais de um
	if power_panel != null and power_panel.visible: # #692: os avisos ficam ao lado do painel de poderes
		right = minf(right, power_panel.panel_rect().position.x - GAP)
	var top := view.y * BELOW_MIDDLE + PROMPT_BAND
	if return_panel != null and return_panel.visible: # o painel da volta (no alto, centrado) desce até a faixa: os avisos vão para o lado mais largo dele
		var panel := Rect2(return_panel.get_global_rect().position - global_position, return_panel.size) # #1442: no lugar da área central, como o resto daqui
		if panel.end.y > top:
			if right - (panel.end.x + GAP) >= (panel.position.x - GAP) - left:
				left = maxf(left, panel.end.x + GAP)
			else:
				right = minf(right, panel.position.x - GAP)
	if bottom - top < TOAST_MIN_H: # #1452: tela baixa com a barra: os avisos vão para a direita do miolo, acima do painel dos poderes
		left = maxf(left, view.x * (1.0 + MIDDLE) / 2.0 + GAP)
		right = view.x - EDGE
		top = view.y * (1.0 - MIDDLE) / 2.0
		if power_panel != null and power_panel.visible:
			bottom = minf(bottom, power_panel.panel_rect().position.y - GAP)
	var same := toasts.anchor_left == 0.0 and toasts.anchor_top == 1.0 and toasts.offset_left == left and toasts.offset_right == right - view.x
	if same and toasts.offset_bottom == bottom - view.y and view == _toast_view:
		return
	_toast_view = view
	toasts.anchor_left = 0.0
	toasts.anchor_right = 1.0
	toasts.anchor_top = 1.0
	toasts.anchor_bottom = 1.0
	toasts.offset_left = left
	toasts.offset_right = right - view.x
	toasts.offset_bottom = bottom - view.y
	toasts.offset_top = bottom - view.y
	toasts.grow_vertical = Control.GROW_DIRECTION_BEGIN
	if toasts.has_method("set_limits"):
		toasts.set_limits(minf(TOAST_MAX_W, right - left), maxf(0.0, bottom - top))


## #543: os retângulos do que o HUD mostra agora (só os visíveis), pelo nome: o teste de leiaute e o passo `hudrects` leem.
func hud_layout() -> Dictionary:
	var out := {}
	var named := {"card": card, "busy": busy_panel, "relation": relation, "hints": hints, "prompt": prompt, "guard": guard_label,
		"cooldown": cooldown, "clock": clock_label, "goal": goal_label, "speed": top_box, "turn": turn_box, "away": away_panel,
		"floor": floor_label}
	for key in named:
		var node: Control = named[key]
		if node != null and node.is_visible_in_tree() and node.modulate.a * node.self_modulate.a > 0.01 and node.size.x > 0.0 and String(node.get("text") if "text" in node else "x") != "":
			out[key] = node.get_global_rect()
	if power_panel != null and power_panel.is_visible_in_tree():
		out["powers"] = Rect2(power_panel.panel_rect().position + power_panel.global_position, power_panel.panel_size())
	if hotbar != null and hotbar.is_visible_in_tree():
		out["hotbar"] = hotbar.get_global_rect()
	if toasts != null and is_instance_valid(toasts) and toasts.is_visible_in_tree():
		var i := 0
		for child in toasts.get_children():
			if child is Control and child.visible and not child.is_queued_for_deletion():
				out["toast%d" % i] = child.get_global_rect()
				i += 1
	return out


## #543: os popups que o HUD não pode cobrir (o guia, a volta do personagem, as metas, a carreira, a mochila), visíveis agora.
func popup_layout() -> Dictionary:
	var out := {}
	var named := {"guide": guide, "return": return_panel, "person": person}
	for key in named:
		var node: Control = named[key]
		if node != null and node.is_visible_in_tree():
			out[key] = node.get_global_rect()
	return out


## #543: o miolo da tela (40% x 40%, centrado), livre para o corpo e a mira.
static func middle_of(view: Vector2) -> Rect2:
	return Rect2(view * (1.0 - MIDDLE) / 2.0, view * MIDDLE)


## #274: o que este HUD cobre na tela, para o balão de quem está atrás subir em vez de ficar escondido (o cartão do corpo, a relação e a barra de ação).
func _publish_hud_rects() -> void:
	var rects: Array = []
	for panel in [card, relation, busy_panel]:
		if panel != null and is_instance_valid(panel) and panel.is_visible_in_tree() and panel.modulate.a > 0.01:
			rects.append(panel.get_global_rect())
	NpcActor.hud_rects = rects


## #255: a fila de ações (`queue` da pose: use, label, object); vazia esconde.
func set_queue(queue: Variant) -> void:
	var list: Array = queue if queue is Array else []
	_queue_size = list.size()
	queue_names = list.map(func(item: Dictionary) -> String: return String(item.get("label", "")))
	if person != null and person.visible:
		person.show_queue()
	queue_label.text = queue_text(list)
	queue_label.visible = _queue_size > 0 and not focus.on


func queue_size() -> int:
	return _queue_size


static func queue_text(list: Array) -> String:
	if list.is_empty():
		return ""
	var parts: PackedStringArray = []
	for i in list.size():
		parts.append("%d %s" % [i + 1, String(list[i].get("label", ""))])
	return "Fila: " + " · ".join(parts) + "
(%s: tirar da fila)" % PlayPrefs.label("person_menu")


## #241: a ação em andamento ("Cortando madeira — 40%", `fraction` 0..1); texto vazio esconde a barra. Fica logo acima do cartão do corpo.
func set_busy(text: String, fraction: float) -> void:
	busy_panel.visible = text != ""
	var doing := text.get_slice(" — ", 0).trim_suffix("…") if text != "" else "" # #246: o cartão diz o que faz, não "Parado" com a barra acima; #268: nem quando o motor leva o corpo ("Indo: Escritório")
	if doing != _doing:
		_doing = doing
		_show_action()
	if text == "":
		return
	busy_label.text = text
	busy_bar.value = fraction
	busy_panel.offset_bottom = -EDGE - card.size.y - GAP


## #228: o próprio corpo anda pela previsão local (permitida só para ele): o cartão diz "Andando"/"Correndo"; "" volta à ação do motor.
func set_motion(kind: String) -> void:
	if kind == _motion:
		return
	_motion = kind
	_show_action()


## #234: o combate lido do motor: `strike_wait_ms` (recarga do golpe), `guard` ("Block" ou "Dodge" enquanto vale) e a recarga da guarda.
## A barra só aparece enquanto falta recarga; a guarda mostra uma palavra. Nada aparece fora de briga.
func set_combat(strike_wait_ms: int, guard: String, guard_wait_ms: int) -> void:
	var waiting := strike_wait_ms > 0 and not blocked
	if cooldown.visible != waiting:
		cooldown.visible = waiting
	if waiting:
		cooldown.value = clampf(1.0 - float(strike_wait_ms) / COOLDOWN_MAX_MS, 0.0, 1.0)
	var text: String = {"Block": "Guarda", "Stance": "Em combate"}.get(guard, "Esquiva") if guard != "" else ("Guarda recarregando" if guard_wait_ms > 0 else "")
	if guard_label.text != text:
		guard_label.text = text
	guard_label.visible = text != "" and not blocked


## #238: o chão sob o corpo (`ground` da pose do motor): "Chão pesado −40%"; vazio fora de rua e mato (dentro de prédio).
func set_ground(drag: Variant) -> void:
	var text := ground_label(drag)
	var slow := int(drag.get("slowPct", 0)) if drag is Dictionary else 0
	if text == _ground and slow == _ground_slow:
		return
	_ground = text
	_ground_slow = slow
	_show_action()


## O rótulo do chão a partir de `ground` do motor: o terreno pelo peso dele (`terrainPct`: 0 firme, até 59 irregular, depois pesado) e,
## se o passo está abaixo do normal, o quanto (`slowPct`) com a causa que o motor aponta (carga, sono, tempo, corpo; "ground" = o chão).
static func ground_label(drag: Variant) -> String:
	if not drag is Dictionary or drag.is_empty():
		return ""
	var pct := int(drag.get("terrainPct", 0))
	var text := "Chão firme" if pct <= 0 else ("Chão irregular" if pct < 60 else "Chão pesado")
	var slow := int(drag.get("slowPct", 0))
	if slow <= 0:
		return text
	return "%s · passo %d%% mais lento%s" % [text, slow, SLOW_CAUSE.get(String(drag.get("cause", "")), "")]


## #543: por que o passo está mais lento, como o motor diz (`PlayerWalk.DragOf`: o maior freio). Antes "Chão pesado −22% (corpo)" não dizia
## o que o corpo tinha a ver; agora a causa diz o que pesa ("pelo peso e pela saúde": o motor soma IMC, passada da criança e saúde).
const SLOW_CAUSE := {"load": " pela carga", "tired": " pelo sono", "weather": " pela lama ou neve", "body": " pelo peso e pela saúde",
	"ground": " pelo chão e pela subida"}


func _show_action() -> void:
	var text := _motion if _motion != "" else (_doing if _doing != "" else _engine_action)
	if _motion != "" and _ground != "":
		text = "%s · %s" % [_motion, _ground]
	action_label.add_theme_color_override("font_color", Color("ffcf8a") if _motion != "" and _ground_slow >= 30 else Color(1, 1, 1, 0.7))
	action_label.text = text
	var named := String(_mood.get("emotionName", "")) != "" # #262: com humor do motor, o "Parado" vira "Feliz · Parado" na linha do rosto
	action_label.visible = text != "" and not named
	mood_row.visible = named
	if named:
		mood_label.text = mood_line(_mood, text)


## #262: a emoção dominante do motor (`mood` da ficha): rosto, cor e nome; os momentos com causa e tempo; vazio ou nulo esconde tudo.
func set_mood(mood: Variant) -> void:
	_mood = mood if mood is Dictionary else {}
	var named := String(_mood.get("emotionName", "")) != ""
	if named:
		mood_icon.kind = String(_mood.get("icon", "")) if _mood.get("icon") != null else ""
		var hex := String(_mood.get("color", "")) if _mood.get("color") != null else ""
		mood_icon.color = Color(hex) if hex.is_valid_html_color() else Color("c9d3da")
		mood_icon.queue_redraw()
		mood_label.add_theme_color_override("font_color", mood_icon.color.lightened(0.25))
	_show_action()
	var lines := moment_lines(_mood.get("moments", []))
	var key := "|".join(lines.map(func(l): return String(l.text)))
	if key == _moments_key:
		return
	_moments_key = key
	for child in moments_box.get_children():
		moments_box.remove_child(child)
		child.queue_free()
	for line in lines:
		var label := _wrap(_label(13, Color("8fdc9a") if bool(line.good) else Color("ff9a8a")), TEXT_W)
		label.text = String(line.text)
		label.tooltip_text = String(line.tip)
		moments_box.add_child(label)
	moments_box.visible = not lines.is_empty()


## "Tensa · Bexiga baixa (14%) · Parado": a emoção (no gênero da pessoa, do motor), a causa principal que o motor diz (#273: `reason`) e o
## que o corpo faz (sem ação, só a emoção). #534: cada parte fica de pé sozinha; o "por" de antes colava a causa numa frase quebrada
## ("Tranquilo, por Fome é a mais baixa (52%)").
static func mood_line(mood: Dictionary, action: String) -> String:
	var name := String(mood.get("emotionName", ""))
	var reason := String(mood.get("reason", "")) if mood.get("reason") != null else ""
	if reason != "":
		name = "%s · %s" % [name, reason]
	return name if action == "" else "%s · %s" % [name, action]


const MOMENTS_SHOWN := 5 ## momentos no cartão (os de maior peso primeiro); o resto vira "+N"


## Cada momento do motor vira uma linha: "Bem descansado +2 · 3 h", "Brigou com Marina ×2 −6 · 5 h", "Cheira mal −2" (sem tempo: dura enquanto a condição valer).
static func moment_lines(list: Variant) -> Array:
	var lines: Array = []
	var moments: Array = list if list is Array else []
	for m in moments.slice(0, MOMENTS_SHOWN):
		var weight := float(m.get("weight", 0))
		var sign_text := ("+%s" if weight >= 0.0 else "−%s") % _num(absf(weight))
		var count := int(m.get("count", 1))
		var left := remaining_text(m.get("remainingMs"))
		var text := "%s%s %s%s" % [String(m.get("name", "")), (" ×%d" % count) if count > 1 else "", sign_text, (" · " + left) if left != "" else ""]
		lines.append({"text": text, "good": weight >= 0.0, "tip": "%s (%s)" % [String(m.get("name", "")), left if left != "" else "enquanto durar"]})
	if moments.size() > MOMENTS_SHOWN:
		lines.append({"text": "+%d momentos" % (moments.size() - MOMENTS_SHOWN), "good": true, "tip": ""})
	return lines


static func _num(value: float) -> String:
	return NumText.decimal(value)


## O que falta para o momento acabar, em tempo de mundo: "3 h", "45 min", "2 d"; nulo (sem prazo) vira vazio.
static func remaining_text(ms: Variant) -> String:
	if ms == null:
		return ""
	var minutes := ceili(float(ms) / 60000.0)
	if minutes >= 2880:
		return "%d d" % int(round(minutes / 1440.0))
	if minutes >= 120:
		return "%d h" % int(round(minutes / 60.0))
	return "%d min" % maxi(1, minutes)


## #222: "Dinheiro 120 · Leva 3 Comida" (o que o motor diz; sem campo, nada). #456: com a mochila de verdade (`pack`), o resumo
## dela ("Leva: 2 comida, 1,5 L de água"); sem o campo (servidor antigo), o `carrying` de antes.
func set_purse(money: Variant, carrying: Variant, name_of: Callable, pack: Variant = null) -> void:
	var parts: Array[String] = []
	if money != null:
		parts.append("Dinheiro %s" % NumText.integer(int(money)))
	if pack is Dictionary:
		var line := PackView.card_line(pack, name_of)
		if line != "":
			parts.append(line)
	elif carrying is Dictionary and int(carrying.get("quantity", 0)) > 0:
		parts.append("Leva %d %s" % [int(carrying.quantity), String(name_of.call(int(carrying.resourceId))) if name_of.is_valid() else ""])
	purse_label.text = " · ".join(parts)
	purse_label.visible = not parts.is_empty()


## #263: o emprego e as contas como o motor diz (`career` da ficha): a linha do cartão e o painel da carreira.
func set_career(view: Variant) -> void:
	_set_turn_buttons(view)
	var lines := CareerPanel.card_lines(view)
	career_label.text = "\n".join(lines)
	career_label.visible = not lines.is_empty()
	career_panel.set_career(view)


## #267: "Ir agora" com a janela do turno aberta; "Pular para a volta do turno" com este corpo (ou alguém da casa) no trabalho e o motor deixando pular (sozinho no mundo).
var can_skip_time := false


func _set_turn_buttons(view: Variant) -> void:
	var job: Dictionary = view.get("job") if view is Dictionary and view.get("job") is Dictionary else {}
	var away := bool(job.get("away", false)) or view is Dictionary and view.get("errand") is Dictionary # #298: no mercado, no posto ou na loja também
	var mates_away: bool = view is Dictionary and view.get("mates") is Array and (view.mates as Array).any(func(m): return bool(m.get("away", false)))
	go_now_button.visible = bool(job.get("canGo", false)) and not away
	skip_button.visible = (away or mates_away) and can_skip_time and not away_panel.visible # com a cena dos dois fora, o pulo é o botão dela
	_show_turn_box()


func _show_turn_box() -> void:
	turn_box.visible = (go_now_button.visible or skip_button.visible) and not focus.on # #929


## #267: a cena de casa vazia: o aviso no centro, sem a figura; some quando alguém volta.
func set_both_away(on: bool, text: String) -> void:
	away_panel.visible = on
	away_label.text = text
	away_skip.visible = can_skip_time
	if on:
		skip_button.visible = false
		_show_turn_box()


func toggle_career() -> void:
	person.toggle("career")


func career_open() -> bool:
	return person.is_open("career")


## #259: a relação da oferta `person` sob a mira (ou nada: esconde). `now_ms` é o instante de mundo da última pose, para dizer "há 2 min".
func set_relation(offer: Dictionary, now_ms: int = 0) -> void:
	relation.show_for(offer, now_ms)


func set_clock(text: String) -> void:
	clock_label.text = text


## #260: a velocidade do tempo como o motor diz (`GET /players/{id}/time`: `canSkip`, `speed`, `maxSpeed`). Os botões só aparecem quando o
## jogador pode mudar o tempo (sozinho no mundo); com mais de um jogador somem. `maxSpeed` esconde as velocidades que o cenário não permite.
func set_speed(view: Dictionary) -> void:
	var can := bool(view.get("canSkip", false)) or bool(view.get("canSetSpeed", false))
	can_skip_time = bool(view.get("canSkip", false))
	if away_panel != null:
		away_skip.visible = can_skip_time and away_panel.visible
	if turn_box != null and not can_skip_time:
		skip_button.visible = false
		_show_turn_box()
	speed_box.visible = can
	alone = view.is_empty() or can # #240: o motor só segura o mundo para quem pode mudar o tempo (sozinho); sem leitura, sim
	engine_speed = int(view.get("speed", 1)) if view.get("speed") != null else 1
	skipping = bool(view.get("skipping", false)) # #535: o tempo pula (dormir, acelerar, crescer, ação longa): o Pular fica marcado
	var list: Array = TimeRuler.rungs_of(view)
	if speed_values.size() != list.size() + 1 or speed_values.slice(1) != list:
		speed_values = [0]
		speed_values.append_array(list)
	_speed_view = view
	var keys := list.size() if can else 0 # #543: sem poder mudar o tempo (outro jogador no mundo), a faixa não oferece as teclas do tempo
	if keys != _hint_speeds:
		_hint_speeds = keys
		_refresh_hints()
	show_clock()


## #634 (AD-413): o estado do relógio (ClockState): a pausa do admin, a janela aberta, o pulo, a pausa do jogador ou o tempo correndo.
func clock_state() -> String:
	return ClockState.of(admin_paused, blocked and alone, engine_speed, skipping)


## #634: o admin pausou (ou soltou) o mundo: a faixa de janela sai (o aviso do admin diz quem pausou) e a régua acende a pausa.
func set_admin_paused(on: bool) -> void:
	if on != admin_paused:
		admin_paused = on
		show_clock()


## #634: a faixa de pausa e o degrau aceso saem do mesmo estado: com uma janela aberta a faixa diz "pausado" e acende a pausa (o 1× não);
## no pulo, o Pular; correndo, a velocidade do motor. Exatamente um degrau aceso, nunca um que contradiga a faixa.
func show_clock() -> void:
	var state := clock_state()
	if pause_band != null:
		pause_band.visible = state == ClockState.HELD
		pause_label.text = pause_text(menu_panel != null and menu_panel.visible)
		place_pause_band()
	speed_now = ClockState.lit(state, engine_speed)
	if pause_button == null:
		return
	if state == ClockState.RUNNING:
		_running_speed = engine_speed
	pause_button.text = "▶" if speed_now == 0 else "II"
	pause_button.tooltip_text = "Soltar o tempo (%s)" % speed_text(_running_speed) if speed_now == 0 else TimeRuler.tooltip(0, 0, _speed_view)
	speed_button.text = "%s ▾" % ("Pausado" if speed_now == 0 else speed_text(speed_now))


## #1189: os degraus como itens do menu do relógio, com a marca no que vale agora (o mesmo de antes, um botão por degrau). O pulo só para
## quem pode pular. `held`: a lista aberta segura o mundo de quem joga sozinho (#240), então a marca é a da pausa. Parado, o degrau a que o
## tempo volta diz isso.
func speed_entries(held := false) -> Array:
	var out: Array = []
	var stopped := speed_now == 0 or (held and alone)
	var back := TimeRuler.SKIP if skipping else (engine_speed if engine_speed != 0 else _running_speed)
	for i in speed_values.size():
		var value := int(speed_values[i])
		var entry := {"id": "speed%d" % i, "text": "Pausa" if value == 0 else ("Pular o tempo" if value == TimeRuler.SKIP else speed_text(value)),
			"on": value == (0 if stopped else speed_now), "tip": TimeRuler.tooltip(value, i, _speed_view), "run": func(): speed_chosen.emit(value)}
		if value != 0:
			entry.text += "  ·  %s por segundo" % TimeRuler.rate_text(value, _speed_view)
			if stopped and value == back:
				entry.text += "  ·  volta a esta"
		elif stopped:
			entry.text = "Pausado agora"
		if i < PlayPrefs.RUNGS:
			entry["key"] = PlayPrefs.code("speed_%d" % i)
		if value == TimeRuler.SKIP and not can_skip_time:
			entry["off"] = "O tempo só pula quando você está sozinho no mundo"
		out.append(entry)
	return out


## #261: a lista de velocidades do motor (`speeds`; sem ela, 1..`maxSpeed` como na #260).
static func speeds_of(view: Dictionary) -> Array:
	return TimeRuler.speeds_of(view)


## #261: o texto de um botão de velocidade ("II" a pausa, "10×", #535: "Pular" o pulo) e a dica com a tecla (F1 a pausa, as outras pela ordem).
static func speed_text(value: int) -> String:
	return TimeRuler.label(value)


static func speed_tip(index: int, value: int) -> String:
	return TimeRuler.tooltip(value, index, {})


## #261: a velocidade do degrau `digit` (0 a pausa; a tecla dele é `speed_<digit>`, #1452; −1 é o pulo), ou NO_KEY se não há botão para ele.
func speed_for_key(digit: int) -> int:
	return int(speed_values[digit]) if digit >= 0 and digit < speed_values.size() else NO_KEY


func _clock_button(parent: Control, text: String, action: Callable) -> Button:
	var button := Button.new()
	button.text = text
	button.focus_mode = Control.FOCUS_NONE
	button.custom_minimum_size = Vector2(40, 30)
	for state in [["normal", Color(0.05, 0.06, 0.09, 0.72)], ["hover", Color(0.15, 0.17, 0.22, 0.85)], ["pressed", Color("b0873a")]]:
		var look := _style(state[1], 8)
		look.content_margin_left = 8
		look.content_margin_right = 8
		button.add_theme_stylebox_override(state[0], look)
	if action.is_valid():
		button.pressed.connect(action)
	parent.add_child(button)
	return button


## A dica sob a mira: "E  Comprar comida (5) · Banca", ou nada. `text` é a linha do motor ("Alvo: Verbo ...").
var _prompt_line := ""


## A dica do E só com a tela livre: sem janela, sem a roda do E e sem a roda de poderes, que abre no mesmo lugar.
func sync_prompt() -> void:
	prompt.visible = prompt.text != "" and not menu_panel.visible and not blocked and not (power_panel != null and power_panel.wheel_open)


func set_prompt(text: String) -> void:
	_prompt_line = text
	prompt.text = (PlayPrefs.label("interact") + "   " + prompt_text(text)) if text != "" else "" # #574: a tecla das Opções
	sync_prompt()


## #233: "Caio: Conversar" -> "Conversar · Caio" (verbo primeiro, o alvo depois).
static func prompt_text(line: String) -> String:
	var cut := line.find(": ")
	var note := line.find("(")
	if cut < 0 or (note >= 0 and note < cut): # #349: o ":" de dentro do parêntese é a nota ("Ir ao mercado (lista: 28)"), não o alvo
		return line
	var target := line.substr(0, cut)
	var verb := line.substr(cut + 2)
	return "%s · %s" % [verb, target] # #228: sem emoji: a fonte do jogo não tem o glifo (aparecia um quadrado)


## O título da roda: "1–8 escolhe" com várias linhas; #543: com uma só, "1 escolhe" (antes "1–1 escolhe").
static func wheel_title(count: int) -> String:
	var out := "B fecha" if PlayPrefs.on_pad else "Esc fecha" # #1308: as teclas do aparelho em uso
	if count <= 0:
		return "Nada ao alcance\n" + out
	return "O que fazer\n%s · %s" % ["A escolhe" if PlayPrefs.on_pad else ("1 escolhe" if count == 1 else "1–%d escolhe" % count), out]


## #228: raio da roda para `n` fatias de ângulo igual: cresce de WHEEL_MIN_RADIUS até nenhum botão (com WHEEL_GAP) tocar outro.
static func wheel_radius(n: int) -> float:
	var radius := WHEEL_MIN_RADIUS
	while radius < 600.0 and _wheel_overlaps(n, radius):
		radius += 6.0
	return radius


static func _wheel_overlaps(n: int, radius: float) -> bool:
	var rects := wheel_rects(n, radius)
	for rect in rects:
		if rect.grow(WHEEL_AIM_CLEAR).has_point(Vector2.ZERO):
			return true # cobre a mira
	for i in rects.size():
		for j in range(i + 1, rects.size()):
			if rects[i].grow(WHEEL_GAP * 0.5).intersects(rects[j].grow(WHEEL_GAP * 0.5)):
				return true
	return false


## #233/#228: o centro da fatia `i` de `n` (px do centro da tela): ângulo igual, a primeira no alto, em sentido horário.
static func wheel_offset(i: int, n: int, radius: float = -1.0) -> Vector2:
	var angle := -PI / 2.0 + TAU * float(i) / float(maxi(n, 1))
	return Vector2(cos(angle), sin(angle)) * (radius if radius > 0.0 else wheel_radius(n))


## #228: os retângulos dos botões da roda (px, a partir do centro da tela).
static func wheel_rects(n: int, radius: float = -1.0) -> Array[Rect2]:
	var r := radius if radius > 0.0 else wheel_radius(n)
	var out: Array[Rect2] = []
	for i in n:
		out.append(Rect2(wheel_offset(i, n, r) - WHEEL_BUTTON / 2.0, WHEEL_BUTTON))
	return out


## #233: a mochila como o motor diz (ficha): dinheiro e o que leva nas mãos; sem dado, "vazia". #456: com `pack`, o recipiente (ou as
## mãos), a barra de capacidade e uma linha com ícone por conteúdo; sem o campo, o comportamento de antes.
func set_inventory(money: Variant, carrying: Variant, name_of: Callable, pack: Variant = null) -> void:
	for child in inventory_box.get_children():
		inventory_box.remove_child(child)
		child.queue_free()
	var title := _label(18, Color("ffe9a6"))
	title.text = "Mochila"
	inventory_box.add_child(title)
	var coins := _label(15, Color.WHITE)
	coins.text = "Dinheiro: %s" % NumText.integer(int(money)) if money != null else "Dinheiro: —"
	inventory_box.add_child(coins)
	if pack is Dictionary:
		_pack_rows(pack, name_of)
		return
	var hands := _label(15, Color.WHITE)
	if carrying is Dictionary and int(carrying.get("quantity", 0)) > 0:
		hands.text = "Nas mãos: %d %s" % [int(carrying.quantity), String(name_of.call(int(carrying.resourceId))) if name_of.is_valid() else ""]
	else:
		hands.text = "Nas mãos: nada"
	inventory_box.add_child(hands)


## #456: o recipiente e o uso (texto e barra), depois uma linha por conteúdo (ícone e quantidade); nada levado diz "nada".
func _pack_rows(pack: Dictionary, name_of: Callable) -> void:
	var holder := _label(15, Color.WHITE)
	holder.name = "pack_container"
	holder.text = PackView.container_text(pack)
	inventory_box.add_child(holder)
	var fill := PackView.fill(pack)
	if fill >= 0.0:
		var bar := ProgressBar.new()
		bar.name = "pack_capacity"
		bar.min_value = 0.0
		bar.max_value = 1.0
		bar.step = 0.0
		bar.value = fill
		bar.show_percentage = false
		bar.custom_minimum_size = Vector2(240, 10)
		bar.mouse_filter = Control.MOUSE_FILTER_IGNORE
		bar.add_theme_stylebox_override("background", _style(Color(1, 1, 1, 0.12), 3))
		bar.add_theme_stylebox_override("fill", _style(Color("e0a43a") if fill > 0.85 else Color("5fb36b"), 3))
		inventory_box.add_child(bar)
		var room := _label(12, Color(1, 1, 1, 0.7))
		room.name = "pack_room"
		room.text = PackView.capacity_text(pack)
		inventory_box.add_child(room)
	var items := PackView.contents(pack)
	if items.is_empty():
		var empty := _label(15, Color(1, 1, 1, 0.7))
		empty.name = "pack_empty"
		empty.text = "Não leva nada"
		inventory_box.add_child(empty)
	for item in items:
		var row := HBoxContainer.new()
		row.name = "pack_item"
		row.add_theme_constant_override("separation", 6)
		row.mouse_filter = Control.MOUSE_FILTER_IGNORE
		row.add_child(NeedIcon.new(PackView.icon_of(item), Color("9fd0ff") if bool(item.get("liquid", false)) else Color("e0a43a")))
		var text := _label(15, Color.WHITE)
		text.text = PackView.amount_text(item, name_of) + (" (nas mãos)" if bool(item.get("inHands", false)) else "")
		row.add_child(text)
		inventory_box.add_child(row)


## #456: o texto que a mochila mostra (para testes e capturas): rótulos e linhas, na ordem.
func inventory_text() -> String:
	var lines: Array[String] = []
	for child in inventory_box.get_children():
		if child is Label:
			lines.append(String(child.text))
		elif child is HBoxContainer:
			for part in child.get_children():
				if part is Label:
					lines.append(String(part.text))
	return "
".join(lines)


## #235: as metas do motor: a mais urgente na linha do HUD e a lista toda no painel.
func set_goals(body: Dictionary) -> void:
	if int(body.get("npcId", -1)) != int(_goal_body.get("npcId", -1)):
		goals.start_clean() # #1444: outro corpo, outra vida
		goals.open_power = ""
	_goal_body = body
	_refresh_goal_label()
	goals.set_goals(body)


## #238: a linha da meta aponta o lado e a distância do passo "andar até" (o motor diz o lugar; a direção é a da câmera, a do WASD).
func set_goal_where(fine: Vector2, forward: Vector2) -> void:
	var step: Variant = GoalsPanel.shown_goal(_goal_body, goals.pinned).get("step") # #1444: a fixada, senão a mais urgente
	var next := ""
	if step is Dictionary and String(step.get("command", "")) == "go" and fine != Vector2.INF:
		var offset := Vector2(float(step.get("x", 0)) + 0.5, float(step.get("y", 0)) + 0.5) - fine
		next = PlayerGuide.where({"x": step.get("x", 0), "y": step.get("y", 0), "distance": int(round(offset.length()))}, fine, forward)
	if next != _goal_where:
		_goal_where = next
		_refresh_goal_label()


func _refresh_goal_label() -> void:
	var line := GoalsPanel.pinned_line(_goal_body, goals.pinned, _goal_where == "")
	goal_label.text = line if _goal_where == "" or line == "" else "%s (%s)" % [line, _goal_where]


func set_diary(body: Dictionary) -> void:
	goals.set_diary(body)


func toggle_goals() -> void:
	person.toggle("goals")


func goals_open() -> bool:
	return person.is_open("goals")


func toggle_inventory() -> void:
	person.toggle("backpack")


func inventory_open() -> bool:
	return person.is_open("backpack")


## As linhas do menu do E no modo de jogo: sem "Bater" (é o clique), as coisas primeiro e só as pessoas mais perto de `at`.
static func game_entries(all: Array, offers: Array, at: Vector2, look: Vector2 = Vector2.ZERO, focus: Dictionary = {}) -> Array:
	var near := {}
	for offer in offers:
		if String(offer.get("kind", "")) == "person":
			near[int(offer.id)] = at.distance_squared_to(Vector2(float(offer.get("x", 0)), float(offer.get("y", 0)))) if at != Vector2.INF else 0.0
	var who := int(focus.get("id", -1)) # #1504: a pessoa da mira (person_aim.gd): entra mesmo numa multidão, e em primeiro
	if near.has(who):
		near[who] = -1.0
	var people: Array = near.keys()
	people.sort_custom(func(a, b): return near[a] < near[b] or (near[a] == near[b] and a < b))
	people = people.slice(0, PEOPLE_MAX)
	var things: Array = []
	var persons: Array = []
	for entry in all:
		if String(entry.verb) == "strike":
			continue
		if String(entry.kind) == "person":
			if int(entry.id) in people:
				persons.append(entry)
		else:
			things.append(entry)
	persons.sort_custom(func(a, b): return people.find(int(a.id)) < people.find(int(b.id)))
	var out := aimed_first(things + persons, offers, at, look)
	var mine := func(e): return String(e.kind) == "person" and int(e.id) == who
	if out.any(mine) and (bool(focus.get("strong", false)) or String(out[0].kind) == "person"):
		out = out.filter(mine) + out.filter(func(e): return not mine.call(e))
	return out


const AIM_CONE := 0.6 ## cosseno mínimo entre o olhar e a direção do alvo (≈53°) para valer como "sob a mira"
const AIM_NEAR := 0.35 ## células: mais perto que isto o alvo está sob os pés, sem direção: vale pela ordem de sempre
const AIM_UNDER_WINS := 1.5 ## #280: a peça sob os pés (a cama) vence a mira que passa por ela até um alvo mais longe que isto (o sofá): o "E Sofá" ao lado da cama


## #243: a ação principal do E é a do alvo para onde a câmera aponta (a árvore realçada), não a da pessoa mais perto: entre as ofertas à
## frente do olhar (`look`, no chão, x e z), a que está mais bem alinhada vem primeiro (empate: a mais perto); as outras linhas seguem na
## ordem de antes, e a roda (segurar E) ainda lista todos, a pessoa incluída. Sem olhar ou sem nada à frente, a ordem não muda.
static func aimed_first(entries: Array, offers: Array, at: Vector2, look: Vector2) -> Array:
	if entries.size() < 2 or at == Vector2.INF or look.length() < 0.001:
		return entries
	var dir := look.normalized()
	var best_key := ""
	var best_score := -2.0
	var best_dist := INF
	var under_key := "" ## a peça (não pessoa) sob os pés
	for offer in offers:
		var spot := Vector2(float(offer.get("x", 0)) + 0.5, float(offer.get("y", 0)) + 0.5)
		if offer.get("fx") != null and offer.get("fy") != null:
			spot = Vector2(float(offer.fx), float(offer.fy))
		var to := spot - at
		var dist := to.length()
		if dist < AIM_NEAR:
			var near_key := "%s:%d" % [String(offer.get("kind", "")), int(offer.get("id", -1))]
			if not String(offer.get("kind", "")) in ["person", "errands"] and under_key == "" and _has_entry(entries, near_key): # #298: "Sair" (o corpo inteiro sai de casa) nunca é o E de baixo dos pés
				under_key = near_key
			continue
		var score := dir.dot(to / dist)
		if score < AIM_CONE:
			continue
		var key := "%s:%d" % [String(offer.get("kind", "")), int(offer.get("id", -1))]
		if not _has_entry(entries, key):
			continue
		if score > best_score + 0.0001 or (absf(score - best_score) <= 0.0001 and dist < best_dist):
			best_key = key
			best_score = score
			best_dist = dist
	if under_key != "" and (best_key == "" or best_dist > AIM_UNDER_WINS):
		best_key = under_key
	if best_key == "":
		return entries
	var front: Array = []
	var rest: Array = []
	for entry in entries:
		if "%s:%d" % [String(entry.kind), int(entry.id)] == best_key:
			front.append(entry)
		else:
			rest.append(entry)
	return front + rest


static func _has_entry(entries: Array, key: String) -> bool:
	for entry in entries:
		if "%s:%d" % [String(entry.kind), int(entry.id)] == key:
			return true
	return false


func show_menu(list: Array) -> void:
	_all_entries = list
	_page = 0
	_render_menu()


## #255: a roda mostra `MENU_MAX` linhas por vez; sobrando linhas, a última é "Mais ▸" (a próxima página, voltando à primeira ao fim).
static func page_of(all: Array, page: int) -> Array:
	if all.size() <= MENU_MAX:
		return all
	var per := MENU_MAX - 1
	var pages := ceili(float(all.size()) / per)
	var at := posmod(page, pages)
	var slice := all.slice(at * per, mini(all.size(), (at + 1) * per))
	slice.append({"text": "Mais ▸ (%d/%d)" % [at + 1, pages], "kind": "more", "id": at + 1, "verb": "more", "resource": -1})
	return slice


## #435: a roda em círculo só serve a rótulo curto; um rótulo que não cabe numa linha do botão põe a roda em lista vertical,
## cada linha com o texto quebrado em até duas linhas (o detalhe desce), do tamanho que a tela (em px lógicos) comporta.
static func menu_layout(texts: Array, viewport: Vector2, font: Font = null, font_size: int = 16) -> Dictionary:
	var f: Font = font if font != null else ThemeDB.fallback_font
	var n := texts.size()
	var circle := true
	for text in texts:
		if f.get_string_size(TranslationServer.translate("%d   %s" % [n, String(text)]), HORIZONTAL_ALIGNMENT_LEFT, -1, font_size).x > WHEEL_BUTTON.x - 24.0:
			circle = false
	if circle:
		var radius := wheel_radius(n)
		return {"list": false, "radius": radius, "rects": wheel_rects(n, radius), "font_size": font_size, "lines": 1}
	var width := clampf(viewport.x - 48.0, 232.0, 560.0)
	var avail := viewport.y - 2.0 * LIST_MARGIN - LIST_TITLE_H - LIST_REASON_H
	var size := font_size
	var rects: Array[Rect2] = []
	var result := {}
	while result.is_empty():
		var line_h := f.get_height(size)
		var gap := 4.0
		var heights: Array[float] = []
		var total := gap * maxf(n - 1, 0)
		for text in texts:
			var lines := mini(2, ceili(f.get_multiline_string_size(TranslationServer.translate("%d   %s" % [n, String(text)]), HORIZONTAL_ALIGNMENT_LEFT, width - 24.0, size).y / line_h))
			var h := maxf(line_h * lines + 8.0, 28.0)
			heights.append(h)
			total += h
		if total <= avail or size <= 11:
			var squeeze := minf(1.0, avail / total)
			var y := -total * squeeze / 2.0
			rects.clear()
			for h in heights:
				rects.append(Rect2(-width / 2.0, y, width, h * squeeze))
				y += h * squeeze + gap * squeeze
			result = {"list": true, "radius": 0.0, "rects": rects, "font_size": size, "lines": 2}
		size -= 1
	return result


func _render_menu() -> void:
	var list := page_of(_all_entries, _page)
	entries = list
	for child in menu_box.get_children():
		menu_box.remove_child(child)
		child.queue_free()
	var texts: Array = []
	for entry in list:
		texts.append(prompt_text(String(entry.text)))
	var vp := menu_viewport if menu_viewport != Vector2.ZERO else (size if is_inside_tree() else Vector2(1280, 720))
	var layout := menu_layout(texts, vp)
	var rects: Array[Rect2] = layout.rects
	var as_list: bool = layout.list
	var radius: float = layout.radius
	var top := rects[0].position.y if as_list else -(radius + WHEEL_BUTTON.y / 2.0)
	var bottom: float = (rects.back().end.y if as_list else radius + WHEEL_BUTTON.y / 2.0) if not rects.is_empty() else 0.0
	var title := _label(15, Color("ffe9a6"))
	title.text = wheel_title(list.size())
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	title.size = Vector2(240, 40)
	title.position = Vector2(-120, top - 52.0 if not as_list else top - LIST_TITLE_H) # #228: acima da roda, longe da mira
	menu_box.add_child(title)
	for i in list.size():
		var entry: Dictionary = list[i]
		var button := Button.new()
		button.text = "%d   %s" % [i + 1, texts[i]]
		button.focus_mode = Control.FOCUS_ALL if PlayPrefs.on_pad else Control.FOCUS_NONE # #1308: no controle, o direcional anda por elas
		if as_list:
			button.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
			button.clip_text = true
			button.alignment = HORIZONTAL_ALIGNMENT_LEFT
			button.add_theme_font_size_override("font_size", layout.font_size)
			button.custom_minimum_size = Vector2.ZERO
		button.size = rects[i].size if as_list else WHEEL_BUTTON
		button.position = rects[i].position if as_list else wheel_offset(i, list.size(), radius) - WHEEL_BUTTON / 2.0
		var look := _style(Color(0.05, 0.06, 0.09, 0.85), 16 if not as_list else 8)
		if as_list:
			look.content_margin_top = 4
			look.content_margin_bottom = 4
		button.add_theme_stylebox_override("normal", look)
		button.pressed.connect(func(): choose(entry))
		if bool(entry.get("dim", false)): # #259: o que não vale agora fica esmaecido; o motivo (do motor) aparece sob a roda
			button.modulate = Color(1, 1, 1, 0.5)
			button.tooltip_text = String(entry.get("reason", ""))
			button.mouse_entered.connect(func(): reason_label.text = String(entry.get("reason", "")))
		else:
			button.mouse_entered.connect(func(): reason_label.text = "")
		menu_box.add_child(button)
	if PlayPrefs.on_pad and not list.is_empty() and is_inside_tree():
		(menu_box.get_child(1) as Button).grab_focus()
	reason_label = _label(14, Color("ffb3a0"))
	reason_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	reason_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	reason_label.size = Vector2(420, 40)
	reason_label.position = Vector2(-210, bottom + 14.0)
	menu_box.add_child(reason_label)
	_menu_dim = list.any(func(e): return bool(e.get("dim", false)))
	if menu_back != null:
		var back := menu_back_rect()
		menu_back.position = back.position
		menu_back.size = back.size
	menu_panel.visible = true
	prompt.visible = false


var _menu_dim := false ## #635: alguma linha da roda está esmaecida: o motivo dela aparece sob a roda (o fundo o cobre)


## #635: o retângulo do fundo da roda: a união do título (com a dica "1 escolhe · Esc fecha"), das opções e, se houver linha esmaecida, do
## motivo, com folga. Em coordenadas da roda (o centro da tela é a origem).
func menu_back_rect() -> Rect2:
	var out := Rect2()
	var first := true
	for child in menu_box.get_children():
		if not child is Control or not (child as Control).visible or (child == reason_label and not _menu_dim):
			continue
		var rect := Rect2(child.position, (child as Control).size.max((child as Control).get_combined_minimum_size()))
		out = rect if first else out.merge(rect)
		first = false
	return out.grow(MENU_BACK_PAD) if not first else Rect2()


## Uma linha escolhida (clique ou tecla): "Mais ▸" só vira a página; o resto sobe para o HUD.
func choose(entry: Dictionary) -> void:
	if String(entry.get("verb", "")) == "more":
		_page = int(entry.id)
		_render_menu()
		return
	chosen.emit(entry)


func close_menu() -> void:
	menu_panel.visible = false
	sync_prompt()


func menu_open() -> bool:
	return menu_panel.visible


## Tecla 1–9 com o menu aberto: a linha dessa posição (ou {} se não há).
func entry_for_key(keycode: int) -> Dictionary:
	var index := keycode - KEY_1
	return entries[index] if index >= 0 and index < entries.size() else {}
