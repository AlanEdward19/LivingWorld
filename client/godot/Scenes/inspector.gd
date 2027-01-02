extends PanelContainer
## Inspetor genérico (ADR-0047): uma ficha para qualquer entidade observável — pessoa, prédio, cidade, processo, lavoura,
## animal, bando, espólio, objeto inventado, mobília do interior, local de trabalho, casa e evento. Atualiza sozinho
## enquanto aberto, tem links clicáveis e histórico (Voltar). Etapa 3: todo tipo com rota usa `GET /entities/{kind}/{id}`
## (nome real, vínculos e história recente) por cima do que a store já tem. Só lê (WorldReader e store).

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Panels := preload("res://Scenes/panels.gd")
const Registry := preload("res://Store/entity_registry.gd")
const Describe := preload("res://Scenes/inspector_describe.gd")
const SkyWatch := preload("res://Scenes/sky/sky_watch.gd")
const Look := preload("res://Scenes/npc_look.gd")
const Works := preload("res://Store/work_book.gd")
const WorkDescribe := preload("res://Scenes/work_describe.gd")
const WellDescribe := preload("res://Scenes/well_describe.gd")
const ActionMenu := preload("res://Scenes/action_menu.gd")
const SheetActions := preload("res://Scenes/sheet_actions.gd") ## #1190: a ação principal e o "Mais"
const PackView := preload("res://Scenes/pack_view.gd") ## #456: "Leva: 2 comida, 1,5 L de água" na ficha da pessoa

signal follow_requested(entity: Dictionary)
signal unfollow_requested()
signal city_enter_requested(city_id: String)
signal enter_requested(building_id: int)
signal trades_requested(workplace_id: int)
signal focus_requested(point: Vector3)
signal powers_requested(npc_id: int, name: String, take: bool) ## #1368
signal inspected(entity: Dictionary)

const REFRESH_SECONDS := 1.0
const LINK_COLOR := "9fc8f0"

var reader
var registry
var store
var labels
var hours_per_day: Callable = func() -> float: return 24.0
var date_of: Callable = func(tick: int) -> String: return "tick %d" % tick
var event_point: Callable = func(_id: int) -> Vector3: return Vector3.INF
var point_of: Callable = func(_entity: Dictionary) -> Vector3: return Vector3.INF ## onde a entidade está na cena ("Ir até lá")
var watching_only: Callable = func() -> bool: return false ## #1190: só assistir (não há como encarnar)
var is_followed: Callable = func(_entity: Dictionary) -> bool: return false
var city_is_open: Callable = func(_id: String) -> bool: return false
var current: Dictionary = {} ## {kind, id}; vazio = fechado
var left_body := -1 ## #1452: de quem se largou o corpo. O personagem próprio sai do mundo com o jogador: a ficha dele fecha, em vez de dizer que não o achou
var history: Array = [] ## referências anteriores (Voltar)
var text := "" ## corpo da ficha genérica (o que não é pessoa nem cidade), testável
var link_refs: Array = [] ## referências dos links mostrados agora, na ordem
var npc_panel
var city_panel
var main_button: Button ## #1190: a ação principal; com o `more_button`, os dois únicos botões da ficha
var more_button: Button
var more_popup: PopupMenu = null
var link_texts: Array = [] ## o texto de cada link mostrado, na ordem de `link_refs`
var _title: Label
var _kind: Label
var _generic: Label
var _extra: Label ## pessoa e cidade: corpo visível e história recente (o resto vai em `_generic`)
var extra_text := "" ## testável
var server_body: Variant = null ## última resposta de /entities para a entidade em foco (null = sem rota ou falhou)
var _links: RichTextLabel ## #1190: os vínculos são texto clicável num nó só, não um botão por linha
var _timer: Timer
var _request := 0
var _link_keys: Array = []


