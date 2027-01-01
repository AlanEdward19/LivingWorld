extends PanelContainer
## Console de admin (ADR-0015): pausa com motivo e teto, retomada, velocidade, busca de NPC e auditoria. Só existe quando
## `LW_ADMIN_TOKEN` está definido (o transporte manda `X-Admin-Token`); o operador se identifica em `X-Admin-Actor`.
## Quem decide é o servidor: aqui se valida o óbvio (motivo, 1..teto) e se mostra o 400/403 que ele devolver.
const WorldTime := preload("res://Contract/world_time.gd")

signal resuming() ## #1033: este jogo vai soltar o mundo
signal closed()
signal warning(text: String)
signal npc_selected(id: int)
signal family_requested()

const MAX_PAUSE_DAYS := 30 ## espelha SimulationHost.MaxAdminPauseDays; o servidor continua sendo o juiz (400)
const DEFAULT_PAUSE_DAYS := 7
const WorldEditor := preload("res://Scenes/world_editor.gd")
const WholeRows := preload("res://Scenes/whole_rows.gd") ## #643: a lista da auditoria termina numa linha inteira
const KINDS := [["name", "nome"], ["city", "cidade"], ["profession", "profissão (número)"]]

var api
var calendar_of: Callable = func() -> Dictionary: return {"hoursPerDay": 24}
var date_of: Callable = func(tick: int) -> String: return "tick %d" % tick
var is_open := false
var actor := "admin"
var pause_info: Dictionary = {} ## última pausa feita POR ESTE cliente: {actor, reason, pausedAtTick}
var state_text := ""
var search_text := ""
var hits: Array = []
var audit_rows: Array = [] ## [String]
var audit_state := ""
var actor_input: LineEdit
var reason_input: LineEdit
var max_spin: SpinBox
var speed_spin: SpinBox
var pause_button: Button
var resume_button: Button
var speed_button: Button
var search_input: LineEdit
var kind_option: OptionButton
var search_button: Button
var result_list: ItemList
var audit_from: SpinBox
var audit_button: Button
var tabs: TabContainer
var create_state := ""
var location_type_spin: SpinBox
var cell_x_spin: SpinBox
var cell_y_spin: SpinBox
var vacancies_spin: SpinBox
var treasury_spin: SpinBox
var workplace_button: Button
var family_button: Button
var _create_state: Label
var _state: Label
var _search_state: Label
var _audit_list: VBoxContainer
var _audit_status: Label


func _init() -> void:
	visible = false
	var box := VBoxContainer.new()
	add_child(box)
	var header := HBoxContainer.new()
	box.add_child(header)
	var title := Label.new()
	title.text = "Console de admin"
	title.add_theme_font_size_override("font_size", 20)
	title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	header.add_child(title)
	var who := Label.new()
	who.text = "operador"
	header.add_child(who)
	actor_input = LineEdit.new()
	actor_input.text = actor
	actor_input.custom_minimum_size.x = 120
	actor_input.text_changed.connect(func(text: String): actor = text.strip_edges() if text.strip_edges() != "" else "admin")
	header.add_child(actor_input)
	var close_button := Button.new()
	close_button.text = "Fechar"
	visibility_changed.connect(func(): close_button.text = "Fechar (%s)" % preload("res://Scenes/play_prefs.gd").label("admin")) # a tecla de agora
	close_button.pressed.connect(func(): close())
	header.add_child(close_button)
	tabs = TabContainer.new()
	tabs.size_flags_vertical = Control.SIZE_EXPAND_FILL
	box.add_child(tabs)
	_build_world_tab()
	_build_create_tab()
	_build_search_tab()
	_build_audit_tab()


## #1167: este mundo tem linhas do tempo, e quem administra vai a qualquer dia e a qualquer linha por aqui.
func offer_lines(action: Callable) -> void:
	var lines := Button.new()
	lines.text = "Linhas do tempo"
	lines.tooltip_text = "Voltar a um dia, mudar de linha, comparar e apagar"
	lines.pressed.connect(action)
	actor_input.get_parent().add_child(lines)
	actor_input.get_parent().move_child(lines, 1)


