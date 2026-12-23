extends RefCounted
## As telas do Novo mundo, uma por assunto: começo (lugar, que já traz o tamanho do mapa), nome e semente, pessoas, planta e
## resumo. Só montagem: cada controle chama o assistente (NewWorldWizard), que guarda o estado e fala com a API.
## #225: o tamanho aparece numa unidade só (metros, pela escala do motor) e vem do servidor; o passo 3 não repete os cartões do
## passo 1; a "prévia" deixou de ser um pixel de terreno sorteado por terra (ruído) e virou a planta do lugar: a vila e os locais de
## trabalho na escala do mapa, com legenda e os nomes que o período dá a cada tipo de local.
## #539 (AD-390): a planta desenha cada local onde o servidor o PÔS (as células do prédio, não o ponto pedido) e a água do mapa
## (rio, lago e fonte do motor: é onde não se constrói); o passo das pessoas e o resumo enchem o painel em vez de deixar meia tela vazia.

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const PeriodArt := preload("res://Scenes/menu/period_art.gd")
const WorldEditor := preload("res://Scenes/world_editor.gd")
const PackPicker := preload("res://Scenes/menu/pack_picker.gd")
const LAND_COLOR := Color("5f7d4e")
const EDGE_COLOR := Color("2c3a2a")
const SETTLEMENT_COLOR := Color("ffd84a")
const WATER_COLOR := Color("4f86b8")
const WORK_COLORS: Array[Color] = [Color("e0b35a"), Color("c8643c"), Color("7fb3d5"), Color("b48ad6"), Color("8fd18a")]
const PLAN_PIXELS := 480 ## lado da planta desenhada (a célula vira um bloco de pixels: marcas nítidas em qualquer tamanho de mapa)


static func _page(w, heading: String, hint: String) -> VBoxContainer:
	var page := VBoxContainer.new()
	page.add_theme_constant_override("separation", 12)
	page.size_flags_vertical = Control.SIZE_EXPAND_FILL
	Kit.title(heading, 28, page, Color.WHITE)
	var line := Kit.text(hint, page, 16)
	line.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	line.name = "hint"
	w.pages_box.add_child(page)
	return page


const PERIOD_HINT := "Escolha o lugar. Ele já traz o tamanho do mapa e quantas pessoas começam."


static func period(w) -> Control:
	var page := _page(w, "Onde a história começa?", PERIOD_HINT)
	w.period_hint = page.get_node("hint")
	w.period_cards = HBoxContainer.new()
	w.period_cards.add_theme_constant_override("separation", 14)
	w.period_cards.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var shelf := ScrollContainer.new() # #812: período novo entra só com o arquivo: com mais do que cabe, a fileira rola (até quatro, igual a antes)
	shelf.name = "period_shelf"
	shelf.vertical_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	shelf.follow_focus = true
	shelf.add_child(w.period_cards)
	page.add_child(shelf)
	w.period_info = Kit.text("", page, 15)
	w.period_info.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	w.pack_picker = PackPicker.new() # #106: só aparece quando o servidor tem pacotes
	page.add_child(w.pack_picker)
	w.pack_picker.changed.connect(w._on_packs_changed) # #732
	return page


## Cartões dos períodos que o servidor oferece (GET /periods), com nome, descrição, pessoas e o mapa (em metros) do cartão dele.
## Se todos são da mesma época, a frase do passo diz isso em vez de prometer épocas que não existem.
static func fill_periods(w, periods: Array) -> void:
	for child in w.period_cards.get_children():
		w.period_cards.remove_child(child) # já: a escolha acha o cartão pela posição na fileira
		child.queue_free()
	var era := PeriodArt.shared_era(periods)
	w.period_hint.text = PERIOD_HINT if era == "" or periods.size() < 2 else \
		"Todos começam na mesma época: %s. O que muda é o tamanho." % era
	for i in periods.size():
		var item: Dictionary = periods[i]
		var id := String(item.periodId)
		var houses := clampi(int(item.get("width", 10)) / 6, 2, 14)
		var card := Kit.card(PeriodArt.name_for(item), PeriodArt.line_for(item), PeriodArt.picture(houses, i + 3), w.period_cards,
			func(): w.pick_period(id))
		card.name = "period_" + id
		card.focus_entered.connect(func(): w.focus_period(id)) # #645: o foco e a escolha andam juntos (um destaque só)