func _init() -> void:
	custom_minimum_size = Vector2(300, 0)
	var card := StyleBoxFlat.new() # #222: um cartão só, do título aos vínculos (o fim da ficha não fica solto sobre a cena)
	card.bg_color = Color(0.07, 0.08, 0.12, 0.9)
	card.set_corner_radius_all(10)
	card.content_margin_left = 8
	card.content_margin_right = 8
	card.content_margin_top = 8
	card.content_margin_bottom = 8
	add_theme_stylebox_override("panel", card)
	var box := VBoxContainer.new()
	add_child(box)
	_kind = Label.new()
	_kind.modulate = Color(1, 1, 1, 0.6)
	_kind.add_theme_font_size_override("font_size", 13)
	box.add_child(_kind)
	_title = Label.new()
	_title.add_theme_font_size_override("font_size", 20)
	box.add_child(_title)
	npc_panel = Panels.NpcDetailPanel.new()
	box.add_child(npc_panel)
	city_panel = Panels.CityPanel.new()
	box.add_child(city_panel)
	_actions_row(box)
	npc_panel.details.get_parent().remove_child(npc_panel.details) # #1190: o essencial, os dois botões e só então o resto da ficha
	box.add_child(npc_panel.details)
	_generic = Label.new()
	_generic.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_generic.custom_minimum_size.x = 280
	box.add_child(_generic)
	_extra = Label.new()
	_extra.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_extra.custom_minimum_size.x = 280
	_extra.modulate = Color(1, 1, 1, 0.85)
	box.add_child(_extra)
	_links = RichTextLabel.new()
	_links.bbcode_enabled = true
	_links.fit_content = true
	_links.scroll_active = false
	_links.meta_underlined = false
	_links.custom_minimum_size.x = 280
	_links.add_theme_font_size_override("normal_font_size", 14)
	_links.add_theme_constant_override("line_separation", 6)
	_links.meta_clicked.connect(func(meta: Variant): open_link(int(meta)))
	_links.meta_hover_started.connect(func(_meta: Variant): _links.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND)
	_links.meta_hover_ended.connect(func(_meta: Variant): _links.mouse_default_cursor_shape = Control.CURSOR_ARROW)
	box.add_child(_links)
	_timer = Timer.new()
	_timer.wait_time = REFRESH_SECONDS
	_timer.autostart = true
	_timer.timeout.connect(_on_timer)
	add_child(_timer)
	visible = false


func _actions_row(box: Control) -> void:
	var row := HBoxContainer.new()
	box.add_child(row)
	main_button = Button.new()
	main_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	main_button.custom_minimum_size.y = 36
	main_button.clip_text = true
	for state in [["normal", "3a6fb0"], ["hover", "4a82c8"]]: # #222: a ação principal em destaque
		var style := StyleBoxFlat.new()
		style.bg_color = Color(state[1])
		style.set_corner_radius_all(7)
		main_button.add_theme_stylebox_override(state[0], style)
	main_button.pressed.connect(run_main)
	row.add_child(main_button)
	more_button = Button.new()
	more_button.text = "Mais ▾"
	more_button.tooltip_text = "O resto do que dá para fazer aqui"
	more_button.pressed.connect(open_more)
	row.add_child(more_button)


## #1190: o texto da ação principal segue o que vale agora (seguindo, vira "Parar de seguir"); só mexe no botão quando muda.
func update_actions() -> void:
	if current.is_empty():
		return
	var actions := SheetActions.of(self)
	main_button.visible = not actions.is_empty()
	if actions.is_empty():
		return
	var label := String(actions[0].text)
	label += " (%s)" % PlayPrefs.label("watch_act") # #1308: a principal é sempre da mesma tecla
	if main_button.text != label:
		main_button.text = label
		main_button.tooltip_text = label


func run_main() -> void:
	var actions := SheetActions.of(self) if is_open() else []
	if not actions.is_empty():
		await actions[0].run.call()
		update_actions()


func open_more() -> void:
	if more_popup != null and is_instance_valid(more_popup) and more_popup.visible:
		more_popup.hide()
	elif is_open():
		more_popup = ActionMenu.open(more_button, SheetActions.more(self))


## Escolhe uma ação da ficha pelo id, a principal ou uma do "Mais"; false se ela não vale agora.
func choose(id: String) -> bool:
	return is_open() and await ActionMenu.choose(actions_now(), id)


