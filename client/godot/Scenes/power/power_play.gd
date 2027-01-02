extends Node
## #692: o jogador usando os poderes do corpo que conduz. Lê a lista do motor (`GET /players/{id}/powers`), manda usar, carregar e trocar de
## forma (ADR-0073) e põe o painel (`power_hud.gd`) na moldura. O motor decide tudo; aqui só há tecla, pedido e a resposta na tela.
## Só existe enquanto o corpo porta poder: quem não porta não tem nó, tecla nem pedido. Só processa com algo a fazer (tecla segurada, recarga
## correndo, lista por reler): o observável do corpo que chega o acorda (`wake`), e parado ele não custa quadro.

const SlowView := preload("res://Scenes/power/slow_view.gd")
const PowerHud := preload("res://Scenes/power/power_hud.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")

const REREAD_S := 1.0 ## intervalo mínimo entre duas leituras da lista

var hud ## player_hud.gd
var api
var view
var slow: Node = null ## #1369: a tela da câmera lenta (`slow_view.gd`), do primeiro uso em diante
var clock_changed := Callable() ## #1369: o app liga: relê o relógio do mundo já
var calm: Callable = func() -> bool: return false ## menos movimento na tela
var focus: Node = null ## #929: `fight_focus.gd` da moldura: o poder em uso e a forma que acaba recolhem a interface
var aim: Callable = func(_power: Dictionary) -> Dictionary: return {} ## {npc: id} ou {cell: Vector2i} sob a mira ao alcance do poder; {} = nada
var sight: Callable = func(_power: Dictionary) -> float: return -1.0 ## #1452: a quantos metros está o que a mira aponta; -1 = nada
var live: Callable = func() -> Dictionary: return {} ## `NpcVisual.power` do próprio corpo
var catalog: Callable = func() -> Variant: return null
var _last_live: Dictionary = {}
var _busy := false
var _dirty := true
var _since := REREAD_S
var _slept_ms := -1 ## quando parou de processar (relógio da máquina); -1 = acordado
var _charging := false ## a tecla da carga está segurada e o motor foi avisado
var _steering := 0 ## no voo: +1 subindo, -1 descendo, 0 na altura em que está
const GRIP_SEND_S := 0.25 ## #1452: de quanto em quanto o poder segurado diz ao motor que segue, com a mira de agora
var list_of: Variant = null ## #1452: de que corpo é a lista lida: ao trocar de pessoa, a anterior ainda está aqui até a nova chegar
var grip := "" ## o poder que o clique segura agora; "" = nenhum
var grip_at := 0 ## quando o clique desceu (ms da máquina)
var _fired: Dictionary = {} ## os cliques que terminaram por o botão subir (o pedido de um pode estar no ar quando o outro sobe); os outros desistiram
var _grips := 0 ## um número por clique: o que ficou para trás sabe que não vale mais


func setup(player_hud, frame: Control) -> void:
	name = "PowerPlay"
	hud = player_hud
	api = player_hud.api
	view = PowerHud.new()
	view.visible = false
	view.catalog = catalog.call()
	view.form_chosen.connect(change_form)
	view.power_picked.connect(func(id: String) -> void: _in_hand("power:" + id))
	view.form_picked.connect(func(id: String) -> void: _in_hand("form:" + id))
	view.barred = _bar() != null
	if _bar() != null:
		view.said.connect(_bar().say)
	if frame != null:
		frame.add_child(view)
		frame.power_panel = view
		focus = frame.focus


func _exit_tree() -> void:
	release()
	if is_instance_valid(focus):
		focus.hold_form(false)
	if view != null and is_instance_valid(view):
		view.queue_free()


func _notification(what: int) -> void:
	if what == NOTIFICATION_APPLICATION_FOCUS_OUT or what == NOTIFICATION_WM_WINDOW_FOCUS_OUT:
		release()


## Solta o que estava segurado sem usar nada: o soltar da tecla não chega aqui com painel aberto, texto em edição, janela sem foco ou corpo
## largado. A carga e a subida são avisadas ao motor direto, mesmo com outro pedido no ar.
func release() -> void:
	if view != null and is_instance_valid(view):
		view.close_wheel(false)
	cancel()
	_want = 0
	_jump_at = NEVER
	_air_tap = NEVER
	_press += 1
	_slow_at = NEVER
	if _charging:
		_charging = false
		api.player_power_charge(hud.player_id, false)
	if _steering != 0:
		var climbed := _steering > 0
		_steering = 0
		var id := _flight()
		if id != "":
			api.player_power_steer(hud.player_id, id, _stay(climbed))


