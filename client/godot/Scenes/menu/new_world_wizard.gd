extends Control
## Mundo livre como jornada em passos: começo (lugar, tamanho e época) → nome e semente → pessoas → planta → resumo, com Voltar/Avançar,
## barra de progresso e "Surpreenda-me" (preenche tudo). "Personalizar" é um desvio opcional a partir do mapa. Guarda o
## rascunho do cenário (texto cru do período com as escolhas) e só fala com a API pelo ApiClient. Criar usa a criação em
## segundo plano do servidor (AD-175) e repassa as etapas reais dele (`creation_progress`); API antiga cai na criação de uma vez.

signal cancelled()
signal creating() ## pedido de criação enviado (o menu mostra o carregamento)
signal created(touchup: bool) ## o servidor criou o mundo
signal create_failed()
signal map_previewed(body: Dictionary) ## mapa real para o fundo 3D do menu
signal family_requested()
signal plan_requested(workplace: int) ## #46: desenhar a planta do local de trabalho dado
signal powers_requested()
signal creation_progress(index: int, count: int, text: String) ## etapa real da criação, dita pelo servidor

const JsonRaw := preload("res://Contract/json_raw.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Pages := preload("res://Scenes/menu/wizard_pages.gd")
const PeriodArt := preload("res://Scenes/menu/period_art.gd")
const CustomizePanel := preload("res://Scenes/menu/customize_panel.gd")
const WorldEditor := preload("res://Scenes/world_editor.gd")
const UiSounds := preload("res://Scenes/menu/ui_sounds.gd")

const STEP_NAMES: Array[String] = ["Começo", "Nome", "Pessoas", "Planta", "Resumo"]
const MAP_STEP := 3
const SUMMARY_STEP := 4
const CUSTOM_STEP := 5 ## fora da barra: desvio opcional
const MAX_SEED := 999999999
const MAX_POLLS := 2400 ## consultas do andamento da criação antes de desistir (com 0,25 s: 10 minutos)

var api
var step := 0
var periods: Array = [] ## os do Mundo livre, que viram cartão
var every: Array = [] ## #1435: todos os que o servidor tem: um roteiro (`period:`) ainda abre os que não estão no menu
var period_ids: Array[String] = []
var selected_period := ""
var life_id := "" ## #1435: a vida escolhida no Modo carreira
var start_npc := -1 ## em quem se entra, dito pelo servidor ao criar
var world_name := ""
var seed_value := 1
var draft := "" ## cenário do período em texto cru, com as escolhas aplicadas (ver WorldEditor)
var professions: Dictionary = {}
var skills: Dictionary = {}
var location_names: Dictionary = {} ## #225: id do tipo de local -> nome que o período dá (`descriptors.locationType` do catálogo)
var touchup_after := false
var timelines := false ## #695: o mundo nasce com o bloco Multiverse (voltar no tempo)
var timelines_check: CheckButton
var preview_body: Dictionary = {}
var wardrobe := "" ## #575: a época do lugar escolhido (`Presentation.Wardrobe`), para o fundo 3D da planta
var busy := false
var start_running := false ## pedir o mundo já rodando (só com o token de admin da sessão; o menu decide)
var poll_seconds := 0.25 ## intervalo entre as consultas do andamento (os testes usam 0)

var pages_box: Control
var pages: Array[Control] = []
var progress: ProgressBar
var step_label: Label
var back_button: Button
var surprise_button: Button
var next_button: Button
var period_cards: HBoxContainer
var period_info: Label
var period_hint: Label
var _names_asked := 0 ## #732: só a última resposta de nomes vale
var pack_picker: VBoxContainer ## #106: os pacotes de dado escolhidos para este mundo
var name_edit: LineEdit
var name_error: Label
var seed_edit: LineEdit
var seed_error: Label
var population_slider: HSlider
var population_label: Label
var size_note: Label ## #225: o mapa do lugar, em metros
var preview_rect: TextureRect
var plan_legend: HBoxContainer
var preview_note: Label
var customize_button: Button
var summary_map: TextureRect
var summary_label: Label
var message_label: Label
var custom: VBoxContainer
var custom_scroll: ScrollContainer ## #539: Personalizar rola dentro da janela (antes transbordava: o fundo e o rodapé saíam da tela)
var people_picture: TextureRect ## #539: o passo das pessoas mostra o tamanho do lugar (antes metade da tela vazia)
var _frame: Control ## o painel do assistente (a conta do espaço que sobra para Personalizar)
var _top_row: Control
var _footer: Control

var _rng := RandomNumberGenerator.new()
var _preview_generation := 0


func _ready() -> void:
	_rng.randomize()
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var box := Kit.screen(self, 980)
	_frame = box.get_parent()
	var top := Kit.row(box)
	_top_row = top
	step_label = Label.new()
	step_label.add_theme_font_size_override("font_size", 16)
	step_label.add_theme_color_override("font_color", Kit.GOLD)
	top.add_child(step_label)
	progress = ProgressBar.new()
	progress.max_value = STEP_NAMES.size()
	progress.show_percentage = false
	progress.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	progress.custom_minimum_size.y = 10
	progress.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	top.add_child(progress)
	pages_box = VBoxContainer.new()
	pages_box.custom_minimum_size.y = 430
	box.add_child(pages_box)
	pages = [Pages.period(self), Pages.names(self), Pages.people(self), Pages.map(self), Pages.summary(self)]
	var custom_page := VBoxContainer.new()
	Kit.title("Personalizar (opcional)", 28, custom_page)
	custom_scroll = ScrollContainer.new()
	custom_scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	custom_page.add_child(custom_scroll)
	custom = CustomizePanel.new()
	custom.wizard = self
	custom.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	custom.family_requested.connect(func(): family_requested.emit())
	custom.plan_requested.connect(func(workplace: int): plan_requested.emit(workplace))
	custom.powers_requested.connect(func(): powers_requested.emit())
	custom.minimum_size_changed.connect(fit_custom)
	custom_scroll.add_child(custom)
	pages_box.add_child(custom_page)
	pages.append(custom_page)
	var footer := Kit.row(box)
	_footer = footer
	back_button = Kit.big_button("◀ Voltar", footer, back)
	surprise_button = Kit.big_button("🎲 Surpreenda-me", footer, surprise)
	next_button = Kit.big_button("Avançar ▶", footer, next)
	for b in [back_button, surprise_button, next_button]:
		b.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	get_viewport().size_changed.connect(fit_custom)
	go_to(0)


## #539 (AD-390): Personalizar inteiro dentro da janela em qualquer tamanho (1280×720, 1600×900, 1920×1080 e janelas mais baixas):
## a lista rola num quadro da altura que sobra depois do resto do painel (título, barra, rodapé e margens); se tudo cabe, não rola.
func fit_custom() -> void:
	if custom_scroll == null or not is_inside_tree():
		return
	var panel: StyleBox = _frame.get_theme_stylebox("panel")
	var column_gap := float((_frame.get_child(0) as VBoxContainer).get_theme_constant("separation"))
	var page: VBoxContainer = pages[CUSTOM_STEP]
	var chrome: float = panel.get_margin(SIDE_TOP) + panel.get_margin(SIDE_BOTTOM) + _top_row.get_combined_minimum_size().y 		+ _footer.get_combined_minimum_size().y + column_gap * 2 		+ page.get_child(0).get_combined_minimum_size().y + float(page.get_theme_constant("separation"))
	var room: float = get_viewport_rect().size.y - Kit.SCREEN_MARGIN * 2 - chrome
	custom_scroll.custom_minimum_size.y = clampf(custom.get_combined_minimum_size().y, 120.0, maxf(room, 120.0))


## Abre o assistente: nome e semente sorteados, períodos do servidor.
func open() -> void:
	if world_name == "":
		roll_name()
		roll_seed()
	if period_ids.is_empty():
		await load_periods()
	go_to(0)


func go_to(index: int) -> void:
	step = index
	for i in pages.size():
		pages[i].visible = i == index
	if period_cards != null:
		_mark_choices()
	var in_bar := mini(index, SUMMARY_STEP)
	progress.value = in_bar + 1
	step_label.text = "Passo %d de %d · %s" % [in_bar + 1, STEP_NAMES.size(), STEP_NAMES[in_bar]] if index != CUSTOM_STEP else "Desvio opcional · Personalizar"
	next_button.text = "Criar mundo ✔" if index == SUMMARY_STEP else ("Pronto ▶" if index == CUSTOM_STEP else "Avançar ▶")
	back_button.text = "◀ Voltar ao menu" if index == 0 else "◀ Voltar"
	surprise_button.visible = index != CUSTOM_STEP
	clear_errors()
	if index == 2:
		_sync_size() # o mapa pode ter mudado em Personalizar
	if index == MAP_STEP or index == SUMMARY_STEP or index == CUSTOM_STEP:
		if index == CUSTOM_STEP:
			custom.sync()
			fit_custom()
		await refresh_preview()
	else:
		cancel_preview() # saiu da tela do mapa
	if index == SUMMARY_STEP:
		_fill_summary()
	if is_inside_tree():
		Kit.fade_in(pages[index])
		focus_default()


func focus_default() -> void:
	if not is_inside_tree():
		return
	match step:
		0:
			var chosen := period_ids.find(selected_period)
			if chosen >= 0 and chosen < period_cards.get_child_count():
				(period_cards.get_child(chosen) as Control).grab_focus()
			else:
				next_button.grab_focus()
		1:
			name_edit.grab_focus()
		2:
			population_slider.grab_focus()
		_:
			next_button.grab_focus()


func next() -> void:
	if busy:
		return
	if step == CUSTOM_STEP:
		go_to(MAP_STEP)
		return
	var error := validate(step)
	if error != "":
		return
	if step == SUMMARY_STEP:
		await create()
		return
	go_to(step + 1)


func back() -> void:
	if busy:
		return
	if step == 0:
		cancelled.emit()
	elif step == CUSTOM_STEP:
		go_to(MAP_STEP)
	else:
		go_to(step - 1)


func show_customize() -> void:
	go_to(CUSTOM_STEP)


## Erro em frase humana ao lado do campo; devolve o texto ("" = ok).
func validate(index: int) -> String:
	clear_errors()
	match index:
		0:
			if selected_period == "" or draft == "":
				period_info.text = "Escolha um lugar para começar (se a lista está vazia, o mundo pode estar desligado)."
				period_info.add_theme_color_override("font_color", Kit.ERROR)
				UiSounds.cue(self, "error")
				return period_info.text
		1:
			if world_name.strip_edges() == "":
				name_error.text = "Dê um nome ao seu mundo (ou aperte Sortear)."
				UiSounds.cue(self, "error")
				return name_error.text
			if not seed_edit.text.strip_edges().is_valid_int() or int(seed_edit.text) < 1 or int(seed_edit.text) > MAX_SEED:
				seed_error.text = "A semente é um número inteiro de 1 a 999.999.999."
				UiSounds.cue(self, "error")
				return seed_error.text
			commit_seed()
	return ""


func clear_errors() -> void:
	if name_error != null:
		name_error.text = ""
		seed_error.text = ""
		message_label.text = ""
		period_info.remove_theme_color_override("font_color")


func show_error(text: String) -> void:
	message_label.text = text


## #46: o que os editores do criador têm a dizer (modelo guardado, recusa do servidor).
func say(text: String, good: bool) -> void:
	message_label.text = text
	message_label.add_theme_color_override("font_color", Kit.OK if good else Kit.ERROR)


func roll_name() -> void:
	world_name = PeriodArt.random_name(_rng)
	if name_edit != null:
		name_edit.text = world_name


func roll_seed() -> void:
	seed_value = _rng.randi_range(1, MAX_SEED)
	if seed_edit != null:
		seed_edit.text = str(seed_value)


func commit_seed() -> void:
	if not seed_edit.text.strip_edges().is_valid_int():
		return
	var parsed := clampi(int(seed_edit.text), 1, MAX_SEED)
	seed_edit.text = str(parsed)
	if parsed != seed_value:
		seed_value = parsed
		edit(WorldEditor.with_seed(draft, seed_value))


func edit(new_draft: String) -> void:
	draft = new_draft
	if step == MAP_STEP or step == SUMMARY_STEP or step == CUSTOM_STEP:
		refresh_preview()


func load_periods() -> void:
	if period_ids.is_empty():
		period_info.text = "Procurando os lugares…" # a primeira leitura do servidor leva alguns segundos
	var response: Dictionary = await api.periods()
	period_ids.clear()
	periods.clear()
	every = [] # troca a lista em vez de esvaziar: a de antes é a própria resposta do servidor
	if not response.ok:
		period_info.text = "Não deu para ver os lugares disponíveis. O mundo está ligado?"
		return
	every = response.body
	periods = every.filter(PeriodArt.is_free) # #1435: as vidas prontas têm a tela delas (Modo carreira)
	periods.sort_custom(func(a, b): return size_of(a) < size_of(b)) # #539: do menor ao maior (antes "Vila pequena" vinha por último)
	for item in periods:
		period_ids.append(String(item.periodId))
	Pages.fill_periods(self, periods)
	var packs: Dictionary = await api.packs()
	preload("res://lang/lang.gd").learn_packs(packs.body) # #1373
	pack_picker.fill(packs.body if packs.ok and packs.body is Array else [])
	if not period_ids.is_empty():
		# #812: abre no menor lugar sem pacotes: um lugar com poderes é escolha do jogador, não o ponto de partida
		var plain := periods.filter(func(item): return not item.get("card", {}).get("packs"))
		await select_period(String((plain if not plain.is_empty() else periods)[0].periodId))


func select_period(id: String) -> void:
	selected_period = id
	_mark_choices()
	_focus_follows_choice()
	period_info.text = "Carregando…"
	var scenario: String = await api.period_scenario(id, seed_value)
	if selected_period != id:
		return
	draft = scenario
	pack_picker.open_with(_packs_of(draft))
	var place := _place(id)
	pack_picker.set_own_era(PeriodArt.era_for(place), PeriodArt.starts_with(place))
	var picked: Array[String] = pack_picker.ids()
	# #732: o pacote marcado à mão fica ao trocar de lugar
	await _load_names(id, picked if picked != pack_picker.asked else null)
	if selected_period != id:
		return # escolheu outro período enquanto este carregava
	if draft != "":
		_sync_size()
		custom.sync()


## Os nomes de ofício, habilidade e tipo de local do lugar escolhido. #732: com `pack_ids`, os do lugar com estes pacotes. Pacote recusado: valem
## os nomes do lugar sem ele, e a prévia diz a recusa.
func _load_names(id: String, pack_ids: Variant) -> void:
	_names_asked += 1
	var mine := _names_asked
	var catalog: Dictionary = await api.period_catalog(id, pack_ids)
	if selected_period != id or mine != _names_asked:
		return # a escolha mudou enquanto a resposta vinha
	if not catalog.ok and pack_ids != null:
		await _load_names(id, null)
		return
	wardrobe = String(catalog.body.get("wardrobe", "")) if catalog.ok and catalog.body is Dictionary else ""
	period_info.text = ""
	if catalog.ok:
		professions.clear()
		for profession_id in catalog.body.professionIds:
			professions[int(profession_id)] = String(catalog.body.professionNames.get(str(int(profession_id)), "Profissão %d" % int(profession_id)))
		skills.clear()
		for skill_id in catalog.body.get("skillIds", []):
			skills[int(skill_id)] = String(catalog.body.get("skillNames", {}).get(str(int(skill_id)), "Habilidade %d" % int(skill_id)))
		location_names.clear()
		var descriptors = catalog.body.get("descriptors", {})
		for item in descriptors.get("locationType", []) if descriptors is Dictionary else []:
			location_names[int(item.get("id", 0))] = String(item.get("name", ""))
		period_info.text = "Ofícios deste lugar: %s" % ", ".join(professions.values())
	if not pack_picker.era_row.visible: # com épocas para escolher, quem diz com o que se começa é a escolhida
		var era := PeriodArt.era_for(_place(id))
		var starts := ("" if era == "" else "Época: %s. " % era) + PeriodArt.starts_with(_place(id))
		period_info.text += ("\n" if period_info.text != "" and starts != "" else "") + starts


## #732: marcou ou soltou um pacote: os nomes que ele soma entram (ou saem) das telas do assistente.
func _on_packs_changed() -> void:
	if selected_period != "":
		await _load_names(selected_period, pack_picker.ids())


## #225: o nome de um tipo de local de trabalho para o jogador: o que o período declara; sem isso, o ofício que trabalha lá
## (`LocationTypeByProfession` do cenário); sem nada, "Local de trabalho". Nunca "tipo 1".
func workplace_name(type_id: int) -> String:
	var declared := String(location_names.get(type_id, ""))
	if declared != "":
		return declared
	var by_profession = WorldEditor._parse(draft, "LocationTypeByProfession") if draft != "" else null
	if by_profession is Dictionary:
		for profession in by_profession:
			if int(by_profession[profession]) == type_id and professions.has(int(profession)):
				return "Trabalho de %s" % String(professions[int(profession)]).to_lower()
	return "Local de trabalho"


## #539: o tamanho de um lugar para ordenar os cartões: as pessoas do cartão; sem cartão (API antiga), a área do mapa.
static func size_of(period: Dictionary) -> int:
	var card = period.get("card", {})
	if card is Dictionary and card.has("initialPopulation"):
		return int(card.initialPopulation)
	return int(period.get("width", 0)) * int(period.get("height", 0))


## O período como o servidor o listou, esteja ou não no menu; {} se ele não o tem.
func _place(id: String) -> Dictionary:
	for item in every:
		if String(item.periodId) == id:
			return item
	return {}


func knows(id: String) -> bool:
	return not _place(id).is_empty()


## #252: início rápido: o período como o servidor o declara (casal, casa e móveis vêm dele), só com semente nova e o nome do cartão,
## criado e aberto direto, sem o assistente. Devolve true se o servidor criou; o erro fica em `message_label`.
func quick_create(id: String, display_name: String, life := "") -> bool:
	if busy:
		return false
	busy = true # #539: ocupado já no pedido do cenário (antes só na criação: dois cliques nesse meio criavam dois mundos)
	roll_seed()
	world_name = display_name
	selected_period = id
	touchup_after = false
	timelines = false
	var scenario: String = await api.period_scenario(id, seed_value)
	busy = false
	if scenario == "":
		message_label.text = "Este lugar não está disponível no servidor."
		create_failed.emit()
		return false
	draft = scenario
	pack_picker.clear() # #106: o início rápido é o período como ele é (o que se marcou no assistente não entra) …
	pack_picker.open_with(_packs_of(draft)) # … com os pacotes que ele já traz (#812)
	life_id = life
	await create()
	life_id = ""
	return message_label.text == ""


## #812: os pacotes que o período já traz ligados, na ordem dele.
static func _packs_of(scenario: String) -> Array[String]:
	var out: Array[String] = []
	var raw := JsonRaw.member(scenario, "Packs")
	var listed = JSON.parse_string(raw) if raw != "" else null
	if listed is Array:
		out.assign(listed.map(func(id): return String(id)))
	return out


## Cartão apertado: escolhe; apertar de novo o já escolhido (Enter duas vezes) avança.
func pick_period(id: String) -> void:
	if id == selected_period and draft != "":
		_mark_choices()
		next()
	else:
		await select_period(id)


func _mark_choices() -> void:
	for i in period_cards.get_child_count():
		(period_cards.get_child(i) as Button).set_pressed_no_signal(i < period_ids.size() and period_ids[i] == selected_period)


## #645 (AD-414): um destaque só entre os cartões. O foco do teclado que está num cartão (ou em lugar nenhum) vai para o escolhido:
## escolher por fora (Surpreenda-me, o passo `period:` da gravação, o 1º ao abrir) não deixa a moldura num e o preenchimento noutro.
## Foco fora dos cartões (num botão de baixo) fica onde está.
func _focus_follows_choice() -> void:
	var chosen := period_ids.find(selected_period)
	if not is_inside_tree() or chosen < 0 or chosen >= period_cards.get_child_count() or not period_cards.is_visible_in_tree():
		return
	var focused := get_viewport().gui_get_focus_owner()
	if focused == null or focused.get_parent() == period_cards:
		(period_cards.get_child(chosen) as Control).grab_focus()


## #645: o foco que anda pelos cartões (setas, Tab) escolhe o cartão em que para, como num seletor: o destacado é o que será usado.
## O clique também põe o foco, mas quem escolhe é o `pressed` (pick_period): senão o 1º clique já contaria como o 2º e avançaria.
func focus_period(id: String) -> void:
	if id != selected_period and not Input.is_mouse_button_pressed(MOUSE_BUTTON_LEFT):
		await select_period(id)


func set_population(count: int) -> void:
	draft = WorldEditor.with_population(draft, count)
	_sync_size()


func _sync_size() -> void:
	if draft == "" or population_slider == null:
		return
	var values: Dictionary = WorldEditor.read(draft)
	population_slider.set_value_no_signal(int(values.population))
	population_label.text = "%s pessoas (%s)" % [preload("res://Scenes/num_text.gd").integer(int(values.population)), PeriodArt.crowd_label(int(values.population))] # #534: "1.200 pessoas"
	if people_picture != null:
		people_picture.texture = PeriodArt.picture(Pages.houses_for(int(values.population)), 7)
	var place := _place(selected_period)
	size_note.text = "Mapa de %s, o do lugar escolhido (%s). Dá para mudar em Personalizar, no passo da planta." % [
		PeriodArt.map_text(int(values.width), int(values.height)), PeriodArt.name_for(place)]


## Preenche tudo de um jeito bom e vai ao resumo, onde ainda dá para voltar e mudar.
func surprise() -> void:
	if busy or period_ids.is_empty():
		return
	roll_name()
	roll_seed()
	await select_period(period_ids[_rng.randi() % period_ids.size()])
	draft = WorldEditor.with_seed(draft, seed_value)
	await go_to(SUMMARY_STEP)


## A prévia em andamento perde a vez: o servidor também para de fazê-la.
func cancel_preview() -> void:
	_preview_generation += 1
	if api != null:
		api.cancel_world_preview()


func refresh_preview() -> void:
	if selected_period == "" or draft == "":
		return
	cancel_preview()
	var generation := _preview_generation
	preview_note.text = "Desenhando o mapa…"
	var response: Dictionary = await api.world_preview(draft, pack_picker.ids())
	if generation != _preview_generation:
		return # uma prévia mais nova já está a caminho
	if not response.ok:
		preview_rect.texture = null
		preview_note.text = "Não deu para desenhar este mapa. Tente outra semente ou outro tamanho."
		if not pack_picker.ids().is_empty() and int(response.status) == 400:
			preview_note.text = "Este mundo não aceita os pacotes escolhidos: %s" % str(response.body)
		return
	preview_body = response.body
	var workplaces: Array = plan_workplaces(response.body, WorldEditor.read_workplaces(draft))
	var texture := ImageTexture.create_from_image(Pages.plan_image(response.body, workplaces))
	preview_rect.texture = texture
	summary_map.texture = texture
	custom.preview_rect.texture = texture
	Pages.fill_legend(self, workplaces, response.body.get("cells", []).any(func(cell): return bool(cell.get("hasWater", false))))
	preview_note.text = plan_note(response.body, workplaces.size())
	map_previewed.emit(response.body)


## #539 (AD-390): os locais de trabalho da planta são os que o servidor PÔS (`workplaces` da prévia: o lote que a criação dá e as
## células do prédio), não o ponto pedido no rascunho: a Vila pede as duas forjas no miolo, e a planta as desenhava uma sobre a
## outra ("5 locais" com 4 à vista). Servidor sem o campo: o rascunho, como antes.
static func plan_workplaces(body: Dictionary, drafted: Array) -> Array:
	var placed = body.get("workplaces", [])
	if not (placed is Array) or placed.is_empty():
		return drafted
	var out: Array = []
	for item in placed:
		var cells: Array = []
		for spot in item.get("footprint", []):
			cells.append(Vector2i(int(spot.x), int(spot.y)))
		out.append({"LocationTypeId": int(item.get("locationTypeId", 0)), "X": int(item.get("x", 0)), "Y": int(item.get("y", 0)), "Footprint": cells})
	return out


## Frase sob a planta: o mapa real (metros), quantas vilas e locais de trabalho, e quanto do chão tem água (do mapa do servidor).
static func plan_note(body: Dictionary, workplace_count: int) -> String:
	var cells: Array = body.get("cells", [])
	var wet := 0
	for cell in cells:
		if bool(cell.get("hasWater", false)):
			wet += 1
	var villages: int = body.get("settlements", []).size()
	var parts: PackedStringArray = ["Mapa de %s" % PeriodArt.map_text(int(body.width), int(body.height)),
		"%d %s" % [villages, "vila" if villages == 1 else "vilas"],
		"%d %s de trabalho" % [workplace_count, "local" if workplace_count == 1 else "locais"]]
	if not cells.is_empty():
		parts.append("água em %d%% do chão" % roundi(100.0 * wet / cells.size()))
	return " · ".join(parts)


func _fill_summary() -> void:
	var values: Dictionary = WorldEditor.read(draft) if draft != "" else {"population": 0, "width": 0, "height": 0}
	summary_label.text = "Nome: %s\nLugar: %s\nÉpoca: %s\nPessoas: %d\nMapa: %s\nSemente: %d%s" % [
		world_name.strip_edges(), PeriodArt.name_for(_place(selected_period)), pack_picker.era_name(),
		int(values.population),
		PeriodArt.map_text(int(values.width), int(values.height)), seed_value,
		"\nDepois de criar: ajustar algumas pessoas" if touchup_after else ""]
	if pack_picker.names() != "":
		summary_label.text += "\nPacotes: %s" % pack_picker.names()


## Manda criar. Erro vira frase humana no resumo; o assistente fica onde está.
func create() -> void:
	if busy:
		return
	busy = true
	clear_errors()
	creating.emit()
	var response: Dictionary = await _create_on_server() if draft != "" else {"ok": false, "status": 0, "body": "lugar indisponível"}
	busy = false
	if response.ok:
		start_npc = int(response.body.startNpcId) if response.get("body") is Dictionary and response.body.get("startNpcId") != null else -1
		UiSounds.cue(self, "confirm")
		created.emit(touchup_after)
		return
	UiSounds.cue(self, "error")
	if int(response.get("status", 0)) == 409:
		message_label.text = "Já existe um mundo com esta semente. Sorteie outra semente ou abra esse mundo em Meus mundos."
	elif int(response.get("status", 0)) == 0:
		message_label.text = "O mundo não respondeu. Ele ainda está ligado?"
	else:
		message_label.text = "Não deu para criar este mundo: %s" % str(response.body)
	create_failed.emit()


## Cria em segundo plano e acompanha as etapas reais do servidor até o fim; devolve {ok, status, body} como a criação
## de uma vez. Servidor sem a rota assíncrona (404/405) cai em `/worlds/create`.
func _create_on_server() -> Dictionary:
	var chosen := world_name.strip_edges()
	var scenario := WorldEditor.with_timelines(draft) if timelines else draft
	var started: Dictionary = await api.world_create_async(scenario, chosen, selected_period, start_running, pack_picker.ids(), life_id)
	if int(started.status) == 404 or int(started.status) == 405:
		return await api.world_create(scenario, chosen, selected_period, start_running, pack_picker.ids(), life_id)
	if not started.ok:
		return started
	var url := String(started.body.get("statusUrl", "")) if started.body is Dictionary else ""
	for i in MAX_POLLS:
		var job: Dictionary = await api.world_create_job(url)
		if not job.ok:
			return {"ok": false, "status": int(job.status), "body": "o servidor parou de dizer como vai a criação"}
		var state: Dictionary = job.body
		creation_progress.emit(int(state.stageIndex), int(state.stageCount), String(state.stageLabel))
		if bool(state.done):
			if bool(state.failed):
				return {"ok": false, "status": int(state.status), "body": String(state.error)}
			return {"ok": true, "status": 200, "body": state.get("result"), "running": bool(state.running)}
		if poll_seconds > 0.0 and is_inside_tree():
			await get_tree().create_timer(poll_seconds).timeout
	return {"ok": false, "status": 0, "body": "a criação demorou demais"}


func _unhandled_input(event: InputEvent) -> void:
	if not is_visible_in_tree():
		return
	if event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		back()
