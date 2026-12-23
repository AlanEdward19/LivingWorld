extends RefCounted
## #695: a porta entre o jogo e o multiverso, o único pedaço que existe com a tela fechada (sem nó e sem `_process`). Abre a tela, manda a
## travessia e acompanha; quando se chega, o Boot troca o App pelo do universo novo por baixo da passagem (`app.crossed`).

const Data := preload("res://Scenes/multiverse/multiverse_data.gd")
const TimeScreen := preload("res://Scenes/multiverse/time_screen.gd")
const Passage := preload("res://Scenes/multiverse/passage.gd")
const PortalDoor := preload("res://Scenes/multiverse/portal_door.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Collision := preload("res://Scenes/multiverse/incursion_text.gd")
const CALM_S := 10.0 ## de quanto em quanto se pergunta se outro universo vem vindo
const NEAR_S := 2.0 ## com um a caminho

var app
var data: Data
var screen: TimeScreen = null
var passage: Passage = null
var button: Button = null
var door: PortalDoor = null ## a passagem aberta na rua, à espera de quem ande até ela
var _opening := false
var _paused := false ## o relógio corria e esta tela o parou
var _cancelled := false
var _watch: Timer = null ## só existe se o servidor conhece colisões (#691)
var _seen := {} ## a colisão como foi dita da última vez
var _looking := false


func _init(p_app) -> void:
	app = p_app
	data = Data.new(app.api)


## Pergunta uma vez se este mundo tem linhas do tempo; tendo, a barra ganha o botão e a pausa, a opção.
func offer() -> void:
	if not await data.probe() or not is_instance_valid(app) or button != null or app.world_button == null:
		return
	button = Button.new()
	button.text = "Tempo ⟲"
	button.tooltip_text = "Voltar no tempo e mudar de linha (F6)"
	button.pressed.connect(open)
	app.world_button.add_sibling(button)
	if app.pause_menu != null:
		app.pause_menu.offer_time_travel()
	await data.load_incursions()
	if data.collides and is_instance_valid(app) and (await data.look()).ok and is_instance_valid(app):
		_watch = Timer.new()
		_watch.wait_time = CALM_S
		_watch.timeout.connect(look_out)
		app.add_child(_watch)
		_watch.start()
		_tell_collision(data.collision())


## Outro universo vem vindo, mudou de etapa, ou o mundo aberto já é outro? O fim de um universo troca o mundo no servidor sem pedido daqui.
func look_out() -> void:
	if _looking or _opening or active() or passage != null:
		return
	_looking = true
	var before: Dictionary = data.current()
	await data.load_incursions()
	var heard: bool = (await data.look()).ok
	_looking = false
	if not heard or not is_instance_valid(app) or active() or passage != null:
		return
	if not before.is_empty() and String(data.current().get("id", "")) != String(before.id):
		await _swept(before)
	else:
		_tell_collision(data.collision())


## Diz cada etapa uma vez, e a barra conta os dias.
func _tell_collision(now: Dictionary) -> void:
	var here := String(data.current().get("id", ""))
	if not now.is_empty() and String(now.stage) != String(_seen.get("stage", "")):
		app.toasts.push("%s vem na direção deste mundo. %s" % [_other(now, here), Collision.deadline(now, calendar())])
	elif now.is_empty() and not _seen.is_empty():
		for incursion in data.incursions:
			if incursion.id == _seen.id:
				app.toasts.push(Words.upper(Collision.ended(incursion, _other(incursion, here), here)))
	_seen = now
	button.text = "Tempo ⟲" if now.is_empty() else "Tempo ⟲ · choque: %s" % Collision.days(int(now.daysLeft))
	_watch.wait_time = CALM_S if now.is_empty() else NEAR_S


func _other(incursion: Dictionary, here: String) -> String:
	return Collision.other(incursion, here, data.universes)


## O mundo em que se estava acabou ou foi trocado por outra pessoa: a passagem cobre a troca, e quem joga segue no corpo que o servidor lhe deu.
func _swept(before: Dictionary) -> void:
	var why := "O mundo aberto agora é outro."
	for incursion in data.incursions:
		if incursion.get("endedMs") != null and String(before.id) in incursion.universes:
			why = Words.upper(Collision.ended(incursion, _other(incursion, String(before.id)), String(before.id)))
			break
	shut_door()
	var player: String = app.player_hud.player_id if app.player_hud.is_active else ""
	passage = Passage.new()
	passage.sound.muted = app.ambience.muted
	app.get_parent().add_child(passage)
	await passage.undo("Este mundo se desfaz", false)
	var here: Dictionary = data.current()
	_arrive({"universe": here, "atMs": here.nowMs, "npcId": await data.body_of(player), "detail": why}, {})


func active() -> bool:
	return screen != null


func calendar() -> Dictionary:
	return {"hours": app.day_cycle.hours_per_day, "days": int(app.day_cycle.days_per_month), "months": int(app.day_cycle.months_per_year)}


func toggle() -> void:
	if active():
		close()
	else:
		await open()


func open() -> bool:
	if active() or _opening or passage != null:
		return active()
	_opening = true
	var ready: bool = (data.available or await data.probe()) and await _pause() and await data.load_all()
	_opening = false
	if not is_instance_valid(app) or not app.is_inside_tree():
		return false
	if not ready:
		_resume()
		app.toasts.push("Este mundo não tem linhas do tempo. Dá para ligar isso ao criar um mundo novo." if data.asked and not data.available else "O mundo não respondeu.")
		return false
	if app.rig.cursor_captured:
		app.rig.set_cursor_captured(false)
	screen = TimeScreen.new()
	screen.data = data
	screen.calendar = calendar()
	screen.creator = app.clock_panel.can_control
	if app.player_hud.is_active:
		screen.player_id = app.player_hud.player_id
		screen.traveler = app.player_hud.npc_name
	screen.closed.connect(close)
	screen.travel_asked.connect(travel)
	app._ui.add_child(screen)
	app.modal.watch(screen) # jogando, o motor segura o tempo como em qualquer janela
	return true


func close() -> void:
	if screen == null:
		return
	var old := screen
	screen = null
	old.queue_free()
	_resume()


## Quem só assiste e manda no relógio para o tempo enquanto escolhe (jogando, quem segura é o popup).
func _pause() -> bool:
	var clock = app.clock_panel
	if not app.player_hud.is_active and clock.can_control and clock.status.has("isPaused") and not bool(clock.status.isPaused):
		_paused = true
		await clock.command("pause")
	return true


func _resume() -> void:
	if _paused:
		_paused = false
		app.clock_panel.command("resume")


func travel(trip: Dictionary) -> void:
	if passage != null:
		return
	if bool(trip.get("onFoot", false)):
		_open_door(trip)
		return
	shut_door()
	var player: String = app.player_hud.player_id if app.player_hud.is_active else ""
	close()
	_cancelled = false
	passage = Passage.new()
	passage.sound.muted = app.ambience.muted
	passage.cancel_asked.connect(func(): _cancelled = true)
	app.get_parent().add_child(passage)
	await passage.undo(String(trip.title), trip.kind == "jump")
	var before := String(data.current().get("id", ""))
	var jump: bool = trip.kind == "jump"
	var response := await _send(data.jump.bind(int(trip.atMs), player, bool(trip.asPlayer), String(trip.get("name", ""))) if jump else data.enter.bind(String(trip.universeId), player, bool(trip.asPlayer)), before)
	var end: Dictionary = response.body if response.ok else {}
	if not response.ok:
		if response.status != 0:
			await _stay(response.error)
			return
		end = await _find(trip, before, player) # a resposta se perdeu; a travessia, talvez não
	if not jump:
		end = await _follow(end, trip, before, player)
	if (end.get("universe") == null) if trip.kind == "jump" else not bool(end.get("entered", false)):
		await _stay(_why(end))
		return
	_arrive(end, trip)


## Abre a passagem na rua; quem conduz o corpo atravessa andando. O preço e a rolagem são do passo para dentro, não de abrir.
func _open_door(trip: Dictionary) -> void:
	close()
	shut_door()
	door = PortalDoor.new()
	app.add_child(door)
	if not door.open(app):
		shut_door()
		app.toasts.push("Não há espaço à sua volta para abrir a passagem. Saia para um lugar aberto.")
		return
	door.entered.connect(func(): travel(trip.merged({"onFoot": false}, true)))
	door.faded.connect(func():
		door = null
		app.toasts.push("A passagem se fechou atrás de você."))
	app.toasts.push("A passagem se abriu. Ande até ela para atravessar; ela se fecha se você se afastar.")


func shut_door() -> void:
	if door != null:
		door.shut()
		door = null


## Acompanha a simulação do tempo que faltava até chegar, desistir ou dar errado.
func _follow(job: Dictionary, trip: Dictionary, before: String, player: String) -> Dictionary:
	var sent := false
	while not bool(job.get("done", true)):
		passage.show_progress(float(job.progress), "O mundo vive o tempo\nem que você esteve fora:\n%s · %d%%" % [Words.date(int(job.atMs), calendar()), int(float(job.progress) * 100.0)], not sent)
		if _cancelled and not sent:
			sent = true
			data.cancel(String(job.jobId), player) # sem esperar: quem diz se o servidor ainda está lá é a pergunta seguinte, que tem limite
		await app.get_tree().create_timer(Data.POLL_S).timeout
		var next := await _ask(data.job.bind(String(job.jobId)))
		if next.ok:
			job = next.body
		elif next.status == 0:
			job = await _find(trip, before, player)
		else:
			return {"failed": true, "error": "o servidor parou de dizer como vai a travessia"}
	return job


var mute_s := 10.0 ## sem ouvir o servidor por este tempo, a passagem devolve o jogo
var ask_s := 5.0 ## uma pergunta curta sem resposta por este tempo conta como silêncio
var patience_s := 20.0 ## um pedido de travessia demora; passado isto, confere se o servidor ainda está lá


## Faz o pedido e espera a resposta, no máximo `limit_s` (0 = sem limite). Silêncio = situação 0.
func _ask(request: Callable, limit_s := ask_s) -> Dictionary:
	var got: Array = []
	_collect(request, got)
	var until := Time.get_ticks_msec() + int(limit_s * 1000.0)
	while got.is_empty() and Time.get_ticks_msec() < until:
		await app.get_tree().process_frame
	return got[0] if not got.is_empty() else {"ok": false, "status": 0, "body": null, "error": ""}


func _collect(request: Callable, got: Array) -> void:
	got.append(await request.call())


## O pedido que atravessa: demora o que precisar enquanto o servidor responder e o mundo aberto ainda for `before`.
func _send(request: Callable, before: String) -> Dictionary:
	var got: Array = []
	_collect(request, got)
	while got.is_empty():
		var until := Time.get_ticks_msec() + int(patience_s * 1000.0)
		while got.is_empty() and Time.get_ticks_msec() < until:
			await app.get_tree().process_frame
		if got.is_empty() and ((await _ask(data.look)).status == 0 or String(data.current().get("id", "")) != before):
			return {"ok": false, "status": 0, "body": null, "error": ""}
	return got[0]


## A conversa caiu no meio: procura onde o servidor deixou o jogador. Devolve a chegada, o andamento a seguir ou, depois de `mute_s`, o silêncio.
func _find(trip: Dictionary, before: String, player: String) -> Dictionary:
	var until := Time.get_ticks_msec() + int(mute_s * 1000.0)
	var heard := false
	while Time.get_ticks_msec() < until:
		passage.wait("O mundo não responde.\nTentando de novo…")
		if (await _ask(data.look)).ok:
			heard = true
			var here: Dictionary = data.current()
			if before != "" and String(here.get("id", "")) != before:
				return {"done": true, "entered": true, "universe": here, "atMs": here.nowMs, "npcId": await data.body_of(player)}
			var job := await _ask(data.job.bind("current"))
			if trip.kind == "enter" and job.ok and String(job.body.universeId) == String(trip.universeId):
				return job.body
		await app.get_tree().create_timer(Data.POLL_S).timeout
	return {"done": true, "entered": false, "mute": not heard, "lost": true}


static func _why(end: Dictionary) -> String:
	if bool(end.get("lost", false)):
		return "O mundo parou de responder, e a passagem se fechou." if bool(end.mute) else "A passagem se fechou antes de abrir. Você ficou onde estava."
	if String(end.get("stage", "")) == "cancelled":
		return "Você desistiu e ficou. O que o outro mundo já viveu fica guardado."
	if bool(end.get("failed", false)):
		push_warning("travessia: %s" % end.get("error", ""))
		return "Algo deu errado no caminho. Você ficou onde estava, e nada se perdeu."
	for key in ["detail", "error"]:
		if end.get(key) != null and String(end[key]) != "":
			return Data.refusal({"status": 409, "body": {"error": end[key]}})
	return "A passagem não se abriu."


## Não foi: o mundo de antes se refaz, com o motivo.
func _stay(why: String) -> void:
	app.toasts.push(why)
	var old := passage
	passage = null
	await old.remake()


## Para onde a câmera olhava (a cidade vazia é o mapa inteiro).
func _view() -> Dictionary:
	return {"city": String(app.store.city.get("id", "")) if app.store.kind == "City" else "", "target": app.rig.target, "yaw": app.rig.yaw, "zoom": app.rig.zoom_size}


func _arrive(end: Dictionary, trip: Dictionary) -> void:
	app.stream.close() # o mundo aberto no servidor já é outro: o que vier não é deste
	app.interior_stream.close()
	var where: String = String(end.universe.name) if end.get("universe") != null else String(data.universe(String(trip.get("universeId", ""))).get("name", ""))
	var text := "Você está em %s, %s." % [where, Words.date(int(end.atMs), calendar())]
	if end.get("detail") != null and String(end.detail) != "":
		text += " " + String(end.detail)
	if bool(end.get("partial", false)):
		text += " Este mundo ainda não alcançou o seu: volte quando quiser que ele viva o resto."
	passage.arrive(where)
	var old := passage
	passage = null
	app.crossed.emit({"npcId": int(end.npcId) if end.get("npcId") != null else -1, "text": text, "passage": old, "view": _view()})