func _held() -> bool:
	return view.wheel_open or grip != "" or _charging or _steering != 0 or _want != 0


## Há o que fazer: volta a processar. `reread` = a lista do motor mudou.
func wake(reread: bool = false) -> void:
	_dirty = _dirty or reread
	if _slept_ms >= 0:
		_since += (Time.get_ticks_msec() - _slept_ms) / 1000.0
		_slept_ms = -1
	set_process(true)


func _process(delta: float) -> void:
	_since += delta
	if _held() and (not hud.is_active or hud.popup_open() or hud.typing()):
		release()
	var now: Dictionary = live.call()
	view.flying = _flies(now) and _flight() != ""
	if not _flies(now):
		_steering = 0 # pousou com a tecla segurada: o próximo voo começa solto
	if not now.is_empty() and now != _last_live:
		# a forma ou um uso novo mudam a lista (recarga, poder da forma); a energia que corre não pede releitura
		if focus != null and hud.is_active and _casting(now, _last_live):
			focus.note()
		if now.form != _last_live.get("form", "") or now.casts.size() != (_last_live.get("casts", []) as Array).size():
			_dirty = true
		_last_live = now
		view.set_live(now.energy, now.energy_max, now.charge > 0.0, now.form)
	if view.slowing == true and not now.is_empty() and float(now.energy) <= 0.0:
		_dirty = true # #1369: sem energia o motor solta o tempo; a tela pergunta
	view.rate = hud.world_rate if hud.world_rate > 0.0 else 1.0
	if _dirty and _since >= REREAD_S and hud.is_active and not _busy:
		refresh()
	if not _dirty and not _busy and not _held() and not view.is_processing():
		_slept_ms = Time.get_ticks_msec()
		set_process(false)


func refresh() -> void:
	_dirty = false
	_since = 0.0
	var who: Variant = hud.get("npc_id")
	var response: Dictionary = await api.player_powers(hud.player_id)
	if is_instance_valid(view) and response.ok and response.body is Dictionary:
		list_of = who
		view.catalog = catalog.call()
		view.set_view(response.body)
		_show_slow()
		_note_form()


## #929: um uso que ainda não estava na lista do corpo (o mesmo uso relido não conta outra vez).
static func _casting(now: Dictionary, before: Dictionary) -> bool:
	var known: Array = before.get("casts", [])
	return now.casts.any(func(cast: Dictionary) -> bool: return not known.any(func(old: Dictionary) -> bool: return old.effect == cast.effect and old.start == cast.start))


## #929: só a forma que o motor já marcou para acabar é de luta; a que fica vestida como roupa não recolhe a interface.
func _note_form() -> void:
	if _bar() != null:
		_bar().powers_read() # #1452: poder novo entra no primeiro espaço vazio
	if focus != null:
		focus.hold_form(view.form_left_ms >= 0.0)


## #1452: a tecla dos poderes (R, ou RB no controle) só abre a roda, com um toque; outro toque nela escolhe o que está apontado (ou fecha).
## Verdadeiro = há o que mostrar.
func power_key(pressed: bool) -> bool:
	if not view.visible or view.entries.is_empty():
		return false
	wake()
	if not pressed:
		return true
	if view.wheel_open:
		view.close_wheel(true)
		return true
	cancel()
	_dirty = true # um segundo poder ganho não muda o que o corpo mostra: a lista é relida ao abrir
	view.open_wheel()
	return true


## #1361: com a roda aberta, o analógico direito é dela, não da vista.
func aims(relative: Vector2) -> bool:
	if not view.wheel_open:
		return false
	view.aim_wheel(relative)
	return true