func actions_now() -> Array:
	return SheetActions.of(self).slice(0, 1) + SheetActions.more(self)


func _on_timer() -> void:
	if is_open():
		refresh(true)


func is_open() -> bool:
	return visible and not current.is_empty()


## Abre a ficha da entidade; a anterior vai para o histórico (Voltar).
func inspect(entity: Dictionary, remember: bool = true) -> void:
	if remember and not current.is_empty() and Registry.key(current) != Registry.key(entity):
		history.append(current)
		if history.size() > 30:
			history.pop_front()
	current = entity
	visible = true
	inspected.emit(entity)
	await refresh()


func _point(entity: Dictionary) -> Vector3:
	if String(entity.get("kind", "")) == Registry.EVENT:
		var at: Vector3 = event_point.call(int(entity.id))
		if at != Vector3.INF:
			return at
	return point_of.call(entity)


## Rota de inspeção do tipo (pessoa vira "npc", objeto inventado "object"...); null se o tipo não tem rota ou falhou.
func _server(entity: Dictionary) -> Variant:
	var kind := String(Registry.SERVER_KINDS.get(String(entity.kind), ""))
	if kind == "" or reader == null or not reader.has_method("entity"):
		return null
	var response: Dictionary = await reader.entity(kind, entity.id)
	return response.body if response.ok and response.body is Dictionary else null


func back() -> void:
	if history.is_empty():
		return
	await inspect(history.pop_back(), false)


func close() -> void:
	_request += 1 # a leitura ainda no ar não encontra mais ninguém aqui
	current = {}
	history.clear()
	visible = false


## Relê a entidade em foco: pessoa pelo reader (cache por hora do mundo), o resto pela store (custo zero de rede).
func refresh(auto: bool = false) -> void:
	if current.is_empty():
		return
	_request += 1
	var ticket := _request
	var kind := String(current.kind)
	_kind.text = {"person": "Pessoa", "building": "Prédio", "city": "Cidade", "process": "Processo", "object": "Objeto",
		"workplace": "Local de trabalho", "household": "Casa", "event": "Evento", "crop": "Lavoura", "animal": "Animal",
		"fauna": "Bando", "leaving": "Espólio", "item": "Objeto inventado", "street": "Rua", "work": "Obra", "well": "Fonte de água"}.get(kind, kind)
	if kind == Registry.LEAVING and SkyWatch.from_the_sky(store.leavings.get(int(current.id), {})):
		_kind.text = "Do céu"
	var links: Array = []
	var body = await _server(current)
	if ticket != _request:
		return
	server_body = body
	var extra: Array[String] = []
	match kind:
		Registry.PERSON:
			var response: Dictionary
			if body is Dictionary and body.get("state") is Dictionary and body.state.get("npc") is Dictionary:
				response = {"ok": true, "status": 200, "body": body.state.npc}
			else:
				response = await reader.npc_detail(int(current.id))
			if ticket != _request:
				return
			if int(response.status) == 404 and int(current.id) == left_body:
				close()
				return
			if response.ok and response.body is Dictionary:
				npc_panel._present(int(current.id), response.body, auto)
				links = person_links(int(current.id), response.body)
			text = "" if response.ok else "Não foi possível ler esta pessoa (erro %d)." % int(response.status)
			var npc = store.npcs.get(int(current.id))
			var hint := Look.hint_of(npc.get("obs", {})) if npc != null else ""
			var carried := PackView.card_line(response.body.get("pack"), _resource_name) if response.ok and response.body is Dictionary else "" # #456
			if carried != "":
				hint = PackView.without_carry_hint(hint) # a ficha diz a carga inteira; o "carrega 10 Água" da dica seria a mesma coisa duas vezes
			if hint != "":
				extra.append(hint)
			if carried != "":
				extra.append(carried)
		Registry.CITY:
			await _show_city(String(current.id), body)
			if ticket != _request:
				return
			text = ""
			var founder := Describe.founder(body) # AD-183: quem liderou a saída e fundou a cidade-filha
			if not founder.is_empty():
				extra.append(String(founder.line))
				links.append(founder.link)
		_:
			var built: Dictionary = await describe(current)
			if ticket != _request:
				return
			text = built.text
			links = built.links
	links = Describe.merge_links(links, Describe.server_links(body))
	if kind == Registry.PERSON:
		links = Describe.without_twin_buildings(links, registry)
	var recent := Describe.recent_lines(registry, body, date_of)
	if not recent.is_empty():
		extra.append("História recente:")
		extra.append_array(recent)
	if kind == Registry.PERSON or kind == Registry.CITY:
		extra_text = "\n".join(extra)
	else:
		extra_text = ""
		if not recent.is_empty():
			text += "\n" + "\n".join(extra)
	_extra.text = extra_text
	_extra.visible = extra_text != ""
	var server_name := String(body.get("name", "")) if body is Dictionary else ""
	var heading: String = (server_name if server_name != "" and kind not in [Registry.EVENT] else registry.title_of(current)) if kind != Registry.PERSON else ""
	_title.text = heading.left(1).to_upper() + heading.substr(1) # #225: "casa dos Morrenow" abre a ficha como "Casa dos Morrenow"
	_title.visible = kind != Registry.PERSON and kind != Registry.CITY
	npc_panel.visible = kind == Registry.PERSON and text == ""
	npc_panel.details.visible = npc_panel.visible and npc_panel.lod != 2
	city_panel.visible = kind == Registry.CITY
	_generic.text = text
	_generic.visible = text != ""
	_set_links(links)
	update_actions()


