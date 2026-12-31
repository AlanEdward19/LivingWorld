extends RefCounted
## #689: passos de captura e medida do cosmos (`--steps "cosmos:planeta;shot:..."`). Sem as rotas no servidor, usam o exemplo do contrato.
## `cosmos:<lugar>[,chave=valor…]`; lugares: regiao, planeta, noite, sistema, cinturao, estrela, buraco, aneis, estrelas, galaxia, multiverso,
## cometa, gigante, nave (segue a que estiver a caminho; `anos` = uma de exemplo, a tantos anos de chegar, `luz` = só o que se vê daqui, `naves` = quantas, `painel` = com o de quem administra), casa (volta e fecha), volta (o botão de voltar), roda (`cliques`, `x`, `y`), viagem (sobe tudo e volta, medindo cada quadro). Chaves: ficha=1, yaw e pitch (graus), nivel, hora, nitidez (1 = prende a
## resolução da janela, 0 = deixa a placa decidir).

const Sample := preload("res://Scenes/cosmos/cosmos_sample.gd")
const Voyage := preload("res://Scenes/cosmos/cosmos_voyage.gd")
const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
## `core`: sem nenhum na vizinhança, vale o do centro da galáxia.
const PLACES := {
	"regiao": {"level": 0.28}, "planeta": {"level": 1.0, "hora": 10.0}, "sistema": {"level": 1.95, "yaw": 25.0}, "estrelas": {"level": 2.55, "yaw": -50.0}, "galaxia": {"level": 3.0}, "multiverso": {"level": 4.0},
	"noite": {"level": 0.64, "hora": 20.5}, "estrela": {"level": 1.05, "find": "star"}, "aneis": {"level": 1.05, "find": "rings", "yaw": 35.0, "pitch": 34.0},
	"gigante": {"level": 1.0, "find": "gasGiant", "pitch": 40.0}, "buraco": {"level": 1.0, "system": "blackHole", "core": true, "pitch": 38.0}, "cinturao": {"belt": true, "level": 1.87, "pitch": 6.0, "yaw": 150.0}, "cometa": {"level": 1.3, "find": "comet"},
	"lua": {"level": 1.05, "find": "moon", "yaw": 30.0, "pitch": 10.0}, "rochoso": {"level": 1.0, "find": "rocky", "yaw": 20.0}}
const SETTLE_LIMIT_S := 40.0


static func run(app, arg: String) -> void:
	var place := arg.get_slice(",", 0)
	var extra := {}
	for pair in arg.split(",", false).slice(1):
		extra[pair.get_slice("=", 0)] = float(pair.get_slice("=", 1))
	var gate = app.cosmos
	if place != "casa":
		await gate.open_with_sample()
		var limit := Time.get_ticks_msec() + int(SETTLE_LIMIT_S * 1000.0)
		while gate.active() and not (gate.view.ready_to_show and gate.data.busy == 0) and Time.get_ticks_msec() < limit:
			await app.get_tree().process_frame
	if not gate.active():
		print("cosmos: ", place, " fechado")
		return
	var view = gate.view
	if place == "viagem":
		await _tour(app, view)
		return
	if place == "nave":
		await _craft(app, view, extra)
		return
	if place == "roda": # #1376: `cliques` > 0 afasta; um evento por clique, com o ponteiro em x,y (0..1 da tela), no ritmo da mão
		var screen: Vector2 = app.get_viewport().get_visible_rect().size
		for i in absi(int(extra.get("cliques", 1.0))):
			var event := InputEventMouseButton.new()
			event.button_index = MOUSE_BUTTON_WHEEL_DOWN if extra.cliques > 0.0 else MOUSE_BUTTON_WHEEL_UP
			event.pressed = true
			event.position = screen * Vector2(extra.get("x", 0.5), extra.get("y", 0.5))
			view._unhandled_input(event)
			await app.get_tree().create_timer(0.08).timeout
		await app.get_tree().create_timer(1.5).timeout
		if is_instance_valid(view):
			print("cosmos: roda nivel=%.3f altura=%s foco=%s" % [view.camera.level, view.hud._measure.text, view.model.body_id])
		return
	if place == "volta": # o botão "Voltar para …"; `s` = só tantos segundos do caminho
		view.hud.here_button.pressed.emit()
		if extra.has("s"):
			await app.get_tree().create_timer(extra.s).timeout
			return
	if place == "casa" or place == "volta":
		if place == "casa":
			view.go_home()
		while gate.active():
			await app.get_tree().process_frame
		print("cosmos: casa")
		return
	if not PLACES.has(place):
		push_error("cosmos: lugar desconhecido '%s'" % place)
		return
	if not await go(app, view, PLACES[place].merged(extra, true)):
		return
	if extra.has("ficha") and view.model.at_home():
		view.hud.card.show_for({"kind": "body", "id": view.model.body_id})
	else:
		view.hud.card.hide_card()
	print("cosmos: %s nivel=%.2f altura=%s geometrias=%d draw_calls=%d textura=%.1f MiB erros=%d imagem=%dx%d placa_ms=%.2f" % [place, view.camera.level, view.hud._measure.text, view.draw_count(), view.draw_calls(), view.texture_bytes() / 1048576.0, gate.data.errors.size(), view.port_size().x, view.port_size().y, view.host.gpu_ms(view.port_rid())])


