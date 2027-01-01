extends RefCounted
## #46: passos dos editores do criador, no roteiro do menu (`menu_steps.gd` chama com o prefixo `creator-`; só com --steps):
##   creator-family              abre "Criar famílias" com uma família
##   creator-home                desenha a casa da família (com creator-family aberto)
##   creator-plan:<n>            abre a planta do n-ésimo local de trabalho do rascunho
##   creator-sample:<casa|loja>  põe na folha o desenho de exemplo e mostra o andar 0
##   creator-floor:<n>           mostra o andar
##   creator-tool:<id>           escolhe a ferramenta (room, erase, wall, door, street, stair, piece, drop)
##   creator-cell:<x>,<y>        aperta a célula com a ferramenta de agora
##   creator-effect:<token>      acrescenta um efeito ao poder aberto
##   creator-powers              abre "Criar poderes" · creator-genetics  liga a herança do poder aberto
##   creator-type:<nome>         cria um tipo de prédio próprio no Personalizar, com móveis e cômodos do lugar
##   creator-magic               abre "Mudar o mundo mágico" com as casas e o dinheiro escolhidos (#1371)
##   creator-scroll:<px>         rola o Personalizar
##   creator-save:<nome>         guarda o modelo na tela aberta · creator-done  conclui a tela aberta
##   creator-card, creator-tab, creator-slide…  o criador de poderes (`power_maker_steps.gd`)
##   creator-says                imprime a conferência do servidor na tela aberta

const PowerMakerSteps := preload("res://Scenes/dev/power_maker_steps.gd")
const HOUSE := {"Floors": [{"Rows": ["aaabbb", "aaabbb", "aaabbb", "aaabbb", "aaabbb"], "Rooms": {"a": "sala", "b": "quarto"}, "Doors": [[2, 2, 3, 2]]},
	{"Rows": ["cccddd", "cccddd", "cccddd", "cccddd", "cccddd"], "Rooms": {"c": "quarto"}, "Doors": [[2, 2, 3, 2]]}], "Door": [1, 4], "Stair": [5, 0],
	"Furniture": [{"Id": "table", "Floor": 0, "X": 0, "Y": 0}, {"Id": "bench", "Floor": 0, "X": 0, "Y": 2, "Facing": 90}, {"Id": "chest", "Floor": 1, "X": 0, "Y": 0}]}
const SHOP := {"Floors": [{"Rows": ["aaaaa", "aaaaa", "aaaaa", "aaaaa"], "Rooms": {"a": "oficina"}}], "Door": [2, 3],
	"Furniture": [{"Id": "counter", "Floor": 0, "X": 0, "Y": 0}, {"Id": "counter", "Floor": 0, "X": 4, "Y": 0}, {"Id": "anvil", "Floor": 0, "X": 2, "Y": 0}]}


static func run(boot: Node, name: String, arg: String) -> void:
	var menu = boot.menu
	var screen = _screen(menu)
	match name:
		"family":
			menu.show_family_builder()
			if menu.family_builder.families.is_empty():
				menu.family_builder.add_family()
		"home":
			menu.family_builder.draw_home()
		"plan":
			menu.show_plan_editor(int(arg))
		"sample":
			screen.open(HOUSE if arg == "casa" else SHOP)
		"floor":
			screen.show_level(int(arg))
		"tool":
			screen.choose_tool(arg)
		"cell":
			screen._on_cell(Vector2i(int(arg.get_slice(",", 0)), int(arg.get_slice(",", 1))), false)
		"powers":
			await menu.show_power_editor()
		"effect":
			screen.powers[screen.index]["Effects"].append(arg)
			screen.rebuild()
			screen.changed()
		"genetics":
			screen.powers[screen.index]["Genetics"] = {"Mode": "Recessive", "AlleleFrequency": 0.05}
			screen.rebuild()
			screen.changed()
		"type":
			var panel = menu.wizard.custom.building_types
			var kinds: Array = preload("res://Scenes/world_editor.gd").room_kinds(menu.wizard.draft)
			panel.apply({"id": -1, "name": arg, "furnishings": ["table", "bench", "shelf"], "rooms": kinds.slice(0, 2)})
		"magic":
			var magic = menu.wizard.custom.magic
			if magic.join.visible: # #1435: o pacote do jogo se liga aqui
				magic.join.button_pressed = true
			await magic._open(true)
			magic.set_houses("school", magic._first_houses("school"))
			magic.say_name("wands", "Varetas da Nair")
			magic._rebuild()
		"scroll":
			menu.wizard.custom_scroll.scroll_vertical = int(arg)
		"save":
			screen.shelf.name_edit.text = arg
			await screen.shelf.save()
		"done":
			screen.finish()
		"says":
			await boot.get_tree().create_timer(1.0).timeout
			print("criador: ", (screen.message if screen.get("message") != null else screen.status).text, " ", screen.counts.text.replace("\n", " | ") if screen.get("counts") != null else "")
		_:
			if screen == null or screen.get("tuning") == null or not await PowerMakerSteps.run(screen, name, arg): # #1440
				push_error("passo do criador desconhecido: " + name)


static func _screen(menu: Node) -> Node:
	if menu.family_builder != null:
		return menu.family_builder.plan_editor if menu.family_builder.plan_editor != null else menu.family_builder
	return menu.creator_screen
