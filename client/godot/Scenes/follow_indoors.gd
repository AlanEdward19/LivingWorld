extends RefCounted
## #1467: a vista de quem observa vai aonde a pessoa seguida vai: abre a casa em que ela está, muda de andar com ela, sai com ela para a
## rua e troca de cidade. Quem diz que ela está na casa é o motor (os ocupantes da casa assinada): a célula dela só escolhe qual assinar.
## Com um corpo conduzido nada disto roda: quem o segue é o app (`_follow_body_scope`, `_reconcile_placement`), e a troca de escopo é a mesma dos dois.

const Registry := preload("res://Store/entity_registry.gd")
const Grid := preload("res://Scenes/grid.gd")
const BodyScope := preload("res://Scenes/body_scope.gd")
const Strip := preload("res://Scenes/follow_strip.gd")

const EVERY_S := 0.25
const DOOR_REACH := 0.75 ## células: a soleira conta como a casa
const GONE_S := 0.6 ## fora dos ocupantes por tanto tempo, a pessoa saiu (a releitura da casa a deixa vazia por um instante)
const HOUSE_MARGIN := 3.0

var app
var _id := -1
var _clock := 0.0
var _gone := 0.0
var _busy := false
var _shown := -1 ## a casa aberta com a pessoa dentro; -1 = nenhuma
var _floor := -1 ## o andar dela; o observador olha outro andar à vontade até ela mudar
var _left := -1 ## a casa que o observador fechou com a pessoa ainda lá: não reabre até ela sair
var _scope: Array = [] ## o escopo desenhado na última passada
var _own_map := false ## o observador abriu o mapa-múndi por conta própria: a vista não o puxa de volta
var _asking := BodyScope.new() ## um pedido da ficha por vez, no ritmo do corpo do jogador
var strip: Strip ## nasce na primeira vez que se segue alguém
var _zoom := {} ## {before, set}: o enquadramento da rua, para a volta


func _init(p_app) -> void:
	app = p_app


## Pediram para seguir (a mesma pessoa de novo também conta): vale ir até ela, seja qual for a vista de agora.
func begin() -> void:
	_id = -1
	_clock = EVERY_S


func followed() -> int:
	if app.director == null or app.stage == null or app.player_hud != null and app.player_hud.is_active:
		return -1
	return int(app.director.target.id) if String(app.director.target.get("kind", "")) == Registry.PERSON else -1


func step(delta: float) -> void:
	var id := followed()
	if id != _id:
		_start(id)
	if strip == null and id >= 0 and app._ui != null:
		strip = Strip.new(app)
		app._ui.add_child(strip)
	if strip != null:
		strip.step(id, delta)
	if id < 0 or _busy:
		return
	_gone = 0.0 if not app.stage.active or app.store.interior.is_empty() or not occupant(id).is_empty() else _gone + delta
	_clock += delta
	if _clock < EVERY_S:
		return
	_clock = 0.0
	_busy = true
	await _go(id)
	_busy = false


func _start(id: int) -> void:
	if id < 0 and _id >= 0 and app.session != null and not app.stage.active and not (app.player_hud != null and app.player_hud.is_active):
		app.session.drop_interior() # a casa da porta dela não fica assinada à toa
	_id = id
	_shown = -1
	_floor = -1
	_left = -1
	_gone = 0.0
	_own_map = false
	_scope = _drawn()


func _go(id: int) -> void:
	if app.stage.active:
		await _inside(id)
		return
	if _shown >= 0:
		_left = _shown # fecharam a casa com ela dentro
		_shown = -1
		_zoom = {}
	var drawn := _drawn()
	if drawn != _scope and not app._seeking_body:
		_own_map = drawn[0] == "World"
	_scope = drawn
	if _own_map or not app.store.kind in ["City", "World"]:
		return
	var at: Vector3 = app.director.resolve()
	if app.director.person_node(id) == null and not app.store.npcs.has(id):
		if not app._seeking_body and _asking.may_ask(Time.get_ticks_msec()):
			await app.seek_scope_of(id, Vector2.INF)
	elif at != Vector3.INF:
		await app.ask_scope(cell_of(at))
	_scope = _drawn()
	if app.store.kind == "City" and at != Vector3.INF and _id == id:
		await _door(id, cell_of(at))


## Com uma casa aberta: a dela muda de andar com ela; a que ela deixou (ou a de outra pessoa) fecha.
func _inside(id: int) -> void:
	var here := occupant(id)
	if here.is_empty():
		if _gone >= GONE_S:
			_shown = -1
			await app.exit_building()
			_frame_street()
		return
	_shown = app.session.interior_building
	var level := level_of(here)
	if level != _floor:
		_floor = level
		app.stage.set_floor(level)


## Assina a casa em que a célula dela cai e a abre quando o motor disser que ela está dentro.
func _door(id: int, fine: Vector2) -> void:
	var near: Dictionary = app.session.nearest_building(fine, DOOR_REACH)
	var building := int(near.get("id", -1))
	if building != _left:
		_left = -1
	if building < 0 or building == _left or app.session.gone_buildings.has(building):
		return
	if app.session.warm_building() != building:
		await app.session.warm(building)
	if _id != id or app.stage.active or int(app.store.interior.get("building", -1)) != building or occupant(id).is_empty():
		return
	await app.enter_building(building)
	_floor = -1
	_gone = 0.0
	_frame_house()
	await _inside(id)


## O ocupante da casa assinada, como o motor o manda; {} se a pessoa não está nela.
func occupant(id: int) -> Dictionary:
	for entry in app.store.interior.get("occupants", []):
		if (int(entry.npc.value) if entry.npc is Dictionary else int(entry.npc)) == id:
			return entry
	return {}


static func level_of(entry: Dictionary) -> int:
	return int(entry.floor.value) if entry.floor is Dictionary else int(entry.floor)


static func cell_of(at: Vector3) -> Vector2:
	return Vector2(at.x, at.z) / Grid.CELL


func _drawn() -> Array:
	return [app.store.kind, String(app.store.city.get("id", "")) if app.store.kind == "City" else ""]


## De longe a casa aberta é uma mancha: a vista chega mais perto, e volta ao que era quando a pessoa sai (salvo se mexeram no zoom).
func _frame_house() -> void:
	var fit: float = maxf(7.0, app.stage.interior_view.span_cells() * 1.4 + HOUSE_MARGIN)
	if app.rig.zoom_size <= fit:
		_zoom = {}
		return
	_zoom = {"before": app.rig.zoom_size, "set": fit}
	app.rig.zoom_smooth(fit / app.rig.zoom_size)


func _frame_street() -> void:
	if not _zoom.is_empty() and absf(app.rig.zoom_size - float(_zoom.set)) < 0.2:
		app.rig.zoom_smooth(float(_zoom.before) / app.rig.zoom_size)
	_zoom = {}