## Verdadeiro = a tecla era dos poderes. Quem não carrega energia por vontade não tem a tecla da carga.
func input(event: InputEvent) -> bool:
	if not view.visible:
		return false
	var got := PlayPrefs.code_of(event)
	if got != KEY_NONE:
		wake()
	if view.wheel_open:
		return _wheel_input(event)
	var charges: bool = view.charges
	if got == KEY_NONE:
		return false
	if event.is_echo():
		return PlayPrefs.is_key(event, "power") and not view.entries.is_empty() or PlayPrefs.is_key(event, "charge") and charges or PlayPrefs.is_key(event, "forms")
	if _flight_key(event):
		return true
	if PlayPrefs.is_key(event, "power"):
		return power_key(event.pressed)
	if event.pressed and PlayPrefs.is_key(event, "charge") and hud.get("run") != null and hud.run.full and hud.run_ceiling > 0.0:
		return true # #1456: com a supervelocidade segurada, esta tecla força o corpo (`run_intent.gd`), e mais nada
	if PlayPrefs.is_key(event, PlayPrefs.slow_key()) and view.slowing != null: # #1369: na mesma tecla de concentrar, o toque curto é o do tempo
		if event.pressed:
			_slow_at = Time.get_ticks_msec()
			if charges and PlayPrefs.is_key(event, "charge"):
				_charge_if_held(_slow_at)
			return true
		if Time.get_ticks_msec() - _slow_at <= PlayPrefs.tap_ms:
			slow_motion(not view.slowing)
		_slow_at = NEVER
		if not (PlayPrefs.is_key(event, "charge") and _charging):
			return true
	if PlayPrefs.is_key(event, "charge") and (charges or _charging):
		if event.pressed or _charging:
			charge(event.pressed)
		return true
	if PlayPrefs.is_key(event, "forms"):
		return power_key(event.pressed)
	return false


const HOVER_M := 2.5 ## #1308: a altura da decolagem: fora do chão e ainda perto dele; segurar sobe o resto
const NEVER := -100000
var _slow_at := NEVER ## quando a tecla da câmera lenta desceu
var _jump_at := NEVER ## quando o pulo saiu do chão: o segundo toque dentro de `PlayPrefs.tap_ms` decola
const LAUNCH_MS := 3000 ## quanto a decolagem espera aparecer no corpo
var _launching := false ## da decolagem até o motor dizer que o corpo voa: as teclas do voo já são dele, mas só dirigem depois
var _want := 0 ## para onde a tecla segurada na decolagem aponta (+1, -1 ou 0)


## #1308: voar é dois toques no pulo. O primeiro é o pulo de sempre, na hora; o segundo decola, se algum poder do corpo tem altura. No ar, o pulo
## segurado sobe e a de descer desce até o chão, que pousa. Outros dois toques no ar desligam o voo, e o corpo cai dali; mais dois, caindo, o religam.
func _flight_key(event: InputEvent) -> bool:
	var up: bool = PlayPrefs.is_key(event, "jump")
	if not up and not PlayPrefs.is_key(event, "descend"):
		return false
	var flight := _flight()
	if flight == "":
		return false
	if _flies(live.call()):
		if not up and event.is_pressed() and hud.get("_block_held") == true:
			return false # com a guarda erguida, a mesma tecla esquiva
		_want = 0
		_press += 1
		if not up or not event.is_pressed():
			if not up:
				_air_tap = NEVER
			steer(-1 if event.is_pressed() else 0)
			return true
		if event.is_echo():
			return true
		if Time.get_ticks_msec() - _air_tap <= PlayPrefs.tap_ms:
			_air_tap = NEVER
			_let_go(flight)
			return true
		_air_tap = Time.get_ticks_msec()
		_rise_if_held(_press)
		return true
	if _launching: # soltar antes de o voo aparecer também vale: o corpo fica na altura da decolagem
		_want = 0 if not event.is_pressed() else (1 if up else -1)
		return true
	if not up or not event.is_pressed():
		return false
	var now := Time.get_ticks_msec()
	if now - _jump_at > PlayPrefs.tap_ms:
		_jump_at = now # ocupado, este toque para a ação (é o que ele já fazia) e o segundo decola
		return hud.has_method("_off_the_ground") and hud._off_the_ground() # caindo, um toque não pula
	_jump_at = NEVER
	_air_tap = NEVER
	_take_off(flight)
	return true


const RISE_HOLD_S := 0.16 ## um toque no ar não sobe: só quem segura
var _press := 0
var _air_tap := NEVER ## o primeiro toque no ar: o segundo desliga o voo


func _rise_if_held(press: int) -> void:
	await get_tree().create_timer(RISE_HOLD_S).timeout
	if press == _press and is_inside_tree() and _flies(live.call()):
		steer(1)


func _let_go(id: String) -> void:
	_steering = 0
	await _turn()
	await _ask(func(): return await api.player_power_let_go(hud.player_id, id), true)