static func names(w) -> Control:
	var page := _page(w, "Como vai se chamar?", "Todo mundo precisa de um nome. A semente decide como o mundo nasce.")
	Kit.text("Nome do mundo", page, 17, Color.WHITE)
	var name_row := Kit.row(page)
	w.name_edit = LineEdit.new()
	w.name_edit.placeholder_text = "Ex.: Vale Dourado"
	w.name_edit.max_length = 40
	w.name_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	w.name_edit.custom_minimum_size.y = 44
	w.name_edit.add_theme_font_size_override("font_size", 20)
	w.name_edit.text_changed.connect(func(text: String): w.world_name = text; w.clear_errors())
	w.name_edit.text_submitted.connect(func(_t: String): w.seed_edit.grab_focus())
	name_row.add_child(w.name_edit)
	Kit.button("🎲 Sortear", name_row, w.roll_name)
	w.name_error = Kit.text("", page, 15, Kit.ERROR)
	Kit.spacer(page, 6)
	Kit.text("Semente", page, 17, Color.WHITE)
	var seed_row := Kit.row(page)
	w.seed_edit = LineEdit.new()
	w.seed_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	w.seed_edit.custom_minimum_size.y = 44
	w.seed_edit.add_theme_font_size_override("font_size", 20)
	w.seed_edit.text_changed.connect(func(_t: String): w.clear_errors())
	w.seed_edit.text_submitted.connect(func(_t: String): w.commit_seed(); w.next())
	w.seed_edit.focus_exited.connect(w.commit_seed)
	seed_row.add_child(w.seed_edit)
	Kit.button("🎲 Sortear", seed_row, func(): w.roll_seed(); w.edit(WorldEditor.with_seed(w.draft, w.seed_value)))
	Kit.text("A semente é o número que dá forma ao mundo: a mesma semente cria sempre o mesmo mapa e as mesmas famílias.", page, 14)
	w.seed_error = Kit.text("", page, 15, Kit.ERROR)
	return page


## #225: só as pessoas. O tamanho do mapa é o do lugar escolhido no passo 1 (dito aqui em metros); os cartões de tamanho que
## repetiam os do passo 1 com outros números saíram.
static func people(w) -> Control:
	var page := _page(w, "Quantas pessoas?", "Mais gente, mais histórias (e mais trabalho para o computador).")
	var people_row := Kit.row(page)
	var caption := Label.new()
	caption.text = "Pessoas no começo"
	caption.add_theme_font_size_override("font_size", 17)
	people_row.add_child(caption)
	w.population_slider = HSlider.new()
	w.population_slider.min_value = 10
	w.population_slider.max_value = WorldEditor.MAX_POPULATION
	w.population_slider.step = 10
	w.population_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	w.population_slider.focus_mode = Control.FOCUS_ALL
	w.population_slider.value_changed.connect(func(v: float): w.set_population(int(v)))
	people_row.add_child(w.population_slider)
	w.population_label = Label.new()
	w.population_label.custom_minimum_size.x = 190
	w.population_label.add_theme_font_size_override("font_size", 17)
	people_row.add_child(w.population_label)
	w.size_note = Kit.text("", page, 16, Color.WHITE)
	w.size_note.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	w.people_picture = TextureRect.new() # #539: quantas casas o lugar terá, mudando com o número de pessoas
	w.people_picture.custom_minimum_size = Vector2(480, 270)
	w.people_picture.size_flags_vertical = Control.SIZE_EXPAND_FILL
	w.people_picture.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	w.people_picture.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	w.people_picture.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	page.add_child(w.people_picture)
	return page


## #539: casinhas do desenho do passo das pessoas: uma por ~12 pessoas (o desenho tem lugar para 14).
static func houses_for(population: int) -> int:
	return clampi(ceili(population / 12.0), 1, 14)