## #456: o nome do recurso pelo catálogo do registro (a ficha já traz o nome do período quando o mundo tem um).
func _resource_name(id: int) -> String:
	return String(registry.resources.get(id, "recurso %d" % id)) if registry != null else "recurso %d" % id


func _show_city(city_id: String, sheet: Variant) -> void:
	if store.kind == "City" and String(store.city.get("id", "")) == city_id:
		city_panel.show_city(store.city)
		return
	var response: Dictionary = await reader.city_snapshot(city_id)
	if response.ok and response.body is Dictionary and response.body.get("payload") is Dictionary:
		var payload: Dictionary = response.body.payload
		city_panel.show_city({"id": city_id, "name": payload.name, "indicators": payload.indicators,
			"pendingResidentIds": payload.get("pendingResidentIds", [])})
	elif int(response.status) == 404 and sheet is Dictionary: # a ficha existe e o retrato ao vivo não: a cidade foi absorvida (#125)
		city_panel.show_ended(city_id, String(sheet.get("name", "")))


## Links da pessoa: mãe, pai, cônjuge, filhos conhecidos, casa, trabalho e a cidade onde está.
func person_links(id: int, detail: Dictionary) -> Array:
	var links: Array = []
	for spec in [["Mãe", "motherId"], ["Pai", "fatherId"], ["Cônjuge", "spouse"]]:
		var value = detail.get(spec[1])
		if value is Dictionary:
			links.append([spec[0], Registry.ref(Registry.PERSON, int(value.value))])
	for child in registry.known_children(id):
		links.append(["Filho(a)", Registry.ref(Registry.PERSON, int(child))])
	if detail.get("household") is Dictionary:
		links.append(["Casa", Registry.ref(Registry.HOUSEHOLD, int(detail.household.value))])
	if detail.get("employer") is Dictionary:
		links.append(["Trabalho", Registry.ref(Registry.WORKPLACE, int(detail.employer.value))])
	var employment = detail.get("employment")
	if employment is Dictionary and employment.get("buildingId") is Dictionary:
		links.append(["Prédio do trabalho", Registry.ref(Registry.BUILDING, int(employment.buildingId.value))])
	if detail.get("city") is Dictionary:
		links.append(["Cidade", Registry.ref(Registry.CITY, String(detail.city.value))])
	return links


## Ficha das entidades que a store já descreve inteiras: {text, links}.
func describe(entity: Dictionary) -> Dictionary:
	if String(entity.kind) == Registry.ITEM:
		return await _describe_item(entity)
	return _describe_sync(entity)