func _take_off(id: String) -> void:
	view.select(id)
	if not view.confirm(id, view.find(id)): # #1158: o voo que cobra caro mostra o preço antes, como no clique
		return
	_want = 1
	_launching = true
	while hud.get("_interrupting") == true and is_inside_tree():
		await get_tree().process_frame # a ação que o primeiro toque parou ainda responde
	await _turn()
	if hud.get("run") != null:
		hud.run.restart()
	var up: bool = await use(id, minf(HOVER_M, float(view.find(id).max_height_m))) == ""
	var until := Time.get_ticks_msec() + LAUNCH_MS
	while up and is_inside_tree() and not _flies(live.call()) and Time.get_ticks_msec() < until:
		await get_tree().process_frame # a pose chega depois da resposta; subir antes dela deixava o soltar sem efeito
	_launching = false
	var way := _want
	_want = 0
	if up and way != 0 and is_inside_tree() and _flies(live.call()):
		steer(way)


## O número `i` (0 a 7) da roda; o 9 passa a página.
func _pick(i: int) -> void:
	if i == 8:
		view.turn_page(1)
		return
	view.pick_entry(i)


func _wheel_input(event: InputEvent) -> bool:
	if event is InputEventMouseMotion:
		view.aim_wheel(event.relative)
		return true
	if event is InputEventMouseButton and event.pressed:
		if event.button_index in [MOUSE_BUTTON_WHEEL_UP, MOUSE_BUTTON_WHEEL_DOWN]:
			view.turn_page(1 if event.button_index == MOUSE_BUTTON_WHEEL_DOWN else -1)
			return true
		view.close_wheel(event.button_index == MOUSE_BUTTON_LEFT)
		return true
	if event is InputEventJoypadButton and event.pressed:
		if event.button_index in [JOY_BUTTON_DPAD_LEFT, JOY_BUTTON_DPAD_RIGHT]:
			view.turn_page(1 if event.button_index == JOY_BUTTON_DPAD_RIGHT else -1)
			return true
		if event.button_index in [JOY_BUTTON_A, JOY_BUTTON_B]:
			view.close_wheel(event.button_index == JOY_BUTTON_A)
			return true
	if PlayPrefs.code_of(event) != KEY_NONE and not event.is_echo():
		if PlayPrefs.is_key(event, "power") or PlayPrefs.is_key(event, "forms"):
			return power_key(event.pressed)
		if not event.pressed and PlayPrefs.is_key(event, "charge") and _charging:
			charge(false)
			return true
		if not event is InputEventKey:
			return false
		if event.pressed and event.keycode == KEY_ESCAPE:
			view.close_wheel(false)
			return true
		if event.pressed and event.keycode >= KEY_1 and event.keycode <= KEY_9:
			_pick(event.keycode - KEY_1)
			return true
	return false


## #1452: o clique desceu com este poder na mão. O jeito é do dado (`manner`): `hold` age enquanto se segura, `charge` carrega e sai ao soltar,
## o resto é um uso por clique. O uso perigoso mostra antes o preço e o risco (#1158) e sai no segundo. O que não pode ser diz por quê.
func press(id: String) -> void:
	wake()
	view.select(id)
	var power: Dictionary = view.find(id)
	var why := cannot(id)
	if why != "":
		view.say(why)
		return
	if not view.confirm(id, power):
		return
	if not power.manner in ["hold", "charge"]:
		await _turn()
		use(id)
		return
	_grips += 1
	grip = id
	grip_at = Time.get_ticks_msec()
	_run_grip(_grips, id)


## Por que o clique não usa este poder agora; "" = pode tentar, e quem decide é o motor.
func cannot(id: String) -> String:
	var power: Dictionary = view.find(id)
	if power.is_empty():
		return "Este poder não está com você agora."
	if power.moves:
		return "%s: dois toques em %s." % [power.name, PlayPrefs.label("jump" if power.max_height_m > 0.0 else "run")]
	if power.ready_ms > 0.0:
		return "%s se recupera: falta %s s." % [power.name, PowerHud.seconds(power.ready_ms)]
	return power.why if not power.usable and power.why != "" else ""


## #1452: a forma no clique: um veste, outro volta ao corpo de sempre.
func press_form(id: String) -> void:
	wake()
	await _turn()
	var form: Dictionary = view.find_form(id)
	if form.is_empty():
		view.say("Esta forma não está com você agora.")
	elif form.active:
		change_form("")
	else:
		view.pick_form(view.forms.find(form))


## A barra de atalhos de quem joga; nula nas medidas e nos testes sem ela.
func _bar() -> Node:
	return hud.get("hotbar")


## Escolhido na roda: vai para a mão, e quem usa é o clique.
func _in_hand(slot: String) -> void:
	if _bar() != null:
		_bar().take(slot)


