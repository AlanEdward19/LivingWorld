extends RefCounted
## Painéis de consulta (UI de espectador): lista de NPCs, ficha de NPC, ficha de cidade e relógio.
## Cada painel é um Control com API pública simples; todos os dados vêm do servidor pelo `api` (ApiClient).

const AgeText := preload("res://Scenes/age_text.gd")
const FaithText := preload("res://Scenes/faith_text.gd") ## #305
const NumText := preload("res://Scenes/num_text.gd") ## #534: vírgula decimal, ponto de milhar e plural, num lugar só
const CalendarText := preload("res://Scenes/calendar_text.gd") ## #557: o ano da tela conta a partir de 1
const PAGE_SIZE := 50


class NpcListPanel extends PanelContainer:
	signal npc_selected(id: int)
	## #225: o que se pode filtrar pelo estado: [rótulo, filtro do servidor, valor]. A ação é a do motor (ActionType: 0 comer, 1
	## dormir, 2 trabalhar, 3 conversar, 4 em deslocamento, 5 parado); o lugar é onde o motor põe o corpo (casa, trabalho, outro prédio, rua).
	const STATES := [["Qualquer estado", "", ""], ["Dormindo", "action", "1"], ["Trabalhando", "action", "2"], ["Comendo", "action", "0"],
		["Conversando", "action", "3"], ["A caminho", "action", "4"], ["À toa", "action", "5"], ["Em casa", "place", "home"],
		["No trabalho", "place", "work"], ["Em outro prédio", "place", "elsewhere"], ["Na rua", "place", "street"]]
	const PLACE_NAMES := {"home": "em casa", "work": "no trabalho", "elsewhere": "em outro prédio", "street": "na rua"}
	const SEARCH_DELAY_S := 0.35
	var api
	var labels ## ActionLabels (o que a pessoa faz, como o motor diz); nulo = só o lugar
	var professions_of: Callable = func() -> Dictionary: return {} ## id -> nome do ofício (catálogo do período)
	var rows: Array = [] ## [{id, name}]
	var total := 0
	var query := ""
	var skip := 0
	var empty_label: Label
	var _list: ItemList
	var _search: LineEdit
	var _page_label: Label
	var profession_select: OptionButton
	var state_select: OptionButton
	var _profession_ids: Array = [-1]
	var _search_timer: Timer
	var city_filter := ""
	var failed := false

	func _init() -> void:
		custom_minimum_size = Vector2(280, 0)
		var box := VBoxContainer.new()
		add_child(box)
		var title := Label.new()
		title.text = "Pessoas"
		title.add_theme_font_size_override("font_size", 18)
		box.add_child(title)
		_search = LineEdit.new()
		_search.placeholder_text = "buscar por nome"
		_search.clear_button_enabled = true
		_search.text_submitted.connect(func(text: String): search(text))
		_search.text_changed.connect(func(_text: String): _search_timer.start()) # #225: busca enquanto digita
		box.add_child(_search)
		_search_timer = Timer.new()
		_search_timer.one_shot = true
		_search_timer.wait_time = SEARCH_DELAY_S
		_search_timer.timeout.connect(func(): if _search.text != query: search(_search.text))
		add_child(_search_timer)
		var filters := HBoxContainer.new() # #225: filtro por ofício e por estado
		box.add_child(filters)
		profession_select = OptionButton.new()
		profession_select.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		profession_select.clip_text = true
		profession_select.tooltip_text = "Filtrar por ofício"
		profession_select.add_item("Qualquer ofício")
		profession_select.item_selected.connect(func(_i: int): search(query))
		filters.add_child(profession_select)
		state_select = OptionButton.new()
		state_select.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		state_select.clip_text = true
		state_select.tooltip_text = "Filtrar pelo que a pessoa faz ou por onde ela está"
		for state in STATES:
			state_select.add_item(state[0])
		state_select.item_selected.connect(func(_i: int): search(query))
		filters.add_child(state_select)
		_list = ItemList.new()
		_list.size_flags_vertical = Control.SIZE_EXPAND_FILL
		_list.item_selected.connect(func(index: int): npc_selected.emit(rows[index].id))
		box.add_child(_list)
		empty_label = Label.new()
		empty_label.text = "nenhum NPC"
		empty_label.visible = false
		box.add_child(empty_label)
		var pager := HBoxContainer.new()
		var prev := Button.new()
		prev.text = "◀"
		prev.pressed.connect(func(): page(-1))
		var next := Button.new()
		next.text = "▶"
		next.pressed.connect(func(): page(1))
		_page_label = Label.new()
		pager.add_child(prev)
		pager.add_child(_page_label)
		pager.add_child(next)
		box.add_child(pager)

	func search(text: String) -> void:
		query = text
		skip = 0
		await load_page()

	func page(direction: int) -> void:
		var next_skip := skip + direction * PAGE_SIZE
		if next_skip < 0 or next_skip >= total:
			return
		skip = next_skip
		await load_page()

	## #225: os ofícios do período no seletor (o catálogo chega depois do painel ser montado; refeito quando muda).
	func refresh_professions() -> void:
		var names: Dictionary = professions_of.call()
		var ids: Array = names.keys()
		ids.sort()
		if [-1] + ids == _profession_ids:
			return
		var chosen: int = _profession_ids[maxi(profession_select.selected, 0)]
		_profession_ids = [-1] + ids
		profession_select.clear()
		profession_select.add_item("Qualquer ofício")
		for id in ids:
			profession_select.add_item(String(names[id]))
		profession_select.select(maxi(_profession_ids.find(chosen), 0))

	## O filtro que vai ao servidor: {professionId?, action?, place?}.
	func filters() -> Dictionary:
		var out := {}
		var profession: int = _profession_ids[maxi(profession_select.selected, 0)] if profession_select.selected < _profession_ids.size() else -1
		if profession >= 0:
			out["professionId"] = profession
		var state: Array = STATES[maxi(state_select.selected, 0)]
		if String(state[1]) != "":
			out[String(state[1])] = String(state[2])
		return out

	## #225: a linha da lista: o nome e o que separa duas pessoas de nome parecido (idade e ofício); o que faz e onde está vão na dica.
	static func row_text(item: Dictionary) -> String:
		var parts: Array[String] = [String(item.name)]
		if item.get("ageYears") != null:
			parts.append(AgeText.years(int(item.ageYears)))
		var profession = item.get("profession")  ## #531: criança vem com profession null (a chave existe) e String(null) quebra.
		if profession != null and String(profession) != "":
			parts.append(String(profession))
		return " · ".join(parts)

	func row_tooltip(item: Dictionary) -> String:
		var parts: Array[String] = []
		if labels != null and item.get("action") != null:
			parts.append(String(labels.label_for(int(item.action))))
		if PLACE_NAMES.has(String(item.get("place", ""))):
			parts.append(String(PLACE_NAMES[String(item.place)]))
		return "%s\n%s" % [row_text(item), ", ".join(parts)] if not parts.is_empty() else row_text(item)

	func load_page() -> void:
		refresh_professions()
		var response: Dictionary = await api.npc_page(query, skip, PAGE_SIZE, city_filter, filters())
		rows.clear()
		_list.clear()
		failed = not response.ok
		if failed:
			total = 0
		else:
			total = int(response.body.total)
			for item in response.body.items:
				var id: int = int(item.id.value)
				rows.append({"id": id, "name": item.name})
				_list.add_item(row_text(item))
				_list.set_item_tooltip(_list.item_count - 1, row_tooltip(item))
		var filtered := query != "" or not filters().is_empty()
		empty_label.text = "erro ao carregar a lista" if failed else ("ninguém com esse filtro" if filtered else "nenhum NPC")
		empty_label.visible = rows.is_empty()
		_page_label.text = "%d–%d de %d" % [skip + 1 if total > 0 else 0, skip + rows.size(), total]


