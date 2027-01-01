extends RefCounted
## #695: a porta entre o jogo e o multiverso, o único pedaço que existe com a tela fechada (sem nó e sem `_process`). Abre a tela, manda a
## travessia e acompanha; quando se chega, o Boot troca o App pelo do universo novo por baixo da passagem (`app.crossed`).
## #1167: quem administra o mundo escolhe na tela inteira (`open`). Quem joga só vai pelo meio que tem: a régua dele (`open_means`), a passagem
## aberta enquanto se concentra (`begin`) e, da tela, o diário do que sabe (`open_diary`).
## #1453: de quem joga, um aviso por vez (`_say`); o portal que ele abre é do mundo (`portals`), e só atravessá-lo leva; a travessia é o mundo a correr em volta
## do corpo (`_leave_world`), e a chegada, uma linha que some (`greet`).

const Grid := preload("res://Scenes/grid.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Data := preload("res://Scenes/multiverse/multiverse_data.gd")
const TimeScreen := preload("res://Scenes/multiverse/time_screen.gd")
const Passage := preload("res://Scenes/multiverse/passage.gd")
const PortalDoor := preload("res://Scenes/multiverse/portal_door.gd")
const MeansScreen := preload("res://Scenes/multiverse/means_screen.gd")
const DiaryScreen := preload("res://Scenes/multiverse/diary_screen.gd")
const CrossingStage := preload("res://Scenes/multiverse/crossing_stage.gd")
const PassageWatch := preload("res://Scenes/multiverse/passage_watch.gd")
const PortalsOpen := preload("res://Scenes/multiverse/portals_open.gd")
const PORTAL_OPENED := 275 ## `WorldEventKind.PortalOpened`: idem
const PASSAGE_STAGE := 189 ## `WorldEventKind.PassageStage`: o contrato manda o número (conferido por teste)
const DATE_POLL_S := 2.0 ## só enquanto ele não sabe que dia é
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Collision := preload("res://Scenes/multiverse/incursion_text.gd")
const WorldRewind := preload("res://Scenes/multiverse/world_rewind.gd")
const ArrivalLine := preload("res://Scenes/multiverse/arrival_line.gd")
const GUIDE := "tela:viagem" ## a explicação da primeira vez, lida uma vez só

var app
var data: Data
var screen: TimeScreen = null
var passage: Passage = null
var diary: DiaryScreen = null
var stage: CrossingStage = null ## a passagem que se abre no corpo, ou a tontura da chegada
var watch: PassageWatch = null ## a passagem de outra pessoa, por perto
var portals: PortalsOpen = null ## os portais abertos que o corpo vê
var _trip := {} ## o destino do portal que ele abriu e ainda não atravessou
var _watching := false
var _dated := -1 ## de quem é `app.date_known` (−1 = de quem se conduz)
var _speed := 0 ## a velocidade do tempo de antes da passagem: o motor a baixa a 1×, e ela volta no fim
var offered := false ## este mundo tem linhas do tempo: o menu ☰ (#1190) e a pausa ganham a opção
var door: PortalDoor = null ## a passagem aberta na rua, à espera de quem ande até ela
var rewind: WorldRewind = null ## o mundo daqui a correr para trás, enquanto se sai dele
var _said := "" ## o último aviso desta porta: o seguinte o substitui
var _opening := false
var _paused := false ## o relógio corria e esta tela o parou
var _cancelled := false
var _seen := {} ## a colisão como foi dita da última vez
var _here := "" ## o universo em que se estava na última leitura do céu


func _init(p_app) -> void:
	app = p_app
	data = Data.new(app.api)


## Pergunta uma vez se este mundo tem linhas do tempo; tendo, o menu ☰ e a pausa ganham a opção.
func offer() -> void:
	if not await data.probe() or not is_instance_valid(app) or offered:
		return
	offered = true
	app.admin_window.offer_lines(open)
	if app.pause_menu != null:
		app.pause_menu.offer_time_travel()
	watch_date()


## O céu leu as colisões (#912): só há pedido com uma à vista. Outro universo vem vindo, mudou de etapa, ou o mundo aberto já é outro? O fim de um
## universo troca o mundo no servidor sem pedido daqui.
func hear_sky(list: Array, universes: Array) -> void:
	if busy() or _still or universes.is_empty(): # `_still`: este mundo já se desfez, e o próximo App é quem ouve
		return
	data.incursions = list
	data.collides = true
	data.universes = universes
	var here := String(data.current().get("id", ""))
	var before := _here
	_here = here
	if before != "" and here != before:
		await _swept(before)
	else:
		_tell_collision(data.collision())


## Diz cada etapa uma vez. Quem conduz alguém só ouve o que se vê no céu: o nome do outro mundo e o prazo são de quem administra, com a contagem numa faixa sob a barra.
func _tell_collision(now: Dictionary) -> void:
	if not now.is_empty() and String(now.stage) != String(_seen.get("stage", "")):
		var stage_said: String = "%s." % now.get("stageName", "") if app.player_hud.is_active else Collision.deadline(now, calendar())
		app.toasts.push("%s vem na direção deste mundo. %s" % [Words.upper(_other(now, _here)), stage_said])
	elif now.is_empty() and not _seen.is_empty():
		for incursion in data.incursions:
			if incursion.id == _seen.id and incursion.get("endedMs") != null:
				app.toasts.push(Words.upper(Collision.ended(incursion, _other(incursion, _here), _here)))
	_seen = now
	app.clash_banner.visible = not now.is_empty() and not app.player_hud.is_active
	if app.clash_banner.visible:
		app.clash_banner.text = "%s vem vindo · choque: %s (%s)" % [Words.upper(_other(now, _here)), Collision.days(int(now.get("daysLeft", 0))), PlayPrefs.label("watch_window")]


func _other(incursion: Dictionary, here: String) -> String:
	return "o outro universo" if app.player_hud.is_active else Collision.other(incursion, here, data.universes)


## O mundo em que se estava acabou ou foi trocado por outra pessoa: a passagem cobre a troca, e quem joga segue no corpo que o servidor lhe deu.
func _swept(before: String) -> void:
	var why := "O mundo aberto agora é outro."
	for incursion in data.incursions:
		if incursion.get("endedMs") != null and before in incursion.universes:
			why = Words.upper(Collision.ended(incursion, _other(incursion, before), before))
			break
	app.clash_banner.visible = false
	shut_door()
	var player: String = app.player_hud.player_id if app.player_hud.is_active else ""
	_cover_up()
	_leave_world(1.0, {})
	var here: Dictionary = data.current()
	_arrive({"universe": here, "atMs": here.nowMs, "npcId": await data.body_of(player), "detail": why}, {})


## Um aviso por vez: o novo toma o lugar do anterior.
func _say(text: String) -> void:
	if _said != "":
		app.toasts.dismiss(_said)
	_said = text
	app.toasts.push(text)


## O que a tecla, o menu ☰ e a pausa abrem. Quem conduz alguém com um poder que viaja escolhe o destino (ir continua a ser do corpo, no mundo); sem
## meio nenhum, lê o diário, que não leva a lugar nenhum.
func visit() -> bool:
	if app.player_hud.is_active:
		var means := own_power()
		return await open_means(means) if not means.is_empty() else await open_diary()
	if app.clock_panel.can_control:
		return await open()
	app.toasts.push("Só quem criou o mundo muda de linha sem entrar em alguém." if data.available or await data.probe() else NO_LINES)
	return false


## O primeiro poder do corpo que leva a outro tempo ({} = nenhum), na forma que `open_means` pede.
func own_power() -> Dictionary:
	var play = app.player_hud.power_play
	for power in play.view.powers if play != null else []:
		if power.jump or power.cross:
			return {"id": power.id, "name": power.name, "jump": power.jump, "cross": power.cross}
	return {}


## Há janela ou passagem à vista?
func active() -> bool:
	return screen != null or diary != null


func busy() -> bool:
	return active() or _opening or passage != null or stage != null


## O corpo está preso à passagem? (desistiu: já não está)
func holds_body() -> bool:
	return passage != null or stage != null and not stage.gone and not stage.arriving


const NO_LINES := "Este mundo não tem linhas do tempo. Dá para ligar isso ao criar um mundo novo."


func calendar() -> Dictionary:
	return {"hours": app.day_cycle.hours_per_day, "days": int(app.day_cycle.days_per_month), "months": int(app.day_cycle.months_per_year)}


func toggle() -> void:
	if active():
		close()
	else:
		await open()


func open() -> bool:
	if busy():
		return active()
	_opening = true
	var ready: bool = (data.available or await data.probe()) and await _pause() and await data.load_all()
	_opening = false
	if not is_instance_valid(app) or not app.is_inside_tree():
		return false
	if not ready:
		_resume()
		app.toasts.push(NO_LINES if data.asked and not data.available else "O mundo não respondeu.")
		return false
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


## #1167: as linhas que o personagem conhece e o que lembra delas.
func open_diary() -> bool:
	if busy():
		return active()
	_opening = true
	var answer: Dictionary = await data.known(app.player_hud.player_id)
	var way := await _way_home() if answer.ok else ""
	_opening = false
	if not is_instance_valid(app) or not app.is_inside_tree() or not app.player_hud.is_active:
		return false
	if not answer.ok:
		app.toasts.push(NO_LINES if answer.status in [404, 409] else "O mundo não respondeu.")
		return false
	diary = DiaryScreen.new()
	diary.known = answer.body
	diary.way = way
	diary.calendar = calendar()
	diary.traveler = app.player_hud.npc_name
	diary.closed.connect(close)
	_show_screen(diary)
	return true


## #1463: como volta para casa quem não tem mais com que ("" = tem, ou está em casa).
func _way_home() -> String:
	var heard: Dictionary = await data.crossing(app.player_hud.player_id)
	var me = app.player_actor()
	if not heard.ok or not heard.body.get("wayHome") is Dictionary or me == null:
		return ""
	var mark: Dictionary = heard.body.wayHome
	return Words.way_home(Vector2i((Vector2(me.position.x, me.position.z) / Grid.CELL).floor()), Vector2i(int(mark.x), int(mark.y)), Grid.cell_meters, int(mark.fromMs) - int(heard.body.atMs), calendar())


## #1167: concentrou-se num meio {id, name, jump, cross}: a régua com o que ele alcança.
func open_means(means: Dictionary) -> bool:
	if busy() or not app.player_hud.is_active:
		return false
	_opening = true
	var player: String = app.player_hud.player_id
	var ready: bool = (data.available or await data.probe()) and await data.load_all(player)
	var answer: Dictionary = await data.known(player) if ready else {"ok": false}
	_opening = false
	if not is_instance_valid(app) or not app.is_inside_tree() or not app.player_hud.is_active:
		return false
	if not answer.ok:
		_say("Neste mundo não dá para viajar no tempo." if data.asked and not data.available else "O mundo não respondeu. Tente de novo.")
		return false
	var made := MeansScreen.new()
	made.data = data
	made.calendar = calendar()
	made.player_id = player
	made.traveler = app.player_hud.npc_name
	made.means = means
	made.places = answer.body
	made.dated = app.date_known
	made.npc_id = app.player_hud.npc_id
	made.guide = app.settings != null and not app.settings.has_seen_guide(GUIDE)
	made.guide_read.connect(_guide_read)
	made.closed.connect(close)
	made.began.connect(begin)
	screen = made
	_show_screen(made)
	CrossingStage.foretell(app)
	return true


func _show_screen(control: Control) -> void:
	if is_instance_valid(_line_shown): # a linha da chegada não fica por cima da janela
		_line_shown.queue_free()
	app._ui.add_child(control)
	app.modal.watch(control) # jogando, o motor segura o tempo como em qualquer janela


func _guide_read() -> void:
	app.settings.mark_guide_seen(GUIDE)
	if app.settings.has_method("save"):
		app.settings.save()


## #1167: escolheu ir. O corpo se prepara no mundo, e o motor conta as etapas.
func begin(trip: Dictionary) -> void:
	if passage != null or stage != null:
		return
	var player: String = app.player_hud.player_id
	var before := String(data.current().get("id", ""))
	_speed = 0 if app.player_hud.skipping_time() else app.player_hud.speed_now()
	close()
	var mine := CrossingStage.new()
	stage = mine
	mine.setup(app, data, player)
	app.add_child(mine)
	mine.over.connect(_let_down)
	mine.opened.connect(func(body: Dictionary):
		_trip = trip
		_let_down("")
		hear_portals(body))
	mine.cover_wanted.connect(_carry.bind(trip, before, player))
	mine.prepare(trip.passage)
	var power := String(trip.powerId)
	var price: Variant = trip.passage.get("price") if trip.get("passage") is Dictionary else null
	var seen: Variant = price.get("deathPercent") if price is Dictionary else null
	var actor = app.player_actor()
	var back := 1.0 # a quantas células do corpo está a câmera: uma quina no meio tapa o que ele vê
	if actor != null and app.rig.camera.is_inside_tree():
		var gap: Vector3 = app.rig.camera.global_position - actor.global_position
		back = maxf(Vector2(gap.x, gap.z).length() / Grid.CELL, 0.5)
	var look := PortalsOpen.facing(app.rig.view_yaw, back)
	var request: Callable = data.jump.bind(int(trip.atMs), player, true, "", power, seen, look) if trip.kind == "jump" else data.enter.bind(String(trip.universeId), player, true, power, seen, look)
	var response: Dictionary = await request.call()
	if not is_instance_valid(mine) or stage != mine:
		return
	if response.ok and String(response.body.get("outcome", "")) != "preparing":
		_let_down(_why(response.body)) # o próprio poder falhou antes de a passagem começar
	elif response.ok or response.status == 0 or response.status >= 500: # sem resposta, ou com um tropeço, a pergunta seguinte diz se começou
		mine.accepted()
	else:
		_let_down(response.error)


func _let_down(why: String) -> void:
	var old := stage
	stage = null
	if old != null:
		old.queue_free()
	if not is_instance_valid(_line_shown):
		app.toasts.held = false
	if why != "":
		_say(why)
	if passage == null and _trip.is_empty(): # com o portal à espera, o tempo não dispara
		_speed_up()


## Os portais à vista de quem joga, como o motor os conta. O nó só existe enquanto há algum.
func hear_portals(body: Dictionary) -> void:
	if portals != null and (portals.player != app.player_hud.player_id or portals.open.is_empty() and (body.get("portals", []) as Array).is_empty()):
		portals.queue_free()
		portals = null
	if passage != null or not app.player_hud.is_active or portals == null and (body.get("portals", []) as Array).is_empty():
		return
	if portals == null:
		portals = PortalsOpen.new()
		portals.setup(app, data, app.player_hud.player_id)
		app.add_child(portals)
		portals.crossed.connect(_through)
		portals.closed_unused.connect(func():
			_trip = {}
			_say("O portal se fechou e você não passou. O que pagou se perdeu.")
			_speed_up())
	portals.hear(body)
	for view in body.get("portals", []):
		if bool(view.mine) and not bool(view.used) and int(view.number) != _told_portal:
			_told_portal = int(view.number)
			if bool(body.get("slowed", false)):
				_say("O tempo voltou ao normal: atravesse o portal antes que ele se feche.")


var _told_portal := -1 ## o último portal seu de que se avisou


## O corpo passou por um portal: o que ele mesmo abriu leva aonde escolheu; qualquer outro, aonde o motor disser.
func _through(portal: Dictionary) -> void:
	var trip := _trip
	var before: String = portals.universe # o de onde saiu: a resposta que trouxe a notícia já pode ser do outro
	_trip = {}
	portals.queue_free() # o que sobrar aberto, ou o próximo, é outro nó que mostra
	portals = null
	if trip.is_empty() or bool(portal.get("used", false)):
		trip = {"kind": "jump" if portal.get("toMs") != null else "enter", "asPlayer": true, "meansName": "o mesmo poder"}
	_carry(trip, before, app.player_hud.player_id)


## A passagem acabou: o tempo volta a correr como quem joga tinha escolhido.
func _speed_up() -> void:
	if not is_instance_valid(app) or not app.is_inside_tree():
		return
	var speed := _speed
	_speed = 0
	var hud = app.player_hud
	if speed <= 1 or not hud.is_active:
		return
	var response: Dictionary = await hud.api.player_speed(hud.player_id, speed)
	if response.ok and response.body is Dictionary and is_instance_valid(app) and hud.is_active:
		hud.apply_time(response.body)
		hud.speed_changed.emit(speed)
		app.toasts.push("O tempo volta a correr a %d×." % speed)


## Já não há volta: o mundo se desfaz enquanto o motor leva o corpo.
func _carry(trip: Dictionary, before: String, player: String) -> void:
	if passage != null:
		return
	_cover_up()
	_leave_world(-1.0 if trip.kind == "jump" else 1.0, trip)
	_let_down("")
	var end := await _await_other_side(before, player)
	if end.is_empty() or not bool(end.get("entered", false)):
		await _stay(_why(end))
		return
	if not trip.has("universeId") and not trip.has("home"):
		trip.home = trip.kind != "jump" and end.universe.get("parentId") == null
	_arrive(end, trip)


func _cover_up() -> void:
	_cancelled = false
	passage = Passage.new()
	_worried = false
	passage.sound.muted = app.ambience.muted
	passage.cancel_asked.connect(func(): _cancelled = true)
	app.get_parent().add_child(passage)


## #1453: sai deste mundo: ele corre para trás (ou para a frente) em volta de quem viaja até o de lá estar pronto (`two_worlds.gd`) ou a viagem falhar.
func _leave_world(way: float, trip: Dictionary) -> void:
	_still = true
	passage.calm = app.settings != null and app.settings.reduce_flash
	app._ui.visible = false
	rewind = WorldRewind.new()
	rewind.setup(app, way, Passage.FILM_S, trip.get("unbuilt", []))
	app.add_child(rewind)
	passage.film(way < 0.0)


## Espera o motor pôr o corpo do outro lado; mostra o andamento quando o mundo de lá ainda tem tempo a viver.
func _await_other_side(before: String, player: String) -> Dictionary:
	var until := Time.get_ticks_msec() + int(mute_s * 1000.0)
	var sent := false
	var bodiless := false
	var answered := Time.get_ticks_msec()
	while Time.get_ticks_msec() < until:
		var heard := await _ask(data.crossing.bind(player))
		if heard.ok or heard.status == 404: # na troca de mundo o corpo some um instante: é resposta
			answered = Time.get_ticks_msec()
			_worry(false)
		if heard.ok:
			until = Time.get_ticks_msec() + int(mute_s * 1000.0)
			if String(heard.body.universeId) != before:
				await _ask(data.look)
				return {"done": true, "entered": true, "landed": true, "universe": data.current(), "atMs": int(heard.body.atMs), "npcId": int(heard.body.npcId), "dateKnown": bool(heard.body.dateKnown)}
			var job := await _ask(data.job.bind("current"))
			if not bool(heard.body.leaving) and heard.body.get("mine") == null:
				return job.body if job.ok and bool(job.body.done) and not bool(job.body.entered) else {"done": true, "entered": false, "mute": false, "lost": true}
			if job.ok and not bool(job.body.done):
				_show_job(job.body, not sent, false) # a data de lá ele descobre lá
				if _cancelled and not sent:
					sent = true
					data.cancel(String(job.body.jobId), player)
		elif heard.status == 404 and bodiless: # duas vezes seguidas: não é a troca de mundo, é o corpo que se foi
			var why := await _ask(data.job.bind("current")) # morreu ao partir: o motor diz do quê
			if why.ok and String(why.body.stage) == "refused" and why.body.get("npcId") != null and int(why.body.npcId) == app.player_hud.npc_id and String(why.body.error) != "":
				return why.body
			return {"done": true, "entered": false, "error": CrossingStage.LOST}
		elif Time.get_ticks_msec() - answered > int(quiet_s * 1000.0):
			_worry(true)
		bodiless = heard.status == 404
		await app.get_tree().create_timer(Data.POLL_S).timeout
	return {"done": true, "entered": false, "mute": true, "lost": true}


## #1167: o App nasceu do outro lado: o corpo cai e se levanta quando o lugar aparece.
func land(speed := 0) -> void:
	_speed = speed
	app.popup_hold.set_reason("arrival", false)
	data.available = true
	watch_date()
	if not app.player_hud.is_active or stage != null:
		return
	app.toasts.held = true
	stage = CrossingStage.new()
	stage.setup(app, data, app.player_hud.player_id)
	app.add_child(stage)
	stage.over.connect(_let_down)
	stage.told.connect(hear_portals)
	stage.arrive()


var _line_shown: Node


## #1453: a chegada dita por cima do lugar, sem janela. Quem só assiste lê o aviso de sempre.
func greet(arrival: Dictionary) -> void:
	var line: Dictionary = arrival.get("line", {})
	if line.is_empty() or not app.player_hud.is_active:
		app.toasts.held = false
		app.toasts.push(String(arrival.text))
		return
	app.toasts.held = true
	_line_shown = ArrivalLine.new(line.title, line.change, line.back)
	_line_shown.tree_exited.connect(func(): if is_instance_valid(app) and app.toasts != null: app.toasts.held = false)
	app.add_child(_line_shown)


## #1167: ele sabe que dia é? Pergunta de novo, de tempos em tempos, só enquanto não sabe. Na volta ao jogo, a passagem que ninguém mais segura se fecha.
func watch_date() -> void:
	if _watching or not data.available:
		return
	_watching = true
	while is_instance_valid(app) and app.is_inside_tree() and app.player_hud.is_active:
		var who: int = app.player_hud.npc_id
		var heard: Dictionary = await data.crossing(app.player_hud.player_id)
		if not is_instance_valid(app) or not app.is_inside_tree():
			return
		if not app.player_hud.is_active or app.player_hud.npc_id != who: # largou ou trocou de corpo enquanto se perguntava
			continue
		if heard.ok:
			if heard.body.get("mine") is Dictionary and String(heard.body.mine.step) != "arrive" and not busy():
				await _pick_up()
			hear_portals(heard.body)
			var found: bool = bool(heard.body.dateKnown) and not app.date_known and _dated in [-1, who]
			_dated = who
			app.set_date_known(bool(heard.body.dateKnown))
			if found:
				_say("Agora você sabe que dia é: %s." % Words.date(int(heard.body.atMs), calendar()))
			if app.date_known:
				break
		await app.get_tree().create_timer(DATE_POLL_S).timeout
		if not is_instance_valid(app):
			return
	_watching = false
	_dated = -1


## #1167: alguém começou uma etapa de passagem. Quem joga olha em volta; o motor diz se ele percebe.
func note(event: Dictionary) -> void:
	if int(event.kind) == PORTAL_OPENED and app.player_hud.is_active and not busy():
		var heard: Dictionary = await data.crossing(app.player_hud.player_id)
		if is_instance_valid(app) and app.is_inside_tree() and heard.ok:
			hear_portals(heard.body)
		return
	if int(event.kind) != PASSAGE_STAGE or not app.player_hud.is_active or int(event.involved.get("subjectId", -1)) == app.player_hud.npc_id:
		return
	if watch != null:
		watch.wake()
		return
	watch = PassageWatch.new()
	watch.setup(app, data, app.player_hud.player_id)
	watch.over.connect(func():
		watch.queue_free()
		watch = null)
	app.add_child(watch)


## Quem saiu do jogo no meio de uma passagem volta sem a segurar.
func _pick_up() -> void:
	var player: String = app.player_hud.player_id
	var answer: Dictionary = await data.give_up(player)
	if answer.status == 200 and answer.body is Dictionary and answer.body.get("last") is Dictionary:
		_say(Words.ended(answer.body.last))
	elif answer.status == 409 and (await data.look()).ok:
		_carry({"kind": "jump", "asPlayer": true}, String(data.current().get("id", "")), player)


func close() -> void:
	if diary != null:
		diary.queue_free()
		diary = null
	if screen == null:
		return
	var old := screen
	screen = null
	old.visible = false # o popup solta o mundo já, e não no fim do quadro: a passagem que começa agora não pode achar a janela aberta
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
	_cover_up()
	_leave_world(-1.0 if trip.kind == "jump" else 1.0, trip)
	var before := String(data.current().get("id", ""))
	var jump: bool = trip.kind == "jump"
	var response := await _send(data.jump.bind(int(trip.atMs), player, bool(trip.asPlayer), String(trip.get("name", ""))) if jump else data.enter.bind(String(trip.universeId), player, bool(trip.asPlayer)), before)
	var end: Dictionary = response.body if response.ok else {}
	if not response.ok:
		if response.status != 0 and response.status < 500: # um tropeço do servidor pode ter vindo depois da partida: vê-se onde ele deixou quem joga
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
		_say("Não há espaço à sua volta. Vá para um lugar aberto.")
		return
	door.entered.connect(func(): travel(trip.merged({"onFoot": false}, true)))
	door.faded.connect(func():
		door = null
		_say("A passagem se fechou."))
	_say("A passagem se abriu. Ande até ela.")


func shut_door() -> void:
	if door != null:
		door.shut()
		door = null


## Acompanha a simulação do tempo que faltava até chegar, desistir ou dar errado.
func _follow(job: Dictionary, trip: Dictionary, before: String, player: String) -> Dictionary:
	var sent := false
	while not bool(job.get("done", true)):
		_show_job(job, not sent, app.date_known)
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


func _show_job(job: Dictionary, can_cancel: bool, dated: bool) -> void:
	passage.show_progress(float(job.progress), "O mundo vive o tempo em que você esteve fora: %s%d%%" % [Words.date(int(job.atMs), calendar()) + " · " if dated else "", int(float(job.progress) * 100.0)], can_cancel)


var mute_s := 10.0 ## sem ouvir o servidor por este tempo, a passagem devolve o jogo
var quiet_s := 2.0 ## e por este só calado não se diz nada: trocar de mundo leva um instante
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


var _worried := false


## O aviso de que o mundo não responde: só depois de `quiet_s` calado, e some quando ele volta a falar.
func _worry(on: bool) -> void:
	if on == _worried:
		return
	_worried = on
	passage.wait("O mundo não responde.\nTentando de novo…" if on else "")


## A conversa caiu no meio: procura onde o servidor deixou o jogador. Devolve a chegada, o andamento a seguir ou, depois de `mute_s`, o silêncio.
func _find(trip: Dictionary, before: String, player: String) -> Dictionary:
	var until := Time.get_ticks_msec() + int(mute_s * 1000.0)
	var heard := false
	var asked := Time.get_ticks_msec()
	while Time.get_ticks_msec() < until:
		if Time.get_ticks_msec() - asked > int(quiet_s * 1000.0):
			_worry(true)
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
		return "O mundo parou de responder. Você ficou onde estava." if bool(end.mute) else "A viagem não aconteceu. Você ficou onde estava."
	if String(end.get("stage", "")) == "cancelled":
		return "Você desistiu e ficou. O que o outro mundo já viveu fica guardado."
	if bool(end.get("failed", false)) and String(end.get("stage", "")) != "refused": # a recusa tem motivo a dizer; o defeito, não
		push_warning("travessia: %s" % end.get("error", ""))
		return "Algo deu errado no caminho. Você ficou onde estava, e nada se perdeu."
	for key in ["detail", "error"]:
		if end.get(key) != null and String(end[key]) != "":
			return Data.refusal({"status": 409, "body": {"error": end[key]}})
	return "A viagem não aconteceu. Você ficou onde estava."


var _still := false ## o mundo daqui parou de receber o que o motor conta: está a desfazer-se
var _kept: Array = []


## #1453: o que o motor conta enquanto este mundo se desfaz fica guardado: desenhar centenas de pessoas de uma vez prendia a cena por mais de meio segundo,
## e se a viagem acontece nada disso será visto. Verdadeiro = ficou aqui.
func keeps(envelope: Dictionary) -> bool:
	if _still:
		_kept.append(envelope)
	return _still


## A viagem não aconteceu: o que ficou guardado entra pela ordem, um por quadro.
func _catch_up() -> void:
	while not _kept.is_empty():
		app.store.apply_delta(_kept.pop_front())
		await app.get_tree().process_frame
	_still = false


## Não foi: o mundo de antes se refaz, com o motivo.
func _stay(why: String) -> void:
	_say(why)
	if rewind != null:
		rewind.restore()
		rewind.queue_free()
		rewind = null
	_catch_up()
	app._ui.visible = true
	var old := passage
	passage = null
	await old.clear()
	_speed_up()
	if not is_instance_valid(app) or not app.player_hud.is_active:
		return
	var heard: Dictionary = await data.crossing(app.player_hud.player_id)
	if is_instance_valid(app) and heard.ok and passage == null: # o portal pode ainda estar aberto
		hear_portals(heard.body)


## Para onde a câmera olhava (a cidade vazia é o mapa inteiro).
func _view() -> Dictionary:
	return {"city": String(app.store.city.get("id", "")) if app.store.kind == "City" else "", "target": app.rig.target, "yaw": app.rig.yaw, "zoom": app.rig.zoom_size}


func _arrive(end: Dictionary, trip: Dictionary) -> void:
	app.stream.close() # o mundo aberto no servidor já é outro: o que vier não é deste
	app.interior_stream.close()
	var where: String = String(end.universe.name) if end.get("universe") != null else String(data.universe(String(trip.get("universeId", ""))).get("name", ""))
	var known: bool = end.get("dateKnown", true) # #1167: quem caiu em outro tempo não sabe ainda que dia é, nem o jogo diz
	var text := "Você está em %s, %s." % [where, Words.date(int(end.atMs), calendar())] if known else "Você caiu em outro tempo. Um jornal ou uma conversa dirá que dia é."
	if end.get("detail") != null and String(end.detail) != "":
		text += " " + String(end.detail)
	if bool(end.get("partial", false)):
		text += " Este mundo ainda não alcançou o seu: volte quando quiser que ele viva o resto."
	passage.arrive()
	var old := passage
	passage = null
	app.crossed.emit({"npcId": int(end.npcId) if end.get("npcId") != null else -1, "text": text, "passage": old, "view": _view(), "line": _line(end, trip, known),
		"landed": bool(end.get("landed", false)), "dateKnown": known, "speed": _speed})


## As linhas da chegada de quem joga ({} = não foi por meio dele): que dia é, o que mudou e como se volta.
func _line(end: Dictionary, trip: Dictionary, known: bool) -> Dictionary:
	if not bool(trip.get("asPlayer", false)):
		return {}
	var at := int(end.atMs)
	var home: bool = trip.kind != "jump" and bool(trip.get("home", false))
	var line := {"title": "Outro tempo", "change": "Que dia é hoje? Um jornal ou uma conversa dirá.", "back": ""}
	if home:
		line = {"title": "De volta ao presente", "change": "Um jornal ou uma conversa dirá que dia é hoje.", "back": ""}
	elif trip.kind == "jump" and int(trip.get("spanMs", 0)) > 0: # o que ele quis, não onde caiu: isso ele descobre lá
		line.change = "Você quis voltar %s. Um jornal ou uma conversa dirá se acertou o dia." % Words.span(int(trip.spanMs), calendar())
	if known:
		line.title = Words.upper("%s, %s" % [Words.date(at, calendar()), Words.hour(at, calendar())])
		line.change = "De volta ao presente." if home else ""
		if trip.kind == "jump" and absi(at - int(trip.atMs)) < int(calendar().hours) * 3600000: # chegou ao dia que viu na escolha: vale o que leu lá
			line.change = Words.changed(trip.get("gone", []), trip.get("notBorn", []), (trip.get("unbuilt", []) as Array).size())
	if end.get("detail") != null and String(end.detail) != "":
		line.change = String(end.detail)
	if not home: # #1463: qualquer meio que sai também leva para casa
		line.back = "Para voltar ao presente, use %s outra vez." % String(trip.get("meansName", "o mesmo poder"))
	return line
