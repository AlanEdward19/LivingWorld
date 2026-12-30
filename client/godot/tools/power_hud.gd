extends Node
## #692: fotos do painel de poderes sobre um chão claro e um escuro, com a roda aberta e fechada (só desenvolvimento).
##   godot --path client/godot res://tools/power_hud.tscn -- out=<pasta>

const PlayerFrame := preload("res://Scenes/player_frame.gd")
const PowerHud := preload("res://Scenes/power/power_hud.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const SpeedGauge := preload("res://Scenes/speed/speed_gauge.gd")
const UiTheme := preload("res://Scenes/ui_theme.gd")


func _ready() -> void:
	var out := "user://"
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("out="):
			out = arg.trim_prefix("out=")
	var layer := CanvasLayer.new()
	add_child(layer)
	var back := ColorRect.new()
	back.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	layer.add_child(back)
	var frame := PlayerFrame.new()
	frame.theme = UiTheme.build()
	layer.add_child(frame)
	frame.visible = true
	frame.set_body("Marina Albuquerque", "Parado", {"health": 100, "hunger": 52, "thirst": 100, "sleep": 92})
	var view := PowerHud.new()
	view.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string("res://tests/fixtures/power_presentation.json")))
	frame.add_child(view)
	frame.power_panel = view
	var powers: Array = []
	for id in view.catalog.effects:
		if powers.size() < 7:
			powers.append({"id": id, "mode": "Active", "effectId": id, "readyInMs": 6400 if powers.size() == 2 else 0, "usable": not powers.size() in [2, 5]})
	var forms: Array = [{"id": "solar", "active": true, "known": true, "usable": false, "drainPerSecond": 0.5, "durationMs": 90000},
		{"id": "abissal", "known": true, "usable": true, "drainPerSecond": 1.5}, {"id": "terceira", "known": false, "usable": false, "refusal": "conflict: formId: ainda não aprendeu esta forma"},
		{"id": "maré-alta", "known": true, "usable": false, "readyInMs": 42000}]
	view.set_view({"energy": 62.0, "energyMax": 100.0, "formId": "solar", "formEndsInMs": 74000, "powers": powers, "forms": forms, "charging": true})
	for shot in [["dia", Color("a8b48a"), false], ["noite", Color("141a26"), false], ["roda", Color("6d7a5c"), true]]:
		back.color = shot[1]
		if shot[2]:
			view.open_wheel()
			view.aim_wheel(Vector2(30, 40))
		for i in 8:
			await get_tree().process_frame
		get_viewport().get_texture().get_image().save_png(out.path_join("hud-%s.png" % shot[0]))
	# #1361: quem corre: o fôlego no painel e no medidor, e a roda dele
	view.close_wheel(false)
	view.set_view({"energy": 0.0, "energyMax": 0.0, "charges": false, "breath": 0.46, "forms": [], "powers": [
		{"id": "corrida", "name": "Passo do poente", "mode": "Passive", "effects": ["movement.sprint:260"], "readyInMs": 0, "usable": true},
		{"id": "salto", "name": "Salto", "mode": "Active", "effects": ["movement.leap:30:12"], "readyInMs": 0, "usable": true},
		{"id": "olhos", "name": "Calor nos olhos", "mode": "Active", "effects": ["combat.beam:calor:30:12"], "readyInMs": 2400, "usable": false}]})
	var gauge := SpeedGauge.new()
	frame.add_child(gauge)
	for i in 90:
		view.gauged = true # como no jogo: correndo, o fôlego está só no centro
		gauge.show_run(212.0, 0.82, 9.0, 1.0 / 30.0, 0.46, 80)
	for shot in [["folego", false], ["folego-roda", true]]:
		if shot[1]:
			view.open_wheel()
			view.aim_wheel(Vector2(30, 40))
		for i in 8:
			await get_tree().process_frame
		get_viewport().get_texture().get_image().save_png(out.path_join("hud-%s.png" % shot[0]))
	get_tree().quit()