class NpcDetailPanel extends PanelContainer:
	## #534: cada traço com a forma do homem e a da mulher, escritas (nunca por regra de terminação): "ambiciosa" na ficha dela
	const _TRAITS := {"extroversion": ["extrovertido", "extrovertida"], "agreeableness": ["amigável", "amigável"],
		"conscientiousness": ["disciplinado", "disciplinada"], "emotionalStability": ["estável", "estável"], "openness": ["curioso", "curiosa"],
		"ambition": ["ambicioso", "ambiciosa"], "loyalty": ["leal", "leal"], "altruism": ["altruísta", "altruísta"],
		"impulsivity": ["impulsivo", "impulsiva"], "riskAversion": ["cauteloso", "cautelosa"]}
	signal highlight(id: int)
	signal follow_requested(id: int)
	signal brain_requested(id: int)
	signal conversation_requested(id: int)
	signal biography_requested(id: int)
	signal incarnate_requested(id: int)
	signal trades_requested(workplace_id: int)
	signal technologies_requested(culture_id: int)
	signal warning(text: String)
	var lod := 0
	var incarnate_button: Button ## #63: o modo espectador o desliga (só assistir não escreve no mundo)
	var _sheet_only: Array = [] ## botões e blocos que só fazem sentido para NPC detalhado (somem no morador anônimo)
	var pooled_note: Label
	var materialize_button: Button
	signal culture_shown(culture_id: int)
	var culture_id := -1
	var tech_button: Button
	var employer_id := -1
	var trades_button: Button
	signal model_known(id: int, profession: int, age_years: float)
	var api
	var labels
	var name_of: Callable = func(id: int) -> String: return "NPC %d" % id
	var profession_name_of: Callable = func(id: int) -> String: return "ofício nº %d" % id
	var skill_name_of: Callable = func(id: int) -> String: return "habilidade %d" % id ## AD-197p: o app liga o catálogo do período
	var detail: Dictionary = {} ## última ficha mostrada (o inspetor monta os links a partir dela)
	signal presented(id: int, detail: Dictionary)
	var npc_id := -1
	var text := ""
	var details_text := ""
	var bars: Dictionary = {} ## "Fome" -> ProgressBar
	var _details: Label
	var _title: Label
	var _subtitle: Label
	var _grid: VBoxContainer

	static func _flat(color: Color, radius: int = 3) -> StyleBoxFlat:
		var style := StyleBoxFlat.new()
		style.bg_color = color
		style.set_corner_radius_all(radius)
		return style

	func _init() -> void:
		custom_minimum_size = Vector2(290, 0)
		add_theme_stylebox_override("panel", StyleBoxEmpty.new()) # #222: o inspetor já é o cartão (sem borda dupla)
		var box := VBoxContainer.new()
		box.add_theme_constant_override("separation", 6)
		add_child(box)
		_title = Label.new()
		_title.add_theme_font_size_override("font_size", 20)
		box.add_child(_title)
		_subtitle = Label.new()
		_subtitle.modulate = Color(1, 1, 1, 0.75)
		box.add_child(_subtitle)
		pooled_note = Label.new()
		pooled_note.text = "Esta pessoa ainda é anônima: faz parte da multidão da cidade."
		pooled_note.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		pooled_note.custom_minimum_size.x = 270
		pooled_note.add_theme_color_override("font_color", Color("ffcf4a"))
		pooled_note.visible = false
		box.add_child(pooled_note)
		materialize_button = Button.new()
		materialize_button.text = "Ver em detalhe"
		materialize_button.visible = false
		materialize_button.pressed.connect(func(): materialize())
		box.add_child(materialize_button)
		_grid = VBoxContainer.new()
		_grid.add_theme_constant_override("separation", 3)
		box.add_child(_grid)
		for spec in [["Saúde", Color("5fb36b")], ["Fome", Color("e0a43a")], ["Sede", Color("4aa3df")], ["Sono", Color("9b7fd1")],
				["Social", Color("d98bb0")]]:
			var row := HBoxContainer.new()
			var name := Label.new()
			name.text = spec[0]
			name.custom_minimum_size.x = 56
			name.add_theme_font_size_override("font_size", 14)
			name.modulate = Color(1, 1, 1, 0.8)
			row.add_child(name)
			var bar := ProgressBar.new() # #222: barra fina, cor por necessidade, fundo discreto
			bar.max_value = 100
			bar.show_percentage = false
			bar.custom_minimum_size = Vector2(190, 8)
			bar.size_flags_horizontal = Control.SIZE_EXPAND_FILL
			bar.size_flags_vertical = Control.SIZE_SHRINK_CENTER
			bar.add_theme_stylebox_override("background", _flat(Color(1, 1, 1, 0.1)))
			bar.add_theme_stylebox_override("fill", _flat(spec[1]))
			row.add_child(bar)
			_grid.add_child(row)
			bars[spec[0]] = bar
		_details = Label.new()
		_details.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		_details.custom_minimum_size.x = 270
		_details.add_theme_font_size_override("font_size", 14)
		_details.modulate = Color(1, 1, 1, 0.8)
		box.add_child(_details)
		# #222: a ação principal em destaque; as outras numa grade de duas colunas
		var incarnate := Button.new()
		incarnate.text = "Jogar com esta pessoa (I)"
		incarnate.custom_minimum_size.y = 38
		incarnate.add_theme_stylebox_override("normal", _flat(Color("3a6fb0"), 7))
		incarnate.add_theme_stylebox_override("hover", _flat(Color("4a82c8"), 7))
		incarnate.pressed.connect(func(): incarnate_requested.emit(npc_id))
		box.add_child(incarnate)
		incarnate_button = incarnate
		_sheet_only.append(incarnate)
		var actions := GridContainer.new()
		actions.columns = 2
		actions.add_theme_constant_override("h_separation", 4)
		actions.add_theme_constant_override("v_separation", 4)
		box.add_child(actions)
		_sheet_only.append(actions)
		for spec in [["Seguir (F)", func(): follow_requested.emit(npc_id)], ["Conversar (T)", func(): conversation_requested.emit(npc_id)],
				["Cérebro (B)", func(): brain_requested.emit(npc_id)], ["Biografia", func(): biography_requested.emit(npc_id)]]:
			var button := Button.new()
			button.text = spec[0]
			button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
			button.pressed.connect(spec[1])
			actions.add_child(button)
		trades_button = Button.new()
		trades_button.text = "Vendas do local de trabalho"
		trades_button.visible = false
		trades_button.pressed.connect(func(): trades_requested.emit(employer_id))
		box.add_child(trades_button)
		tech_button = Button.new()
		tech_button.text = "Tecnologias da cultura"
		tech_button.visible = false # só aparece se a cultura já descobriu algo (o app confere)
		tech_button.pressed.connect(func(): technologies_requested.emit(culture_id))
		box.add_child(tech_button)
		visible = false

	func show_npc(id: int) -> void:
		var response: Dictionary = await api.npc_detail(id)
		if not response.ok or not (response.body is Dictionary):
			return
		_present(id, response.body)


	## Comando explícito (nunca o GET): materializa o morador ainda anônimo do pool e mostra a ficha completa.
	func materialize() -> void:
		if npc_id < 0 or lod != 2:
			return
		var id := npc_id
		var response: Dictionary = await api.materialize_npc(id)
		if id != npc_id:
			return # outro NPC foi selecionado durante a espera
		if response.ok and response.body is Dictionary:
			_present(id, response.body)
		elif response.status == 404:
			warning.emit("Esta pessoa não pode ser detalhada: não existe mais.")
		else:
			warning.emit("Não foi possível detalhar esta pessoa (erro %d)." % response.status)


	## `quiet`: atualização automática da mesma pessoa (inspetor aberto) — não repete a checagem de tecnologias nem
	## o pedido de modelo; o botão de tecnologias fica como estava.
	func _present(id: int, npc: Dictionary, quiet: bool = false) -> void:
		quiet = quiet and id == npc_id
		var tech_was: bool = tech_button.visible
		npc_id = id
		lod = int(npc.get("lod", 0))
		var anonymous := lod == 2
		pooled_note.visible = anonymous
		materialize_button.visible = anonymous
		_grid.visible = not anonymous
		_details.visible = not anonymous
		for control in _sheet_only:
			control.visible = not anonymous
		var action_text := ""
		if labels != null and npc.get("currentAction") != null:
			action_text = labels.label_for(int(npc.currentAction))
		culture_id = int(npc.culture.id) if npc.get("culture") is Dictionary else -1
		tech_button.visible = tech_was if quiet else false
		employer_id = int(npc.employer.value) if npc.get("employer") is Dictionary else -1
		trades_button.visible = employer_id >= 0 and not anonymous
		var named := String(npc.get("name", "")) != ""
		_title.text = npc.name if named and not anonymous else "Pessoa anônima" # #593/#602: sem gênero suposto e sem o id interno
		_subtitle.text = "faz parte da multidão da cidade" if anonymous else "%d anos%s" % [int(npc.ageYears), (" · " + action_text) if action_text != "" else ""]
		var values := {"Saúde": npc.health, "Fome": npc.hunger, "Sede": npc.thirst, "Sono": npc.sleep, "Social": npc.social}
		for key in values:
			bars[key].value = float(values[key])
			bars[key].modulate = Color.WHITE if float(values[key]) >= 25.0 else Color(1.0, 0.55, 0.55) # #222: a cor é da necessidade; baixa, avermelha
		text = "%s\nIdade %d · saúde %d\nFome %d · Sede %d · Sono %d · Social %d" % [
			npc.name, int(npc.ageYears), int(npc.health), int(npc.hunger), int(npc.thirst), int(npc.sleep), int(npc.social)]
		details_text = _describe(npc)
		_details.text = details_text
		detail = npc
		visible = true
		highlight.emit(id)
		presented.emit(id, npc)
		if quiet:
			return
		if culture_id >= 0:
			culture_shown.emit(culture_id)
		var profession = npc.get("profession")
		model_known.emit(id, int(profession.id) if profession is Dictionary else -1, float(npc.ageYears))


	## Ficha em linhas curtas: quem é, o ofício (pelo nome do catálogo), o que sabe e como é. Parentesco, casa e
	## trabalho viram links clicáveis no inspetor (Scenes/inspector.gd), não texto morto.
	## O traço no gênero da pessoa (sexo 0 = mulher, como a ficha manda); chave sem tradução fica como veio.
	static func trait_word(key: String, sex: int) -> String:
		var forms: Array = _TRAITS.get(key, [key, key])
		return String(forms[0 if sex != 0 else 1])


	func _describe(npc: Dictionary) -> String:
		var lines: Array[String] = []
		var profession = npc.get("profession")
		# #449 (AD-348): quem trocou de ofício lê "ex-artesã, lavradora desde ..." (o motor guarda o ofício de antes; o texto, no
		# gênero da pessoa, vem pronto da API): é o que explica "Artesanato 90" no lavrador
		var trade = npc.get("tradeHistory")
		var trade_text := String(trade.get("summary", "")) if trade is Dictionary else ""
		# #532 (AD-375): quem não tem ofício (a criança abaixo da idade de ofício, id -1) não ganha linha de ofício: "Mulher", não "Mulher · Lavrador"
		var sex_text := "Mulher" if int(npc.get("sex", 0)) == 0 else "Homem"
		var has_trade: bool = profession is Dictionary and int(profession.get("id", -1)) >= 0
		if trade_text != "":
			lines.append("%s · %s" % [sex_text, trade_text])
		elif has_trade:
			# #534: a API manda o ofício no gênero da pessoa ("Lavradora"); sem o campo (servidor antigo), o nome do catálogo
			var trade_name := String(npc.get("professionName", "")) if npc.get("professionName") != null else ""
			lines.append("%s · %s" % [sex_text, trade_name if trade_name != "" else profession_name_of.call(int(profession.id))])
		else:
			lines.append(sex_text)
		var skills: Dictionary = npc.get("skills", {}).get("values", {})
		if not skills.is_empty():
			var parts: Array[String] = []
			# AD-197p: a chave é o id da habilidade (o nome vem do catálogo do período) e o valor já é o nível 0–100, não uma fração
			# #225: a mais alta primeiro e sem os zeros: quem trocou de ofício (o motor muda para o trabalho que vale mais, AD-128) lê
			# "Artesanato 90, Agricultura 2" e não "Agricultura 0, Artesanato 90" como se o lavrador soubesse nada da lavoura por erro
			var keys: Array = skills.keys().filter(func(k) -> bool: return roundi(float(skills[k])) > 0)
			keys.sort_custom(func(a, b) -> bool: return float(skills[a]) > float(skills[b]))
			for key in keys:
				parts.append("%s %d" % [skill_name_of.call(int(key)), roundi(float(skills[key]))])
			if not parts.is_empty():
				lines.append("Habilidades: " + ", ".join(parts))
		var personality: Dictionary = npc.get("personality", {})
		var traits: Array = personality.keys()
		traits.sort_custom(func(a, b) -> bool: return float(personality[a]) > float(personality[b]))
		if traits.size() >= 2:
			lines.append("Traços fortes: %s, %s" % [trait_word(traits[0], int(npc.get("sex", 0))), trait_word(traits[1], int(npc.get("sex", 0)))])
		if not npc.get("powerIds", []).is_empty():
			lines.append("Poderes: %d" % npc.powerIds.size())
		if npc.get("faith") is Dictionary: # #305
			lines.append(FaithText.line(npc.faith))
		lines.append_array(body_lines(npc))
		return "\n".join(lines)


	## #320/#321/#316: o corpo como o motor diz na ficha: a doença que a pessoa sente (só depois do sintoma), os sintomas com a força e a roupa
	## vestida (suja, gasta). Sem nada disso (mundo sem o catálogo da casa), nenhuma linha.
	static func body_lines(npc: Dictionary) -> Array[String]:
		var lines: Array[String] = []
		var illness: Variant = npc.get("illness")
		if illness is Dictionary:
			var tail := ""
			if bool(illness.get("sawDoctor", false)):
				tail += " · em tratamento"
			if illness.get("sickNoteUntilMs") != null:
				tail += " · com atestado"
			lines.append("Doente: %s%s" % [String(illness.get("name", "")).to_lower(), tail])
		var felt: Array[String] = []
		for symptom in npc.get("symptoms", []) if npc.get("symptoms") is Array else []:
			if symptom is Dictionary and int(symptom.get("intensity", 0)) > 0:
				felt.append("%s (%s)" % [String(symptom.get("name", "")).to_lower(), strength_text(int(symptom.intensity))])
		if not felt.is_empty():
			lines.append("Sente: " + ", ".join(felt))
		var outfit: Variant = npc.get("outfit")
		if outfit is Dictionary:
			var state := wear_text(int(outfit.get("dirt", 0)), int(outfit.get("condition", 100)))
			var line := "Veste: %s%s" % [String(outfit.get("name", outfit.get("kind", ""))).to_lower(), (" · " + state) if state != "" else ""]
			var outer: Variant = outfit.get("outer")
			if outer is Dictionary: # #361: o agasalho por cima da peça de baixo
				var worn := wear_text(int(outer.get("dirt", 0)), int(outer.get("condition", 100)), true).replace(", ", " e ")
				line += " · %s%s por cima" % [String(outer.get("name", "agasalho")).to_lower(), (" " + worn) if worn != "" else ""]
			lines.append(line)
		return lines


	## A força do sintoma (0–100) em palavra: leve, moderada, forte.
	static func strength_text(intensity: int) -> String:
		return "forte" if intensity >= 60 else ("moderada" if intensity >= 25 else "leve")


	## A roupa como está: limpa e nova não diz nada; "um pouco suja"/"suja" pela sujeira (100 = suja) e "gasta"/"surrada" pela conservação.
	static func wear_text(dirt: int, condition: int, masculine := false) -> String:
		var parts: Array[String] = []
		var o := "o" if masculine else "a" # #361: "a roupa suja", "o agasalho sujo"
		if dirt >= 100:
			parts.append("suj" + o)
		elif dirt >= 60:
			parts.append("um pouco suj" + o)
		if condition < 30:
			parts.append("surrad" + o)
		elif condition < 60:
			parts.append("gast" + o)
		return ", ".join(parts)


