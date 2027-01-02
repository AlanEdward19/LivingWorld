extends RefCounted
## #1371: liga ao jogo o que o mundo diz dos lugares mágicos (`Presentation.places` e `rails`): a casca dos prédios e a linha do trem. Sem eles, nada nasce.

const Look := preload("res://Scenes/render/arcane_look.gd")
const Rails := preload("res://Scenes/render/arcane_rails.gd")


static func learn(app, raw: Variant) -> void:
	var view = app.world_view
	if Look.learn(raw):
		view.far.repaint() # #1600
		for id in view.buildings.nodes.keys():
			var info: Variant = app.store.buildings.get(id)
			if info != null and Look.has(info):
				view.buildings._stale[id] = true # a planta e o estado são os mesmos: quem mudou foi a casca
				view.buildings.redraw(info, app.store.building_states.get(id, {}))
	for old in view.get_children():
		if old is Rails:
			old.queue_free()
	for line: Dictionary in Rails.lines(raw):
		var rails := Rails.new()
		rails.ground_at = view.ground_at
		rails.clock_ms = func() -> float: return view.npcs.clock.tick * 3600000.0
		rails.school_here = func() -> bool: return app.store.kind == "City" and app.store.buildings.values().any(func(b: Dictionary) -> bool: return Look.has(b) and Look.places[int(b.type)].kind == "castle")
		rails.setup(line)
		view.add_child(rails)
