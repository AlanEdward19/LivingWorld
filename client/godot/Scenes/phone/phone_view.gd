extends PanelContainer
## #1366: a tela do celular. Só desenha o que o motor diz (`GET /players/{id}/phone`) e devolve o verbo de cada botão (`interact {kind:"phone"}`);
## candidatar-se usa a interação de trabalho que já existia. Nada aqui calcula preço, chance ou permissão.

const NumText := preload("res://Scenes/num_text.gd")
const APPS := [["people", "Contatos"], ["bank", "Banco\u2060"], ["jobs", "Vagas"], ["homes", "Imóveis"]] ## #1373: "\u2060" não aparece; separa o banco do dinheiro do banco de sentar na tradução
const DAYS := "%02dh às %02dh"
const SIZE := Vector2(430, 620)
const SOFT := Color(0.78, 0.84, 0.95)
const MINE := Color("9fe0b0")
const LACK := Color("f0b48a")

signal warning(text: String)

var api
var player_of: Callable
var is_open := false
var known_for := "" ## o jogador de quem o motor já disse se tem celular
var exists := false ## o que ele disse: o mundo tem celular e esta pessoa tem idade
var data: Dictionary = {}
var app_id := "people"
var contact := -1 ## a conversa aberta
var sure := "" ## o verbo que espera a confirmação (sair do emprego, entregar as chaves)
var note := ""
var busy := false
var _list: VBoxContainer
var _title: Label
var _note: Label
var _tabs: HBoxContainer


func _init() -> void:
	name = "Phone"
	visible = false
	custom_minimum_size = SIZE
	set_anchors_preset(Control.PRESET_CENTER)
	grow_horizontal = Control.GROW_DIRECTION_BOTH
	grow_vertical = Control.GROW_DIRECTION_BOTH
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 8)
	add_child(box)
	var top := HBoxContainer.new()
	box.add_child(top)
	_title = Label.new()
	_title.add_theme_font_size_override("font_size", 20)
	_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	top.add_child(_title)
	var shut := _button("Fechar", func(): close())
	shut.name = "close"
	top.add_child(shut)
	_tabs = HBoxContainer.new()
	box.add_child(_tabs)
	for pair in APPS:
		var tab := _button(pair[1], func(): show_app(pair[0]))
		tab.name = pair[0]
		tab.toggle_mode = true
		tab.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		_tabs.add_child(tab)
	_note = _label("", MINE)
	box.add_child(_note)
	var scroll := ScrollContainer.new()
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	box.add_child(scroll)
	_list = VBoxContainer.new()
	_list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_list.add_theme_constant_override("separation", 6)
	scroll.add_child(_list)


func toggle() -> void:
	if is_open:
		close()
	else:
		open()


func open() -> bool:
	if busy:
		return false
	note = ""
	if not await _read():
		return false
	is_open = true
	visible = true
	_draw_app()
	return true


func close() -> void:
	is_open = false
	visible = false
	sure = ""


func show_app(id: String) -> void:
	app_id = id
	contact = -1
	sure = ""
	note = ""
	_draw_app()


## Pergunta ao motor, sem aviso na tela, se quem se conduz agora tem celular: é o que mostra ou esconde o botão.
func ask() -> void:
	if not busy:
		await _read(true)


func forget() -> void:
	known_for = ""
	exists = false


func _read(quiet := false) -> bool:
	busy = true
	var player: String = player_of.call()
	var reply: Dictionary = await api.player_phone(player)
	busy = false
	if int(reply.status) in [200, 404]:
		known_for = player
		exists = int(reply.status) == 200
	if int(reply.status) != 200 or not reply.body is Dictionary:
		if not quiet:
			warning.emit(_why(reply, "O celular está sem sinal agora."))
		return false
	data = reply.body
	return true


## Manda o verbo ao motor e relê o celular; o motivo da recusa aparece no próprio celular.
func act(verb: String, kind: String = "phone", id: int = 0) -> void:
	if busy:
		return
	if verb in ["quit", "leave"] and sure != verb:
		sure = verb
		_draw_app()
		return
	sure = ""
	busy = true
	var reply: Dictionary = await api.player_interact(player_of.call(), kind, id, verb)
	busy = false
	var done := int(reply.status) == 200
	var text: String = _text(reply.body.get("note")) if done and reply.body is Dictionary else _why(reply, "Não deu certo.")
	if done:
		await _read()
	note = text
	_note.modulate = Color.WHITE if done else LACK
	if is_open:
		_draw_app()


