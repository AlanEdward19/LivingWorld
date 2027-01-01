extends "res://tests/test_base.gd"

## #1371: num mundo com lugar escondido, a cena é pedida dizendo com que corpo se olha; nos outros, o pedido é o de sempre.

const CursorStream := preload("res://Contract/cursor_stream.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const VeilSync := preload("res://Scenes/veil_sync.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")


class Hud extends RefCounted:
	var npc_id := 7
	var is_active := false


class App extends Node:
	var stream
	var interior_stream
	var player_hud := Hud.new()


func _app() -> Array:
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot()})
	var app := App.new()
	app.stream = CursorStream.new(transport, tree)
	app.stream.validate_shapes = false
	tree.root.add_child(app)
	return [app, transport]


func _asked(transport) -> Array:
	return transport.calls.filter(func(r): return "/visual/subscribe" in r)


func test_the_scene_is_asked_again_when_the_player_enters_and_leaves_a_body() -> void:
	var made := _app()
	var app: App = made[0]
	VeilSync.watch(app, true)
	await app.stream.subscribe("City", "1")
	check(not "playerNpcId" in _asked(made[1])[-1], "sem corpo, a cena é a de quem só assiste")
	app.player_hud.is_active = true
	await tree.process_frame
	await tree.process_frame
	eq(_asked(made[1]).size(), 2, "entrou num corpo: pede de novo, uma vez")
	check("playerNpcId=7" in _asked(made[1])[-1], "diz com que corpo olha")
	app.player_hud.is_active = false
	await tree.process_frame
	await tree.process_frame
	check(not "playerNpcId" in _asked(made[1])[-1], "saiu do corpo: volta a ver tudo")
	app.free()


func test_the_look_of_the_places_is_asked_with_the_body_and_never_without_saying() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /extraordinary/presentation", {"status": 200, "body": {"effects": [], "forms": []}})
	var api := ApiClient.new(transport)
	await api.power_presentation()
	await api.power_presentation(-1)
	await api.power_presentation(7)
	eq(transport.calls.map(func(c: String) -> String: return c.get_slice("presentation", 1)), ["", "?playerNpcId=-1", "?playerNpcId=7"])


func test_a_world_with_nothing_hidden_never_asks_twice() -> void:
	var made := _app()
	var app: App = made[0]
	VeilSync.watch(app, true)
	VeilSync.watch(app, false)
	await app.stream.subscribe("City", "1")
	app.player_hud.is_active = true
	await tree.process_frame
	await tree.process_frame
	eq(_asked(made[1]).size(), 1)
	eq(app.get_node_or_null("VeilSync"), null)
	app.free()


func test_the_map_is_asked_with_the_body_too() -> void:
	var made := _app()
	var app: App = made[0]
	app.stream.viewer = 7
	await app.stream.subscribe("World", "")
	check("scope=World" in _asked(made[1])[-1] and "playerNpcId=7" in _asked(made[1])[-1], "o mapa grande também diz com que corpo se olha")
	app.free()


func test_the_city_asked_ahead_of_the_body_is_the_one_that_body_sees() -> void:
	var made := _app()
	var app: App = made[0]
	await app.stream.prefetch("City", "1", 7)
	check("playerNpcId=7" in _asked(made[1])[-1], "o pedido adiantado já diz o corpo")
	app.stream.viewer = 7
	await app.stream.subscribe("City", "1")
	eq(_asked(made[1]).size(), 1, "e é ele que a assinatura usa")
	app.free()
