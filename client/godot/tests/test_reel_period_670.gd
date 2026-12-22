extends "res://tests/test_base.gd"
## #670: o `period:` da gravação com a lista de períodos chegando DEPOIS do passo. Antes a escolha automática do 1º período,
## ao chegar a lista, passava por cima da pedida e o reel criava "Vila pequena" (40) no lugar da "Vila" (150), saindo com 0.

const MainMenu := preload("res://Scenes/main_menu.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const MenuSteps := preload("res://Scenes/menu/menu_steps.gd")
const ReelSteps := preload("res://Scenes/dev/reel_steps.gd")
const SETTINGS_PATH := "user://test-reel-period.cfg"


## A lista de períodos só responde quando o teste solta (`release`).
class LateList extends "res://tests/fake_transport.gd":
	signal released
	var holding := true

	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		if path == "/periods" and holding:
			await released
		return super.request(method, path, body, extra_headers)

	func release() -> void:
		holding = false
		released.emit()


## O que os passos do menu usam do boot.
class FakeBoot extends Node:
	var menu
	var app
	var quit_fn := Callable()
	var quits := 0

	func quit_gracefully() -> void:
		quits += 1


func _boot() -> FakeBoot:
	var transport := LateList.new()
	for period in [["vila-pequena", 40], ["cidade-media", 150]]:
		transport.on("GET /periods/%s/catalog" % period[0], {"status": 200, "body": {"professionIds": [], "professionNames": {}}})
		transport.on("GET /periods/%s" % period[0], {"status": 200, "body": {},
			"text": '{"periodDefinition":{"Width":2,"Height":2,"Seed":1,"InitialPopulation":%d}}' % period[1]})
	transport.on("GET /periods", {"status": 200, "body": [
		{"periodId": "vila-pequena", "card": {"initialPopulation": 40}}, {"periodId": "cidade-media", "card": {"initialPopulation": 150}}]})
	var boot := FakeBoot.new()
	boot.menu = MainMenu.new()
	boot.menu.api = ApiClient.new(transport)
	boot.menu.api.validate_shapes = false
	boot.menu.probe_delays = [0.0, 0.0]
	boot.menu.settings = GameSettings.load_from(SETTINGS_PATH)
	tree.root.add_child(boot)
	boot.add_child(boot.menu)
	return boot


func _done(boot: FakeBoot) -> void:
	boot.free()
	ReelSteps.asked_period = ""
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS_PATH))


## Roda o roteiro sem esperar; o retorno vira [true] quando ele acaba.
func _run(boot: FakeBoot, steps: Array) -> Array:
	var done := [false]
	var go := func():
		await MenuSteps.run(boot, steps)
		done[0] = true
	go.call()
	return done


func test_the_period_step_waits_for_a_list_that_arrives_after_it() -> void:
	var boot := _boot()
	var done := _run(boot, ["new", "period:cidade-media"])
	for _i in 10:
		await tree.process_frame
	boot.menu.api.transport.release()
	check(await wait_until(func(): return done[0]), "o passo terminou")
	for _i in 10:
		await tree.process_frame
	var wizard = boot.menu.wizard
	eq(wizard.selected_period, "cidade-media", "o período do roteiro, não o 1º da lista")
	check('"InitialPopulation":150' in wizard.draft, "o rascunho é o da Vila de 150: " + wizard.draft)
	eq(boot.quits, 0, "sem recusa")
	_done(boot)


func test_createplay_refuses_another_period_and_quits_with_an_error() -> void:
	var boot := _boot()
	boot.menu.api.transport.holding = false
	await MenuSteps.run(boot, ["new", "period:cidade-media"])
	await boot.menu.wizard.select_period("vila-pequena") # alguém passou por cima da escolha
	await MenuSteps.run(boot, ["createplay"])
	eq(boot.quits, 1, "o roteiro para e fecha o jogo")
	eq(boot.quit_fn.get_bound_arguments(), [1], "código de saída 1")
	eq(boot.menu.api.transport.count_calls("POST /worlds/create"), 0, "nenhum mundo criado")
	_done(boot)


func test_the_period_step_refuses_a_period_the_list_does_not_have() -> void:
	var boot := _boot()
	boot.menu.api.transport.holding = false
	await MenuSteps.run(boot, ["new", "period:nao-existe", "createplay"])
	eq(boot.quits, 1, "recusa uma vez e não segue para o createplay")
	eq(boot.menu.api.transport.count_calls("POST /worlds/create"), 0, "nenhum mundo criado")
	_done(boot)