static func map(w) -> Control:
	var page := _page(w, "A planta do lugar", "A vila e os locais de trabalho, na escala do mapa. Não gostou? Sorteie outro.")
	w.preview_rect = TextureRect.new()
	w.preview_rect.custom_minimum_size = Vector2(600, 360) # #539: a planta maior (sobrava painel)
	w.preview_rect.size_flags_vertical = Control.SIZE_EXPAND_FILL
	w.preview_rect.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	w.preview_rect.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	w.preview_rect.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	page.add_child(w.preview_rect)
	w.plan_legend = Kit.row(page, 16)
	w.plan_legend.alignment = BoxContainer.ALIGNMENT_CENTER
	w.preview_note = Kit.text("", page, 15)
	w.preview_note.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	var row := Kit.row(page)
	row.alignment = BoxContainer.ALIGNMENT_CENTER
	Kit.button("🎲 Outro mapa", row, func(): w.roll_seed(); w.edit(WorldEditor.with_seed(w.draft, w.seed_value)))
	w.customize_button = Kit.button("Personalizar mais… (opcional)", row, w.show_customize)
	return page


static func summary(w) -> Control:
	var page := _page(w, "Tudo pronto?", "Confira e crie. O mundo começa a viver assim que nascer.")
	var row := Kit.row(page, 20)
	row.size_flags_vertical = Control.SIZE_EXPAND_FILL
	w.summary_map = TextureRect.new()
	w.summary_map.custom_minimum_size = Vector2(400, 330) # #539: a planta do tamanho do painel (antes 260×200 e meia tela vazia)
	w.summary_map.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	w.summary_map.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	w.summary_map.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	row.add_child(w.summary_map)
	w.summary_label = Kit.text("", row, 19, Color.WHITE)
	w.summary_label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	w.timelines_check = CheckButton.new() # #695
	w.timelines_check.text = "Linhas do tempo: poder voltar ao passado e mudar a história"
	w.timelines_check.tooltip_text = "O mundo guarda os dias vividos e cada volta ao passado abre uma linha nova. Ocupa mais espaço no disco."
	w.timelines_check.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	w.timelines_check.focus_mode = Control.FOCUS_ALL
	w.timelines_check.toggled.connect(func(on: bool): w.timelines = on)
	page.add_child(w.timelines_check)
	w.message_label = Kit.text("", page, 16, Kit.ERROR)
	w.message_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	return page


## Cor de um tipo de local de trabalho na planta e na legenda (a mesma para o mesmo tipo).
static func work_color(type_id: int) -> Color:
	return WORK_COLORS[posmod(type_id, WORK_COLORS.size())]


## Planta do mapa real que o servidor devolveu (`/worlds/preview`: largura, altura, água e vilas) com os locais de trabalho:
## chão liso com borda, a água do mapa em azul, cada vila como um disco dourado e cada local na cor do tipo. #539: um local com
## `Footprint` (o lote que o servidor deu, ver `plan_workplaces`) pinta as células do prédio com contorno escuro (dois vizinhos
## não viram um borrão); sem ele (servidor antigo), o quadrado no ponto pedido. A célula vira um bloco de `scale` pixels, então a
## imagem tem a proporção do mapa e o clique em Personalizar acha a célula pela mesma conta de antes.
static func plan_image(body: Dictionary, workplaces: Array) -> Image:
	var width := maxi(int(body.get("width", 1)), 1)
	var height := maxi(int(body.get("height", 1)), 1)
	var scale := clampi(PLAN_PIXELS / maxi(width, height), 1, 12)
	var image := Image.create(width * scale, height * scale, false, Image.FORMAT_RGB8)
	image.fill(LAND_COLOR)
	for x in image.get_width():
		image.set_pixel(x, 0, EDGE_COLOR)
		image.set_pixel(x, image.get_height() - 1, EDGE_COLOR)
	for y in image.get_height():
		image.set_pixel(0, y, EDGE_COLOR)
		image.set_pixel(image.get_width() - 1, y, EDGE_COLOR)
	for cell in body.get("cells", []):
		if bool(cell.get("hasWater", false)):
			image.fill_rect(Rect2i(int(cell.x) * scale, int(cell.y) * scale, scale, scale), WATER_COLOR)
	var mark := maxi(1, int(round(maxf(width, height) * 0.03))) # meia largura da marca, em células
	# a vila por baixo: a ferraria fica no centro da vila (o motor a põe lá) e precisa aparecer sobre o disco
	for settlement in body.get("settlements", []):
		_disc(image, Vector2i(int(settlement.x), int(settlement.y)), mark + 1, scale, SETTLEMENT_COLOR)
	# o tipo mais comum (as lavouras) vai por baixo: um local raro (a ferraria) ao lado de uma lavoura não some sob ela
	var count := {}
	for workplace in workplaces:
		var type_id := int(workplace.get("LocationTypeId", 0))
		count[type_id] = int(count.get(type_id, 0)) + 1
	var ordered := workplaces.duplicate()
	ordered.sort_custom(func(a, b): return int(count[int(a.get("LocationTypeId", 0))]) > int(count[int(b.get("LocationTypeId", 0))]))
	for workplace in ordered:
		var color := work_color(int(workplace.get("LocationTypeId", 0)))
		var footprint: Array = workplace.get("Footprint", [])
		if footprint.is_empty():
			_square(image, Vector2i(int(workplace.get("X", 0)), int(workplace.get("Y", 0))), mark, scale, color)
		else:
			_building(image, footprint, scale, color)
	return image


