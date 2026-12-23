extends "res://tests/test_base.gd"
## #695: quatro linhas de mentira e a tela aberta sobre elas; quem herda só testa.

const App := preload("res://Scenes/app.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const LineTree := preload("res://Scenes/multiverse/line_tree.gd")
const PortalDoor := preload("res://Scenes/multiverse/portal_door.gd")
const PlayerBody := preload("res://Scenes/player_body.gd")
const Grid := preload("res://Scenes/grid.gd")
const DAY := 86400000
const CALENDAR := {"hours": 24, "days": 30, "months": 12}

var _universes: Array = []


func _line(id: String, parent: Variant, line_name: String, from_day: int, to_day: int, here: bool = false, holds: Array = []) -> Dictionary:
	return {"id": id, "parentId": parent, "kind": "branch" if parent != null else "foreign", "name": line_name, "divergeMs": from_day * DAY, "nowMs": to_day * DAY,
		"simulatedToMs": to_day * DAY, "isCurrent": here, "anchorKinds": holds}


func _family() -> Array:
	return [_line("mae", null, "Vila", 0, 400, false, ["root"]), _line("a", "mae", "Sem a febre", 60, 90, true, ["active"]), _line("b", "mae", "A outra", 80, 200),
		_line("a1", "a", "Neta", 70, 75)]


func _side(line_name: String, more: Dictionary) -> Dictionary:
	return {"name": line_name, "atMs": 90 * DAY, "population": 12, "births": 1, "deaths": 0, "wealth": 100, "cities": 1, "technologies": 3, "onlyHereCount": 0, "onlyHere": [],
		"firstDivergence": null}.merged(more, true)


func _diff() -> Dictionary:
	return {"a": "a", "b": "b", "sharedUntilMs": 60 * DAY, "sameInBoth": 10,
		"inA": _side("Sem a febre", {"onlyHereCount": 1, "onlyHere": [{"npcId": 5, "name": "Ana Prado", "ageYears": 32, "elsewhere": "dead"}]}),
		"inB": _side("A outra", {"deaths": 1, "firstDivergence": {"atMs": 82 * DAY, "kind": "Death", "label": "Um habitante faleceu", "participants": [5]}})}


func _open(preview: Dictionary = {}, player: bool = false, creator: bool = true) -> Array:
	_universes = _family()
	var world := Fx.snapshot(0, {"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")
	world.scope.kind = 0
	var transport := FakeTransport.new()
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": true, "ticksPerSecond": 1.0, "atMs": 90 * DAY, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": world})
	transport.on("GET /multiverse/universes", func(_path): return {"status": 200, "body": _universes})
	transport.on("GET /multiverse/timeline", {"status": 200, "body": {"universeId": "a", "parentId": "mae", "name": "Sem a febre", "divergeMs": 60 * DAY, "nowMs": 90 * DAY,
		"simulatedToMs": 90 * DAY, "instants": [{"atMs": 0}, {"atMs": 60 * DAY}], "branches": [], "events": [], "facts": []}})
	transport.on("GET /multiverse/preview", {"status": 200, "body": {"universeId": "a", "atMs": 60 * DAY, "population": 12, "populationNow": 12, "goneCount": 0, "gone": [],
		"notBornCount": 0, "notBorn": [], "homeId": null, "passage": null, "full": null}.merged(preview, true)})
	transport.on("GET /multiverse/diff", {"status": 200, "body": _diff()})
	transport.on("DELETE /multiverse/universes/a1", func(_path):
		_universes = _universes.filter(func(u): return u.id != "a1")
		return {"status": 200, "body": {}})
	var app := App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	app.clock_panel.can_control = creator
	if player:
		app.player_hud.is_active = true
		app.player_hud.player_id = "eu"
	check(await app.multiverse.open(), "a tela abre")
	var screen = app.multiverse.screen
	check(await wait_until(func(): return not screen.preview.is_empty()), "a prévia chega")
	return [app, screen, transport]