## Vai a pé ver o imóvel: a rota é do motor.
func visit(offer: Dictionary) -> void:
	if busy:
		return
	busy = true
	var reply: Dictionary = await api.player_go(player_of.call(), {"buildingId": int(offer.building)}, String(offer.name))
	busy = false
	if int(reply.status) == 200:
		close()
	else:
		note = _why(reply, "Não há caminho até lá.")
		_draw_app()


# --- as telas --------------------------------------------------------------------------------------------------------------------------------------

func _draw_app() -> void:
	_title.text = _text(data.get("name", "Celular"))
	_note.text = note
	_note.visible = note != ""
	for tab in _tabs.get_children():
		tab.button_pressed = String(tab.name) == app_id
	for child in _list.get_children():
		_list.remove_child(child)
		child.queue_free()
	match app_id:
		"people":
			_people()
		"bank":
			_bank()
		"jobs":
			_jobs()
		"homes":
			_homes()


func _people() -> void:
	var people: Array = data.get("contacts", [])
	for person in people:
		if int(person.id) == contact:
			_chat(person)
			return
	if people.is_empty():
		_say("Ninguém nos contatos ainda. Converse com as pessoas na rua: quem você conhece aparece aqui.")
	for person in people:
		var waiting: bool = person.notes.any(func(n: Dictionary) -> bool: return bool(n.canAnswer))
		var relation := _text(person.relation)
		var row := _button("%s%s%s" % [person.name, "  ·  " + relation if relation != "" else "", "  ·  espera resposta" if waiting else ""], func():
			contact = int(person.id)
			_draw_app())
		row.name = "contact_%d" % int(person.id)
		row.alignment = HORIZONTAL_ALIGNMENT_LEFT
		_list.add_child(row)


func _chat(person: Dictionary) -> void:
	var back := _button("‹ Contatos", func(): show_app("people"))
	back.name = "back"
	_list.add_child(back)
	_head(String(person.name))
	for one in person.notes:
		_say("%s%s  (%s)" % ["Você: " if one.mine else "", one.text, one.when], MINE if one.mine else Color.WHITE)
		if _text(one.get("reply")) != "":
			_say("%s%s" % ["" if one.mine else "Você: ", one.reply], Color.WHITE if one.mine else MINE)
		elif one.canAnswer:
			var row := HBoxContainer.new()
			_list.add_child(row)
			row.add_child(_button("Responder bem", func(): act("answer:%d:yes" % int(one.id))))
			row.add_child(_button("Agora não", func(): act("answer:%d:no" % int(one.id))))
	_head("Mandar mensagem")
	for choice in person.messages:
		var button := _button(String(choice.label), func(): act(String(choice.verb)))
		button.disabled = _text(choice.get("why")) != ""
		button.tooltip_text = _text(choice.get("why"))
		_list.add_child(button)
	_head("Mandar dinheiro")
	var line := HBoxContainer.new()
	_list.add_child(line)
	var spin := SpinBox.new()
	spin.name = "amount"
	spin.min_value = 1
	spin.max_value = maxi(1, mini(int(data.bank.wallet), int(data.bank.maxTransfer)))
	spin.value = mini(10, int(spin.max_value))
	line.add_child(spin)
	var send := _button("Enviar", func(): act("send:%d:%d" % [int(person.id), int(spin.value)]))
	send.name = "send"
	send.disabled = int(data.bank.wallet) < 1
	line.add_child(send)


func _bank() -> void:
	var bank: Dictionary = data.bank
	_head("Você tem %s" % coins(int(bank.wallet)))
	_say("A casa toda junta: %s." % coins(int(bank.house)))
	_head("Contas")
	if bank.bills.is_empty():
		_say("Nenhuma conta por enquanto.")
	for bill in bank.bills:
		var due := int(bill.open) + int(bill.fee)
		_say("%s: %s. %s%s" % [bill.name, coins(due) if due > 0 else "em dia", _text(bill.dueText), "  Cortada." if bill.cut else ""], LACK if bill.late else SOFT)
		if int(bill.get("savingsTax", 0)) > 0:
			_say("Inclui %s de imposto sobre a poupança da casa: o cofre da cidade está abaixo da reserva." % coins(int(bill.savingsTax)))
		if due > 0:
			_list.add_child(_button("Pagar %s" % coins(due), func(): act("pay:%s" % bill.id)))
	_head("Extrato")
	if bank.moves.is_empty():
		_say("Nada entrou nem saiu ainda.")
	for move in bank.moves:
		_say("%s%s  ·  %s  ·  %s" % ["+" if int(move.amount) > 0 else "−", NumText.integer(absi(int(move.amount))), move.text, move.when], MINE if int(move.amount) > 0 else SOFT)