func open() -> void:
	is_open = true
	visible = true
	var hours := _hours_per_day()
	max_spin.max_value = hours * MAX_PAUSE_DAYS
	max_spin.value = hours * DEFAULT_PAUSE_DAYS


func close() -> void:
	if not is_open:
		return
	is_open = false
	visible = false
	closed.emit()


func _hours_per_day() -> int:
	return int(calendar_of.call().get("hoursPerDay", 24))


# --- mundo: pausa, retomada, velocidade -----------------------------------------

func _build_world_tab() -> void:
	var tab := VBoxContainer.new()
	tab.name = "Mundo"
	tabs.add_child(tab)
	reason_input = LineEdit.new()
	reason_input.placeholder_text = "motivo da pausa (obrigatório)"
	tab.add_child(reason_input)
	var row := HBoxContainer.new()
	tab.add_child(row)
	var label := Label.new()
	label.text = "Retoma sozinho em (horas reais)"
	row.add_child(label)
	max_spin = SpinBox.new()
	max_spin.min_value = 1
	max_spin.max_value = 24 * MAX_PAUSE_DAYS
	max_spin.value = 24 * DEFAULT_PAUSE_DAYS
	row.add_child(max_spin)
	pause_button = Button.new()
	pause_button.text = "Pausar o mundo"
	pause_button.pressed.connect(func(): pause())
	row.add_child(pause_button)
	resume_button = Button.new()
	resume_button.text = "Retomar"
	resume_button.pressed.connect(func(): resume())
	row.add_child(resume_button)
	var speed_row := HBoxContainer.new()
	tab.add_child(speed_row)
	var speed_label := Label.new()
	speed_label.text = "Velocidade (ticks/s)"
	speed_row.add_child(speed_label)
	speed_spin = SpinBox.new()
	speed_spin.min_value = 0.5
	speed_spin.max_value = 1000
	speed_spin.step = 0.5
	speed_spin.value = 1
	speed_row.add_child(speed_spin)
	speed_button = Button.new()
	speed_button.text = "Aplicar"
	speed_button.pressed.connect(func(): set_speed(speed_spin.value))
	speed_row.add_child(speed_button)
	_state = Label.new()
	_state.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_state.custom_minimum_size.x = 520
	tab.add_child(_state)


func pause() -> void:
	var reason := reason_input.text.strip_edges()
	if reason == "":
		_set_state("Informe o motivo da pausa.")
		return
	var ceiling := _hours_per_day() * MAX_PAUSE_DAYS
	var max_ticks := int(max_spin.value)
	if max_ticks < 1 or max_ticks > ceiling:
		_set_state("O teto da pausa deve ficar entre 1 e %d horas." % ceiling)
		return
	var response: Dictionary = await api.admin_pause(actor, reason, max_ticks)
	if response.ok:
		pause_info = {"actor": String(response.body.get("actor", actor)), "reason": reason, "pausedAtTick": WorldTime.hours_of(response.body, "pausedAtMs")}
		_set_state("Pausado por %s desde %s: %s (retoma sozinho em %d h reais)." % [pause_info.actor, date_of.call(pause_info.pausedAtTick), reason, max_ticks])
	else:
		_fail(response)


func resume() -> void:
	resuming.emit()
	var response: Dictionary = await api.admin_resume(actor)
	if response.ok:
		pause_info = {}
		_set_state("Mundo retomado.")
	else:
		_fail(response)


func set_speed(ticks_per_second: float) -> void:
	if ticks_per_second <= 0.0:
		_set_state("A velocidade deve ser positiva.")
		return
	var response: Dictionary = await api.admin_speed(actor, ticks_per_second)
	if response.ok:
		_set_state("Velocidade: %s ticks/s." % str(ticks_per_second))
	else:
		_fail(response)


## Faixa do topo para TODOS quando o mundo está pausado. Quem pausou e por quê vem de `GET /simulation/status` (ADR-0027), não
## do que este cliente fez: vale também para a pausa de outro operador.
func pause_banner(status: Dictionary) -> String:
	if not bool(status.get("isPaused", false)):
		return ""
	if status.get("pausedBy") == null:
		return "Mundo pausado"
	var reason := String(status.get("pauseReason", ""))
	return "Pausado por %s desde %s%s" % [String(status.pausedBy), date_of.call(WorldTime.hours_of(status, "pausedAtMs")), ": " + reason if reason != "" else ""]


