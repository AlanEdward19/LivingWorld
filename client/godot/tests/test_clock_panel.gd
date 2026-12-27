extends "res://tests/test_base.gd"

const Panels := preload("res://Scenes/panels.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")


func test_buttons_call_routes_and_show_status() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /simulation/", {"status": 200, "body": null})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": true, "ticksPerSecond": 2.0, "atMs": 48 * 3600000, "tickDeltaMs": 3600000, "year": 0}})
	var panel := Panels.ClockPanel.new()
	var api := ApiClient.new(transport)
	api.validate_shapes = false
	panel.api = api

	await panel.command("pause")
	await panel.command("resume")
	await panel.set_speed(4.0)
	await panel.command("step")

	var posts: Array = transport.calls.filter(func(c): return c.begins_with("POST"))
	eq(posts, ["POST /simulation/pause", "POST /simulation/resume", "POST /simulation/speed", "POST /simulation/step"])
	check("PAUSADO" in panel.status_text and "tick 48" in panel.status_text, "estado vem de /simulation/status: " + panel.status_text)
	panel.free()


func _status(paused: bool) -> Dictionary:
	return {"status": 200, "body": {"isPaused": paused, "ticksPerSecond": 20.0, "atMs": 48 * 3600000, "tickDeltaMs": 50, "year": 0}}


## #1033: o tempo que volta a andar sem este jogo pedir é dito uma vez; o que ele mesmo soltou, não.
func test_time_that_runs_again_by_itself_is_told_once() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /simulation/", {"status": 200, "body": null})
	var panel := Panels.ClockPanel.new()
	panel.api = ApiClient.new(transport)
	panel.api.validate_shapes = false
	var told := [0]
	panel.released.connect(func(): told[0] += 1)

	transport.on("GET /simulation/status", _status(true))
	await panel.command("pause")
	for _i in 200: # mais que as 168 voltas de antes: parado enquanto o motor disser parado
		await panel.refresh()
	eq(told[0], 0, "parado: nada a dizer")
	transport.on("GET /simulation/status", _status(false))
	await panel.refresh()
	await panel.refresh()
	eq(told[0], 1, "voltou a andar sozinho: uma vez")

	transport.on("GET /simulation/status", _status(true))
	await panel.command("pause")
	transport.on("GET /simulation/status", _status(false))
	await panel.command("resume")
	eq(told[0], 1, "quem pediu não é avisado")
	transport.on("GET /simulation/status", _status(true))
	await panel.refresh()
	transport.on("GET /simulation/status", _status(false))
	await panel.choose(1)
	eq(told[0], 1, "escolher a velocidade também é pedir")
	panel.free()