class CityPanel extends PanelContainer:
	signal chronicle_requested(city_id: String)
	signal beliefs_requested(city_id: String)
	signal history_requested(city_id: String)
	signal treasury_requested(city_id: String)
	signal anonymous_requested(npc_id: int)
	var anonymous_ids: Array = [] ## moradores do pool ainda anônimos (pendingResidentIds do snapshot da cidade)
	var anonymous_button: Button
	var treasury_button: Button
	var text := ""
	var city_id := ""
	var city_name := ""
	var _title: Label
	var _body: Label

	func _init() -> void:
		custom_minimum_size = Vector2(290, 0)
		var box := VBoxContainer.new()
		add_child(box)
		_title = Label.new()
		_title.add_theme_font_size_override("font_size", 20)
		box.add_child(_title)
		_body = Label.new()
		_body.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		_body.custom_minimum_size.x = 270
		box.add_child(_body)
		var chronicle := Button.new()
		chronicle.text = "Crônica"
		chronicle.pressed.connect(func(): chronicle_requested.emit(city_id))
		box.add_child(chronicle)
		var beliefs := Button.new()
		beliefs.text = "O que a cidade acredita"
		beliefs.pressed.connect(func(): beliefs_requested.emit(city_id))
		box.add_child(beliefs)
		var history := Button.new()
		history.text = "História da cidade"
		history.pressed.connect(func(): history_requested.emit(city_id))
		box.add_child(history)
		treasury_button = Button.new()
		treasury_button.text = "Tesouro"
		treasury_button.pressed.connect(func(): treasury_requested.emit(city_id))
		box.add_child(treasury_button)
		anonymous_button = Button.new()
		anonymous_button.visible = false
		anonymous_button.pressed.connect(func(): if not anonymous_ids.is_empty(): anonymous_requested.emit(int(anonymous_ids[0].value)))
		box.add_child(anonymous_button)
		visible = false

	## Indicador nulo ou ausente = "não medido" (o servidor ainda não tem fonte): mostra "—", nunca 0.
	static func _measured(indicators: Dictionary, key: String) -> String:
		var value = indicators.get(key)
		return "—" if value == null else str(int(value))

	## `info` = WorldStore.city: {name, indicators:{population, wealth, health (média), inequality, economy, housing,
	## security?, education?, infrastructure? (nulos = não medido)}}
	func show_city(info: Dictionary) -> void:
		var indicators: Dictionary = info.indicators
		var name: String = info.name if info.name != "" else "Cidade"
		city_id = String(info.get("id", ""))
		city_name = name
		treasury_button.visible = true
		anonymous_ids = info.get("pendingResidentIds", [])
		anonymous_button.visible = not anonymous_ids.is_empty()
		anonymous_button.text = "Conhecer um dos %d moradores anônimos" % anonymous_ids.size()
		text = "%s\nPopulação %s\nRiqueza %s · Saúde (média) %s\nDesigualdade %s · Economia %d · Habitação %d\nSegurança %s · Educação %s · Infraestrutura %s" % [
			name, NumText.integer(int(indicators.population)), NumText.integer(int(indicators.wealth)), NumText.decimal(float(indicators.health)),
			NumText.decimal(float(indicators.inequality), 2), int(indicators.economy), int(indicators.housing),
			_measured(indicators, "security"), _measured(indicators, "education"), _measured(indicators, "infrastructure")]
		_title.text = name
		_body.text = text.substr(text.find("\n") + 1)
		visible = true

	## #125: cidade que acabou não tem retrato ao vivo nem tesouro, mas continua com nome e com história.
	func show_ended(id: String, name: String) -> void:
		city_id = id
		city_name = name if name != "" else "Cidade"
		anonymous_ids = []
		anonymous_button.visible = false
		treasury_button.visible = false
		text = "%s\nEsta cidade não existe mais." % city_name
		_title.text = city_name
		_body.text = text.substr(text.find("\n") + 1)
		visible = true