func _describe_item(entity: Dictionary) -> Dictionary:
	var object = store.objects.get(int(entity.id))
	var design = null
	if object != null and reader != null and reader.has_method("design"):
		var response: Dictionary = await reader.design(int(object.design_id))
		design = response.body if response.ok else null
	var built := Describe.item(store, int(entity.id), design)
	var state = server_body.get("state") if server_body is Dictionary else null
	var known := Describe.item_reading(state.get("reading") if state is Dictionary else null)
	if known != "":
		built.text += "\n" + known
	return built


func _describe_sync(entity: Dictionary) -> Dictionary:
	var id = entity.id
	match String(entity.kind):
		Registry.BUILDING:
			return _describe_building(int(id))
		Registry.PROCESS:
			return _describe_process(int(id))
		Registry.OBJECT:
			return _describe_object(String(id))
		Registry.WORKPLACE:
			return Describe.workplace(store, registry, int(id))
		Registry.HOUSEHOLD:
			return Describe.household(store, registry, int(id), server_body)
		Registry.EVENT:
			return Describe.event(registry, int(id), date_of)
		Registry.CROP:
			return Describe.crop(store, registry, int(id))
		Registry.ANIMAL:
			return Describe.animal(store, int(id))
		Registry.FAUNA:
			return Describe.fauna(store, String(id))
		Registry.LEAVING:
			return Describe.leaving(store, registry, int(id), date_of)
		Registry.STREET:
			return Describe.street(store, String(id))
		Registry.WORK: # AD-193
			return WorkDescribe.describe(store, registry, WorkDescribe.work_of(store, int(id), server_body), hours_per_day.call(), date_of)
		Registry.WELL: # #194
			return WellDescribe.describe(store, int(id), server_body, date_of)
	return {"text": "", "links": []}


func _describe_building(id: int) -> Dictionary:
	var building = store.buildings.get(id)
	if building == null:
		return {"text": "Este prédio não está no escopo atual (ou foi demolido).", "links": []}
	var lines: Array[String] = ["%s · %d andar%s" % [registry.building_name(id), int(building.floors), # #225: sem número interno nem célula
		"es" if int(building.floors) > 1 else ""]]
	var site := Works.of_building(store, id)
	if not site.is_empty(): # AD-193: canteiro — o prédio ainda não existe; a ficha é a da obra
		var view := WorkDescribe.describe(store, registry, site, hours_per_day.call(), date_of)
		var site_links: Array = [["Obra", Registry.ref(Registry.WORK, int(site.id))]]
		site_links.append_array(view.links)
		return {"text": "Canteiro de obra (ninguém mora nem trabalha aqui ainda)\n" + String(view.text) + "\n" + "\n".join(lines), "links": site_links}
	var lodging = building.get("lodging")
	if lodging is Dictionary:
		lines.append("Hospedagem: %d/%d vagas · aluguel %d/mês%s" % [int(lodging.occupied), int(lodging.units), int(lodging.rentPerMonth),
			(" · diária %d" % int(lodging.nightlyRate)) if int(lodging.nightlyRate) > 0 else ""])
	var founder := int(building.get("founder", -1)) # #195
	if founder >= 0:
		lines.append("Casa de quem fundou a cidade: o largo se abriu na porta dela")
	if int(building.get("value", 0)) > 0:
		lines.append("Valor estimado: %d" % int(building.value))
	if store.pending_footprints.has(id):
		lines.append("Recém-construído: sem planta ainda (servidor antigo).")
	var state_view := Describe.building_state(store, registry, id)
	lines.append_array(state_view.lines)
	var lot_view := Describe.lot(store, id)
	lines.append_array(lot_view.lines)
	var links: Array = lot_view.links + state_view.links
	if founder >= 0:
		links.append(["Fundador(a)", Registry.ref(Registry.PERSON, founder)])
	if int(store.interior.get("building", -1)) == id:
		lines.append("Quem está dentro agora:")
		for occupant in store.interior.get("occupants", []):
			links.append(["Dentro", Registry.ref(Registry.PERSON, int(occupant.npc.value) if occupant.npc is Dictionary else int(occupant.npc))])
	else:
		lines.append("Entre (duplo clique) para ver quem está dentro.")
	return {"text": "\n".join(lines), "links": links}