## Leva a câmera direto ao lugar (sem esperar a viagem: a captura é da chegada) e deixa assentar. Falso, com erro, se o lugar não existe
## neste mundo: a câmera não sai de onde está, para ninguém tomar uma captura por outra.
static func go(app, view, look: Dictionary) -> bool:
	var home: Dictionary = view.data.universe
	var system: String = home.system
	var body: String = home.body
	if look.has("system"):
		var found: Array = view.data.neighbours.filter(func(s: Dictionary) -> bool: return s.kind == look.system)
		system = found[0].id if not found.is_empty() else (home.galaxy.core if look.get("core", false) else "")
		if system == "":
			push_error("cosmos: nenhuma estrela do tipo '%s' na vizinhança" % look.system)
			return false
		if (await view.data.system(system)).is_empty():
			push_error("cosmos: o sistema '%s' não veio" % system)
			return false
		body = ""
	elif look.has("find"):
		var near := INF
		for id in view.data.systems[home.system].order:
			var b: Dictionary = view.data.systems[home.system].bodies[id]
			if b.kind == look.find or (look.find == "rings" and not b.rings.is_empty() and b.rings.opacity > 0.5):
				var far := M.length(M.orbit_position(b, view.now_ms))
				if body == home.body or (look.find == "comet" and far < near): # o cometa que interessa é o que está perto da estrela, com cauda
					body = id
					near = far
		if body == home.body:
			push_error("cosmos: nada como '%s' no sistema da casa" % look.find)
			return false
	if look.get("belt", false) and view.data.systems[home.system].belts.is_empty():
		push_error("cosmos: o sistema da casa não tem cinturão")
		return false
	view.model.anchor(home.id, system, body)
	view.camera.route = {}
	view.camera.level = look.get("nivel", look.level)
	view.camera.goal = view.camera.level
	view.camera.user_yaw = deg_to_rad(look.get("yaw", 0.0))
	view.camera.user_pitch = deg_to_rad(look.get("pitch", 0.0))
	view.host.set_hour = look.get("hora", NAN)
	view.sharpness.pinned = look.get("nitidez", view.sharpness.pinned)
	view.camera.rest()
	view.camera.place(view.now_ms, view.host.hour())
	view.camera.yaw_goal = view.camera.user_yaw
	view.camera.pitch_goal = view.camera.user_pitch
	for _i in 12:
		await app.get_tree().process_frame
	return true


## #1181: segue uma nave. Sem nenhuma a caminho, ou com `anos`, usa a do exemplo, com `luz=1` (a olho nu) ou `luz=2` (observatório) como quem joga a vê.
static func _craft(app, view, extra: Dictionary) -> void:
	var data = view.data
	if not extra.has("anos") and not extra.has("luz"):
		await data.load_crafts()
	if data.underway > 0 and not extra.has("anos") and not extra.has("luz"):
		view.hud.oversee(true)
		var limit := Time.get_ticks_msec() + 20000
		while data.overseen.is_empty() and Time.get_ticks_msec() < limit:
			await app.get_tree().process_frame
	if data.crafts.is_empty() or extra.has("anos"):
		var read = Read.new()
		var now: float = view.host.now_ms()
		var years: float = extra.get("anos", 0.02)
		data.lights = Voyage.lights(read, Sample.lights(now, extra.get("luz", 0.0) > 1.5, years))
		data.overseen = Voyage.voyages(read, Sample.fleet(now, int(extra.get("naves", 1.0)), years))
		data.underway = data.overseen.size()
		data.overseeing = not extra.has("luz")
		data._pick_crafts()
	if extra.has("painel"):
		view.hud._offer_orders(true)
		view.hud.oversee(true)
		data.overseeing = true # também sem o token: a lista é a de exemplo
		data._pick_crafts()
	if extra.has("nivel"): # sem seguir nenhuma: o céu cheio, da altura pedida
		view.release_craft() # a de um passo anterior puxava a câmera de volta
		view.hud.card.hide_card()
		await go(app, view, {"level": extra.nivel, "yaw": extra.get("yaw", 0.0), "pitch": extra.get("pitch", 0.0)})
		print("cosmos: naves=%d nivel=%.2f draw_calls=%d" % [data.crafts.size(), view.camera.level, view.draw_calls()])
		return
	view.choose({"kind": "craft", "id": data.crafts[0].id})
	view.camera.yaw_goal = deg_to_rad(extra.get("yaw", 0.0))
	view.camera.pitch_goal = deg_to_rad(extra.get("pitch", 0.0))
	await app.get_tree().create_timer(extra.get("s", 9.0)).timeout
	print("cosmos: nave nivel=%.2f altura=%s geometrias=%d draw_calls=%d erros=%d" % [view.camera.level, view.hud._measure.text, view.draw_count(), view.draw_calls(), data.errors.size()])


## Sobe da casa ao multiverso e volta, com a roda, e imprime o maior salto do quadro e os tempos.
static func _tour(app, view) -> void:
	var worst := 0.0
	var times: Array[float] = []
	var draws := 0
	var calls := 0
	view.camera.goal = 4.0
	for leg in 2:
		var limit := Time.get_ticks_msec() + 30000
		var last: float = view.camera.level
		while is_instance_valid(view) and view.is_processing() and absf(view.camera.goal - view.camera.level) > 0.002 and Time.get_ticks_msec() < limit:
			var before := Time.get_ticks_usec()
			await app.get_tree().process_frame
			if not is_instance_valid(view) or not view.is_processing():
				break
			times.append((Time.get_ticks_usec() - before) / 1000.0)
			worst = maxf(worst, absf(view.camera.level - last))
			last = view.camera.level
			draws = maxi(draws, view.draw_count())
			calls = maxi(calls, view.draw_calls())
		if is_instance_valid(view):
			view.camera.goal = view.camera.low
	times.sort()
	if not times.is_empty():
		print("cosmos: viagem quadros=%d ms_medio=%.2f ms_p95=%.2f ms_pior=%.2f geometrias_max=%d draw_calls_max=%d passo_max=%.4f" % [times.size(), times.reduce(func(a, b): return a + b) / times.size(),
			times[int(times.size() * 0.95)], times[-1], draws, calls, worst])