## #539: as células de um prédio na cor do tipo, com a borda de fora escurecida (só onde a vizinha não é do mesmo prédio).
static func _building(image: Image, cells: Array, scale: int, color: Color) -> void:
	var inside := {}
	for cell in cells:
		inside[cell] = true
	var edge := color.darkened(0.55)
	var bounds := Rect2i(Vector2i.ZERO, image.get_size())
	var line := maxi(1, scale / 4)
	for cell in cells:
		var origin: Vector2i = cell * scale
		image.fill_rect(Rect2i(origin, Vector2i(scale, scale)).intersection(bounds), color)
		if not inside.has(cell + Vector2i.LEFT):
			image.fill_rect(Rect2i(origin, Vector2i(line, scale)).intersection(bounds), edge)
		if not inside.has(cell + Vector2i.RIGHT):
			image.fill_rect(Rect2i(origin + Vector2i(scale - line, 0), Vector2i(line, scale)).intersection(bounds), edge)
		if not inside.has(cell + Vector2i.UP):
			image.fill_rect(Rect2i(origin, Vector2i(scale, line)).intersection(bounds), edge)
		if not inside.has(cell + Vector2i.DOWN):
			image.fill_rect(Rect2i(origin + Vector2i(0, scale - line), Vector2i(scale, line)).intersection(bounds), edge)


static func _square(image: Image, cell: Vector2i, half: int, scale: int, color: Color) -> void:
	var rect := Rect2i((cell - Vector2i(half, half)) * scale, Vector2i(half * 2 + 1, half * 2 + 1) * scale)
	image.fill_rect(rect.intersection(Rect2i(Vector2i.ZERO, image.get_size())), color)


static func _disc(image: Image, cell: Vector2i, radius: int, scale: int, color: Color) -> void:
	var center := (Vector2(cell) + Vector2(0.5, 0.5)) * scale
	var r := (radius + 0.5) * scale
	for y in range(maxi(0, int(center.y - r)), mini(image.get_height(), int(center.y + r) + 1)):
		for x in range(maxi(0, int(center.x - r)), mini(image.get_width(), int(center.x + r) + 1)):
			if Vector2(x + 0.5, y + 0.5).distance_to(center) <= r:
				image.set_pixel(x, y, color)


## Legenda da planta: a vila e um item por tipo de local de trabalho presente, com o nome que o período dá.
static func fill_legend(w, workplaces: Array, has_water := false) -> void:
	for child in w.plan_legend.get_children():
		w.plan_legend.remove_child(child)
		child.queue_free()
	_legend_item(w.plan_legend, SETTLEMENT_COLOR, "Vila")
	if has_water:
		_legend_item(w.plan_legend, WATER_COLOR, "Água")
	var seen := {}
	for workplace in workplaces:
		var type_id := int(workplace.get("LocationTypeId", 0))
		if seen.has(type_id):
			continue
		seen[type_id] = true
		_legend_item(w.plan_legend, work_color(type_id), w.workplace_name(type_id))


static func _legend_item(parent: Control, color: Color, label: String) -> void:
	var swatch := ColorRect.new()
	swatch.color = color
	swatch.custom_minimum_size = Vector2(16, 16)
	swatch.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	parent.add_child(swatch)
	var text := Kit.text(label, parent, 15, Color.WHITE)
	text.autowrap_mode = TextServer.AUTOWRAP_OFF # sem largura mínima a legenda quebrava letra por letra