func _describe_process(id: int) -> Dictionary:
	var process = store.processes.get(id)
	if process == null:
		return {"text": "Este processo terminou.", "links": []}
	var lines: Array[String] = ["%s · %d%%" % [registry.process_name(process), int(round(float(process.progress) * 100.0))]]
	if process.remaining != null:
		lines.append("Faltam %s" % _hours_text(float(process.remaining)))
	if process.quality != null:
		lines.append("Qualidade %d%%" % int(round(float(process.quality) * 100.0)))
	if process.has_cell:
		lines.append("Célula %d,%d" % [process.cell.x, process.cell.y])
	var links: Array = []
	match String(process.kind):
		"rest", "food", "cook", "water", "process":
			links.append(["Quem faz", Registry.ref(Registry.PERSON, int(process.target))])
		"extraordinary-construct":
			links.append(["Criador(a)", Registry.ref(Registry.PERSON, int(process.target))])
		"construction":
			lines.append("Obra: %s" % registry.building_type_name(int(process.target)))
		"crop":
			links.append(["Lavoura", Registry.ref(Registry.CROP, int(process.target))])
	return {"text": "\n".join(lines), "links": links}


func _hours_text(hours: float) -> String:
	var per_day: float = maxf(hours_per_day.call(), 1.0)
	return "%d h" % int(hours) if hours < per_day else preload("res://Scenes/num_text.gd").measure(hours / per_day, "dias") # #534: vírgula


func _describe_object(object_id: String) -> Dictionary:
	var descriptor: Dictionary = registry.objects.get(object_id, {})
	var lines: Array[String] = ["%s · %s" % [object_id, String(descriptor.get("category", "objeto"))]]
	var uses: Array[String] = []
	for point in descriptor.get("usePoints", []):
		if point.get("action") != null:
			uses.append(labels.label_for(int(point.action)) if labels != null else str(point.action))
	lines.append("Serve para: %s" % (", ".join(uses) if not uses.is_empty() else "enfeite (sem ponto de uso)"))
	lines.append("Partes: %d" % descriptor.get("shape", []).size())
	var links: Array = []
	for occupant in store.interior.get("occupants", []):
		if String(occupant.get("usingObject", "")) == object_id:
			links.append(["Usando agora", Registry.ref(Registry.PERSON, int(occupant.npc.value) if occupant.npc is Dictionary else int(occupant.npc))])
	return {"text": "\n".join(lines), "links": links}


func _notification(what: int) -> void:
	if what == NOTIFICATION_TRANSLATION_CHANGED:
		_link_keys = [] # #1373: os vínculos são escritos uma vez; a próxima atualização os refaz no idioma


func _set_links(links: Array) -> void:
	var wanted: Array = links.map(func(link): return "%s|%s|%s" % [link[0], Registry.key(link[1]), registry.title_of(link[1])])
	if wanted == _link_keys:
		return # atualização sozinha sem mudança: não refaz os links a cada segundo
	_link_keys = wanted
	link_refs = []
	link_texts = []
	_links.clear()
	_links.visible = not links.is_empty()
	for link in links:
		var entity: Dictionary = link[1]
		link_refs.append(entity)
		var title: String = registry.title_of(entity)
		# #222: sem repetir o papel quando o nome já o diz ("Prédio: Prédio tipo 1" vira "Prédio tipo 1")
		var line: String = title if title.to_lower().begins_with(String(link[0]).to_lower()) else "%s: %s" % [link[0], title]
		link_texts.append(line)
		if link_refs.size() > 1:
			_links.newline()
		_links.push_meta(link_refs.size() - 1)
		_links.push_color(Color(LINK_COLOR))
		_links.add_text(tr("› " + line))
		_links.pop()
		_links.pop()


## Para testes e atalhos: aperta o link N como o usuário faria.
func open_link(index: int) -> void:
	if index >= 0 and index < link_refs.size():
		await inspect(link_refs[index])
