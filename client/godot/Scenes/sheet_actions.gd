extends RefCounted
## #1190: o que dá para fazer com o que está aberto na ficha. A primeira da lista é a ação principal, o botão grande; as outras vão no
## "Mais". Só o que vale agora: sem emprego não há vendas, sem tecnologia não há a janela dela, o morador anônimo só pode ser conhecido.

const Registry := preload("res://Store/entity_registry.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const FOLLOWABLE := [Registry.PERSON, Registry.HOUSEHOLD, Registry.CITY]
const LINE := {"line": true}


## `sheet` = Scenes/inspector.gd com uma entidade aberta. Cada item: ver Scenes/action_menu.gd (`main` = o texto no botão grande).
static func of(sheet) -> Array:
	var out: Array = []
	match String(sheet.current.kind):
		Registry.PERSON:
			out.append_array(_person(sheet, sheet.npc_panel))
		Registry.CITY:
			out.append_array(_city(sheet, sheet.city_panel))
		Registry.BUILDING:
			out.append({"id": "enter", "text": "Entrar", "run": func(): sheet.enter_requested.emit(int(sheet.current.id))})
		Registry.WORKPLACE:
			out.append({"id": "trades", "text": "Vendas", "run": func(): sheet.trades_requested.emit(int(sheet.current.id))})
	if String(sheet.current.kind) in FOLLOWABLE:
		var follow := _follow(sheet)
		if sheet.watching_only.call() and String(sheet.current.kind) == Registry.PERSON and sheet.npc_panel.lod != 2:
			out.push_front(follow) # quem só assiste não encarna: a principal vira seguir
		else:
			out.insert(mini(1, out.size()), follow)
	if String(sheet.current.kind) == Registry.EVENT or sheet.point_of.call(sheet.current) != Vector3.INF:
		out.append({"id": "go", "text": "Ir até lá", "run": func(): sheet.focus_requested.emit(sheet._point(sheet.current))})
	return out


## O "Mais": as outras ações, os vínculos (os mesmos links da ficha, para quem está no teclado ou no controle), voltar e fechar.
static func more(sheet) -> Array:
	var out := of(sheet).slice(1)
	if not out.is_empty():
		out.append(LINE)
	if not sheet.link_refs.is_empty():
		var links: Array = []
		for i in sheet.link_refs.size():
			links.append({"id": "link%d" % i, "text": sheet.link_texts[i], "run": func(): sheet.open_link(i)})
		out.append({"text": "Ver a ficha de", "items": links})
	if not sheet.history.is_empty():
		out.append({"id": "back", "text": "Voltar para %s" % sheet.registry.title_of(sheet.history.back()), "key": PlayPrefs.code("watch_back"), "run": func(): sheet.back()})
	out.append({"id": "close", "text": "Fechar a ficha (Esc)", "run": func(): sheet.close()})
	return out


static func _follow(sheet) -> Dictionary:
	var person: bool = String(sheet.current.kind) == Registry.PERSON
	var entry := {"id": "follow", "text": "Seguir", "run": func(): sheet.follow_requested.emit(sheet.current)}
	if sheet.is_followed.call(sheet.current):
		entry = {"id": "unfollow", "text": "Parar de seguir", "run": func(): sheet.unfollow_requested.emit()}
	if person:
		entry["key"] = PlayPrefs.code("watch_follow")
	return entry


static func _person(sheet, panel) -> Array:
	var id: int = panel.npc_id
	if sheet.text != "":
		return [] # a ficha não pôde ser lida: não há com quem agir
	if panel.lod == 2:
		return [{"id": "materialize", "text": "Ver em detalhe", "run": func(): panel.materialize()}]
	var alone := "Você está só assistindo" if sheet.watching_only.call() else ""
	var out: Array = [
		{"id": "incarnate", "text": "Jogar com esta pessoa", "key": PlayPrefs.code("watch_play"), "off": alone, "run": func(): panel.incarnate_requested.emit(id)},
		{"id": "talk", "text": "Conversar", "key": PlayPrefs.code("watch_talk"), "run": func(): panel.conversation_requested.emit(id)},
		{"id": "brain", "text": "O que pensa", "key": PlayPrefs.code("watch_brain"), "run": func(): panel.brain_requested.emit(id)},
		{"id": "biography", "text": "Biografia", "run": func(): panel.biography_requested.emit(id)}]
	for pair in [["give_power", "Dar poder…", false], ["take_power", "Tirar poder…", true]]: # #1368
		out.append({"id": pair[0], "text": pair[1], "run": func(): sheet.powers_requested.emit(id, sheet.registry.title_of(sheet.current), pair[2])})
	if panel.employer_id >= 0:
		out.append({"id": "trades", "text": "Vendas do local de trabalho", "run": func(): panel.trades_requested.emit(panel.employer_id)})
	if panel.has_technologies:
		out.append({"id": "technologies", "text": "Tecnologias da cultura", "run": func(): panel.technologies_requested.emit(panel.culture_id)})
	return out


static func _city(sheet, panel) -> Array:
	var id := String(sheet.current.id)
	var out: Array = []
	var ended: bool = panel.ended and panel.city_id == id # #125: não há onde entrar nem tesouro; a principal vira a história
	var history := {"id": "history", "text": "História da cidade", "run": func(): panel.history_requested.emit(id)}
	if ended:
		out.append(history)
	elif not sheet.city_is_open.call(id):
		out.append({"id": "enter_city", "text": "Entrar na cidade", "run": func(): sheet.city_enter_requested.emit(id)})
	out.append({"id": "chronicle", "text": "Crônica", "run": func(): panel.chronicle_requested.emit(id)})
	out.append({"id": "beliefs", "text": "O que a cidade acredita", "run": func(): panel.beliefs_requested.emit(id)})
	if ended:
		return out
	out.append(history)
	out.append({"id": "treasury", "text": "Tesouro", "run": func(): panel.treasury_requested.emit(id)})
	if not panel.anonymous_ids.is_empty():
		var count: int = panel.anonymous_ids.size()
		out.append({"id": "anonymous", "text": "Conhecer um dos %d moradores anônimos" % count if count > 1 else "Conhecer o morador anônimo",
			"run": func(): panel.anonymous_requested.emit(int(panel.anonymous_ids[0].value))})
	return out