## O relógio voltou a andar (retomada de outro operador ou teto vencido): esquece a pausa lembrada.
func note_running() -> void:
	pause_info = {}


func _failure(response: Dictionary) -> String:
	match response.status:
		403:
			return "Acesso negado: confira o token de admin (LW_ADMIN_TOKEN)."
		400:
			return "O servidor recusou: %s" % (String(response.body.get("error", "")) if response.body is Dictionary else "pedido inválido")
		409:
			return "O mundo está em pausa de admin: retome antes de criar."
	return "Não foi possível concluir (erro %d)." % response.status


func _set_state(text: String) -> void:
	state_text = text
	_state.text = text


## Falha do servidor: mostra na aba e avisa por toast.
func _fail(response: Dictionary) -> void:
	_set_state(_failure(response))
	warning.emit(state_text)


# --- criar com o mundo rodando (ADR-0033) -------------------------------------------

func _build_create_tab() -> void:
	var tab := VBoxContainer.new()
	tab.name = "Criar"
	tabs.add_child(tab)
	var family_label := Label.new()
	family_label.text = "Família e pessoas chegam à cidade mais antiga, com os mesmos campos do criador de mundo."
	family_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	tab.add_child(family_label)
	family_button = Button.new()
	family_button.text = "Criar família…"
	family_button.pressed.connect(func(): family_requested.emit())
	tab.add_child(family_button)
	var place_label := Label.new()
	place_label.text = "Local de trabalho"
	tab.add_child(place_label)
	location_type_spin = _spin(tab, "Tipo de local (número)", 1, 0, 999)
	cell_x_spin = _spin(tab, "Célula X", 0, 0, 999)
	cell_y_spin = _spin(tab, "Célula Y", 0, 0, 999)
	vacancies_spin = _spin(tab, "Vagas", 4, 1, 999)
	treasury_spin = _spin(tab, "Caixa inicial", 1000, 0, 100000000)
	workplace_button = Button.new()
	workplace_button.text = "Fundar local de trabalho"
	workplace_button.pressed.connect(func(): create_workplace())
	tab.add_child(workplace_button)
	_create_state = Label.new()
	_create_state.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_create_state.custom_minimum_size.x = 520
	tab.add_child(_create_state)


func _spin(parent: Control, text: String, value: float, minimum: float, maximum: float) -> SpinBox:
	var row := HBoxContainer.new()
	parent.add_child(row)
	var label := Label.new()
	label.text = text
	label.custom_minimum_size.x = 170
	row.add_child(label)
	var spin := SpinBox.new()
	spin.min_value = minimum
	spin.max_value = maximum
	spin.value = value
	row.add_child(spin)
	return spin


## Uma chamada por família; o servidor valida tudo (o mesmo loader do cenário) e o resumo diz quantas chegaram.
func create_households(families: Array) -> void:
	var arrived := 0
	var people := 0
	for family in families:
		var response: Dictionary = await api.admin_create_household(actor, WorldEditor.household_body(family))
		if not response.ok:
			_say_create(_failure(response) + (" (%s já tinham chegado)" % preload("res://Scenes/num_text.gd").count(arrived, "família", "famílias") if arrived > 0 else ""))
			warning.emit(create_state)
			return
		arrived += 1
		people += response.body.npcIds.size()
	var num := preload("res://Scenes/num_text.gd") # #534: plural pela contagem
	_say_create("%s %s (%s)." % [num.count(arrived, "família", "famílias"), "chegou" if arrived == 1 else "chegaram", num.count(people, "pessoa", "pessoas")] if arrived > 0 else "Nenhuma família para criar.")


func create_workplace() -> void:
	var body := WorldEditor.workplace_body(
		int(location_type_spin.value), Vector2i(int(cell_x_spin.value), int(cell_y_spin.value)),
		int(vacancies_spin.value), int(treasury_spin.value))
	var response: Dictionary = await api.admin_create_workplace(actor, body)
	if not response.ok:
		_say_create(_failure(response))
		warning.emit(create_state)
		return
	_say_create("Local de trabalho fundado na célula (%d, %d)." % [int(response.body.x), int(response.body.y)])


func _say_create(text: String) -> void:
	create_state = text
	_create_state.text = text