func _jobs() -> void:
	var work: Dictionary = data.work
	var job: Variant = work.get("job")
	if job is Dictionary:
		_head("Seu trabalho: %s" % _text(job.get("title")))
		_say("%s por hora, %s." % [coins(int(job.get("wagePerHour", 0))), DAYS % [int(job.get("startHour", 0)), (int(job.get("startHour", 0)) + int(job.get("hours", 0))) % 24]])
		if _text(job.get("nextTitle")) != "":
			_say("Próximo cargo: %s, %s por hora. Turnos bons: %d de %d (nota acima de %d)." % [job.nextTitle, coins(int(job.get("nextWagePerHour", 0))), int(job.get("good", 0)), int(job.get("promoteAfter", 0)), int(job.get("promoteAt", 0))], MINE)
		_list.add_child(_button("Confirmar: deixar o emprego" if sure == "quit" else "Pedir demissão…", func(): act("quit")))
	_head("Vagas abertas")
	if not work.searched:
		_say("Procure para ver as vagas de hoje e a sua chance em cada uma.")
	elif work.listings.is_empty():
		_say("Nenhuma vaga aberta hoje. Tente amanhã.")
	var look := _button("Procurar vagas" if not work.searched else "Procurar de novo", func(): act("search"))
	look.name = "search"
	_list.add_child(look)
	for one in work.listings:
		_say("%s (%s)\n%s por hora, %s. Chance de %d%%." % [one.title, one.careerName, coins(int(one.wagePerHour)), DAYS % [int(one.startHour), (int(one.startHour) + int(one.hours)) % 24], roundi(float(one.chance) * 100.0)])
		_list.add_child(_button("Candidatar-se", func(): act("apply:%s@%d" % [one.career, int(one.employer)], "job", _me())))
	_head("Aonde cada carreira leva")
	for career in work.careers:
		var steps: Array = career.levels.map(func(l: Dictionary) -> String: return "%s (%s/h%s)" % [l.title, NumText.integer(int(l.wagePerHour)), ", habilidade %d" % int(l.minSkill) if float(l.minSkill) > 0.0 else ""])
		_say("%s%s: %s" % [career.name, "" if career.get("here", true) else " (sem vaga nesta cidade)", " → ".join(steps)], SOFT)


func _homes() -> void:
	var housing: Dictionary = data.housing
	_say(String(housing.now))
	if housing.canLeave:
		_list.add_child(_button("Confirmar: entregar as chaves e ficar sem teto" if sure == "leave" else "Entregar as chaves…", func(): act("leave")))
	_head("Para alugar")
	if housing.offers.is_empty():
		_say("Nada anunciado agora.")
	for offer in housing.offers:
		_say("%s  ·  %s a cada %d dias\n%s  ·  dono: %s  ·  %s" % [offer.name, coins(int(offer.rent)), int(housing.everyDays), NumText.count(int(offer.floors), "andar", "andares"), offer.landlord,
			"cabe mais %s" % NumText.count(int(offer.free), "família", "famílias")])
		var row := HBoxContainer.new()
		_list.add_child(row)
		row.add_child(_button("Ir ver", func(): visit(offer)))
		var rent := _button("Alugar e mudar", func(): act(String(offer.verb)))
		rent.name = "rent_%d" % int(offer.building)
		rent.tooltip_text = "Paga o primeiro período agora: %s" % coins(int(offer.rent))
		row.add_child(rent)


# --- peças ------------------------------------------------------------------------------------------------------------------------------------------

func _me() -> int:
	return int(data.get("id", 0))


static func coins(amount: int) -> String:
	return NumText.count(amount, "moeda", "moedas")


static func _text(value: Variant) -> String:
	return "" if value == null else str(value)


static func _why(reply: Dictionary, fallback: String) -> String:
	var body: Variant = reply.get("body")
	var text := _text(body.get("error")) if body is Dictionary else ""
	for prefix in ["conflict:", "not_found:", "invalid:"]:
		text = text.trim_prefix(prefix)
	text = text.strip_edges()
	return fallback if text == "" else text[0].to_upper() + text.substr(1)


func _head(text: String) -> void:
	var label := _label(text, Color.WHITE)
	label.add_theme_font_size_override("font_size", 17)
	_list.add_child(label)


func _say(text: String, color: Color = SOFT) -> void:
	_list.add_child(_label(text, color))


static func _label(text: String, color: Color) -> Label:
	var label := Label.new()
	label.text = text
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.add_theme_color_override("font_color", color)
	return label


static func _button(text: String, pressed: Callable) -> Button:
	var button := Button.new()
	button.text = text
	button.pressed.connect(pressed)
	return button