## O clique subiu: o poder para, e o carregado sai.
func let_go() -> void:
	if grip != "":
		_fired[_grips] = true
	cancel()


## O que segurava deixou de valer (janela, foco, roda, outro espaço, corpo largado): o poder para, e o carregado não sai nem se gasta.
func cancel() -> void:
	grip = ""
	_grips += 1


## Enquanto o clique segura: repete o pedido com a mira de agora. O soltar (ou a desistência) vai sempre, mesmo com outro pedido no ar.
func _run_grip(mine: int, id: String) -> void:
	await _turn()
	if not is_inside_tree() or not hud.is_active or mine != _grips and not _fired.has(mine):
		return # desistiu antes de o primeiro pedido sair
	if hud.has_method("note_power_use"):
		hud.note_power_use()
	var began := false
	var refused := ""
	while not began or mine == _grips:
		var sent := Time.get_ticks_msec()
		refused = _used(id, await _send_grip(id, true))
		if refused != "" and not (began and _keeps):
			if mine == _grips:
				cancel()
			if not began:
				return
			break
		began = true
		while mine == _grips and Time.get_ticks_msec() - sent < GRIP_SEND_S * 1000.0 and is_inside_tree():
			await get_tree().process_frame
		if not is_inside_tree():
			return
		await _turn()
	if not is_inside_tree():
		return
	if not _fired.erase(mine):
		_give_up(id)
		return
	var last := _used(id, await _send_grip(id, false))
	if refused != "" and last == "":
		view.say(refused)


## A desistência vai direto, como a da carga (`release`): o corpo pode já não ser dele e não há resposta a mostrar.
func _give_up(id: String) -> void:
	api.player_power_use(hud.player_id, id, -1, null, -1.0, -1.0, null, true)


var _keeps := false ## a última recusa foi só da mira: o poder segue ligado e volta a valer com alguém ao alcance


func _send_grip(id: String, on: bool) -> Dictionary:
	var at: Dictionary = aim.call(view.find(id))
	var risk: float = view.risk_read(id, view.find(id))
	return await _ask(func(): return await api.player_power_use(hud.player_id, id, int(at.get("npc", -1)), at.get("cell"), -1.0, risk, on, false, at.get("pitch")), not on)


## Usa o poder; `height` só no voo, a altura a que decola (sem ela, a do poder). "" = o motor aplicou; senão, por que não.
func use(id: String, height := -1.0) -> String:
	wake()
	view.select(id)
	var power: Dictionary = view.find(id)
	if power.jump or power.cross: # #1167: o destino vem antes; quem abre a passagem é quem segura, na régua
		hud.passage_wanted.emit({"id": id, "name": power.name, "jump": power.jump, "cross": power.cross})
		return ""
	if hud.has_method("note_power_use"):
		hud.note_power_use() # #956: o salto, o fio e o teletransporte movem o corpo por ordem dele
	var at: Dictionary = aim.call(view.find(id))
	var risk: float = view.risk_read(id, view.find(id))
	var response: Dictionary = await _ask(func(): return await api.player_power_use(hud.player_id, id, int(at.get("npc", -1)), at.get("cell"), height, risk, null, false, at.get("pitch")))
	return _used(id, response)


## A resposta de um uso: "" = o motor aplicou; senão, por que não (e o painel diz).
func _used(id: String, response: Dictionary) -> String:
	_keeps = false
	if response.is_empty() or not response.ok:
		return _why_not(response)
	var use_result: Dictionary = response.body.get("use", {}) if response.body.get("use") is Dictionary else {}
	var wait := float(use_result.get("readyInMs", 0))
	if use_result.get("applied", true):
		if grip != id or wait > 0.0:
			view.note_used(id, wait)
		if focus != null and hud.is_active:
			focus.note() # #929: com o mundo parado o uso não chega pela lista do corpo
		return ""
	_keeps = wait <= 0.0
	var refused: String = PowerHud.reason(use_result.get("reason")) if use_result.get("reason") is String else "O poder não pegou."
	view.say(refused)
	return refused


func _why_not(response: Dictionary) -> String:
	return "outro pedido no ar, ou o corpo foi largado" if response.is_empty() else "%s (erro %d)" % [view.hint, int(response.get("status", 0))]


