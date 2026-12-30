extends RefCounted
## #1368 (só com --steps): dar e tirar poder pela tela, como o jogador faria.
##   gift:me · gift:mate · gift:mate,take   abre a janela pelo menu de quem joga, ou pela ficha de quem mora junto (ou da primeira pessoa à vista)
##   gift:pick,<id>[,<origem>]     põe o poder à vista · gift:send  confirma e imprime o que a janela disse
##   gift:new,<nome>               abre o editor e dá o nome · gift:keep  conclui · gift:close  fecha
##   creatorpower:<id>[,<origem>]  na etapa Poderes do criador de personagem, escolhe (ou desfaz) o poder

static func run(app: Node, name: String, arg: String) -> void:
	var a := arg.split(",")
	if name == "creatorpower":
		var shelf = app.creator.designer.powers
		if shelf.pick(a[0], a[1] if a.size() > 1 else ""):
			shelf.press()
		else:
			push_error("creatorpower: sem o poder %s" % a[0])
		return
	match a[0]:
		"me":
			await app.player_menu.choose("powers")
		"mate":
			var who: int = int(app.player_hud.housemates[0].id) if not app.player_hud.housemates.is_empty() else int(app.world_view.npc_nodes.keys().filter(func(id): return id != app.player_hud.npc_id)[0])
			await app.select_npc(who)
			await app.inspector.choose("take_power" if a.size() > 1 else "give_power")
		"pick":
			if not app.power_gift.catalog.pick(a[1], a[2] if a.size() > 2 else ""):
				push_error("gift: sem o poder %s na lista" % a[1])
		"send":
			await app.power_gift._send(app.power_gift.catalog.power(), app.power_gift.catalog.origin())
			print("gift: ", app.power_gift.status.text)
		"new":
			var catalog = app.power_gift.catalog
			await catalog.open_editor()
			catalog.editor.powers[0].Id = a[1]
			catalog.editor.select(0)
			while catalog.editor.error == "conferindo":
				await app.get_tree().process_frame
			print("gift: editor ", catalog.editor.status.text)
		"keep":
			await app.power_gift.catalog._keep(app.power_gift.catalog.editor.powers)
			print("gift: criado ", app.power_gift.catalog.power().get("name"))
		"close":
			app.power_gift.close()
		_:
			push_error("gift: passo desconhecido " + arg)
