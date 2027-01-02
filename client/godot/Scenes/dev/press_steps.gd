extends RefCounted
## #1566 (só captura): `jornal:quem` joga com alguém do povo escondido; `jornal:<pasta>,<rótulo>[,idioma]` abre o jornal de quem se joga e fotografa cada jornal em cada meio que o motor oferece agora.

const Screens := preload("res://Scenes/dev/screen_steps.gd")
const Lang := preload("res://lang/lang.gd")


static func run(app: Node, arg: String) -> void:
	if arg == "quem": # `jornal:quem` joga com alguém do povo escondido (a primeira moldura), que é quem lê o jornal dele
		var shown: Dictionary = await app.api.power_pictures(-1)
		var faces: Array = shown.get("body", {}).get("shown", {}).get("portraits", []) if shown.get("body") is Dictionary else []
		if not faces.is_empty():
			await app.select_npc(int(faces[0]))
			await app.incarnate(int(faces[0]))
		return
	var parts := arg.split(",")
	if parts.size() > 2:
		Lang.use(parts[2])
	var view: Control = app.press_button.press
	if not await view.open():
		print("jornal: este mundo não tem")
		return
	for one in view.data.outlets:
		print("jornal: ", one.name, " meios=", one.channels, " edições=", one.editions.size())
		view.outlet_id = one.id
		for way in one.channels if not one.channels.is_empty() else [""]:
			view.channel = way
			view._draw_page()
			await Screens.shot(app.get_tree(), "%s/%s-%s-%s.png" % [parts[0], parts[1], one.id, way], Vector2i(1600, 900))
	view.close()