# --- busca -----------------------------------------------------------------------

func _build_search_tab() -> void:
	var tab := VBoxContainer.new()
	tab.name = "Busca"
	tabs.add_child(tab)
	var row := HBoxContainer.new()
	tab.add_child(row)
	search_input = LineEdit.new()
	search_input.placeholder_text = "buscar NPC"
	search_input.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	search_input.text_submitted.connect(func(_text: String): search())
	row.add_child(search_input)
	kind_option = OptionButton.new()
	for kind in KINDS:
		kind_option.add_item(kind[1])
	row.add_child(kind_option)
	search_button = Button.new()
	search_button.text = "Buscar"
	search_button.pressed.connect(func(): search())
	row.add_child(search_button)
	_search_state = Label.new()
	_search_state.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	tab.add_child(_search_state)
	result_list = ItemList.new()
	result_list.size_flags_vertical = Control.SIZE_EXPAND_FILL
	result_list.custom_minimum_size.y = 120
	result_list.item_selected.connect(func(index: int): npc_selected.emit(int(hits[index].id)))
	tab.add_child(result_list)


func search() -> void:
	var query := search_input.text.strip_edges()
	hits = []
	result_list.clear()
	if query == "":
		_search_say("Digite o que buscar.")
		return
	var kind: String = KINDS[kind_option.selected][0]
	var response: Dictionary = await api.admin_search(actor, query, kind)
	if not response.ok:
		_search_say(_failure(response))
		warning.emit(search_text)
		return
	hits = response.body
	if hits.is_empty():
		_search_say("Nenhum NPC encontrado.")
		return
	_search_say("%d encontrados. Clique para abrir a ficha." % hits.size())
	for hit in hits:
		result_list.add_item("#%d · %s · %s · ofício %d%s" % [int(hit.id), hit.name, hit.city if hit.city != "" else "sem cidade", int(hit.professionId), "" if hit.alive else " · já morreu"]) # #593: sem gênero


func _search_say(text: String) -> void:
	search_text = text
	_search_state.text = text


# --- auditoria -------------------------------------------------------------------

func _build_audit_tab() -> void:
	var tab := VBoxContainer.new()
	tab.name = "Auditoria"
	tabs.add_child(tab)
	var row := HBoxContainer.new()
	tab.add_child(row)
	var label := Label.new()
	label.text = "A partir do tick"
	row.add_child(label)
	audit_from = SpinBox.new()
	audit_from.min_value = 0
	audit_from.max_value = 1000000000
	row.add_child(audit_from)
	audit_button = Button.new()
	audit_button.text = "Carregar"
	audit_button.pressed.connect(func(): load_audit())
	row.add_child(audit_button)
	_audit_status = Label.new()
	tab.add_child(_audit_status)
	# #643: as linhas quebram na largura do console (antes corriam além da borda e eram cortadas à direita) e a de baixo fica inteira
	var scroll := ScrollContainer.new()
	scroll.custom_minimum_size.y = 120
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	_audit_list = VBoxContainer.new()
	_audit_list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.add_child(_audit_list)
	var rows := WholeRows.new()
	rows.size_flags_vertical = Control.SIZE_EXPAND_FILL
	rows.hold(scroll, _audit_list)
	tab.add_child(rows)


func load_audit() -> void:
	audit_rows = []
	for child in _audit_list.get_children():
		_audit_list.remove_child(child)
		child.queue_free()
	var response: Dictionary = await api.admin_audit(actor, int(audit_from.value))
	if not response.ok:
		_audit_say(_failure(response))
		warning.emit(audit_state)
		return
	if response.body.is_empty():
		_audit_say("Nenhuma ação registrada a partir deste tick.")
		return
	_audit_say("%d ações." % response.body.size())
	for entry in response.body:
		var detail := String(entry.detail)
		var line := "%s · %s · %s · %s%s" % [date_of.call(WorldTime.hours_of(entry, "atMs")), entry.actor, entry.action, entry.target, (" · " + detail) if detail != "" else ""]
		audit_rows.append(line)
		var label := Label.new()
		label.text = line
		label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		_audit_list.add_child(label)


func _audit_say(text: String) -> void:
	audit_state = text
	_audit_status.text = text
