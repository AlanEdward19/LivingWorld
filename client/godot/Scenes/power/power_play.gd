extends Node
## #692: o jogador usando os poderes do corpo que conduz. Lê a lista do motor (`GET /players/{id}/powers`), manda usar, carregar e trocar de
## forma (ADR-0073) e põe o painel (`power_hud.gd`) na moldura. O motor decide tudo; aqui só há tecla, pedido e a resposta na tela.
## Só existe enquanto o corpo porta poder: quem não porta não tem nó, tecla nem pedido.

const PowerHud := preload("res://Scenes/power/power_hud.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")

const REREAD_S := 1.0 ## intervalo mínimo entre duas leituras da lista

var hud ## player_hud.gd
var api
var view
var aim: Callable = func() -> Dictionary: return {} ## {npc: id} ou {cell: Vector2i} sob a mira; {} = nada
var live: Callable = func() -> Dictionary: return {} ## `NpcVisual.power` do próprio corpo
var catalog: Callable = func() -> Variant: return null
var _last_live: Dictionary = {}
var _busy := false
var _dirty := true
var _since := REREAD_S
var _used_number := false ## um número foi apertado com a tecla segurada: soltar não dispara de novo


func setup(player_hud, frame: Control) -> void:
	name = "PowerPlay"
	hud = player_hud
	api = player_hud.api
	view = PowerHud.new()
	view.visible = false
	view.catalog = catalog.call()
	view.form_chosen.connect(change_form)
	if frame != null:
		frame.add_child(view)
		frame.power_panel = view


func _exit_tree() -> void:
	if view != null and is_instance_valid(view):
		view.queue_free()


func _process(delta: float) -> void:
	_since += delta
	var now: Dictionary = live.call()
	if not now.is_empty() and now != _last_live:
		# a forma ou um uso novo mudam a lista (recarga, poder da forma); a energia que corre não pede releitura
		if now.form != _last_live.get("form", "") or now.casts.size() != (_last_live.get("casts", []) as Array).size():
			_dirty = true
		_last_live = now
		view.set_live(now.energy, now.energy_max, now.charge > 0.0, now.form)
	view.rate = hud.world_rate if hud.world_rate > 0.0 else 1.0
	if _dirty and _since >= REREAD_S and hud.is_active and not _busy:
		refresh()


func refresh() -> void:
	_dirty = false
	_since = 0.0
	var response: Dictionary = await api.player_powers(hud.player_id)
	if is_instance_valid(view) and response.ok and response.body is Dictionary:
		view.catalog = catalog.call()
		view.set_view(response.body)


## Verdadeiro = a tecla era dos poderes. Segurar a tecla dos poderes arma os números; soltar sem número usa o escolhido.
func input(event: InputEvent) -> bool:
	if not view.visible:
		return false
	if view.wheel_open:
		return _wheel_input(event)
	if not event is InputEventKey or event.echo:
		return event is InputEventKey and (PlayPrefs.is_key(event, "power") or PlayPrefs.is_key(event, "charge") or PlayPrefs.is_key(event, "forms"))
	if PlayPrefs.is_key(event, "power") and not view.powers.is_empty():
		view.held = event.pressed
		view.queue_redraw()
		if event.pressed:
			_used_number = false
			view.set_process(true)
		elif not _used_number:
			use(view.powers[view.selected].id)
		return true
	if view.held and event.keycode >= KEY_1 and event.keycode <= KEY_9:
		if event.pressed:
			_used_number = true
			var n: int = event.keycode - KEY_0
			if n == 9:
				view.page = (view.page + 1) % view.pages()
				view.queue_redraw()
			elif view.power_at(n) != "":
				use(view.power_at(n))
		return true
	if PlayPrefs.is_key(event, "charge") and view.energy_max > 0.0:
		charge(event.pressed)
		return true
	if PlayPrefs.is_key(event, "forms") and event.pressed and view.forms.size() > 1:
		view.open_wheel()
		return true
	return false


func _wheel_input(event: InputEvent) -> bool:
	if event is InputEventMouseMotion:
		view.aim_wheel(event.relative)
		return true
	if event is InputEventMouseButton and event.pressed:
		view.close_wheel(event.button_index == MOUSE_BUTTON_LEFT)
		return true
	if event is InputEventKey and not event.echo:
		if PlayPrefs.is_key(event, "forms") and not event.pressed:
			view.close_wheel(true)
			return true
		if event.pressed and event.keycode == KEY_ESCAPE:
			view.close_wheel(false)
			return true
		if event.pressed and event.keycode >= KEY_1 and event.keycode <= KEY_9:
			view.pick_form(event.keycode - KEY_1)
			return true
	return false


func use(id: String) -> void:
	view.select(id)
	var at: Dictionary = aim.call()
	var response: Dictionary = await _ask(func(): return await api.player_power_use(hud.player_id, id, int(at.get("npc", -1)), at.get("cell")))
	if response.is_empty() or not response.ok:
		return
	var use_result: Dictionary = response.body.get("use", {}) if response.body.get("use") is Dictionary else {}
	if use_result.get("applied", true):
		view.note_used(id, float(use_result.get("readyInMs", 0)))
	else:
		view.say(PowerHud.reason(use_result.get("reason")) if use_result.get("reason") is String else "O poder não pegou.")


func charge(on: bool) -> void:
	await _ask(func(): return await api.player_power_charge(hud.player_id, on), not on)


func change_form(id: String) -> void:
	await _ask(func(): return await api.player_power_form(hud.player_id, id))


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
	elif not always:
		var why: Variant = response.body.get("error") if response.body is Dictionary else null
		view.say(PowerHud.reason(why) if why is String else "O motor não respondeu (erro %d)." % response.status)
	return response
