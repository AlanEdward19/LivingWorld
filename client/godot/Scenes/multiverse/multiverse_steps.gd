extends RefCounted
## #695: passos de `--steps` da viagem no tempo, para fotos e medidas (só pelo que o jogador aperta):
## mvopen · mvpick:N (instante; negativo conta do fim) · mvfact:N (antes do N-ésimo fato à vista) · mvask (Voltar para este dia) · mvhome
## (Voltar para casa) · mvback (Ainda não) · mvclose · mvgo[:rótulo] (Abrir a passagem; mede os quadros até chegar e segue o roteiro lá) ·
## mvphoto:pasta (a próxima travessia grava uma foto por etapa ali, com o preparo do mvhold; estraga a medida) ·
## mvcancel (a próxima travessia desiste assim que der) · mvinfo (o que a tela diz) · mvname:nome (o da linha nova, depois de mvask) ·
## mvtab:0|1 (régua | as linhas) · mvline:N (escolhe a linha) · mvpin (Fixar para comparar) · mventer (Ir para esta linha) · mvdelete
## (Apagar esta linha) · mvyes (confirma apagar) · mvwalk[:rótulo] (Abrir à minha frente, anda até lá e mede como mvgo) ·
## mvdoor (só abre a passagem na rua) · #1167, quem joga: mvmeans[:object] (abre a régua do poder que atravessa, ou do objeto nas mãos) ·
## mvnext (o passo seguinte da escolha) · mvto:N (o N-ésimo lugar que ele conhece) · mvhold[:segundos] (vai, medindo como mvgo; com segundos, desiste antes) · mvdiary (o que o personagem sabe) ·
## mvcross[:rótulo] (anda até o portal que o mvhold deixou aberto, entra e mede como mvgo) ·
## mvplace:wall (leva o corpo a encarar a parede mais perto) · mvplace:slope (leva-o à ladeira mais forte em volta, virado para cima) ·
## mvother:poder (quem administra dá o poder a quem está mais perto na rua e manda usá-lo; o corpo vai até perto e olha: a passagem dos outros).
## mvcollide[:N] (aba Colisão, na ferramenta de quem administra: Fazer colidir com o N-ésimo) · mvmend (Fechar a fenda de vez) ·
## mvswept[:rótulo] (espera, com a tela fechada, o mundo acabar e o refúgio abrir; mede como mvgo).