class ClockPanel extends HBoxContainer:
	const TimeRuler := preload("res://Scenes/time_ruler.gd") ## #535: a mesma régua do jogador (rótulos, teclas, o pulo "Pular")
	var api
	var rungs: Array = [1, TimeRuler.SKIP] ## #535: o valor de cada item do seletor, da lista do motor (`speeds`) e o pulo; antes da 1ª leitura, só 1× e Pular
	var status: Dictionary = {}
	var status_text := ""
	var _label: Label
	var _timer: Timer
	var _speed_buttons: Array = []
	var _command_buttons: Array = []
	var can_control := true
	var locked_reason := ""
	var show_status_text := true ## falso: a linha de estado vai só na dica (barra estreita)
	signal changed()
	signal status_changed(status: Dictionary)
	signal released() ## #1033: o tempo estava parado e voltou a andar sem este jogo pedir (o prazo venceu ou outra pessoa soltou)
	var asked := false ## #1033: este jogo pediu para o tempo andar

	var play_button: Button ## #222: um botão só: ▶ quando pausado, ⏸ quando rodando
	var speed_picker: OptionButton ## #222: a velocidade num seletor (cabia mal em cinco botões)
	var more_button: MenuButton ## #222: Passo e +1 ano (raros) num menu "⋯"

	func _init() -> void:
		add_theme_constant_override("separation", 4)
		_label = Label.new()
		add_child(_label)
		play_button = Button.new()
		play_button.text = "⏸"
		play_button.tooltip_text = "Pausar ou continuar o tempo (Espaço no menu de pausa)"
		play_button.custom_minimum_size.x = 40
		play_button.pressed.connect(func(): command("resume" if bool(status.get("isPaused", false)) else "pause"))
		add_child(play_button)
		_command_buttons.append(play_button)
		speed_picker = OptionButton.new()
		speed_picker.tooltip_text = "Velocidade do tempo"
		speed_picker.focus_mode = Control.FOCUS_NONE
		_build_rungs(rungs)
		speed_picker.item_selected.connect(func(index: int): choose(int(rungs[index])))
		add_child(speed_picker)
		_speed_buttons.append(speed_picker)
		more_button = MenuButton.new()
		more_button.text = "Avançar ▾"
		more_button.tooltip_text = "Avançar o tempo"
		more_button.flat = false
		more_button.get_popup().add_item("Avançar uma hora", 0)
		more_button.get_popup().add_item("Avançar um ano", 1)
		more_button.get_popup().id_pressed.connect(func(id: int): command("step" if id == 0 else "advance-year"))
		add_child(more_button)
		_command_buttons.append(more_button)
		_timer = Timer.new()
		_timer.wait_time = 1.0
		_timer.autostart = true
		_timer.timeout.connect(refresh)
		add_child(_timer)

	## #535 (AD-391): os itens do seletor são os degraus da régua do motor, com o rótulo do jogador ("1×" é tempo real em todo modo).
	func _build_rungs(list: Array) -> void:
		rungs = list.duplicate()
		speed_picker.clear()
		for value in rungs:
			speed_picker.add_item(TimeRuler.label(int(value)))

	## #535: o degrau Pular no ritmo rápido ocioso do mundo (uma hora por tick, ADR-0050) corre o que o laço do admin diz; escolhido, o do pulo.
	static func live_skip(status: Dictionary) -> Dictionary:
		var live := status.duplicate()
		if String(status.get("rhythm", "")) == "Fast" and status.get("tickDeltaMs") != null and status.get("loopTicksPerSecond") != null:
			live["skipHoursPerSecond"] = float(status.tickDeltaMs) * float(status.loopTicksPerSecond) / 3600000.0
		return live

	## #535: o degrau que o motor diz estar valendo (`speed`; −1 = o pulo); servidor sem a régua: o ritmo diz (rápido = pulo).
	static func rung_now(status: Dictionary) -> int:
		if status.get("speed") != null:
			return int(status.speed)
		return TimeRuler.SKIP if String(status.get("rhythm", "Fast")) in ["Fast", "Accelerated"] else 1

	## #535: escolher um degrau: a velocidade (vezes o tempo real) ou o pulo, como o jogador; com o mundo pausado, escolher também o solta.
	func choose(rung: int) -> void:
		if not can_control:
			return
		await api.observer_speed(rung)
		if bool(status.get("isPaused", false)):
			asked = true
			await api.clock_command("resume")
		await refresh()
		changed.emit()

	## #535: as teclas do observador são as do jogador: 0 pausa, 1..N as velocidades, N+1 o pulo (só com a barra do observador à vista).
	func _unhandled_key_input(event: InputEvent) -> void:
		if not (event is InputEventKey) or not event.pressed or event.echo or event.shift_pressed or event.ctrl_pressed or event.alt_pressed:
			return
		var digit: int = event.keycode - KEY_0
		if digit < 0 or digit > 9 or not is_visible_in_tree() or not can_control or digit > rungs.size():
			return
		var focus := get_viewport().gui_get_focus_owner()
		if focus is LineEdit or focus is TextEdit:
			return
		get_viewport().set_input_as_handled()
		if digit == 0:
			command("resume" if bool(status.get("isPaused", false)) else "pause")
		else:
			choose(int(rungs[digit - 1]))

	## Tempo é só do admin (ADR-0015, decisão do dono em 2026-11-17): sem token os botões ficam desabilitados com o
	## motivo na dica, em vez de mandar o comando e receber 403.
	func set_control_enabled(enabled: bool, reason: String = "") -> void:
		can_control = enabled
		locked_reason = "" if enabled else reason
		for button in _command_buttons + _speed_buttons:
			button.disabled = not enabled
			button.tooltip_text = locked_reason
		tooltip_text = locked_reason

	func command(action: String) -> void:
		if not can_control:
			return
		asked = action == "resume"
		await api.clock_command(action)
		await refresh()
		changed.emit()

	func set_speed(ticks_per_second: float) -> void:
		if not can_control:
			return
		await api.set_speed(ticks_per_second)
		await refresh()

	func refresh() -> void:
		var response: Dictionary = await api.clock_status()
		if not response.ok:
			status_text = "sem conexão"
		else:
			var was_paused := bool(status.get("isPaused", false))
			status = response.body
			if not bool(status.isPaused):
				if was_paused and not asked:
					released.emit()
				asked = false
			status_text = "%s · %s ticks/s · tick %d · %s%s" % [
				"PAUSADO" if status.isPaused else "rodando", str(status.ticksPerSecond), preload("res://Contract/world_time.gd").hours_of(status, "atMs"), CalendarText.year_text(int(status.year), false),
				"" if can_control else " · tempo: só admin"]
			var list := TimeRuler.rungs_of(status) if status.get("speeds") is Array else rungs
			if list != rungs:
				_build_rungs(list)
			var now := rung_now(status)
			var live := live_skip(status)
			for i in rungs.size():
				speed_picker.set_item_tooltip(i, TimeRuler.tooltip(int(rungs[i]), i + 1, live if int(rungs[i]) == now else status))
				if int(rungs[i]) == now and speed_picker.selected != i:
					speed_picker.select(i)
			if can_control:
				speed_picker.tooltip_text = "Velocidade do tempo · " + TimeRuler.tooltip(now, rungs.find(now) + 1, live)
			play_button.text = "▶" if bool(status.isPaused) else "⏸"
			status_changed.emit(status)
		_label.text = status_text
		_label.visible = show_status_text
		if not show_status_text:
			tooltip_text = locked_reason if locked_reason != "" else status_text
