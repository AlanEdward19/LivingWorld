extends RefCounted
## #1190: o menu ☰ de quem observa (só do mouse: no teclado, C abre as camadas e Tab a janela do mundo, #1308). Tudo o que era botão solto na barra mora aqui, com o atalho direto
## ao lado, se o jogador pôs um. A lista é montada ao abrir, só com o que vale agora: sem token de admin não há console nem avanço do tempo; sem cidade aberta
## não há "voltar ao mapa".

const ActionMenu := preload("res://Scenes/action_menu.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Grid := preload("res://Scenes/grid.gd")
const Underground := preload("res://Scenes/underground.gd")
const LINE := {"line": true}

var app
var button: Button
var popup: PopupMenu = null


func _init(p_app, p_button: Button) -> void:
	app = p_app
	button = p_button
	button.pressed.connect(open)


func open() -> void:
	_show(entries())


## #1308: as camadas do mapa e o que há embaixo do chão, direto da tecla: abrir e escolher são os dois passos.
func open_layers() -> void:
	_show(layers() + below())


func _show(list: Array) -> void:
	if is_open():
		popup.hide()
		return
	popup = ActionMenu.open(button, list)


func is_open() -> bool:
	return popup != null and is_instance_valid(popup) and popup.visible


func choose(id: String) -> bool:
	return await ActionMenu.choose(entries(), id)


func entries() -> Array:
	var out: Array = []
	if app.stage.active:
		out.append({"id": "leave_building", "text": "Sair do prédio", "run": func(): app.exit_building()})
		out.append({"id": "floor_up", "text": "Andar de cima", "key": PlayPrefs.code("floor_up"), "run": func(): app.stage.set_floor(app.stage.interior_view.current_floor + 1)})
		out.append({"id": "floor_down", "text": "Andar de baixo", "key": PlayPrefs.code("floor_down"), "run": func(): app.stage.set_floor(app.stage.interior_view.current_floor - 1)})
	if app.store.kind == "City":
		out.append({"id": "city", "text": "Ficha da cidade", "run": func(): app._show_city_summary(String(app.store.city.id))})
		if not app.stage.active:
			out.append({"id": "world", "text": "Voltar ao mapa do mundo", "run": func(): app.enter_scope("World", "")})
	if app.cosmos != null and app.cosmos.offered():
		out.append({"id": "space", "text": "Subir ao espaço", "tip": "Do mapa ao planeta, ao sistema e à galáxia (ou afaste a câmera até o fim)", "run": func(): app.cosmos.toggle()})
	if not out.is_empty():
		out.append(LINE)
	out.append({"text": "Camadas do mapa", "items": layers()})
	out.append_array(below())
	out.append({"id": "people", "text": "Lista de pessoas", "key": PlayPrefs.code("watch_people"), "on": app.list_panel.visible, "run": func(): app.toggle_people(true)})
	out.append({"id": "next_event", "text": "Próximo acontecimento", "key": PlayPrefs.code("watch_next"), "run": func(): app.next_event()})
	out.append({"id": "watch", "text": "Assistir aos acontecimentos", "key": PlayPrefs.code("watch_live"), "on": app.director.watching, "run": func(): app.toggle_watch()})
	out.append({"id": "reports", "text": "Histórias que circulam", "key": PlayPrefs.code("watch_reports"), "run": func(): app._toggle_reports()})
	out.append(LINE)
	out.append({"id": "newcomer", "text": "Entrar como pessoa nova", "tip": "Entrar no mundo como alguém da população de uma cidade", "run": func(): app.open_creator()})
	out.append({"id": "spectate", "text": "Só assistir", "on": app.spectating, "tip": "Vê o mundo como ele é, sem encarnar nem criar ninguém", "run": func(): app.set_spectating(not app.spectating)})
	if app.clock_panel.can_control:
		out.append({"text": "Avançar o tempo", "items": [
			{"id": "hour", "text": "Uma hora", "run": func(): app.clock_panel.command("step")},
			{"id": "year", "text": "Um ano", "run": func(): app.clock_panel.command("advance-year")},
			{"id": "advance", "text": "Avançar até…", "tip": "Anos, uma data ou um acontecimento, com resumo no fim", "run": func(): app.advance_window.open()}]}) # #1466
	if app.multiverse != null and app.multiverse.offered and app.clock_panel.can_control: # #1167: sem corpo, só quem administra muda de linha
		out.append({"id": "time_travel", "text": "Linhas do tempo", "key": PlayPrefs.code("timeline"), "run": func(): app.multiverse.visit()})
	out.append(LINE)
	out.append({"id": "sound", "text": "Som", "key": PlayPrefs.code("watch_sound"), "on": not app.ambience.muted, "run": func(): app.ambience.set_muted(not app.ambience.muted)})
	out.append({"id": "help", "text": "Ajuda e atalhos", "key": PlayPrefs.code("help"), "run": func(): app.first_steps.toggle_help()})
	if app.admin_enabled:
		out.append({"id": "console", "text": "Console do mundo", "key": PlayPrefs.code("admin"), "run": func(): app._toggle_admin()})
	out.append({"id": "pause", "text": "Pausa, opções e sair", "run": func(): app.pause_menu.open()})
	return out


## #308: embaixo do chão, só em mundo com relevo (e a gruta, só onde o motor conhece alguma). A mesma entrada fecha a vista aberta.
func below() -> Array:
	var out: Array = []
	if Grid.hilly():
		out.append({"id": "section", "text": "Corte do chão", "key": PlayPrefs.code("watch_section"), "on": app.underground.state == Underground.SECTION, "run": func(): app.underground.toggle_section()})
		if not app.world_view.mines.mouths.is_empty():
			out.append({"id": "cave", "text": "Gruta por dentro", "key": PlayPrefs.code("watch_cave"), "on": app.underground.state == Underground.CAVE, "run": func(): app.underground.explore()})
	return out


## As camadas do mapa num lugar só: o que se liga por cima da cidade, cada uma com a sua marca de ligada.
func layers() -> Array:
	return [
		{"id": "xray", "text": "Ver por dentro (raio-x)", "key": PlayPrefs.code("watch_xray"), "on": app.world_view.buildings.xray, "run": func(): app.reading.toggle_xray()},
		{"id": "plan", "text": "Planta da cidade", "key": PlayPrefs.code("watch_plan"), "on": app.reading.plan_open(), "run": func(): app.reading.toggle_plan()},
		{"id": "heat", "text": "Por onde mais se anda", "key": PlayPrefs.code("watch_heat"), "on": app.world_view.ground.heat, "run": func(): app.reading.toggle_heat()},
		{"id": "labels", "text": "Nomes dos lugares", "on": app.reading.labels_on, "run": func(): app.reading.toggle_labels()},
		{"id": "minimap", "text": "Minimapa", "key": PlayPrefs.code("watch_minimap"), "on": app.minimap_wanted, "run": func(): app.toggle_minimap()}]