const FrameClock := preload("res://Scenes/dev/frame_clock.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Grid := preload("res://Scenes/grid.gd")
const ARRIVE_S := 240.0

static var _cancel := false
static var _photos := ""


## Devolve se o resto do roteiro já foi cumprido no App de chegada.
static func run_step(app: Node, name: String, arg: String, rest: Array) -> bool:
	var gate = app.multiverse
	if name == "mvopen":
		print("mvopen: ", await gate.open())
		return false
	if name == "mvdiary":
		print("mvdiary: ", await gate.open_diary(), " | ", Kit.all_text(gate.diary).replace("\n", " / ") if gate.diary != null else app.toasts.history.back())
		return false
	if name == "mvmeans":
		print("mvmeans: ", await _open_means(app, arg))
		return false
	if name == "mvplace":
		print("mvplace: ", await _place(app, arg))
		return false
	if name == "mvother":
		print("mvother: ", await _other(app, arg))
		return false
	if name == "mvcross":
		return await _cross(app, arg, rest)
	if name == "mvswept":
		var until := Time.get_ticks_msec() + 90000
		while gate.passage == null and Time.get_ticks_msec() < until:
			await app.get_tree().process_frame
		if gate.passage == null:
			print("mvswept: FALHOU, o mundo não mudou em 90 s")
			return false
		return await _measure(app, arg, rest)
	var screen = gate.screen
	if screen == null and name == "mvclose":
		gate.close()
		return false
	if screen == null:
		print("%s: FALHOU, a tela não está aberta" % name)
		return false
	match name:
		"mvcancel": # a próxima travessia desiste assim que der
			_cancel = true
		"mvphoto":
			_photos = arg
		"mvpick":
			var at := int(arg)
			screen.ruler.select(at if at >= 0 else screen.ruler.instants.size() + at)
			await _settle(app, screen)
		"mvfact":
			screen.ruler.select_fact(screen.ruler.facts[clampi(int(arg), 0, screen.ruler.facts.size() - 1)])
			await _settle(app, screen)
		"mvask":
			screen.go_button.pressed.emit()
			await app.get_tree().create_timer(0.4).timeout
		"mvhome":
			await _settle(app, screen)
			if not screen.home_button.visible:
				print("mvhome: FALHOU, quem está aqui já está em casa")
				return false
			screen.home_button.pressed.emit()
			await app.get_tree().create_timer(1.0).timeout
		"mvname":
			screen.line_name.text = arg
		"mvnext":
			screen.next()
			await app.get_tree().create_timer(0.5).timeout
		"mvto":
			screen._pick_place(screen.places[int(arg)])
			await _settle(app, screen)
		"mvtab":
			screen.show_tab(int(arg))
			await _compared(app, screen)
		"mvline":
			screen.lines.tree.select(int(arg))
			await _compared(app, screen)
		"mvpin":
			screen.lines.pin_button.pressed.emit()
			await _compared(app, screen)
		"mventer", "mvdelete":
			var wanted: Button = screen.lines.enter_button if name == "mventer" else screen.lines.delete_button
			if wanted.disabled:
				print("%s: FALHOU, %s" % [name, wanted.tooltip_text])
				return false
			wanted.pressed.emit()
			await app.get_tree().create_timer(1.0).timeout
		"mvyes":
			if not screen.confirm_panel.visible:
				print("mvyes: FALHOU, nada a confirmar")
				return false
			screen.confirm_yes.pressed.emit()
			await app.get_tree().create_timer(1.5).timeout
		"mvwalk", "mvdoor":
			if screen.confirm_walk == null:
				print("%s: FALHOU, sem corpo não há passagem na rua" % name)
				return false
			screen.confirm_walk.pressed.emit()
			await app.get_tree().create_timer(1.2).timeout
			if gate.door == null:
				print("%s: FALHOU, a passagem não se abriu" % name)
				return false
			print("%s: aberta a %.1f m" % [name, gate.door.body_at().distance_to(gate.door.at) * preload("res://Scenes/grid.gd").cell_meters])
			return await _walk_in(app, arg, rest) if name == "mvwalk" else false
		"mvcollide", "mvmend":
			await _incursion(app, screen, name, arg)
		"mvback":
			screen.close_confirm()
		"mvclose":
			gate.close()
		"mvinfo":
			if screen.lines == null: # a régua de quem joga
				print("mvinfo: ", Kit.all_text(screen).replace("\n", " / "), " | instantes=", screen.ruler.instants.size(), " | pode=", not screen.go_button.disabled)
				return false
			print("mvinfo: ", screen.heading.text.get_slice("\n", 0), " | instantes=", screen.ruler.instants.size(), " fatos=", screen.ruler.facts.size(), " ramos=", screen.ruler.branches.size(),
				" | ", Kit.all_text(screen.instant_box).replace("\n", " / "), " | ", Kit.all_text(screen.passage_box).replace("\n", " / "), " | casa=", screen.home_button.text if screen.home_button.visible else "-",
				" | colisão=", (Kit.all_text(screen.incursion.story) + " / " + Kit.all_text(screen.incursion.fate)).replace("\n", " / ") if screen.incursion != null else "-", " | linhas=", screen.lines.tree.rows.map(func(r): return r.universe.name), " | ", screen.lines.summary.text, " | ", " || ".join(screen.lines.sides.map(func(b): return Kit.all_text(b).replace("\n", " / "))))
		"mvhold":
			await _settle(app, screen)
			return await _hold(app, screen, arg, rest)
		"mvgo":
			return await _go(app, screen, arg, rest)
	return false


## Põe o corpo, andando, onde a passagem tem mais dificuldade de se abrir.
static func _place(app: Node, where: String) -> String:
	var actor = app.player_actor()
	if actor == null:
		return "FALHOU, ninguém é conduzido"
	var from := Vector2(actor.position.x, actor.position.z) / Grid.CELL
	var goal := Vector2.INF
	if where == "slope":
		var steepest := 0.0
		for x in range(-12, 13):
			for y in range(-12, 13):
				var rise := _rise(app, from + Vector2(x, y))
				if rise.length() > steepest and app.player_neighborhood(from + Vector2(x, y))[0].is_empty():
					steepest = rise.length()
					goal = from + Vector2(x, y)
	else:
		var walls: Array = app.player_neighborhood(from)[0].map(func(entry): return entry[0])
		if walls.is_empty() and app.world_view.buildings != null: # na rua, sem parede por perto: a do prédio mais próximo
			for node in app.world_view.buildings.nodes.values():
				walls.append_array(node.get_meta("solid", []).map(func(wall): return Rect2(wall.position.x, wall.position.z, wall.size.x, wall.size.z)))
		for wall: Rect2 in walls:
			var nearest := from.clamp(wall.position, wall.end)
			if goal == Vector2.INF or nearest.distance_to(from) < goal.distance_to(from):
				goal = nearest
	if goal == Vector2.INF:
		return "FALHOU, não há %s por perto" % where
	var way := from.direction_to(goal)
	var steps = load("res://Scenes/dev_steps.gd")
	await steps.run(app, ["walkto:%f,%f,%f" % [goal.x, goal.y, 40.0 if where == "slope" else clampf(from.distance_to(goal), 1.5, 40.0)]])
	if where == "slope":
		var at := Vector2(actor.position.x, actor.position.z) / Grid.CELL
		way = _rise(app, at).normalized()
		var up := at + way * 4.0
		await steps.run(app, ["walkto:%f,%f,0.6" % [up.x, up.y]])
		return "ladeira de %.0f graus" % rad_to_deg(atan(_rise(app, at).length()))
	var beyond := goal + way * 3.0 # o que ainda falta é só o olhar: contra a parede o corpo não anda, mas se vira
	await steps.run(app, ["walkto:%f,%f,2.5" % [beyond.x, beyond.y]])
	var there := Vector2(actor.position.x, actor.position.z) / Grid.CELL
	return "parede a %.1f m, dentro=%s" % [there.distance_to(goal) * Grid.cell_meters, app.stage != null and app.stage.active]


## A passagem de quem não é o jogador, vista de perto.
static func _other(app: Node, power: String) -> String:
	var actor = app.player_actor()
	if actor == null:
		return "FALHOU, ninguém é conduzido"
	var chosen = null
	var id := -1
	for other in app.world_view.npc_nodes:
		var node = app.world_view.npc_nodes[other]
		if node == actor or not node.is_visible_in_tree():
			continue
		if chosen == null or node.position.distance_to(actor.position) < chosen.position.distance_to(actor.position):
			chosen = node
			id = int(other)
	if chosen == null:
		return "FALHOU, ninguém à vista"
	var steps = load("res://Scenes/dev_steps.gd")
	var way: Vector3 = actor.position.direction_to(chosen.position)
	var stop: Vector3 = chosen.position - way * Grid.units(5.0)
	if actor.position.distance_to(chosen.position) > Grid.units(6.0):
		await steps.run(app, ["walkto:%f,%f,40" % [stop.x / Grid.CELL, stop.z / Grid.CELL]])
	for verb in ["grant", "invoke"]:
		var response: Dictionary = await app.api.transport.request("POST", "/authoring/npcs/%d/extraordinary/%s" % [id, verb], {"powerId": power})
		if verb == "invoke" and int(response.get("status", 0)) >= 300:
			return "FALHOU, o motor recusou: %s" % response
	var until := Time.get_ticks_msec() + 15000
	while app.multiverse.watch == null and Time.get_ticks_msec() < until:
		await app.get_tree().process_frame
	if not is_instance_valid(chosen):
		return "FALHOU, a pessoa saiu de vista"
	await steps.run(app, ["walkto:%f,%f,0.2" % [chosen.position.x / Grid.CELL, chosen.position.z / Grid.CELL]])
	return "%s a %.1f m, %s" % [app.store.npcs.get(id, {}).get("name", id), actor.position.distance_to(chosen.position) / Grid.CELL * Grid.cell_meters, "à vista" if app.multiverse.watch != null else "FALHOU, ninguém percebeu"]


## Para onde o chão sobe em `at`, e quanto por unidade.
static func _rise(app: Node, at: Vector2) -> Vector2:
	var here := Vector3(at.x, 0, at.y) * Grid.CELL
	var rise := Vector2(app.world_view.ground_at(here + Vector3.RIGHT) - app.world_view.ground_at(here + Vector3.LEFT),
		app.world_view.ground_at(here + Vector3.BACK) - app.world_view.ground_at(here + Vector3.FORWARD)) / 2.0
	return rise if rise.is_finite() else Vector2.ZERO


## Pelo caminho de quem joga: usa o primeiro poder que atravessa, ou a oferta do objeto.
static func _open_means(app: Node, which: String) -> String:
	var hud = app.player_hud
	if which == "object":
		var entry: Array = (await hud._reach_entries()).filter(func(e): return e.kind == hud.PASSAGE_KIND)
		if entry.is_empty():
			return "FALHOU, nada nas mãos atravessa"
		hud.interact(entry[0])
	else:
		var until := Time.get_ticks_msec() + 15000
		while (hud.power_play == null or hud.power_play.view.powers.is_empty()) and Time.get_ticks_msec() < until:
			await app.get_tree().create_timer(0.2).timeout
		var able: Array = hud.power_play.view.powers.filter(func(p): return p.jump or p.cross) if hud.power_play != null else []
		if able.is_empty():
			return "FALHOU, o corpo não tem poder que atravesse"
		await hud.power_play.use(able[0].id)
	for _i in 100:
		if app.multiverse.screen != null:
			await _settle(app, app.multiverse.screen)
			return "aberta"
		await app.get_tree().create_timer(0.1).timeout
	return "FALHOU, a régua não abriu"


## Vai até o mundo se desfazer (e mede a travessia), ou desiste aos `seconds`; conta quem é quem em cada etapa e os piores quadros do preparo.
static func _hold(app: Node, screen, arg: String, rest: Array) -> bool:
	if screen.go_button.disabled:
		print("mvhold: FALHOU, ", Kit.all_text(screen.passage_box).replace("\n", " / "))
		return false
	var gate = app.multiverse
	var from := Time.get_ticks_msec()
	var seconds := float(arg) if arg.is_valid_float() else INF
	screen.go()
	var stage = gate.stage
	var clock: FrameClock = await FrameClock.from_next_frame(app.get_tree())
	var times: Array[float] = []
	var said := {}
	while is_instance_valid(stage) and gate.stage == stage and gate.passage == null:
		await app.get_tree().process_frame
		times.append(clock.tick())
		if is_instance_valid(stage) and (Time.get_ticks_msec() - from) / 1000.0 >= seconds:
			stage.let_go()
		if _photos != "" and is_instance_valid(stage) and stage.state.get("mine") is Dictionary and stage.share() > 0.6 and not said.has("foto" + stage.state.mine.step):
			said["foto" + stage.state.mine.step] = true
			await RenderingServer.frame_post_draw
			app.get_viewport().get_texture().get_image().save_png(_photos.path_join("preparo_%s.png" % String(stage.state.mine.step).to_lower()))
			var portal = app.power_layer.find(stage.glow._portal) if app.power_layer != null and stage.glow._portal != 0 else null
			if portal != null:
				var body = app.player_actor()
				var gap := Vector2(portal.to.x - body.position.x, portal.to.z - body.position.z)
				print("mvhold: a passagem a %.1f m, %.0f graus para o lado, %.1f m acima do pé, tamanho %.1f" % [gap.length() / Grid.CELL * Grid.cell_meters,
					rad_to_deg(Vector2(sin(body.rotation.y), cos(body.rotation.y)).angle_to(gap)), (portal.to.y - body.position.y) / Grid.CELL * Grid.cell_meters, stage.glow.size])
		if is_instance_valid(stage) and stage.state.get("mine") is Dictionary and not said.has(stage.state.mine.step):
			said[stage.state.mine.step] = true
			print("mvhold: aos %.1f s, %s | %s" % [(Time.get_ticks_msec() - from) / 1000.0, stage.ring.step_label.text, Kit.all_text(stage.ring).replace("\n", " / ")])
	var sum: float = times.reduce(func(a, b): return a + b, 0.0)
	var worst: float = times.max() if not times.is_empty() else 0.0
	print("mvhold: preparo de %.1f s, %d quadros, média %.1f ms, acima de 100 ms: %d, pior %.1f ms (o %dº)" % [sum, times.size(), sum / maxi(times.size(), 1) * 1000.0,
		times.filter(func(t): return t > 0.1).size(), worst * 1000.0, times.find(worst) + 1])
	if gate.portals != null and gate.portals.waiting():
		print("mvhold: portal aberto: ", gate.portals._say())
		return false
	if gate.passage == null:
		print("mvhold: ficou: ", app.toasts.history.back() if not app.toasts.history.is_empty() else "")
		return false
	return await _measure(app, arg, rest)


static func _incursion(app: Node, screen, name: String, arg: String) -> void:
	var panel = screen.incursion
	if panel == null:
		print("%s: FALHOU, este servidor não conhece colisões" % name)
		return
	screen.show_tab(2)
	var wanted: Button = panel.close_button
	if name == "mvcollide":
		wanted = panel.start_button
		if arg != "":
			panel.choice.select(int(arg))
	if not wanted.visible:
		print("%s: FALHOU, o botão não está à vista" % name)
		return
	wanted.pressed.emit()
	await app.get_tree().create_timer(0.6).timeout
	screen.confirm_yes.pressed.emit()
	await app.get_tree().create_timer(1.5).timeout
	print("%s: %s" % [name, Kit.all_text(screen.confirm_panel).replace("\n", " / ") if screen.confirm_panel.visible else "feito"])


static func _settle(app: Node, screen) -> void:
	for _i in 200:
		if not screen.preview.is_empty():
			return
		await app.get_tree().create_timer(0.05).timeout
	print("prévia: FALHOU, não chegou em 10 s")


static func _compared(app: Node, screen) -> void:
	for _i in 300:
		if screen.lines == null or screen.lines.summary == null or not screen.lines.summary.text.begins_with("Comparando"):
			return
		await app.get_tree().create_timer(0.05).timeout
	print("comparação: FALHOU, não chegou em 15 s")


## Vira o olhar para a passagem e segura W até entrar.
static func _walk_in(app: Node, label: String, rest: Array) -> bool:
	var gate = app.multiverse
	return await _step_through(app, "mvwalk", label, rest, func() -> Vector2: return gate.door.at if gate.door != null else Vector2.INF)


## O mesmo com o portal que o poder abriu.
static func _cross(app: Node, label: String, rest: Array) -> bool:
	var gate = app.multiverse
	return await _step_through(app, "mvcross", label, rest, func() -> Vector2:
		var view: Dictionary = gate.portals.nearest() if gate.portals != null else {}
		return Vector2(int(view.x) + 0.5, int(view.y) + 0.5) if not view.is_empty() else Vector2.INF)


static func _step_through(app: Node, name: String, label: String, rest: Array, goal: Callable) -> bool:
	var press := InputEventKey.new()
	press.keycode = KEY_W
	press.physical_keycode = KEY_W
	press.pressed = true
	Input.parse_input_event(press)
	var until := Time.get_ticks_msec() + 30000
	while app.multiverse.passage == null and Time.get_ticks_msec() < until:
		var to: Vector2 = goal.call()
		if to == Vector2.INF:
			break
		var me = app.player_actor()
		var way: Vector2 = to - (app.player_hud.fine if app.player_hud.fine != Vector2.INF else Vector2(me.position.x, me.position.z) / Grid.CELL)
		if way.length() > 0.2: # em cima dele o rumo não diz nada
			app.rig.yaw = atan2(-way.x, -way.y)
			app.rig.view_yaw = app.rig.yaw
		await app.get_tree().process_frame
	var release: InputEventKey = press.duplicate()
	release.pressed = false
	Input.parse_input_event(release)
	if app.multiverse.passage == null:
		print("%s: FALHOU, não chegou à passagem; corpo em " % name, app.player_hud.fine, " alvo ", goal.call())
		return false
	return await _measure(app, label, rest)


static func _go(app: Node, screen, label: String, rest: Array) -> bool:
	if screen.confirm_yes == null or not screen.confirm_panel.visible:
		print("mvgo: FALHOU, nada a confirmar")
		return false
	screen.confirm_yes.pressed.emit()
	return await _measure(app, label, rest)


static func _measure(app: Node, label: String, rest: Array) -> bool:
	var boot := app.get_parent()
	var tree := boot.get_tree()
	var clock: FrameClock = await FrameClock.from_next_frame(tree)
	var until := Time.get_ticks_msec() + int(ARRIVE_S * 1000.0)
	var times: Array[float] = []
	var slow: Array = [] ## os mais lentos, com o que a passagem fazia
	var passage = boot.get_node_or_null("Passage")
	var taken := {}
	var before := FrameCost.usec.duplicate()
	while is_instance_valid(passage) and passage.cover.visible and Time.get_ticks_msec() < until:
		await tree.process_frame
		var took := clock.tick()
		times.append(took)
		if _cancel and is_instance_valid(passage) and passage.cancel_button.visible and not passage.cancel_button.disabled:
			passage.cancel_button.pressed.emit()
		if _photos != "" and is_instance_valid(passage):
			await _photograph(boot, passage, label, taken)
		if is_instance_valid(passage):
			slow.append([took, "%.0f ms aos %.1f s (%s%s)" % [took * 1000.0, times.reduce(func(a, b): return a + b, 0.0), passage.stage, _spent(before) if took > 0.05 else ""]])
		before = FrameCost.usec.duplicate()
	var sum: float = times.reduce(func(a, b): return a + b, 0.0)
	_photos = ""
	_cancel = false
	slow.sort_custom(func(a, b): return a[0] > b[0])
	print("mvgo[%s]: %.1f s, %d quadros, média %.1f ms, acima de 100 ms: %d; os piores: %s" % [label, sum, times.size(), sum / maxi(times.size(), 1) * 1000.0,
		times.filter(func(t): return t > 0.1).size(), ", ".join(slow.slice(0, 8).map(func(s): return s[1]))])
	print("mvgo[%s]: memória %.0f MB, %d objetos, %d nós, %d soltos" % [label, Performance.get_monitor(Performance.MEMORY_STATIC) / 1048576.0,
		int(Performance.get_monitor(Performance.OBJECT_COUNT)), int(Performance.get_monitor(Performance.OBJECT_NODE_COUNT)), int(Performance.get_monitor(Performance.OBJECT_ORPHAN_NODE_COUNT))])
	if is_instance_valid(app) and boot.get("app") == app:
		print("mvgo: ficou no mesmo mundo: ", app.toasts.history.back() if not app.toasts.history.is_empty() else "")
		return false
	await load("res://Scenes/dev_steps.gd").run(boot.app, rest)
	return true


static func _photograph(boot: Node, passage, label: String, taken: Dictionary) -> void:
	var key := ""
	if passage.stage == "chegar":
		key = "chegar_%d" % int((1.0 - passage.picture.modulate.a) * 2.0) if passage.cover.visible else ""
	elif passage._progress > 0.3 and not taken.has("andamento"):
		key = "andamento"
	else:
		key = "correr_%d" % int(passage.ran)
	if key == "" or taken.has(key):
		return
	taken[key] = true
	await RenderingServer.frame_post_draw
	boot.get_viewport().get_texture().get_image().save_png(_photos.path_join("%s_%s.png" % [label, key]))


## O que as etapas medidas (`FrameCost`) gastaram no quadro.
static func _spent(before: Dictionary) -> String:
	var parts := ""
	for key in FrameCost.usec:
		var ms := (int(FrameCost.usec[key]) - int(before.get(key, 0))) / 1000.0
		if ms >= 3.0:
			parts += " %s=%.0f" % [key, ms]
	return parts
