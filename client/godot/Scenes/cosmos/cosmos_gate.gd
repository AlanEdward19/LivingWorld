extends RefCounted
## #689: a porta entre o mapa e o cosmos, o único pedaço que existe na cidade (sem nó e sem `_process`). A câmera do mapa avisa que bateu
## no fim do zoom; se o servidor tem as rotas do cosmos, a visão nasce dali; se não tem, nada acontece e nada é dito.

const Data := preload("res://Scenes/cosmos/cosmos_data.gd")
const Host := preload("res://Scenes/cosmos/cosmos_host.gd")
const View := preload("res://Scenes/cosmos/cosmos_view.gd")
const Sample := preload("res://Scenes/cosmos/cosmos_sample.gd")

signal universe_chosen(id: String) ## repassa o da vista, que nasce e morre: quem escuta liga uma vez só

var app
var data
var view = null
var button: Button = null ## "Espaço ▲" na barra, só depois que o servidor respondeu
var _opening := false


func _init(p_app) -> void:
	app = p_app
	data = Data.new(func(path: String) -> Dictionary: return await app.transport.request("GET", path), _tick)
	if app.admin_enabled: # #1181: as ordens às naves a caminho são de quem administra
		data.give = func(path: String, body: Dictionary) -> Dictionary: return await app.transport.request("POST", path, body, {"X-Admin-Actor": app.admin_window.actor})
	app.rig.beyond.connect(func() -> void: open(1.0))


func _tick() -> float:
	return app.day_cycle._tick


func active() -> bool:
	return view != null


## Abre a visão (se o servidor a tem) e já sobe `clicks` da roda.
func open(clicks: float) -> bool:
	if active():
		return true
	if _opening or not allowed():
		return false
	if not data.available:
		if not data.can_ask():
			return false
		_opening = true
		var ok: bool = await data.open()
		_opening = false
		if not ok or not allowed() or active():
			return false
	return raise(clicks)


## Só da vista de cima do mundo: quem está num corpo ou dentro de casa não tem o zoom do mapa.
func allowed() -> bool:
	return is_instance_valid(app) and app.is_inside_tree() and app.rig != null and app.rig.mode == app.rig.ISO and app.store.kind == "World" and not app.rig.build_view and not app.stage.active


func raise(clicks: float) -> bool:
	var host := Host.new(app)
	host.start_clock(data.universe.time_ms, data.read_tick)
	host.learn_name()
	view = View.new()
	view.name = "Cosmos"
	view.setup(data, host)
	view.closed.connect(close)
	view.arrived_city.connect(func(id: String) -> void: app.enter_scope("City", id))
	view.universe_chosen.connect(universe_chosen.emit)
	app.add_child(view)
	view.camera.zoom(clicks)
	if app.tooltip != null:
		app.tooltip.visible = false
	_offer_button()
	return true


## Leva ao Multiverso, abrindo a visão se for preciso. Falso = o servidor não a tem ou aqui não se abre.
func back_to_multiverse() -> bool:
	if not await open(1.0):
		return false
	view.back_to_multiverse()
	return true


func close() -> void:
	if view == null:
		return
	var old = view
	view = null
	old.queue_free()


func shutdown() -> void:
	close()
	data.close()


## Depois da primeira resposta do servidor, a barra ganha o atalho: a visão deixa de depender de alguém achar o fim do zoom.
func _offer_button() -> void:
	if button != null or app.world_button == null:
		return
	button = Button.new()
	button.text = "Espaço ▲"
	button.tooltip_text = "Sobe do mapa ao planeta, ao sistema, à galáxia e ao multiverso (ou afaste a câmera até o fim)"
	button.pressed.connect(func() -> void:
		if active():
			view.go_home()
		elif await open(0.0):
			view.go_level(1.0))
	app.world_button.add_sibling(button)


## Passos de captura e medida: usa o exemplo quando o servidor ainda não tem as rotas.
func open_with_sample() -> void:
	if active():
		return
	if not data.available and not await data.open():
		data.close()
		data = Data.new(func(path: String) -> Dictionary:
			var body: Variant = Sample.answer(path, app.day_cycle._tick * 3.6e6)
			return {"status": 200 if body != null else 404, "body": body}, _tick)
		await data.open()
	raise(1.0)