## No voo: sobe (+1), desce (-1) ou fica na altura de agora (0). O motor leva o corpo na velocidade do poder.
func steer(way: int) -> void:
	if way == _steering:
		return
	var climbed := _steering > 0
	_steering = way
	await _turn()
	var id := _flight()
	if _steering != way or id == "":
		return # a tecla já mudou (ou o voo acabou) enquanto o outro pedido voltava
	var goal: float = _stay(climbed) if way == 0 else (float(view.find(id).max_height_m) if way > 0 else 0.0) # parar é na altura do motor: a daqui chega atrasada
	await _ask(func(): return await api.player_power_steer(hud.player_id, id, goal), way == 0)


## Parar é na altura do motor (-1), que a daqui chega atrasada; quem solta a subida ainda rente ao chão fica na da decolagem.
func _stay(climbed: bool) -> float:
	var low := minf(HOVER_M, float(view.find(_flight()).get("max_height_m", HOVER_M)))
	return low if climbed and float((live.call().get("air", {}) as Dictionary).get("height", 0.0)) < low else -1.0


static func _flies(now: Dictionary) -> bool:
	return (now.get("air", {}) as Dictionary).get("kind", "") == "flight"


## O poder que sustenta o voo: o que o motor diz ou, sem isso, o do corpo que tem altura.
## O corpo tem algum poder que o tira do chão?
func can_fly() -> bool:
	return view.powers.any(func(power: Dictionary) -> bool: return power.max_height_m > 0.0)


func _flight() -> String:
	var said := String((live.call().get("air", {}) as Dictionary).get("power", ""))
	if float(view.find(said).get("max_height_m", 0.0)) > 0.0:
		return said
	var able: Array = view.powers.filter(func(power: Dictionary) -> bool: return power.max_height_m > 0.0)
	if able.any(func(power: Dictionary) -> bool: return power == view.powers[view.selected]):
		return view.powers[view.selected].id # vários: o que se usou por último
	return able[0].id if not able.is_empty() else ""


func charge(on: bool) -> void:
	_charging = on
	await _turn()
	if _charging != on:
		return
	await _ask(func(): return await api.player_power_charge(hud.player_id, on), not on)


## #1369: a câmera lenta: um toque liga, outro desliga. Quem segura o mundo é o motor, e a energia dela acaba.
func slow_motion(on: bool) -> void:
	await _turn()
	await _ask(func(): return await api.player_power_focus(hud.player_id, on), not on)


## Só quem segue com a tecla no fundo concentra: o toque curto nem pede ao motor.
func _charge_if_held(since: int) -> void:
	while is_inside_tree() and _slow_at == since and Time.get_ticks_msec() - since <= PlayPrefs.tap_ms:
		await get_tree().process_frame
	if is_inside_tree() and _slow_at == since and not _charging:
		charge(true)


func _show_slow() -> void:
	var on: bool = view.slowing == true
	if slow == null:
		if not on:
			return
		slow = SlowView.new()
		add_child(slow)
	if slow.on == on:
		return
	slow.calm = calm.call()
	slow.tell(on)
	if clock_changed.is_valid():
		clock_changed.call()


## Troca de forma ("" = o corpo de sempre). "" = o motor aceitou; senão, por que não.
func change_form(id: String) -> String:
	wake()
	var risk: float = view.risk_read(PowerHud.FORM_KEY + id, view.find_form(id))
	var response: Dictionary = await _ask(func(): return await api.player_power_form(hud.player_id, id, risk))
	return _why_not(response) if response.is_empty() or not response.ok else ""


## A tecla segurada espera a vez dela: o pedido no ar volta antes, e a ordem de apertar e soltar é a mesma no motor.
func _turn() -> void:
	while _busy and is_inside_tree():
		await get_tree().process_frame


## Um pedido por vez (soltar a carga nunca é descartado). A resposta traz a lista nova; a recusa aparece no painel.
func _ask(send: Callable, always: bool = false) -> Dictionary:
	if not hud.is_active or (_busy and not always):
		return {}
	_busy = true
	var response: Dictionary = await send.call()
	_busy = false
	if not is_instance_valid(view) or not is_inside_tree():
		return {}
	if response.ok and response.body is Dictionary:
		if response.body.get("powers") is Dictionary:
			view.set_view(response.body.powers)
			_show_slow()
			_note_form()
	elif not always:
		var why: Variant = response.body.get("error") if response.body is Dictionary else null
		view.say(PowerHud.reason(why) if why is String else "O motor não respondeu (erro %d)." % response.status)
		wake(true) # a lista envelheceu (o risco subiu, o corpo mudou): relê, e o próximo toque mostra o de agora
	return response
