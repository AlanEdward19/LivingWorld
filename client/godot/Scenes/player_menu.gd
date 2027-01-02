extends RefCounted
## #1189, #1308: o que quem joga pode pedir além do corpo: `entries` é a lista inteira, só com o que vale agora. As do alto (`ON_TOP`) vão para a
## janela da pessoa; as outras já têm lugar nela (as abas), na roda do E (casa), na câmera ou no menu do Esc. O menu do relógio (clique na
## velocidade) guarda as velocidades do motor, dormir, crescer e parar o pulo. Aberto, conta como janela (#240): o cursor solta e o motor
## segura o mundo de quem joga sozinho.

const ActionMenu := preload("res://Scenes/action_menu.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const TimeRuler := preload("res://Scenes/time_ruler.gd")
const LifeMenu := preload("res://Scenes/life_menu.gd")
const Registry := preload("res://Store/entity_registry.gd")
const LINE := {"line": true}

var app
var popup: PopupMenu = null


func _init(p_app) -> void:
	app = p_app
	app.player_frame.menu_button.pressed.connect(open)
	app.player_frame.person.actions_of = actions
	app.player_frame.speed_button.pressed.connect(open_time)


func is_open() -> bool:
	return popup != null and is_instance_valid(popup) and popup.visible


## #1308: o ☰ abre a janela da pessoa, a mesma do Tab.
func open() -> void:
	if app.player_hud.is_active and (app.player_frame.person.visible or not app.modal.active):
		app.player_hud.toggle_tab()


const ON_TOP := ["phone", "press", "switch", "free_will", "search_memory", "mind", "admin_names", "powers", "time_travel"] ## o que fica no alto da janela, se existe agora


func actions() -> Array:
	var out := entries().filter(func(entry: Dictionary) -> bool: return String(entry.get("id", "")) in ON_TOP)
	out.sort_custom(func(a: Dictionary, b: Dictionary) -> bool: return ON_TOP.find(String(a.id)) < ON_TOP.find(String(b.id)))
	return out


func open_time() -> void:
	_show(app.player_frame.speed_button, time_entries())


func _show(from: Control, list: Array) -> void:
	if is_open():
		popup.hide()
		return
	if not app.player_hud.is_active or app.modal.active:
		return
	var opened := ActionMenu.open(from, list)
	popup = opened
	app.modal.open(self)
	opened.popup_hide.connect(func(): app.modal.close(self))


## Escolhe pelo id, no menu da pessoa ou no do relógio.
func choose(id: String) -> bool:
	return await ActionMenu.choose(entries() + time_entries(), id)


## O item com a tecla da ação das Opções ao lado.
func _item(id: String, text: String, action: String, run: Callable) -> Dictionary:
	return {"id": id, "text": text, "key": PlayPrefs.code(action), "run": run}


func entries() -> Array:
	var hud = app.player_hud
	var frame = app.player_frame
	var out: Array = [
		_item("backpack", "Mochila", "backpack", func(): hud.toggle_inventory()),
		{"id": "life", "text": "Sua vida e propostas%s" % LifeMenu.count_text(hud.proposal_count), "run": func(): hud.open_life()},
		_item("goals", "Minha história", "goals", func(): hud.toggle_goals()),
		_item("career", "Carreira e contas", "career", func(): hud.toggle_career()),
		_item("card", "Ficha completa na tela", "show_all", func(): frame.focus.toggle()).merged({"on": frame.focus.card_open()}),
		{"id": "map", "text": "Mapa", "key": PlayPrefs.code("map"), "run": func(): app.map_window.toggle()},
		{"id": "powers", "text": "Ganhar ou perder um poder…", "run": func(): app.open_powers(hud.npc_id, hud.npc_name)}, # #1368
		LINE]
	if app.get("press_button") != null and app.press_button.press.exists:
		out.push_front(_item("press", "Jornal", "press", func(): app.press_button.press.toggle()))
	if app.phone_button != null and app.phone_button.phone.exists:
		out.push_front(_item("phone", "Celular", "phone", func(): app.phone_button.phone.toggle()))
	if frame.is_inside():
		out.append(_item("buy", "Construir e mobiliar", "buy", func(): hud.buy_requested.emit()))
		out.append(_item("walls", "Mudar as paredes", "walls", func(): hud.walls_cycled.emit()))
	out.append(_item("camera", "Câmera de perto ou de fora", "camera", func(): app.rig.toggle_person()))
	if app.rig.mode == app.rig.THIRD:
		out.append(_item("shoulder", "Trocar o ombro da câmera", "shoulder", func(): app.rig.swap_shoulder()))
	out.append(LINE)
	if hud.free_will != null:
		out.append(_item("free_will", "Cuidar de si sem ordem", "free_will", func(): hud.toggle_free_will()).merged({"on": bool(hud.free_will)}))
	var back: Dictionary = hud.way_back()
	if not back.is_empty(): # #1442
		out.push_front({"id": "way_back", "text": "Voltar como %s" % String(back.name), "run": func(): hud.go_back()})
	var next: Dictionary = hud.next_housemate()
	if not next.is_empty():
		out.append(_item("switch", "Passar a ser %s" % String(next.get("name", "")), "switch_body", func(): hud.switch_body()))
	if hud.mind_access.get("next") != null: # #1462: ainda há o que alcançar
		out.append({"id": "search_memory", "text": "Vasculhar a memória", "run": func(): hud.search_memory()})
	if app.admin_enabled:
		out.append({"id": "admin_names", "text": "Nomes que só o administrador sabe", "on": Registry.admin_names, "run": func(): Registry.admin_names = not Registry.admin_names})
	if hud.can_enter_mind():
		out.append(_item("mind", "Entrar na mente", "mind", func(): hud.mind_requested.emit()))
	if app.multiverse != null and app.multiverse.offered:
		out.append({"id": "time_travel", "text": "Viajar no tempo", "key": PlayPrefs.code("timeline"), "run": func(): app.multiverse.open()})
	out.append({"id": "help", "text": "Ajuda e atalhos", "key": PlayPrefs.code("help"), "run": func(): app.first_steps.toggle_help()})
	out.append({"id": "options", "text": "Opções", "run": func():
		await app.pause_menu.open()
		app.pause_menu.show_options()})
	out.append({"id": "pause", "text": "Pausa e salvar", "run": func(): app.pause_menu.open()})
	out.append(LINE)
	out.append({"id": "leave", "text": "Sair do personagem", "run": func(): hud.logout()})
	return out


## O relógio: as velocidades que o motor declara (0 a 9 seguem valendo) e, para quem pode pular o tempo, dormir e crescer.
func time_entries() -> Array:
	var hud = app.player_hud
	var frame = app.player_frame
	var view: Dictionary = hud.time_view
	var out: Array = frame.speed_entries(true)
	if bool(view.get("skipping", false)):
		out.append(LINE)
		out.append({"id": "wake", "text": "Acordar" if bool(view.get("sleeping", false)) else "Parar de pular o tempo", "run": func(): hud.wake()})
	elif frame.can_skip_time:
		out.append(LINE)
		out.append({"id": "sleep_rest", "text": "Dormir até descansar", "run": func(): hud.sleep(-1)})
		for hour in wake_hours(hud.hours_per_day):
			out.append({"id": "sleep_%d" % hour, "text": "Dormir até as %02d:00" % hour, "run": func(): hud.sleep(hour)})
		var growth: Variant = view.get("growth")
		if growth is Dictionary and bool(growth.get("canGrow", false)):
			for pair in [["birthday", hud.growth_row.birthday_button.text], ["playable", hud.growth_row.playable_button.text]]:
				out.append({"id": "grow_%s" % pair[0], "text": pair[1], "run": func(): hud.grow(pair[0])})
	out.append(LINE)
	out.append({"id": "advance", "text": "Avançar anos, até…", "tip": "Você larga o corpo, que envelhece e vive sozinho", "run": func(): app.advance_window.open()}) # #1466
	return out


## As horas de acordar que o menu oferece: os quartos do dia deste mundo (6, 12 e 18 num dia de 24 h), sem número fixo.
static func wake_hours(hours_per_day: int) -> Array:
	return [hours_per_day / 4, hours_per_day / 2, hours_per_day * 3 / 4].filter(func(h: int) -> bool: return h > 0)
