extends RefCounted
## Roteiro de desenvolvimento para capturas e demonstrações automáticas:
##   godot --path client/godot -- --steps "wait:2;shot:/tmp/a.png;city;wait:2;shot:/tmp/b.png;enter:0;quit"
## Passos (#264, modo comprar: buy · buytab:buy|mine|build · buycat · buyitem:id · buyfind:id[,cômodo] · buyat:X,Y[,giro] · buyface:graus · buyask · buyclick · buycmd:verbo · buyhome · buycut:cômodo · buyedgefind:op · buyextendfind · buytool:nome · buypaint:id · buyroomcell:tipo · buymovefind:N · buyonpiece:N · mousepos:X,Y · mousebuy · golocal:X,Y · partner) · (#452: light:HH[,estação[,clear]] · #272: waitbell:S · visit:Nome · annex:W,H · #269: sky · places · #258: goto:X,Y · skip:S · delta:MS · speed:N · #260: speedinfo · lamps · walls): wait:s · shot:caminho · city (entra na 1ª cidade) · world · enter:ID · exit · floor:N · zoom:fator ·
##         yaw:graus · list · select:ID · brain:ID · whatif:fome · talk:ID · gametalk:ID (conversa do modo jogador, #237) · talkhome (#631: com quem mora junto e está perto, pelo E) · talkframe (#631: a conversa na tela, medida) · pick:N (fala N do motor) · pickid:id (#455) · say:texto · timesay:texto (mede quanto a UI espera) · bio:ID · chronicle · reports · player:ID · switch (#252: troca para a outra pessoa da casa) · useverb:Objeto|Uso (#255: usa ou enfileira o uso do móvel) · needs (#255: barras, dica, ação e fila) · waituse:S · cancelq:N · where (#252: onde está o corpo) · use:texto (#252: usa a oferta do motor com esse texto) · act:Nome · creator · creatorstep:N (etapa do criador, #222) · creatorrandom · creatorset:campo=valor,... · creatorcreate (AD-197t) · skiptil:day|night (#529: acelera até o dia claro ou a noite) · creatorpick:N (AD-197q) · materialize (aperta Ver em detalhe) · demo:janela (mostra uma janela com dados de exemplo) · size:LxA · treasury · trades:ID · tech:CULTURA · admin:motivo (pausa com o console) · adminsearch:texto · follow · near:zoom · selectfirst · building · next · watch · benchbig:N · third/first (câmera do jogador, AD-197d) · cam:first|third (só o modo, AD-197o) · playstreet (encarna quem está na rua) · unplayer (sai do personagem; medida pareada) · stacks (conta pessoas sobrepostas, AD-197r) · xray · plan · street · lot · ground (AD-177) · roads · walker · walkloop:S (#248: anda S s virando o olhar e mede puxões) · walkstats[:reset] · clipwatch:S[,rótulo[,pasta]] (#589: corpo atravessando chão/móvel/parede, quadro a quadro) · heat (AD-181) · pause (menu de pausa) · tips:N (dica N) · mvopen, mvpick... (#695, ver multiverse_steps.gd) · help · pausequit (#1384: abre a pausa e aperta "Sair do jogo") · tomenu (#542: volta ao menu; os passos seguintes são do menu) · quit. Não é usado em produção (sem --steps nada roda).


const VisualLevels := preload("res://Scenes/render/visual_levels.gd")
const Registry := preload("res://Store/entity_registry.gd")
const FireParse := preload("res://Store/observable_parse.gd")
const Grid := preload("res://Scenes/grid.gd")
const VehicleModelsRef := preload("res://Scenes/render/vehicle_models.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const HouseScene := preload("res://Scenes/dev/house_scene.gd") ## #828: a casa medida (entrar no corpo, provar que está dentro)
const PlazaScene := preload("res://Scenes/dev/plaza_scene.gd") ## #1320: a praça medida (a mesma pessoa no mesmo tick)
const FrameClock := preload("res://Scenes/dev/frame_clock.gd") ## #794: a medida de FPS pelo relógio (o delta do motor para em 133 ms)
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const SocialMenu := preload("res://Scenes/social_menu.gd")
const RiftStep := preload("res://Scenes/dev/rift_step.gd")
const NatureStep := preload("res://Scenes/dev/nature_step.gd") ## #1427
const ReelSteps := preload("res://Scenes/dev/reel_steps.gd") ## #591: os passos da gravação de gameplay (rec, cut, snap, orbit...)
const MultiverseSteps := preload("res://Scenes/multiverse/multiverse_steps.gd") ## #695
const BankScene := preload("res://Scenes/dev/bank_scene.gd") ## #611: gente na beira do rio (captura e varredura)
const CarryScene := preload("res://Scenes/dev/carry_scene.gd") ## #47: a multidão do `stress` com peças inventadas
const TalkProbe := preload("res://Scenes/dev/talk_probe.gd") ## #631: a conversa do corpo medida na tela


static func parse(args: PackedStringArray) -> Array:
	return preload("res://Scenes/dev/step_args.gd").parse(args)


static func _print_warning(text: String) -> void:
	print("aviso: ", text)


static func _need_line(sheet: Dictionary) -> String:
	var line := PackedStringArray()
	for key in ["health", "hunger", "thirst", "sleep", "social"]:
		line.append("%s=%s" % [key, sheet.get(key)])
	for row in sheet.get("catalogNeeds", []):
		line.append("%s=%d%s" % [row.id, int(row.value), "!" if bool(row.urgent) else ""])
	return " ".join(line)


## #265: o transporte do móvel como o motor o diz, numa linha por assunto.
static func _print_haul(reply: Dictionary) -> void:
	if not reply.ok or not reply.body is Dictionary or not reply.body.get("haul") is Dictionary:
		print("homeview: sem transporte (", reply.get("status"), ")")
		return
	var haul: Dictionary = reply.body.haul
	print("homeview: dinheiro=", reply.body.get("wallet"), " loja=", haul.get("shopFront"), " casa=", haul.get("homeFront"), " alcance=", haul.get("reachM"), " m")
	for data in haul.get("parcels", []):
		var ok_verbs: Array = []
		var no_verbs: Array = []
		for action in data.get("actions", []):
			if bool(action.ok):
				ok_verbs.append(String(action.verb))
			else:
				no_verbs.append("%s(%s)" % [String(action.verb), String(action.get("reason", ""))])
		print("homeview: pedido ", data.seq, " ", data.name, " ", data.where, " ", data.kg, " kg ", data.liters, " L | vale: ", ok_verbs, " | não vale: ", no_verbs)
	if haul.get("car") is Dictionary:
		print("homeview: carro ", haul.car.get("x"), ",", haul.car.get("y"), " dirigindo=", haul.car.get("driving"), " carga=", haul.car.get("loadKg"), "/", haul.car.get("trunkKg"), " kg")
	for courier in haul.get("couriers", []):
		print("homeview: entregador ", courier.get("name"), " sai em ", courier.get("startsInMs"), " ms, chega em ", courier.get("arrivesInMs"), " ms, rota de ", courier.get("path", []).size(), " células")


static func _print_needs(app: Node) -> void:
	app.player_hud.api.invalidate_npc(app.player_hud.npc_id)
	var sheet: Dictionary = (await app.player_hud.api.npc_detail(app.player_hud.npc_id)).body
	print("needs: [", app.player_frame.clock_label.text, "] ", app.player_hud.npc_name, " ", _need_line(sheet), " | dica: ", PlayerFrame.hint_line(sheet.get("needHint")), " | busy: ", app.player_hud.busy.action, "/",
		app.player_hud.busy.phase, "/", app.player_hud.busy.label, " | fila: ", app.player_frame.queue_label.text.replace("\n", " "))


## #262: o humor do corpo e da outra pessoa pela ficha do motor, e o que o cartão do jogador mostra (rosto, linha da emoção, momentos).
static func _print_mood(app: Node) -> void:
	var who: Array = [[app.player_hud.npc_id, app.player_hud.npc_name]]
	for housemate in app.player_hud.housemates:
		who.append([int(housemate.id), String(housemate.name)])
	for entry in who:
		app.player_hud.api.invalidate_npc(int(entry[0]))
		var sheet: Dictionary = (await app.player_hud.api.npc_detail(int(entry[0]))).body
		var mood: Variant = sheet.get("mood")
		if not mood is Dictionary:
			print("mood: ", entry[1], " (sem humor do motor)")
			continue
		var moments: Array = mood.moments.map(func(m): return "%s %+.0f%s" % [m.name, float(m.weight), (" · " + PlayerFrame.remaining_text(m.get("remainingMs"))) if m.get("remainingMs") != null else ""])
		print("mood: ", entry[1], " ", mood.emotionName, " (", mood.emotion, ", rosto ", mood.get("face"), ") nota ", mood.score, " ", mood.get("label"), " | momentos: ", moments, " | aspiração: ", mood.get("aspirationName"),
			" ", mood.points, " pts | desejos: ", mood.wishes.map(func(w): return w.text), " | cumpridos: ", mood.recent.map(func(d): return d.text), " | dominante do observável: ", sheet.get("dominantEmotion"))
	print("mood-card: [", app.player_frame.clock_label.text, "] ", app.player_frame.mood_label.text if app.player_frame.mood_row.visible else "(sem linha de humor)", " | ",
		app.player_frame.moments_box.get_children().map(func(l): return String(l.text)))


## #259: a linha da interação social `interaction` (trecho do nome) da pessoa `person` (trecho do nome), pelo menu "Interagir ▸" da oferta do motor.
static func _social_line(app: Node, person: String, interaction: String) -> Dictionary:
	var entries: Array = await app.player_hud._reach_entries()
	for entry in entries:
		if String(entry.get("verb", "")) != "social_menu" or not person.to_lower() in String(entry.text).to_lower():
			continue
		for cat in SocialMenu.category_entries(entry):
			if String(cat.get("verb", "")) != "social_cat":
				continue
			for line in SocialMenu.interaction_entries(cat):
				if (String(line.verb).begins_with("social:") or String(line.verb) in ["call", "wait_use"]) and interaction.to_lower() in String(line.text).to_lower(): # #268: Chamar e Esperar terminar também
					return line
	return {}


static var auto_close_s := 0.0 ## playtest 14: `autoclose:S` o `until` fecha a roda (o jornal de vagas segura o tempo, #240) se o relógio ficou parado S s reais com ela aberta, como o jogador que aperta Esc
static var keep_speed := 0 ## playtest 9: `keepspeed:300` faz o `until` reapertar a velocidade quando o motor a desce a 1× (alarme, campainha...), como o jogador reaperta


## #280: `nome:argumento`; o argumento é TUDO depois do primeiro ":" (`until:2 07:30` perdia os minutos com get_slice e virava 07:00).
static func split_step(step: String) -> Array:
	var cut := step.find(":")
	return [step, ""] if cut < 0 else [step.substr(0, cut), step.substr(cut + 1)]


## #271: os minutos de mundo do relógio da tela ("Dia 2 · 07:30" → dia × 24 h + hora); -1 sem relógio legível.
static func clock_minutes(text: String) -> int:
	var m := RegEx.create_from_string("Dia (\\d+) · (\\d+):(\\d+)").search(text)
	return -1 if m == null else int(m.get_string(1)) * 24 * 60 + int(m.get_string(2)) * 60 + int(m.get_string(3))


## #267/#271: o veredito do `until:<dia> <hh:mm> [limite]` a cada leitura do relógio, só em HORAS DE MUNDO desde a primeira leitura (`first_min`; o tempo real não entra:
## 1×, pausa ou 300× dão o mesmo): "" segue esperando; "chegou"; ou o limite (padrão 72 h de mundo).
static func until_verdict(arg: String, first_min: int, now_min: int) -> String:
	var parts := arg.split(" ")
	var want := int(parts[0]) * 24 * 60 + int(parts[1].get_slice(":", 0)) * 60 + int(parts[1].get_slice(":", 1))
	var cap_hours := float(parts[2]) if parts.size() > 2 else 72.0
	if now_min >= want:
		return "chegou"
	if float(now_min - first_min) / 60.0 > cap_hours:
		return "limite de %d h de mundo" % int(cap_hours)
	return ""


static func run(app: Node, steps: Array) -> void:
	for step in steps:
		var parsed := split_step(step)
		var name: String = parsed[0]
		var arg: String = parsed[1]
		match name:
			"wait":
				await app.get_tree().create_timer(float(arg)).timeout
			"shot":
				await RenderingServer.frame_post_draw
				app.get_viewport().get_texture().get_image().save_png(arg)
				print("shot ", arg)
				if app.get_node_or_null("FrameMeter") != null:
					app.get_node("FrameMeter").ignore(3) # o PNG custa ~130 ms: não é quadro do jogo
			"gente": # #1188: `gente:espera`, `gente:cena,<pasta>,<rótulo>` e `gente:perto,<pasta>,<rótulo>` (`Scenes/dev/people_steps.gd`)
				await load("res://Scenes/dev/people_steps.gd").run(app, arg)
			"rua": # #257: `rua:<cidade>,<metros>` e `rua:conta` (`Scenes/dev/crowd_steps.gd`)
				await load("res://Scenes/dev/crowd_steps.gd").run(app, arg)
			"escada": # #182: `escada:entra`, `escada:prova,<pasta>,<rótulo>[,first|third]` e `escada:olha,<pasta>,<rótulo>` (`Scenes/dev/stair_steps.gd`)
				await load("res://Scenes/dev/stair_steps.gd").run(app, arg)
			"jornal": # #1566: `jornal:<pasta>,<rótulo>[,idioma]` (`Scenes/dev/press_steps.gd`)
				await load("res://Scenes/dev/press_steps.gd").run(app, arg)
			"golpe": # #1460: `golpe:perto`, `golpe:bate[,n]`, `golpe:diz` (`Scenes/dev/blow_steps.gd`)
				await load("res://Scenes/dev/blow_steps.gd").run(app, arg)
			"hudrects": # #543: `hudrects[:rótulo]` conta, no HUD do jogador de agora, as sobreposições entre os elementos, com os popups e com o miolo (40% x 40%)
				var frame = app.player_frame
				var view: Vector2 = app.get_viewport().get_visible_rect().size
				var rects: Dictionary = {}
				var named := {"card": frame.card, "busy": frame.busy_panel, "relation": frame.relation, "hints": frame.hints, "prompt": frame.prompt,
					"guard": frame.guard_label, "cooldown": frame.cooldown, "clock": frame.clock_label, "goal": frame.goal_label, "speed": frame.top_box}
				for key in named:
					if named[key] != null and named[key].is_visible_in_tree() and named[key].size.x > 0.0:
						rects[key] = named[key].get_global_rect()
				var toast_i := 0
				for child in app.toasts.get_children():
					if child is Control and child.visible and not child.is_queued_for_deletion():
						rects["toast%d" % toast_i] = child.get_global_rect()
						toast_i += 1
				var popups := {}
				for key in ["guide", "return_panel"]:
					var node = frame.get(key)
					if node != null and node.is_visible_in_tree():
						popups[key] = node.get_global_rect()
				var middle := Rect2(view * 0.3, view * 0.4)
				var hits: Array = []
				var keys := rects.keys()
				for i in keys.size():
					if (rects[keys[i]] as Rect2).intersects(middle):
						hits.append("%s/miolo" % keys[i])
					for other in popups:
						if (rects[keys[i]] as Rect2).intersects(popups[other]):
							hits.append("%s/%s" % [keys[i], other])
					for j in range(i + 1, keys.size()):
						if (rects[keys[i]] as Rect2).intersects(rects[keys[j]]):
							hits.append("%s/%s" % [keys[i], keys[j]])
				print("hudrects %s: %d sobreposições %s · %s" % [arg, hits.size(), hits, keys])
			"busybar": # #543: `busybar[:rótulo]` imprime o valor da barra da ação (o teste da pausa: 5 s parado, 0% de variação)
				print("busybar %s: %.4f %s visível=%s" % [arg, float(app.player_frame.busy_bar.value), app.player_frame.busy_label.text, app.player_frame.busy_panel.is_visible_in_tree()])
			"talkhome": # #543/#631: só medição: a conversa de jogo com quem mora junto e está mais perto do corpo, como no jogo: o corpo vai até a pessoa e puxa conversa pelo E (o motor valida o alcance)
				var mate: int = await TalkProbe.talk_near(app)
				print("talkhome: ", mate, " ", app.registry.person_name(mate), " aberta=", app.conversation.is_open)
				for i in 30: # a câmera assenta no par (molas de ~0,1 s; dentro de casa, ~0,8 s)
					await app.get_tree().process_frame
				print(TalkProbe.line(TalkProbe.measure(app)))
			"talkframe": # #631/#658: a conversa aberta na tela: interlocutor no quadro e longe do painel, corpo fora dele, realce, rótulo do andar
				print(TalkProbe.line(TalkProbe.measure(app)))
			"talklines": # #543: as falas da conversa e quantas vezes cada resposta aparece na janela
				var shown: Array = []
				for label in app.conversation.find_children("*", "Label", true, false):
					if (label as Label).is_visible_in_tree() and (label as Label).text != "":
						shown.append((label as Label).text)
				var dup := 0
				for line in app.conversation.lines:
					if line.who != "Você" and shown.filter(func(t): return String(line.text) in t).size() > 1:
						dup += 1
				print("talklines: jogador=%d respostas=%d repetidas=%d %s" % [app.conversation.lines.filter(func(l): return l.who == "Você").size(),
					app.conversation.lines.filter(func(l): return l.who != "Você").size(), dup, app.conversation.lines.map(func(l): return "%s: %s" % [l.who, l.text])])
			"aside": # #1225: `aside:X,Y` move a câmera até a pessoa escolhida ficar no ponto X,Y da tela (px lógicos); `aside:-60` = a 60 px da ficha
				var who: Node3D = app.director.person_node(app.selected_npc)
				if who != null:
					var xy: PackedStringArray = arg.split(",")
					var spot: Vector2 = Vector2(float(xy[0]), float(xy[1])) if xy.size() > 1 else app.inspector.get_global_rect().position + Vector2(float(arg), 120)
					var eye: Camera3D = app.rig.camera
					var ray := eye.project_ray_origin(spot)
					var toward := eye.project_ray_normal(spot)
					var ground := ray + toward * ((who.global_position.y - ray.y) / toward.y)
					app.rig.focus(app.rig.target + who.global_position - ground)
			"controls": # #1190: `controls[:rótulo]` conta os botões à vista na barra do topo e na ficha de quem observa
				var seen := func(root: Node) -> Array:
					return root.find_children("*", "BaseButton", true, false).filter(func(b): return b.is_visible_in_tree()).map(func(b): return b.text.strip_edges())
				print("controls %s: barra=%s ficha=%s tela=%d" % [arg, seen.call(app.top_bar), seen.call(app.inspector), seen.call(app._ui).size()])
			"city": # `city:<id>` entra nessa cidade (AD-193: a fumaça escolhe a que tem obra); sem id, a primeira
				var ids: Array = app.store.cities.keys()
				if arg != "":
					await app.enter_scope("City", arg)
				elif ids.size() > 0:
					await app.enter_scope("City", ids[0])
			"world":
				await app.enter_scope("World", "")
			"enter":
				await app.enter_building(int(arg))
			"exit":
				await app.exit_building()
			"placed": # #237: `placed:-1` faz de conta que o motor disse "saiu do prédio" (`placed:<id>` entra), como a pose faz
				await app._on_player_placed(int(arg), 0)
			"floor":
				app.stage.set_floor(int(arg))
			"carview": # #276: `carview[:tamanho[,giro]]` aponta a câmera para o carro da casa (só captura); imprime onde ele está e o tamanho que desenha
				var car_node = app.home_freight.car if app.home_freight != null else null
				if car_node != null and is_instance_valid(car_node):
					if arg != "": # sem argumento só imprime; com tamanho (e giro) a câmera isométrica vai ao carro
						app.rig.set_mode(app.rig.ISO)
						app.rig.focus(Vector3(car_node.position.x, 0.0, car_node.position.z))
						app.rig.set_zoom(float(arg.get_slice(",", 0)))
						if arg.contains(","):
							app.rig.orbit(deg_to_rad(float(arg.get_slice(",", 1))))
					var car_box := AABB()
					for part in car_node.find_children("*", "MeshInstance3D", true, false):
						var piece := part as MeshInstance3D
						car_box = car_box.merge(piece.global_transform * piece.mesh.get_aabb()) if car_box.size != Vector3.ZERO else piece.global_transform * piece.mesh.get_aabb()
					print("carview: em ", car_node.position, " rot=", snappedf(rad_to_deg(car_node.rotation.y), 0.1), " tamanho(m)=", car_box.size * Grid.cell_meters)
				else:
					print("carview: sem carro")
			"fairview": # #788: `fairview[:barraca[,distância]]` põe uma câmera (só captura) no largo, de frente para a barraca da feira aberta; imprime as barracas e quem está nelas
				if arg in ["on", "off"]: # `fairview:off` esconde as barracas, para contar desenhos com e sem elas na mesma câmera
					app.world_view.fairs.visible = arg == "on"
				elif app.store.fairs.is_empty():
					print("fairview: sem feira")
				else:
					var stalls: Array = app.store.fairs.values()[0].stalls
					var pose: Transform3D = app.world_view.fairs.place(stalls[clampi(int(arg.get_slice(",", 0)), 0, stalls.size() - 1)])
					var away := float(arg.get_slice(",", 1)) if arg.contains(",") else 4.0
					var eye: Camera3D = app.get_node_or_null("FairEye")
					if eye == null:
						eye = Camera3D.new()
						eye.name = "FairEye"
						app.add_child(eye)
					eye.look_at_from_position(pose * Vector3(away * 0.35, 1.9, away), pose * Vector3(0, 1.1, 0.2))
					eye.current = true
					print("fairview: ", stalls, " compradores=", app.store.npcs.values().filter(func(n): return n.get("target") is Dictionary and n.target.get("kind") == "stall").map(func(n): return [n.get("name"), n.cell]))
			"streetcar": # #296: `streetcar[:casa[,distância[,altura]]|wait|ride|near|go|back]` põe uma câmera (só captura) que segue o carro da casa (sem casa, o 1º que estiver na rua); imprime os carros. `streetcar:off` os esconde (contar desenhos)
				if arg in ["on", "off"]:
					app.world_view.cars.visible = arg == "on"
				elif arg == "go": # o corpo sai de carro para as compras, pela ordem do menu "Sair ▸" (para o `perf` da saída)
					var trips: Array = (await app.player_hud._reach_entries()).filter(func(e): return e.get("verb") == "errands_menu")
					var rides: Array = app.player_hud.errand_entries(trips[0]).filter(func(e): return "de carro" in String(e.text)) if not trips.is_empty() else []
					print("streetcar: ", rides[0].text if not rides.is_empty() else "nenhuma ida de carro", " -> ", await HouseScene.use(app, rides[0]) if not rides.is_empty() else "FALHOU")
				elif arg == "back": # corre a 60× até perto de um minuto antes de um carro chegar, e volta a 1× (para o `perf` da volta)
					await app.player_hud.set_speed(60)
					for i in 6000:
						if app.store.cars.values().any(func(c): return not c.trip.is_empty() and c.trip.home > app.world_view.npcs.clock.tick and c.trip.home - app.world_view.npcs.clock.tick < 0.025):
							break
						await app.get_tree().create_timer(0.05).timeout
					await app.player_hud.set_speed(1)
					print("streetcar: volta em (min): ", app.store.cars.values().filter(func(c): return not c.trip.is_empty()).map(func(c): return snappedf((c.trip.home - app.world_view.npcs.clock.tick) * 60.0, 0.1)))
				else:
					var layer: Node3D = app.world_view.cars
					if arg == "wait": # espera (até 5 min reais) um carro andar na rua
						var clock = app.world_view.npcs.clock
						for i in 1200: # o admin salta até um carro sair, e de novo aos poucos até perto da volta dele; dali em diante, tempo real
							var homes: Array = app.store.cars.values().filter(func(c): return not c.trip.is_empty() and c.trip.home > clock.tick).map(func(c): return c.trip.home - clock.tick)
							if not homes.is_empty() and homes.min() < 0.35:
								break
							await app.api.transport.request("POST", "/simulation/accelerate", {"on": true})
							await app.get_tree().create_timer(0.05).timeout
							await app.api.transport.request("POST", "/simulation/accelerate", {"on": false})
							await app.get_tree().create_timer(0.2).timeout
						print("streetcar: ", app.player_frame.clock_label.text, " voltas em (min): ", app.store.cars.values().filter(func(c): return not c.trip.is_empty()).map(func(c): return snappedf((c.trip.home - clock.tick) * 60.0, 0.1)))
						if not app.player_hud.is_active: # quem só observa muda o ritmo pela régua do admin
							await app.api.transport.request("POST", "/simulation/observer-speed", {"speed": 10})
						await app.player_hud.set_speed(10)
						for i in 3000:
							if app.store.cars.values().any(func(c): return not c.trip.is_empty() and c.trip.home > clock.tick and c.trip.home - clock.tick < 0.1): # poucos minutos para a volta (um quadro lento a 10× anda minutos)
								break
							await app.get_tree().create_timer(0.05).timeout
						if not app.player_hud.is_active: # quem só observa muda o ritmo pela régua do admin
							await app.api.transport.request("POST", "/simulation/observer-speed", {"speed": 1})
						await app.player_hud.set_speed(1) # a 1× a volta na rua dura uns segundos
						for i in 3000:
							if app.store.cars.values().any(func(c): return layer.CarBook.at(c, clock.tick).moving):
								break
							await app.get_tree().create_timer(0.05).timeout
						app.get_tree().create_timer(1.5).timeout.connect(func(): app.get_tree().paused = true) # o desenho para com o carro onde está (só captura)
						arg = ""
					elif arg.begins_with("ride"): # #1418: `ride[,distância[,altura]]` adianta o mundo até um carro voltar e segue com ele em tempo real (para o vídeo)
						var hours = app.world_view.npcs.clock
						var due := func(c, left: float) -> bool: return not c.trip.is_empty() and c.trip.home > hours.tick and c.trip.home - hours.tick < left
						for pace in [[300, due.bind(0.5)], [60, due.bind(0.06)], [10, func(c): return layer.CarBook.at(c, hours.tick).moving]]:
							await app.api.transport.request("POST", "/simulation/observer-speed", {"speed": pace[0]})
							for i in 9000:
								if app.store.cars.values().any(pace[1]):
									break
								await app.get_tree().create_timer(0.03).timeout
						await app.api.transport.request("POST", "/simulation/observer-speed", {"speed": 1})
						arg = arg.replace("ride", "-1")
					elif arg.begins_with("near"): # #1417: `near[,distância[,altura]]` adianta o mundo até alguém passar a pé rente a um carro parado e olha para esse carro em tempo real
						await app.api.transport.request("POST", "/simulation/observer-speed", {"speed": 10})
						var beside := -1
						for i in 9000:
							for id in app.store.cars:
								var parked: Node3D = layer.get_node_or_null("Car%d" % id)
								if parked != null and parked.visible and app.world_view.npc_nodes.values().any(func(n): return n.visible and not n.seated and n.is_moving() and n.position.distance_to(parked.position) < 3.0 * parked.scale.x):
									beside = id
							if beside >= 0:
								break
							await app.get_tree().create_timer(0.03).timeout
						await app.api.transport.request("POST", "/simulation/observer-speed", {"speed": 1})
						arg = arg.replace("near", str(beside))
					var picked := int(arg.get_slice(",", 0)) if arg != "" else -1
					for id in app.store.cars:
						var spot: Dictionary = layer.CarBook.at(app.store.cars[id], app.world_view.npcs.clock.tick)
						print("streetcar: casa %d (%s) em %s andando=%s fora=%s ida=%s" % [id, app.store.cars[id].look.get("model", ""), spot.at, spot.moving, spot.away, app.store.cars[id].trip.get("driver", "-")])
						if picked < 0 and spot.moving:
							picked = id
					var car: Node3D = layer.get_node_or_null("Car%d" % picked)
					if car == null:
						print("streetcar: nenhum carro na rua")
					else:
						var near := float(arg.get_slice(",", 1)) if arg.contains(",") else 3.0
						var high := float(arg.get_slice(",", 2)) if arg.count(",") > 1 else 1.7 # #1418: de cima, para ver onde ele parou
						var follow: Camera3D = car.get_node_or_null("CarEye")
						if follow == null:
							follow = Camera3D.new()
							follow.name = "CarEye"
							car.add_child(follow)
						follow.look_at_from_position(car.to_global(Vector3(near * 0.8, high, -near)), car.to_global(Vector3(0, 0.9, 0)))
						follow.current = true
			"zoom":
				app.rig.zoom_by(float(arg))
			"yaw":
				app.rig.orbit(deg_to_rad(float(arg)))
			"list":
				app.list_panel.visible = true
				await app.list_panel.load_page()
			"listfilter": # #225: `listfilter:1,7,ali` escolhe o item 1 de ofício, o 7 de estado e busca "ali" na lista de pessoas
				var lf: PackedStringArray = arg.split(",")
				app.list_panel.visible = true
				app.list_panel.profession_select.select(int(lf[0]))
				app.list_panel.state_select.select(int(lf[1]) if lf.size() > 1 else 0)
				app.list_panel._search.text = lf[2] if lf.size() > 2 else ""
				await app.list_panel.search(app.list_panel._search.text)
				print("listfilter: ", app.list_panel.filters(), " total=", app.list_panel.total)
			"select":
				await app.select_npc(int(arg))
			"brain":
				await app.select_npc(int(arg))
				await app.open_brain(int(arg))
			"whatif":
				app.brain_panel.set_sandbox_mode(true)
				app.brain_panel.need_sliders["hunger"].value = float(arg)
				await app.brain_panel.simulate()
			"bio":
				await app.select_npc(int(arg))
				await app.open_biography(int(arg))
			"chronicle":
				var cities: Array = app.store.cities.keys()
				if cities.size() > 0:
					await app.enter_scope("City", cities[0])
					await app.open_chronicle(String(cities[0]))
			"reports":
				await app.narrative.show_reports()
			"player":
				await app.select_npc(int(arg))
				await app.incarnate(int(arg))
			"mind": # #207: `mind` abre ou fecha a mente da pessoa possuída; `mind:texto` fala com ela e espera a resposta; `perf:S,mente` mede com ela aberta
				if app.player_frame != null and app.player_frame.guide.visible:
					app.player_frame.guide.close() # o guia do primeiro corpo ocupa a mesma coluna
				if arg == "" or not app.mind.is_open:
					await app.mind.toggle()
				if arg != "":
					await app.mind.send(arg)
					var asked := Time.get_ticks_msec()
					while app.mind.waiting and Time.get_ticks_msec() - asked < 13000:
						await app.get_tree().process_frame
				print("mind: aberta=", app.mind.is_open, " linhas=", app.mind.lines.map(func(l): return "%s: %s" % [l.kind, l.text]), " estado=", app.mind.status_text)
			"mindact": # #207: `mindact:Eat` ordena a ação ao corpo e imprime o pensamento que ela provocou
				var ordered: Dictionary = await app.api.player_action(app.player_hud.player_id, arg)
				await app.get_tree().create_timer(0.4).timeout
				print("mindact: ", arg, " ok=", ordered.ok, " pensou=", app.mind.lines[-1] if not app.mind.lines.is_empty() else {}, " aviso=", app.toasts.history.slice(-1))
			"balloons": # #271: o balão de cada pessoa desenhada: o que o motor disse que faz e o humor
				var said := []
				for bid in app.world_view.npc_nodes:
					var node = app.world_view.npc_nodes[bid]
					if is_instance_valid(node) and node.has_method("set_thought") and (node.thought_text != "" or node.mood_text != ""):
						said.append("%s: %s | %s" % [app.store.names.get(bid, bid), node.thought_text, node.mood_text])
				print("balloons: ", " ; ".join(said))
			"unplayer": # AD-197r: sai do personagem (o servidor o libera; encarnar o mesmo corpo na rodada seguinte não dá 409)
				await app.player_hud.logout()
				print("unplayer: ativo=", app.player_hud.is_active)
			"switch": # #252 (sandbox do casal): troca de corpo para a outra pessoa da casa (o motor solta a de antes sem sumir)
				if app.player_hud.housemates.is_empty():
					await app.player_hud.refresh_housemates()
				var before: int = app.player_hud.npc_id
				var switched: bool = await app.player_hud.switch_body()
				print("switch: ", before, " -> ", app.player_hud.npc_id, " ok=", switched, " ativo=", app.player_hud.is_active)
			"social": # #259: `social:Marina|Elogiar` pede a interação social do catálogo (pelo menu "Interagir ▸" da oferta do motor); a recusa diz o motivo
				var sparts := arg.split("|")
				var picked_social := await _social_line(app, sparts[0], sparts[1] if sparts.size() > 1 else "")
				for _try in 15: # #267: a outra pessoa pode estar ocupada (usa um móvel, anda): espera ela ficar livre (até ~60 s) e vai até ela de novo
					if picked_social.is_empty() or not bool(picked_social.get("disabled", false)) or not "disponível" in String(picked_social.get("reason", "")):
						break
					await app.get_tree().create_timer(4.0).timeout
					await run(app, ["clickgo:" + sparts[0]])
					picked_social = await _social_line(app, sparts[0], sparts[1] if sparts.size() > 1 else "")
				print("social: ", arg, " -> ", picked_social.get("text", "(nada)"), " ", "(esmaecida: " + String(picked_social.get("reason", "")) + ")" if bool(picked_social.get("disabled", false)) else "")
				if not picked_social.is_empty():
					await app.player_hud.interact(picked_social)
			"socialmenu": # #259: `socialmenu:Marina` abre a roda de baixo ("Interagir ▸" aberto nas categorias); `socialmenu:Marina|Amigável` abre as interações da categoria
				var mparts := arg.split("|")
				var found_social: Array = await app.player_hud._reach_entries()
				for entry in found_social:
					if String(entry.get("verb", "")) == "social_menu" and mparts[0].to_lower() in String(entry.text).to_lower():
						var shown: Array = SocialMenu.category_entries(entry)
						if mparts.size() > 1:
							for cat in shown:
								if String(cat.get("verb", "")) == "social_cat" and mparts[1].to_lower() in String(cat.text).to_lower():
									shown = SocialMenu.interaction_entries(cat)
									break
						app.player_hud.frame.show_menu(shown)
						app.player_hud._show_relation_of([entry])
						print("socialmenu: ", shown.map(func(e): return String(e.text) + (" [esmaecida: " + String(e.reason) + "]" if bool(e.get("disabled", false)) else "")))
						break
			"jobwheel": # #435: abre a roda das vagas do jornal com `arg` (padrão 5) vagas de texto longo, para capturar a roda legível
				var jw_list: Array = []
				var jw_titles := ["Auxiliar administrativo", "Atendente de balcão", "Ajudante de cozinha", "Auxiliar de estoque", "Entregador de bairro", "Caixa de mercado", "Zelador de prédio", "Recepcionista"]
				for jw_i in clampi(int(arg) if arg != "" else 5, 1, 8):
					jw_list.append({"title": jw_titles[jw_i], "careerName": "Escritório", "wagePerHour": 9 + jw_i, "commuteMin": 1 + jw_i * 7, "chance": 0.55 + 0.04 * jw_i, "career": "office", "employer": jw_i})
				app.player_hud._show_vacancies(jw_list)
			"diary": # #272 (8º teste): imprime as habilidades e o diário como o painel J os mostra (`diary:N` limita as linhas; o diário agrupa os fatos iguais "×N")
				var d_goals: Dictionary = await app.player_hud.api.player_goals(app.player_hud.player_id, false)
				var d_diary: Dictionary = await app.player_hud.api.player_diary(app.player_hud.player_id)
				var GoalsPanelScript = preload("res://Scenes/goals_panel.gd")
				if d_goals.ok and d_goals.body is Dictionary:
					print("diary-skills: ", (d_goals.body.get("skills", []) as Array).map(func(sk): return GoalsPanelScript.skill_text(sk)))
				if d_diary.ok and d_diary.body is Dictionary:
					var d_lines: Array = []
					for entry in (d_diary.body.get("entries", []) as Array).slice(0, int(arg) if arg != "" else 14):
						d_lines.append("%s  %s" % [GoalsPanelScript.when_text(entry), GoalsPanelScript.entry_text(entry)])
					print("diary: ", " | ".join(d_lines))
			"waitbell": # #272: `waitbell:S` espera até S segundos reais (120 se omitido) o aviso de campainha do motor e imprime o que o jogador lê; o tempo desce a 1× sozinho (o dado `stopKinds`)
				var rang: Array = [false]
				var on_bell := func() -> void: rang[0] = true
				app.player_hud.doorbell_rang.connect(on_bell)
				var bell_waited := 0.0
				while not bool(rang[0]) and bell_waited < (float(arg) if arg != "" else 120.0):
					await app.get_tree().create_timer(0.5).timeout
					bell_waited += 0.5
				app.player_hud.doorbell_rang.disconnect(on_bell)
				print("waitbell: ", "tocou" if bool(rang[0]) else "ninguém tocou", " após ", bell_waited, " s; relógio ", app.player_frame.clock_label.text)
			"warnlog": # #259: imprime os avisos do HUD (os que o jogador lê: recusas, "Marina gostou do elogio (+5)"...)
				if not app.player_hud.warning.is_connected(_print_warning):
					app.player_hud.warning.connect(_print_warning)
			"socialnote": # #259: imprime o último fato social e se o corpo está numa interação, pela ficha do motor
				app.player_hud.api.invalidate_npc(app.player_hud.npc_id)
				var note_sheet: Dictionary = (await app.player_hud.api.npc_detail(app.player_hud.npc_id)).body
				print("socialnote: [", app.player_frame.clock_label.text, "] ", app.player_hud.npc_name, " fato=", note_sheet.get("socialNote"), " ocupado=", note_sheet.get("socialBusy"), " tarefa=", app.player_hud.busy.kind(), " | ", app.player_frame.busy_label.text)
			"accel": # #259: o tempo acelerado com o corpo parado (só quem joga sozinho): o motor corre até algo chamar
				await app.player_hud.accelerate()
			"watchsocial": # #259: `watchsocial:S` imprime por S s reais a ficha social do corpo e a da outra pessoa (ação e ocupação), a cada 2 s
				var watched := 0.0
				while watched < float(arg):
					app.player_hud.api.invalidate_npc(app.player_hud.npc_id)
					var mine_sheet: Dictionary = (await app.player_hud.api.npc_detail(app.player_hud.npc_id)).body
					var other_line := ""
					for housemate in app.player_hud.housemates:
						app.player_hud.api.invalidate_npc(int(housemate.id))
						var other_sheet: Dictionary = (await app.player_hud.api.npc_detail(int(housemate.id))).body
						other_line += " | %s ação=%s ocupado=%s social=%s" % [other_sheet.name, other_sheet.get("currentAction"), other_sheet.get("socialBusy"), other_sheet.get("social")]
					print("watchsocial: [", app.player_frame.clock_label.text, "] fato=", mine_sheet.get("socialNote"), " ocupado=", mine_sheet.get("socialBusy"), " tarefa=", app.player_hud.busy.kind(), other_line)
					await app.get_tree().create_timer(2.0).timeout
					watched += 2.0
			"relation": # #259: imprime a relação com a pessoa ao alcance, como o motor a diz (a que o painel mostra)
				await app.player_hud._reach_entries()
				for offer in app.player_hud.offers:
					if String(offer.get("kind", "")) == "person":
						print("relation: ", offer.get("label"), " ", offer.get("relation"))
			"use": # #252: `use:Geladeira` usa a oferta do motor cujo texto tem esse trecho (o que o E faria): imprime as ofertas e o que foi feito
				var entries: Array = await app.player_hud._reach_entries()
				var chosen: Dictionary = {}
				for entry in entries:
					if arg.to_lower() in String(entry.text).to_lower():
						chosen = entry
						break
				print("use: ", arg, " -> ", chosen.get("text", "(nada)"), " | ofertas: ", entries.map(func(e): return String(e.text)))
				if not chosen.is_empty():
					await app.player_hud.interact(chosen)
			"useverb": # #255: `useverb:Chuveiro|Tomar banho` usa (ou, com o corpo ocupado, enfileira) o uso do objeto pelo nome, pela oferta do motor
				var parts := arg.split("|")
				var found: Array = await app.player_hud._reach_entries()
				var object_entry: Dictionary = {}
				for entry in found:
					if String(entry.get("verb", "")) == "menu" and parts[0].to_lower() in String(entry.text).to_lower():
						object_entry = entry
						break
				var picked: Dictionary = {}
				for line in app.player_hud.use_entries(object_entry, app.player_hud.busy.active()) if not object_entry.is_empty() else []:
					if parts.size() < 2 or parts[1].to_lower() in String(line.text).to_lower():
						picked = line
						break
				print("useverb: ", arg, " -> ", picked.get("text", "(nada)"), " | usos: ", (app.player_hud.use_entries(object_entry, app.player_hud.busy.active()) if not object_entry.is_empty() else []).map(func(e): return String(e.text)), " | objetos: ", found.map(func(e): return String(e.text)))
				var use_error := "não há esse uso ao alcance" if picked.is_empty() else await HouseScene.use(app, picked)
				if use_error != "": # #828: o client-stress.sh derruba a rodada: medir sem o uso seria medir outra cena
					print("useverb: FALHOU ", arg, ": ", use_error)
			"usestart": # #828: `usestart[:limite_s]` espera o corpo chegar ao móvel e começar o uso pedido (sem isso o `perf` mede a caminhada)
				var use_late: String = await HouseScene.use_started(app, float(arg if arg != "" else "60"))
				print("usestart: ", app.player_hud.busy.label) if use_late == "" else print("useverb: FALHOU ", use_late)
			"casa": # #828: `casa[:limite_s]` entra no corpo da 1ª pessoa da casa, fecha o guia e imprime a cena (relógio do motor e onde está cada um)
				if await HouseScene.enter(app, float(arg if arg != "" else "60")):
					await run(app, ["guide:close"])
				print(HouseScene.line(app))
			"career": # #263: imprime o cartão do emprego (a linha do HUD), o cargo, o desempenho, as contas abertas, os avisos e as vagas, como o motor os diz na ficha
				app.player_hud.api.invalidate_npc(app.player_hud.npc_id)
				var career_sheet: Dictionary = (await app.player_hud.api.npc_detail(app.player_hud.npc_id)).body
				var career = career_sheet.get("career")
				print("career: [", app.player_frame.clock_label.text, "] ", app.player_hud.npc_name, " dinheiro=", career_sheet.get("money"), " | cartão: ", app.player_frame.career_label.text.replace("\n", " / "),
					" | job: ", (career.get("job") if career is Dictionary else null), " | contas: ", (career.get("bills") if career is Dictionary else null),
					" | vagas: ", (career.get("listings") if career is Dictionary else null))
				if career is Dictionary:
					for notice in career.get("notices", []):
						print("career-notice: ", notice.get("id"), " ", notice.get("kind"), " ", notice.get("text"))
			"careerpanel": # #263: abre (ou fecha) o painel da carreira, como a tecla O
				app.player_frame.toggle_career()
				await app.get_tree().create_timer(0.3).timeout
			"needs": # #255: imprime as barras do corpo (as de sempre e as do catálogo), a dica, a ação em curso e a fila
				await _print_needs(app)
			"buy": # #264: abre (ou fecha) o modo comprar e construir (a tecla B)
				await app.toggle_buy_mode()
				app.buy_mode.mouse_follow = false # a captura manda a célula; `mousebuy` devolve o mouse
				print("buy: aberto=", app.buy_mode.is_open, " dinheiro=", app.buy_mode.home.get("wallet"), " itens=", app.buy_mode.home.get("items", []).size(), " peças=", app.buy_mode.home.get("pieces", []).size(), " loja=", app.buy_mode.home.get("shop"))
			"mousepos": # #264: `mousepos:X,Y` põe o mouse da janela ali (o fantasma segue; o ponto vira célula pela câmera de cima) e imprime a célula e a volta ao pixel
				var mp: PackedStringArray = arg.split(",")
				var where := Vector2(float(mp[0]), float(mp[1]))
				app.get_viewport().warp_mouse(where)
				await app.get_tree().process_frame
				await app.get_tree().process_frame
				var cell_point: Vector3 = app.buy_mode.floor_point(where)
				app.buy_mode.point_hovered(cell_point)
				var back: Vector2 = app.rig.camera.unproject_position(Grid.to_world(app.stage.interior_view.origin + app.buy_mode.hover, 0.0))
				print("mousepos: ", where, " -> célula local ", app.buy_mode.hover, " aresta ", app.buy_mode.hover_edge, " | volta ao pixel (centro da célula) ", back, " | mouse da janela ", app.get_viewport().get_mouse_position())
			"mousebuy": # #264: o fantasma volta a seguir o mouse (use `hover:X,Y` para movê-lo)
				app.buy_mode.mouse_follow = true
			"buylook": # #266: `buylook:X,Y,tamanho[,giro[,inclinação]][,sem-painel]` aponta a câmera do modo comprar para o ponto X,Y da planta (célula + fração; tamanho = largura vista em unidades; giro em graus); "sem-painel" esconde os painéis
				var look := arg.split(",")
				var look_origin: Vector2i = app.stage.interior_view.origin
				var look_at := Vector3((float(look_origin.x) + float(look[0]) + 0.5) * Grid.CELL, float(app.buy_mode.floor_level) * Grid.floor_height(), (float(look_origin.y) + float(look[1]) + 0.5) * Grid.CELL)
				app.rig.build_pitch = -deg_to_rad(float(look[4])) if look.size() > 4 and look[4].is_valid_float() else app.rig.BUILD_PITCH
				app.rig.set_build_view(true, look_at, float(look[2]), deg_to_rad(float(look[3])) if look.size() > 3 and look[3].is_valid_float() else 0.0)
				for panel in [app.buy_mode._top, app.buy_mode._side, app.buy_mode._rooms_panel, app.buy_mode._foot]:
					if panel != null:
						panel.visible = not ("sem-painel" in look)
			"foodlook": # #322 (só captura): `foodlook:spoiled|passing|clear` desenha na casa aberta a comida como a ficha a mandaria (estragada, com o lixo de 1 h atrás e a geladeira sem luz), sem mexer no motor
				var units: Array = {"spoiled": [0, 2], "passing": [1, 0], "clear": [0, 0]}.get(arg, [0, 0])
				var fake_food := {"items": [{"resource": 1, "name": "Comida", "units": 9, "passing": units[0], "spoiled": units[1]}], "account": {"storage": "room" if arg == "spoiled" else "fridge"}}
				var fake_notices: Array = [{"id": 1, "ms": app.world_ms - 3600000.0, "kind": "food-threw", "text": ""}] if arg == "spoiled" else []
				app.stage.interior_view.set_food(fake_food, fake_notices, app.world_ms)
				print("foodlook: ", app.stage.interior_view.food_marks())
			"wearlook": # #424 (só captura): `wearlook:<índice>[,broken]` marca a peça da casa aberta como gasta (ou quebrada, com a etiqueta do conserto) como a ficha mandaria, sem mexer no motor
				var wear_args := arg.split(",")
				var fake_wear := {"items": [], "account": {"storage": "fridge", "wear": [{"piece": int(wear_args[0]), "object": "", "name": "", "wear": 0.8, "worn": true, "broken": "broken" in wear_args}]}}
				app.stage.interior_view.set_food(fake_wear, [], app.world_ms)
				print("wearlook: ", app.stage.interior_view.wear_marks())
			"linelook": # #316 (só captura): pendura no varal da casa aberta as peças como a ficha as mandaria (secando por mais 3 h), sem mexer no motor
				var fake_line: Array = []
				for kind in ["work", "home", "sleep", "out", "home"]:
					fake_line.append({"owner": 0, "kind": kind, "name": kind, "color": null, "readyMs": app.world_ms + 3.0 * 3600000.0})
				app.stage.interior_view.set_clothesline(fake_line, app.world_ms)
				var rack_node: Node3D = app.stage.interior_view._line_rack
				if arg != "" and rack_node != null: # `linelook:tamanho[,giro]` leva a câmera isométrica ao varal
					app.rig.set_mode(app.rig.ISO)
					app.rig.focus(Vector3(rack_node.global_position.x, 0.0, rack_node.global_position.z))
					app.rig.set_zoom(float(arg.get_slice(",", 0)))
					if arg.contains(","):
						app.rig.orbit(deg_to_rad(float(arg.get_slice(",", 1))))
				print("linelook: ", app.stage.interior_view.clothesline_shown(), " peças em ", rack_node.global_position if rack_node != null else Vector3.INF, " ao lado de ", rack_node.get_parent().name if rack_node != null else "-", " ", rack_node.get_parent().global_position if rack_node != null else Vector3.INF, " visível=", rack_node.is_visible_in_tree() if rack_node != null else false)
			"outfits": # #316: a roupa de cada ocupante como o motor manda e como o boneco a pinta (só captura)
				print("outfits: palco=", app.stage.active, " ocupantes=", app.store.interior.get("occupants", []).size(), " bonecos=", app.stage.interior_view.occupant_nodes.keys())
				for occupant in app.store.interior.get("occupants", []):
					var oid: int = int(occupant.npc.value) if occupant.npc is Dictionary else int(occupant.npc)
					var figure = app.stage.interior_view.occupant_nodes.get(oid)
					print("outfits: ", oid, " motor=", occupant.get("outfit"), " boneco=", figure.worn if figure != null else "(corpo do jogador)")
			"homeview": # #265: imprime o transporte do móvel como o motor o diz (pedidos pagos e onde estão, carro, entregadores, pontos da loja e da casa)
				var home_reply: Dictionary = await app.api.player_home(app.player_hud.player_id)
				_print_haul(home_reply)
			"homecmd": # #265: `homecmd:verbo` manda um verbo de casa ao motor (fetch:1, load:1, drive:shop, deliver:1, drop:1, place:1:0:2:3:0...) e imprime a resposta
				var home_now: Dictionary = await app.api.player_home(app.player_hud.player_id)
				var building := int(home_now.body.get("building", 0)) if home_now.ok and home_now.body is Dictionary else 0
				var verb_text: String = String(step).substr(String(step).find(":") + 1) # o verbo tem dois-pontos: vale tudo depois do nome do passo
				var done: Dictionary = await app.api.player_interact(app.player_hud.player_id, "home", building, verb_text)
				var said: Variant = done.body
				if said is Dictionary:
					said = said.get("note", said.get("error", ""))
				print("homecmd: ", verb_text, " -> ", done.status, " ", said)
			"waitparcel": # #265: `waitparcel:seq,onde[,s]` espera (até s s reais, padrão 60) o móvel pago chegar a `shop|hands|car|courier|depot`
				var wanted := arg.split(",")
				var waited := 0.0
				var seen := ""
				while waited < (float(wanted[2]) if wanted.size() > 2 else 60.0):
					var read: Dictionary = await app.api.player_home(app.player_hud.player_id)
					if read.ok and read.body is Dictionary:
						for data in read.body.get("haul", {}).get("parcels", []):
							if int(data.seq) == int(wanted[0]):
								seen = String(data.where)
					if seen == wanted[1]:
						break
					await app.get_tree().create_timer(0.5).timeout
					waited += 0.5
				print("waitparcel: ", arg, " -> ", seen, " em ", waited, " s")
			"waitdepart": # #265: `waitdepart:ms[,s]` espera (até s s reais, padrão 90) o entregador estar a `ms` ms de sair da loja (para baixar a velocidade do tempo e ver o trajeto)
				var gap := arg.split(",")
				var spent_wait := 0.0
				var left_in := -1
				while spent_wait < (float(gap[1]) if gap.size() > 1 else 90.0):
					var look: Dictionary = await app.api.player_home(app.player_hud.player_id)
					if look.ok and look.body is Dictionary:
						for courier in look.body.get("haul", {}).get("couriers", []):
							left_in = int(courier.startsInMs)
					if left_in >= 0 and left_in <= int(gap[0]):
						break
					await app.get_tree().create_timer(0.25).timeout
					spent_wait += 0.25
				print("waitdepart: sai em ", left_in, " ms (esperou ", spent_wait, " s)")
			"buytab": # #264: `buytab:buy|mine|build`
				app.buy_mode.set_tab(arg)
			"buycat": # #264: filtra a categoria (`buycat:decor`; vazio = tudo)
				app.buy_mode.set_category(arg)
			"buyitem": # #264: escolhe o móvel (`buyitem:sofa`)
				app.buy_mode.select_item(arg)
			"buytool": # #264: `buytool:wall|open|door|shut|extend|paint_floor|paint_wall` (+ `buypaint:id`)
				app.buy_mode.use_tool(arg)
			"buypaint":
				app.buy_mode.paint_id = arg
				app.buy_mode._rebuild()
			"buyface": # #264: giro em graus
				app.buy_mode.facing = int(arg)
				app.buy_mode._update_ghost()
			"buyat": # #264: `buyat:X,Y[,giro]` põe o fantasma na célula local e pergunta ao motor (imprime o veredito)
				var at: PackedStringArray = arg.split(",")
				app.buy_mode.hover = Vector2i(int(at[0]), int(at[1]))
				if at.size() > 2:
					app.buy_mode.facing = int(at[2])
				await app.buy_mode.ask(app.buy_mode.current_verb())
				app.buy_mode._update_ghost()
				app.buy_mode._update_marks()
				print("buyat: ", app.buy_mode.current_verb(), " -> ", app.buy_mode.verdict, " verde=", app.buy_mode.ghost_is_green(), " vermelho=", app.buy_mode.ghost_is_red())
			"buyedge": # #264: `buyedge:ax,ay,bx,by` a aresta alvo das ferramentas de obra
				var edge: PackedStringArray = arg.split(",")
				app.buy_mode.hover_edge = [int(edge[0]), int(edge[1]), int(edge[2]), int(edge[3])]
				app.buy_mode.hover = Vector2i(int(edge[0]), int(edge[1]))
				await app.buy_mode.ask(app.buy_mode.current_verb())
				app.buy_mode._update_marks()
				print("buyedge: ", app.buy_mode.current_verb(), " -> ", app.buy_mode.verdict)
			"buyfind": # #264: `buyfind:sofa[,sala]` acha pelo motor a primeira célula e giro onde o móvel cabe (opcionalmente no cômodo do tipo) e põe o fantasma ali
				var want: PackedStringArray = arg.split(",")
				if want[0].begins_with("#"): # #265: `buyfind:#N` pega o móvel N do depósito (em vez de escolher da loja)
					app.buy_mode.start_place(int(want[0].substr(1)))
					# #269: o motor diz onde cabe (`fit:N[:cômodo]`: o lugar válido mais perto, preferindo o cômodo); o fantasma vai para lá e o clique põe
					var fit_reply: Dictionary = await app.buy_mode.api.player_home_check(app.buy_mode.player_id, "fit:%d%s" % [int(want[0].substr(1)), (":" + want[1]) if want.size() > 1 else ""])
					if fit_reply.ok and fit_reply.body is Dictionary and fit_reply.body.get("fit") is Dictionary:
						var spot: Dictionary = fit_reply.body.fit
						app.buy_mode.floor_level = int(spot.floor)
						app.buy_mode.hover = Vector2i(int(spot.x), int(spot.y))
						app.buy_mode.facing = int(spot.facing)
						await app.buy_mode.ask(app.buy_mode.current_verb())
						app.buy_mode._update_ghost()
						app.buy_mode._update_marks()
						print("buyfind: o motor diz que cabe em ", spot, " | ", app.buy_mode.current_verb(), " ", app.buy_mode.verdict.get("note", ""), " verde=", app.buy_mode.ghost_is_green())
					else:
						print("buyfind: o motor não achou onde pôr: ", fit_reply.get("body"))
					continue
				else:
					app.buy_mode.select_item(want[0])
				var rooms: Array = app.store.interior.get("rooms", [])
				var allowed := {}
				if want.size() > 1 and rooms.size() > 0:
					for room in rooms[0].get("rooms", []):
						if String(room.get("kind", "")) == want[1]:
							for room_cell in room.cells:
								allowed[Vector2i(int(room_cell.x), int(room_cell.y))] = true
				var found := false
				for entry in app.store.interior.layout[0].cells:
					var cell := Vector2i(int(entry.cell.x), int(entry.cell.y))
					if found or (not allowed.is_empty() and not allowed.has(cell)):
						continue
					for turn in [0, 90, 180, 270]:
						app.buy_mode.hover = cell
						app.buy_mode.facing = turn
						await app.buy_mode.ask(app.buy_mode.current_verb())
						if bool(app.buy_mode.verdict.get("ok", false)):
							found = true
							break
				app.buy_mode._update_ghost()
				app.buy_mode._update_marks()
				print("buyfind: cômodo ", want[1] if want.size() > 1 else "-", " células=", allowed.size(), " cômodos no retrato=", rooms.size(), " | ", want[0], " -> ", app.buy_mode.current_verb(), " ", app.buy_mode.verdict.get("note", ""), " verde=", app.buy_mode.ghost_is_green())
			"buyonpiece": # #264: `buyonpiece:N` põe o fantasma sobre a peça N da casa (o motor deve dizer que já tem móvel ali)
				var onto: Dictionary = app.buy_mode.piece_by_index(int(arg))
				app.buy_mode.hover = Vector2i(int(onto.x), int(onto.y))
				await app.buy_mode.ask(app.buy_mode.current_verb())
				app.buy_mode._update_ghost()
				app.buy_mode._update_marks()
				print("buyonpiece: ", app.buy_mode.current_verb(), " -> ", app.buy_mode.verdict.get("reason"), " vermelho=", app.buy_mode.ghost_is_red())
			"buyask": # #264: pergunta ao motor o verbo de agora e imprime o veredito
				await app.buy_mode.ask(app.buy_mode.current_verb())
				app.buy_mode._update_ghost()
				app.buy_mode._update_marks()
				print("buyask: ", app.buy_mode.current_verb(), " -> ", app.buy_mode.verdict, " verde=", app.buy_mode.ghost_is_green(), " vermelho=", app.buy_mode.ghost_is_red())
			"buymovefind": # #264: `buymovefind:N` começa a mover a peça N e acha pelo motor outra célula e giro onde ela cabe
				var piece := int(arg)
				var from: Dictionary = app.buy_mode.piece_by_index(piece)
				app.buy_mode.start_move(piece)
				var moved := false
				for entry in app.store.interior.layout[0].cells:
					var cell := Vector2i(int(entry.cell.x), int(entry.cell.y))
					if moved or (cell == Vector2i(int(from.x), int(from.y))):
						continue
					for turn in [0, 90, 180, 270]:
						app.buy_mode.hover = cell
						app.buy_mode.facing = turn
						await app.buy_mode.ask(app.buy_mode.current_verb())
						if bool(app.buy_mode.verdict.get("ok", false)):
							moved = true
							break
				app.buy_mode._update_ghost()
				print("buymovefind: ", app.buy_mode.current_verb(), " ", app.buy_mode.verdict)
			"buyedgefind": # #264: `buyedgefind:wall|open|door|shut` acha pelo motor a primeira aresta onde a obra vale (e a marca)
				var op := arg
				app.buy_mode.use_tool(op)
				var cells := {}
				for entry in app.store.interior.layout[0].cells:
					cells[Vector2i(int(entry.cell.x), int(entry.cell.y))] = true
				var picked := false
				for cell in cells:
					for step_dir in [Vector2i(1, 0), Vector2i(0, 1)]:
						var other: Vector2i = cell + step_dir
						if picked or not cells.has(other):
							continue
						app.buy_mode.hover = cell
						app.buy_mode.hover_edge = [cell.x, cell.y, other.x, other.y]
						await app.buy_mode.ask(app.buy_mode.current_verb())
						if bool(app.buy_mode.verdict.get("ok", false)):
							picked = true
				app.buy_mode._update_marks()
				print("buyedgefind: ", app.buy_mode.current_verb(), " ", app.buy_mode.verdict)
			"buycut": # #264: `buycut:sala` divide o cômodo por uma linha reta de paredes (a primeira com porta, para ninguém ficar preso); cada trecho é um comando ao motor
				var rooms3: Array = app.store.interior.get("rooms", [])
				var room_cells := {}
				for room in rooms3[0].get("rooms", []) if rooms3.size() > 0 else []:
					if String(room.get("kind", "")) == arg and room_cells.is_empty():
						for room_cell in room.cells:
							room_cells[Vector2i(int(room_cell.x), int(room_cell.y))] = true
				var line: Array = []
				var xs: Array = room_cells.keys().map(func(c): return c.x)
				var ys: Array = room_cells.keys().map(func(c): return c.y)
				var cuts: Array = range(xs.min(), xs.max())
				cuts.sort_custom(func(a, b): return absf(a - (xs.min() + xs.max() - 1) / 2.0) < absf(b - (xs.min() + xs.max() - 1) / 2.0)) # do meio para as pontas
				for cut_x in cuts:
					var edges: Array = []
					for y in range(ys.min(), ys.max() + 1):
						if room_cells.has(Vector2i(cut_x, y)) and room_cells.has(Vector2i(cut_x + 1, y)):
							edges.append([cut_x, y, cut_x + 1, y])
					if line.is_empty() and edges.size() == ys.max() - ys.min() + 1:
						line = edges
				app.buy_mode.use_tool("wall")
				var made := 0
				for index in line.size():
					var e: Array = line[index]
					var wall_verb := "wall:0:%d:%d:%d:%d" % [e[0], e[1], e[2], e[3]]
					await app.buy_mode.ask(wall_verb)
					var ok_wall: bool = await app.buy_mode.command(wall_verb)
					print("buycut: ", wall_verb, " ", app.buy_mode.verdict.get("reason", "ok") if not ok_wall else "ok")
					made += 1 if ok_wall else 0
					if index == 0 and ok_wall:
						var door_verb := "door:0:%d:%d:%d:%d" % [e[0], e[1], e[2], e[3]]
						await app.buy_mode.ask(door_verb)
						var ok_door: bool = await app.buy_mode.command(door_verb)
						print("buycut: ", door_verb, " ", app.buy_mode.verdict.get("reason", "ok") if not ok_door else "ok")
				print("buycut: ", arg, " linha=", line, " trechos=", made, " dinheiro=", app.buy_mode.home.get("wallet"), " cômodos=", app.buy_mode.home.get("rooms", []).map(func(r): return "%s:%s" % [r.kind, r.cells]))
			"buyextendfind": # #264: acha pelo motor a primeira célula onde a casa pode ampliar e a marca
				app.buy_mode.use_tool("extend")
				var known := {}
				for entry in app.store.interior.layout[0].cells:
					known[Vector2i(int(entry.cell.x), int(entry.cell.y))] = true
				var chosen := false
				for cell in known:
					for dir in [Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, -1), Vector2i(0, 1)]:
						var out: Vector2i = cell + dir
						if chosen or known.has(out):
							continue
						app.buy_mode.hover = out
						await app.buy_mode.ask(app.buy_mode.current_verb())
						if bool(app.buy_mode.verdict.get("ok", false)):
							chosen = true
				app.buy_mode._update_marks()
				print("buyextendfind: ", app.buy_mode.current_verb(), " ", app.buy_mode.verdict)
			"buyroomcell": # #264: `buyroomcell:sala` põe o mouse numa célula do cômodo (para pintar)
				var rooms2: Array = app.store.interior.get("rooms", [])
				for room in rooms2[0].get("rooms", []) if rooms2.size() > 0 else []:
					if String(room.get("kind", "")) == arg:
						app.buy_mode.hover = Vector2i(int(room.cells[0].x), int(room.cells[0].y))
						break
				await app.buy_mode.ask(app.buy_mode.current_verb())
				app.buy_mode._update_marks()
				print("buyroomcell: ", app.buy_mode.current_verb(), " ", app.buy_mode.verdict)
			"buyclick": # #264: o clique do mouse (manda o verbo se o motor disse que pode)
				var before_money := int(app.buy_mode.home.get("wallet", 0))
				await app.buy_mode.click()
				print("buyclick: dinheiro ", before_money, " -> ", app.buy_mode.home.get("wallet"), " | ", app.buy_mode.last_note, " | peças=", app.buy_mode.home.get("pieces", []).size())
			"buycmd": # #264: manda um verbo de casa direto (`buycmd:sell:3`)
				var full_verb: String = step.substr(name.length() + 1)
				var sent: bool = await app.buy_mode.command(full_verb)
				print("buycmd: ", full_verb, " aceito=", sent, " dinheiro=", app.buy_mode.home.get("wallet"))
			"annex": # #272: `annex:W,H` escolhe o tamanho do anexo da ferramenta Ampliar a casa (o verbo vira extend:x:y:W:H)
				app.buy_mode.set_annex(int(arg.get_slice(",", 0)), int(arg.get_slice(",", 1)))
				print("annex: ", app.buy_mode.annex_w, "x", app.buy_mode.annex_h, " verbo=", app.buy_mode.current_verb())
			"buyhome": # #264: o que o motor diz da casa: dinheiro, peças, cômodos com a beleza e as encomendas
				await app.buy_mode.reload()
				var home: Dictionary = app.buy_mode.home
				print("buyhome: dinheiro=", home.get("wallet"), " loja=", home.get("shop"), " peças=", home.get("pieces", []).map(func(p): return "%d:%s@%d,%d/%d" % [int(p.piece), p.id, int(p.x), int(p.y), int(p.facing)]),
					" cômodos=", home.get("rooms", []).map(func(r): return "%s %s cél beleza %s" % [r.kind, r.cells, r.beauty]), " encomendas=", home.get("orders", []), " estoque=", home.get("items", []).map(func(i): return "%s:%d" % [i.object, int(i.stock)]))
			"partner": # #264: o que as outras pessoas da casa fazem agora (o uso do catálogo e a peça): o parceiro usando o móvel novo
				var doing: Array = []
				for occupant in app.store.interior.get("occupants", []):
					var who := int(occupant.npc.value) if occupant.npc is Dictionary else int(occupant.npc)
					doing.append("%s:%s/%s@%d,%d" % [app.store.names.get(who, who), occupant.get("usingObject"), occupant.get("usingUse"), int(occupant.localCell.x), int(occupant.localCell.y)])
				print("partner: ", doing, " peças do motor=", app.store.interior.objects.furniture.size())
			"mood": # #262: imprime o humor do corpo e da outra pessoa como o motor diz (emoção, nota, momentos com causa e tempo, aspiração, desejos) e o que o cartão mostra
				await app.player_hud.refresh_body_now()
				await _print_mood(app)
			"dowish": # #262: cumpre o primeiro desejo social do motor pelo menu "Interagir ▸" ("Abraçar Rafael" -> Abraçar); a pessoa precisa estar ao alcance (`walkperson` antes)
				var wish_sheet: Dictionary = (await app.player_hud.api.npc_detail(app.player_hud.npc_id)).body
				var wished: Array = wish_sheet.get("mood", {}).get("wishes", []) if wish_sheet.get("mood") is Dictionary else []
				var verbs := {"Abraçar": "Abraçar", "Elogiar": "Elogiar", "Beijar": "Beijar", "Fazer": "piada", "Conversar": "papo"}
				var done_wish := false
				for wish in wished:
					var first_word := String(wish.text).get_slice(" ", 0)
					if int(wish.other) < 0 or not verbs.has(first_word):
						continue
					var person_name := ""
					for housemate in app.player_hud.housemates:
						if int(housemate.id) == int(wish.other):
							person_name = String(housemate.name)
					var line := await _social_line(app, person_name, String(verbs[first_word]))
					print("dowish: ", wish.text, " -> ", line.get("text", "(nada)"))
					if not line.is_empty():
						await app.player_hud.interact(line)
						done_wish = true
					break
				if not done_wish:
					print("dowish: nenhum desejo social ao alcance: ", wished.map(func(w): return w.text))
			"needslog": # #255: `needslog:S` imprime as barras a cada 3 s reais por S s (o log do dia)
				var logged := 0.0
				while logged < float(arg):
					await _print_needs(app)
					await app.get_tree().create_timer(3.0).timeout
					logged += 3.0
			"bothlog": # #255: `bothlog:S` imprime as barras do corpo e da outra pessoa da casa a cada 3 s reais por S s (o log do dia dos dois)
				var both := 0.0
				while both < float(arg):
					await _print_needs(app)
					for housemate in app.player_hud.housemates:
						app.player_hud.api.invalidate_npc(int(housemate.id))
						var mate2: Dictionary = (await app.player_hud.api.npc_detail(int(housemate.id))).body
						print("theother: [", app.player_frame.clock_label.text, "] ", mate2.name, " ação=", mate2.get("currentAction"), " ", _need_line(mate2))
					await app.get_tree().create_timer(3.0).timeout
					both += 3.0
			"sleepfast": # #255: dormir acelerando (só quem joga sozinho): o motor corre o tempo até descansar
				await app.player_hud.sleep(-1)
				app.player_hud.api.invalidate_npc(app.player_hud.npc_id)
				var slept: Dictionary = (await app.player_hud.api.npc_detail(app.player_hud.npc_id)).body
				print("sleepfast: ação=", slept.get("currentAction"), " (1 = dormir) sono=", slept.get("sleep"), " tempo=", app.player_hud.time_view)
			"theotherlog": # #255: `theotherlog:S` imprime as barras da outra pessoa da casa (a que ninguém conduz) a cada 6 s reais por S s
				var seen := 0.0
				while seen < float(arg):
					for housemate in app.player_hud.housemates:
						app.player_hud.api.invalidate_npc(int(housemate.id))
						var mate: Dictionary = (await app.player_hud.api.npc_detail(int(housemate.id))).body
						print("theother: [", app.player_frame.clock_label.text, "] ", mate.name, " ação=", mate.get("currentAction"), " ", _need_line(mate))
					await app.get_tree().create_timer(6.0).timeout
					seen += 6.0
			"interrupt": # #255: Espaço: para o que o corpo faz (o que já subiu fica)
				await app.player_hud.interrupt()
			"theother": # #255: o NPC que ninguém conduz: imprime as barras dele pela ficha do motor
				for housemate in app.player_hud.housemates:
					app.player_hud.api.invalidate_npc(int(housemate.id))
					var other: Dictionary = (await app.player_hud.api.npc_detail(int(housemate.id))).body
					print("theother: [", app.player_frame.clock_label.text, "] ", other.name, " ação=", other.get("currentAction"), " em=", other.get("currentLocation"), " ", _need_line(other), " | dica: ", PlayerFrame.hint_line(other.get("needHint")))
			"waituse": # #255: espera (até S s reais) o uso acabar; imprime as barras uma vez por segundo
				var waited := 0.0
				while app.player_hud.busy.active() and waited < float(arg):
					await app.get_tree().create_timer(1.0).timeout
					waited += 1.0
				print("waituse: ", waited, " s; ocupado=", app.player_hud.busy.active())
			"cancelq": # #255: tira a ação N da fila (0 = a próxima)
				await app.player_hud.cancel_queued(int(arg))
			"where": # #252: onde está o corpo conduzido (id, nome, posição fina, prédio e andar do motor, câmera)
				print("where: chão=", app.player_frame._ground, " npc=", app.player_hud.npc_id, " ", app.player_hud.npc_name, " fine=", app.player_hud.fine, " prédio=", app.player_hud.building_id,
					" andar=", app.player_hud.floor_level, " câmera=", app.rig.target, " seguindo=", app.rig.following)
			"wallcover": # #453: na casa em foco, quanto da tela a parede opaca cobre (raios do frustum) e se ela tapa o peito ou os pés do corpo conduzido
				var house = app.stage.interior_view
				var own = app.world_view.npc_nodes.get(app.player_hud.npc_id)
				var cam: Camera3D = app.rig.camera
				var size: Vector2 = app.get_viewport().get_visible_rect().size
				var cover: float = house.opaque_cover(cam.global_transform, cam.fov, size.x / maxf(size.y, 1.0))
				var hidden := "-" if own == null else "peito=%s pés=%s" % [house.opaque_between(cam.global_position, own.global_position + Vector3(0, house.wall_height() * 0.55, 0)),
					house.opaque_between(cam.global_position, own.global_position + Vector3(0, 0.1, 0))]
				print("wallcover: %d%% da tela com parede opaca, tapado: %s, braço=%s giro=%s" % [roundi(cover * 100.0), hidden, snappedf(app.rig.arm, 0.01), snappedf(rad_to_deg(app.rig.get("_swing") if app.rig.get("_swing") != null else 0.0), 0.1)])
			"rooms": # #268: os cômodos do andar como a câmera de dentro os enxerga (caixas em células) e a caixa da casa; `rooms:cam` imprime também o enquadramento do olho
				var iv = app.stage.interior_view
				var cell_size: float = preload("res://Scenes/grid.gd").CELL
				var floor_cells: AABB = iv.floor_box()
				print("rooms: casa=", Vector2(floor_cells.position.x, floor_cells.position.z) / cell_size, " tam=", Vector2(floor_cells.size.x, floor_cells.size.z) / cell_size)
				for box: AABB in iv.room_boxes():
					print("rooms: cômodo ", Vector2(box.position.x, box.position.z) / cell_size, " tam=", Vector2(box.size.x, box.size.z) / cell_size)
				if arg == "cam":
					print("rooms: braço=", snappedf(app.rig.arm, 0.01), " inclinação=", snappedf(rad_to_deg(app.rig.view_pitch), 0.1), " corpo=", app.player_hud.fine)
			"quietui": # #1189: a tela de quem joga como no jogo de verdade (as medidas correm sem preferências); `quietui:known` com as teclas já aprendidas
				var quiet = preload("res://Scenes/menu/game_settings.gd").new()
				quiet.path = "user://quietui.cfg"
				if arg == "known":
					for lesson in app.AppUi.KeyLessons.TAUGHT:
						quiet.lessons[lesson] = 9
				app.AppUi.quiet_player(app, quiet)
				app.player_frame.focus.refresh()
				if arg == "keys": # #1308: `quietui:keys` o aviso das teclas novas, como o vê quem já tinha trocado algumas
					quiet.bindings_before = {"goals": KEY_K, "strike": KEY_F}
					quiet.bindings = quiet.bindings_before.duplicate()
					quiet.keys_changed = true
					app.settings = quiet
					app.keys_notice.offer()
			"playermenu": # #1189: abre o menu da pessoa (`playermenu:time` o do relógio)
				if arg == "time":
					app.player_menu.open_time()
				elif arg == "life": # #955: a vida do personagem e as propostas
					app.player_hud.open_life()
				else:
					app.player_menu.open()
			"ruler": # #535: a régua do tempo como cada modo a mostra (rótulos, degrau marcado, dica); `ruler:open` abre o seletor do observador
				var picker: OptionButton = app.clock_panel.speed_picker
				var watched: Array = []
				for ri in picker.item_count:
					watched.append(picker.get_item_text(ri))
				var played: Array = app.player_frame.speed_values.map(func(v): return app.player_frame.speed_text(int(v))) if app.player_frame != null else []
				print("ruler: observador=", watched, " marcado=", picker.get_item_text(picker.selected) if picker.selected >= 0 else "", " dica=", picker.tooltip_text.replace("
", " "),
					" | jogador=", played, " marcado=", app.player_frame.speed_now if app.player_frame != null else "", " visível=", app.player_frame.speed_box.visible if app.player_frame != null else false)
				if arg == "open" and picker.is_visible_in_tree():
					picker.show_popup()
					await app.get_tree().create_timer(0.3).timeout
				elif arg == "close":
					picker.get_popup().hide()
			"speedinfo": # #260: a velocidade do tempo como o HUD e o motor a mostram (botões, relógio, ritmo)
				var st: Dictionary = (await app.api.clock_status()).body
				print("speedinfo: botões=", app.player_frame.speed_box.visible, " marcado=", app.player_frame.speed_now, " hud=", app.player_hud.speed_now(), " motor=", st.get("playerSpeed"),
					" Δ=", st.get("tickDeltaMs"), " modo=", st.get("rhythm"), " relógio=", app.player_frame.clock_label.text)
			"clockrate": # #261: `clockrate:S` mede por S s reais quanto o relógio do MOTOR andou (segundos de mundo por segundo real) e imprime com a velocidade e o relógio da tela
				var rate_a: Dictionary = (await app.api.clock_status()).body
				var rate_t0 := Time.get_ticks_msec()
				await app.get_tree().create_timer(float(arg if arg != "" else "3")).timeout
				var rate_b: Dictionary = (await app.api.clock_status()).body
				var real_s := (Time.get_ticks_msec() - rate_t0) / 1000.0
				print("clockrate: velocidade=", rate_b.get("playerSpeed"), " Δ=", rate_b.get("tickDeltaMs"), " ticks/s do laço=", rate_b.get("loopTicksPerSecond"), " mundo andou ",
					snappedf((float(rate_b.atMs) - float(rate_a.atMs)) / 1000.0, 0.1), " s em ", snappedf(real_s, 0.1), " s reais = ", snappedf((float(rate_b.atMs) - float(rate_a.atMs)) / 1000.0 / real_s, 0.1),
					"× | relógio da tela=", app.player_frame.clock_label.text)
			"lamps": # #260: as luzes dos objetos da casa (quantas, em que nível) e a luz do dia que o cliente usa
				var view = app.stage.interior_view
				print("lamps: casa=", app.stage.active, " luzes=", view.lamp_count(), " ligadas pelo motor=", view.lit_count(), " nível=", view._lamp_level, " luz do dia=", app.day_cycle.daylight(), " hora=", app.day_cycle.hour, " | luzes do motor (delta)=", app.store.interior.get("lights"),
					" | peças das luzes=", view._lamps.map(func(l): return [l.get_meta("piece", -1), l.get_meta("switch", false), l.visible]))
			"usefx": # #306: os efeitos de uso ligados agora (o motor diz quem usa o quê), as partículas de fim de uso e o que os ocupantes usam
				var fx_view = app.stage.interior_view
				print("usefx: ligados=", fx_view.active_fx(), " de ", fx_view._fx.size(), " | fim de uso=", fx_view.sparkles_shown, " | janelas=", fx_view.window_count(),
					" | em uso (motor)=", app.store.interior.get("inUse"))
			"look": # #306: `look:glow=0`, `look:grade=0` (#452), `look:shadow=0`, `look:tex=0` (1 volta) desliga uma parte do acabamento na mesma sessão, para medir o custo de cada uma com `fps`
				var look_view = app.stage.interior_view
				var look_on := arg.get_slice("=", 1) != "0"
				match arg.get_slice("=", 0):
					"all": # tudo do #306 junto (aproxima a base na mesma sessão: o par mais limpo numa máquina dividida)
						for part in ["glow", "shadow", "tex", "trim", "windows", "fx"]:
							await run(app, ["look:%s=%s" % [part, arg.get_slice("=", 1)]])
					"glow":
						app._environment.glow_enabled = look_on
					"grade": # #452: a gradação de cor (saturação e contraste pela hora)
						app._environment.adjustment_enabled = look_on
					"shadow":
						for lamp in look_view._lamps:
							if is_instance_valid(lamp):
								lamp.shadow_enabled = look_on
					"lamps": # acende (só no desenho) todas as luzes da casa, para medir a sombra sem depender de o motor ligá-las
						for lamp in look_view._lamps:
							if is_instance_valid(lamp):
								lamp.visible = look_on
								lamp.light_energy = float(lamp.get_meta("energy", 1.0)) if look_on else 0.0
					"trim", "windows": # rodapés / janelas de dentro somem
						for wall in look_view._walls:
							if arg.begins_with("trim") and wall.get("trim") is Node3D:
								wall.trim.visible = look_on
							elif arg.begins_with("windows"):
								for pane in wall.get("panes", []):
									pane.visible = look_on
					"fx": # os nós dos efeitos de uso somem da árvore de desenho (mesmo apagados)
						for fx in look_view._fx:
							if is_instance_valid(fx):
								fx.visible = look_on
					"tex":
						for material in look_view._materials.values():
							if not material.has_meta("tex"):
								material.set_meta("tex", material.albedo_texture)
							material.albedo_texture = material.get_meta("tex") if look_on else null
				print("look: ", arg)
			"places": # #269: os nomes dos prédios como o cliente os rotula (o que `clickgo:place=` procura) e a casa do corpo conduzido
				var names: Array = []
				for bid in app.store.buildings:
					names.append("%s=%s" % [bid, app.world_view.building_labels.text_for(app.store.buildings[bid], app.store.building_states.get(bid, {}), app.registry)])
				print("places: casa=", app.player_hud.home_building, " | ", names)
			"light": # #452 (só captura): `light:HH[,estação[,clear]]` prende o céu na hora HH (e a estação winter|spring|summer|autumn do chão, das copas e do sol) sem mexer no motor
				var light_args := arg.split(",")
				if light_args.size() > 1:
					app.store.climate = app.store.climate.duplicate()
					app.store.climate.season_key = light_args[1]
					var dressed: Dictionary = (app.store.climate.get("weather", {}) as Dictionary).duplicate() # #871: e a folhagem da estação (a foto de verão numa semente em janeiro saía cinza)
					dressed.foliage = {"winter": {"fraction": 0.0, "phase": "bare", "turning": 0.0}, "spring": {"fraction": 1.0, "phase": "full", "turning": 0.0},
						"summer": {"fraction": 1.0, "phase": "full", "turning": 0.0}, "autumn": {"fraction": 0.8, "phase": "turning", "turning": 0.8}}.get(light_args[1], {})
					if dressed.size() > 1: # mundo sem o tempo do motor segue sem tempo
						app.store.climate.weather = dressed
					if light_args.size() > 2 and light_args[2] == "clear": # céu limpo e chão seco, nascer 6 h e pôr 18 h (mesma cena antes/depois)
						var clear_sky: Dictionary = (app.store.climate.get("weather", {}) as Dictionary).duplicate()
						clear_sky.merge({"now_c": 18.0, "feels_c": 18.0, "min_c": 12.0, "max_c": 22.0, "mm": 0.0, "wind": 0.0, "daylight": 12.0, "wet_pm": 0, "lost_days": 0}) # mundo cujo clima ainda não chegou
						clear_sky.merge({"precipitation": "none", "intensity": "", "storm": false, "ground": "dry", "snow_cm": 0.0, "frost": false, "sunrise": 6.0, "sunset": 18.0}, true)
						app.store.climate.weather = clear_sky
						app.store.climate_regions = []
						for road_cell in app.store.roads:
							app.store.roads[road_cell].ground = "dry"
							app.store.roads[road_cell].snow_cm = 0.0
						app.world_view._mark_ground()
					app.store.climate_changed.emit()
				app.day_cycle.hold(float(light_args[0]))
				print("light: janelas acesas=", _window_light(app), " de ", app.store.buildings.size())
				print("light: hora=", app.day_cycle.hour, " estação=", app.day_cycle.season, " fase=", app.day_cycle.phase_name(), " exposição=", snappedf(app.day_cycle.environment.tonemap_exposure, 0.01))
			"rift": # #912: a incursão no céu, de ensaio ou de verdade (formas no alto de `dev/rift_step.gd`)
				await RiftStep.run(app, arg)
			"nature": # #1427: a mata, a praia e os bichos de perto (formas no alto de `dev/nature_step.gd`)
				NatureStep.run(app, arg)
			"sky": # #269: o céu que o cliente usa agora (hora, nascer e pôr do sol, fase, luz) e o tempo do motor que chegou
				var cycle = app.day_cycle
				print("sky: hora=", snapped(cycle.hour, 0.01), " nascer=", cycle.sunrise, " pôr=", cycle.sunset, " fase=", cycle.phase_name(), " luz=", snapped(cycle.daylight(), 0.01),
					" | tempo do motor: nascer=", app.store.weather_at(Vector2i(0, 0)).get("sunrise"), " pôr=", app.store.weather_at(Vector2i(0, 0)).get("sunset"), " luz do dia=", app.store.weather_at(Vector2i(0, 0)).get("daylight"))
			"walls": # #260: troca o modo das paredes (a tecla V)
				app.cycle_walls()
			"hudclock": # #256: `hudclock:N` imprime a cada 1 s, por N s, o relógio que a TELA mostra (texto e horas do mundo) e o ritmo que o cliente usa
				var clock_start := Time.get_ticks_msec()
				var clock_first := -1.0
				for _tick in int(float(arg if arg != "" else "1")) + 1:
					var hours: float = app.day_cycle._tick
					if clock_first < 0.0:
						clock_first = hours
					print("hudclock: t=%.2f s relogio=%s mundo=%.5f h (+%.1f s de mundo) ritmo=%.1f s/s" % [(Time.get_ticks_msec() - clock_start) / 1000.0,
						app.day_cycle.clock_text(), hours, (hours - clock_first) * 3600.0, app.day_cycle._ticks_per_second * 3600.0])
					await app.get_tree().create_timer(1.0).timeout
			"gait": # #256: `gait:W=5` anda 5 s e mede o que está desenhado: m/s do corpo, passos/s e quanto o pé de apoio anda no mundo (deslize)
				var gkey := OS.find_keycode_from_string(arg.get_slice("=", 0))
				var gpress := InputEventKey.new()
				gpress.keycode = gkey
				gpress.physical_keycode = gkey
				gpress.pressed = true
				Input.parse_input_event(gpress)
				var secs := float(arg.get_slice("=", 1)) if "=" in arg else 5.0
				var samples: Array = []
				var elapsed := 0.0
				while elapsed < secs:
					await app.get_tree().process_frame
					var dt := app.get_process_delta_time()
					elapsed += dt
					var actor = app.player_actor()
					if actor == null or actor._rig == null or elapsed < 1.5: # a 1ª parte é a arrancada
						continue
					var ankle: Vector3 = actor.transform * (actor._legs[0].transform * actor._rig._knees[0].transform * actor._rig._ankles[0].transform).origin
					samples.append({"t": elapsed, "pos": actor.position, "phase": actor._rig.phase, "ankle": ankle, "stance": fposmod(actor._rig.phase / TAU, 1.0) < actor._rig._duty})
				var grelease: InputEventKey = gpress.duplicate()
				grelease.pressed = false
				Input.parse_input_event(grelease)
				if samples.size() > 2:
					var first: Dictionary = samples[0]
					var last: Dictionary = samples[samples.size() - 1]
					var span: float = last.t - first.t
					var cell_m: float = load("res://Scenes/grid.gd").cell_meters
					var mps: float = (last.pos - first.pos).length() * cell_m / span
					var cycles: float = (last.phase - first.phase) / TAU / span
					var drift := 0.0
					var stance_travel := 0.0
					var path_len := 0.0
					var worst_step := 0.0
					var rig_speed := 0.0
					for i in range(1, samples.size()):
						var d: float = (samples[i].pos - samples[i - 1].pos).length()
						path_len += d
						worst_step = maxf(worst_step, d)
					print("gait: caminho percorrido %.2f m x deslocamento liquido %.2f m (puxoes aumentam o primeiro), maior passo por quadro %.3f m em %d quadros" % [
						path_len * cell_m, (last.pos - first.pos).length() * cell_m, worst_step * cell_m, samples.size()])
					for i in range(1, samples.size()):
						if samples[i].stance and samples[i - 1].stance:
							drift += (samples[i].ankle - samples[i - 1].ankle).length()
							stance_travel += (samples[i].pos - samples[i - 1].pos).length()
					print("gait: %.2f m/s | %.2f passos/s | pé de apoio andou %.3f unidades para %.3f do corpo no apoio (deslize %.0f%%) | amostras=%d" % [mps, cycles * 2.0, drift, stance_travel,
						100.0 * drift / maxf(stance_travel, 0.0001), samples.size()])
				else:
					print("gait: sem amostras (ator=", app.player_actor() != null, ")")
			"act":
				await app.player_hud.act(arg)
			"creator": # AD-197q: abre o criador de personagem (cidades e primeira amostra do motor)
				await app.open_creator()
			"lineup": # #454: `lineup:world|preview` mulher e homem de 8, 25, 45 e 70 anos lado a lado, pelo MESMO corpo do mundo (só captura)
				await _lineup(app, arg)
			"creatorset": # AD-197t: `creatorset:name=Ana,age=29,role=child,family=0,money=90,height=1.65,look.skinTone=30,outfit=3` preenche o criador
				await _creator_set(app, arg)
			"creatorstep": # #222: `creatorstep:N` vai à etapa N do criador (1 Origem … 5 Poderes, 6 Revisar), com a prévia do motor
				await app.creator.designer.go_to(int(arg) - 1)
			"account": # #1458: `account:linked+cronicas` (Scenes/dev/account_steps.gd)
				load("res://Scenes/dev/account_steps.gd").run(app, arg)
			"camtrail": # #1443: grava e mede o balanço da câmera da 3ª pessoa num trajeto
				await preload("res://Scenes/dev/camera_trail.gd").run(app, arg)
			"gift", "creatorpower", "creatorlevel": # #1368: dar e tirar poder pela tela
				await preload("res://Scenes/dev/gift_steps.gd").run(app, name, arg)
			"creatorrandom": # #222: sorteia a aparência no cliente (o motor valida)
				app.creator.designer._randomize_look(app.creator.designer._all_look_keys())
				await app.creator.designer.refresh()
			"creatorcreate": # AD-197t: cria a pessoa montada e entra
				await app.creator.designer.refresh()
				await app.creator.designer.create()
			"creatorpick": # AD-197q: `creatorpick:N` entra como o N-ésimo candidato que a vontade deixa (0 = o primeiro)
				if app.creator.mode != "sample":
					await app.creator.set_mode("sample")
				var open_cards: Array = app.creator.cards.filter(func(c): return not c.button.disabled)
				if int(arg) < open_cards.size():
					var card: Dictionary = open_cards[int(arg)]
					var who: String = ""
					for c in app.creator.sample.get("candidates", []):
						if int(c.npcId) == int(card.npc_id):
							who = String(c.name)
					await app.creator.choose(int(card.npc_id), who)
			"admin":
				app.admin_window.open()
				app.admin_window.reason_input.text = arg
				await app.admin_window.pause()
			"adminsearch":
				app.admin_window.open()
				app.admin_window.tabs.current_tab = 1
				app.admin_window.search_input.text = arg
				await app.admin_window.search()
			"treasury":
				var cities: Array = app.store.cities.keys()
				if cities.size() > 0:
					await app.enter_scope("City", cities[0])
					await app.economy.show_treasury(String(cities[0]), "Cidade")
			"trades":
				await app.open_trades(int(arg))
			"tech":
				await app.technology.show_culture(int(arg))
			"size":
				var wh: PackedStringArray = arg.split("x")
				DisplayServer.window_set_size(Vector2i(int(wh[0]), int(wh[1])))
				await app.get_tree().create_timer(0.5).timeout
			"hover": # #436: `hover:X,Y` põe o mouse ali (a dica do espectador lê o que está sob ele) e imprime se a dica está na tela
				var hp: PackedStringArray = arg.split(",")
				app.get_viewport().warp_mouse(Vector2(float(hp[0]), float(hp[1])))
				await app.get_tree().create_timer(0.3).timeout
				print("hover: dica=", app.tooltip.visible, " texto=", app.tooltip_label.text if app.tooltip.visible else "")
			"demo":
				_demo(app, arg)
			"materialize":
				await app.npc_panel.materialize()
			"talk":
				await app.select_npc(int(arg))
				await app.talk_to(int(arg))
			"timesay":
				var started := Time.get_ticks_msec()
				app.conversation.send(arg)
				while app.conversation.waiting and Time.get_ticks_msec() - started < 30000:
					await app.get_tree().process_frame
				print("timesay: esperou ", Time.get_ticks_msec() - started, " ms; avisos=", app.toasts.history, " linhas=", app.conversation.lines.size())
			"gametalk": # #237: a conversa do modo jogador (caixa de jogo com escolhas) com o NPC `arg`, sem depender de quem está ao lado
				app._on_player_menu(true)
				app.conversation.game_style = app.player_mode
				app.conversation.player_id = app.player_hud.player_id # #455: as falas do motor
				await app.conversation.start(int(arg), app.registry.person_name(int(arg)))
				print("gametalk: falas=", app.conversation.choices.map(func(c): return "%s%s" % [c.get("text", ""), "" if c.get("available", false) else " [%s]" % c.get("reason", "")]))
			"toasts":
				print("toasts: ", app.toasts.history)
			"pick":
				await app.conversation.pick(int(arg) - 1)
				print("pick: linhas=", app.conversation.lines.map(func(l): return "%s: %s" % [l.who, l.text]), " status=", app.conversation.status_text)
				print(TalkProbe.line(TalkProbe.measure(app))) # #631: a conversa na tela depois da resposta
			"pickid": # #455: escolhe a fala do motor pelo id (`pickid:ask-work`), seja qual for a posição na lista
				var at := -1
				for i in app.conversation.choices.size():
					if String(app.conversation.choices[i].get("id", "")) == arg:
						at = i
				await app.conversation.pick(at)
				print("pickid: ", arg, " em ", at, " linhas=", app.conversation.lines.map(func(l): return "%s: %s" % [l.who, l.text]), " status=", app.conversation.status_text)
			"say":
				await app.conversation.send(arg)
			"follow":
				app.follow_selected()
			"pause": # #1458: `pause:options` já nas Opções; `pause:close` fecha tudo
				if arg == "options":
					app.pause_menu.show_options()
				elif arg == "close":
					app.pause_menu.close()
				else:
					await app.pause_menu.open()
			"tips":
				app.first_steps.start(true)
				for _i in int(arg):
					app.first_steps.next_tip()
			"help":
				app.first_steps.open_help()
				if arg == "actions": # #238: a página "O que dá para fazer" da ajuda do jogador
					app.first_steps.toggle_actions()
			"guide": # #238: o guia da primeira posse (`guide:N` vai ao passo N, de 1; `guide:close` fecha)
				if arg == "close": # #618: o guia da 1ª posse chega 1,2 s + a resposta do motor depois da posse; fechar antes dele não o impedia de abrir
					var hud = app.player_hud # depois (e ficar aberto, pausando o resto do roteiro): espera a oferta (até 10 s) e fecha
					var guide_wait := 0.0
					while hud.settings != null and not hud.settings.has_seen_guide("guide:" + hud.world_key) and guide_wait < 10.0:
						await app.get_tree().process_frame
						guide_wait += app.get_process_delta_time()
					hud.frame.guide.close()
					continue
				await app.player_hud.show_guide()
				var guide = app.player_hud.frame.guide
				for _i in maxi(int(arg) - 1, 0):
					guide.go(1)
				print("guide: ", guide.steps.size(), " passos; passo ", guide.index + 1, ": ", guide.steps[guide.index].text if guide.visible else "(fechado)")
			"xray": # AD-177: raio-x, planta, ficha da rua mais usada e do lote com quintal, contagem do chão
				app.reading.toggle_xray()
			"clean": # #308: só captura: some com os painéis (`clean:0` os traz de volta)
				app._ui.visible = arg == "0"
				app.toasts.visible = arg == "0"
			"focuscell": # #243: só captura: `focuscell:x,y` põe a câmera na célula (sem corpo), para fotografar a árvore cortada e o toco
				var cell_xy := arg.split(",")
				app.focus_point(Vector3((float(cell_xy[0]) + 0.5) * Grid.CELL, 0.0, (float(cell_xy[1]) + 0.5) * Grid.CELL))
			"underground": # #308: `underground:section[,linha]` abre o corte do chão, `underground:cave[,boca]` entra na gruta, `underground:walk,<s>` anda para a frente nela, `underground:off` fecha
				match arg.get_slice(",", 0):
					"section":
						await app.underground.toggle_section(int(arg.get_slice(",", 1)) if arg.contains(",") else Grid.to_cell(app.rig.target).y)
					"cave":
						app.underground.explore(int(arg.get_slice(",", 1)) if arg.contains(",") else -1)
					"walk":
						for _i in int(float(arg.get_slice(",", 1)) * 20.0):
							app.underground.walk(Vector2(0, -1), 0.05)
					_:
						app.underground.close()
				print("underground: estado=", app.underground.state, " linha=", app.underground.row, " celula=", app.underground.at, " galeria=", app.underground.cells.size())
			"hills": # #308: quantos blocos de relevo, e os triângulos que a placa desenhou no quadro (o nível de detalhe por distância)
				print("hills: blocos=", app.world_view.terrain.ground_mesh.get_child_count(), " triangulos=", RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_PRIMITIVES_IN_FRAME),
					" chamadas=", RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_DRAW_CALLS_IN_FRAME))
			"focuswork": # AD-193: câmera e ficha na primeira obra do escopo (captura da fumaça)
				for work_id in app.store.works:
					app.focus_point(app.point_of({"kind": "work", "id": int(work_id)}))
					await app.inspect({"kind": "work", "id": int(work_id)})
					break
			"plan":
				app.reading.toggle_plan()
			"street":
				var best := Vector2i(-1, -1)
				for cell in app.world_view.ground.drawn_roads:
					if best == Vector2i(-1, -1) or int(app.store.roads[cell].users) > int(app.store.roads[best].users):
						best = cell
				if best != Vector2i(-1, -1):
					await app.inspect(Registry.ref(Registry.STREET, "%d,%d" % [best.x, best.y]))
					app.rig.focus(Grid.to_world(best))
			"lot":
				for id in app.store.buildings:
					if not app.store.buildings[id].get("lot", {}).get("croft", []).is_empty():
						await app.inspect(Registry.ref(Registry.BUILDING, int(id)))
						app.rig.focus(app.world_view.building_center(int(id)))
						break
			"ground":
				var crofts: int = app.store.buildings.values().filter(func(b): return not b.get("lot", {}).get("croft", []).is_empty()).size()
				print("ground: scope=%s roads=%d drawn=%d buildings=%d with_croft=%d road_pieces=%d lot_pieces=%d syncs=%d" % [app.store.kind,
					app.store.roads.size(), app.world_view.ground.drawn_roads.size(), app.store.buildings.size(), crofts,
					app.world_view.ground.road_pieces, app.world_view.ground.lot_pieces, app.road_sync.refreshes])
			"roads": # AD-181: rua por delta, obras e quem anda pela rota agora
				var surfaces := {}
				for cell in app.store.roads:
					surfaces[app.store.roads[cell].surface] = surfaces.get(app.store.roads[cell].surface, 0) + 1
				var walking: int = app.world_view.npc_nodes.values().filter(func(a): return a.walk != null).size()
				print("roads: scope=%s live=%s cells=%d drawn=%d reserved=%d surfaces=%s works=%d walking=%d routes=%d syncs=%d" % [app.store.kind,
					app.store.roads_live, app.store.roads.size(), app.world_view.ground.drawn_roads.size(), app.world_view.ground.reserved.size(),
					surfaces, preload("res://Store/road_book.gd").work_cells(app.store.roads).size(), walking,
					app.store.npcs.values().filter(func(n): return not n.get("route", []).is_empty()).size(), app.road_sync.refreshes])
			"walker": # segue alguém andando pela rota (rota no chão)
				for id in app.world_view.npc_nodes:
					if app.world_view.npc_nodes[id].walk != null and not app.world_view.npc_nodes[id].walk.done:
						await app.select_npc(int(id))
						app._highlight(int(id))
						app.follow_selected()
						break
			"heat":
				app.reading.toggle_heat()
			"log":
				var moving := 0
				var actions := {}
				for id in app.store.npcs:
					var a: int = app.store.npcs[id].action
					actions[a] = actions.get(a, 0) + 1
				print("log: scope=", app.store.kind, " cursor=", app.stream.cursor, " state=", app.stream.state, " npcs=", app.store.npcs.size(), " actions=", actions)
				# AD-193: obras que o cliente recebeu e quantas desenhou como canteiro (e quem está no lote com a obra como alvo)
				var sites := 0
				for node in app.world_view.buildings.nodes.values():
					if node.has_meta("work_id"):
						sites += 1
				var on_site := 0
				for id in app.store.npcs:
					if String(app.store.npcs[id].get("target", {}).get("kind", "")) == "work":
						on_site += 1
				var works_text: Array = []
				for work in app.store.works.values():
					var mat := ""
					for entry in work.materials: # AD-194: material no lote / posto / total
						mat += ":mat=%d/%d/%d" % [int(entry.get("on_site", -1)), int(entry.placed), int(entry.needed)]
					works_text.append("%d:%s:%d%%:%s:turma=%d+%d:lote=%d%s" % [int(work.id), String(work.kind), int(round(float(work.progress) * 100.0)),
						String(work.halt) if String(work.halt) != "" else "anda", work.crew.size(), work.helpers.size(), work.on_site.size(), mat])
				var arrivals := 0
				for event in app.registry.events.values():
					if String(event.get("label", "")).begins_with("Chegou ao lote"):
						arrivals += 1
				var carrying := 0 # AD-195: quem leva material nas mãos (observável `carried`)
				for id in app.store.npcs:
					for load in app.store.npcs[id].get("obs", {}).get("carried", []):
						if int(load.get("resource_id", load.get("resourceId", -1))) == 3:
							carrying += 1
				print("log-works: carregando=", carrying, " cargas_no_registro=", arrivals, " works=", app.store.works.size(), " sites=", sites, " npcs_on_site=", on_site, " ", " ".join(works_text))
			"walls":
				var view = app.stage.interior_view
				var heights := {}
				for wall in view._walls:
					heights[snappedf(wall.mesh.size.y, 0.01)] = heights.get(snappedf(wall.mesh.size.y, 0.01), 0) + 1
				print("walls: n=", view._walls.size(), " heights=", heights, " dir=", view._view_dir, " center=", view._center)
			"click", "dblclick", "hover":
				var xy: PackedStringArray = arg.split(",")
				var position := Vector2(float(xy[0]), float(xy[1]))
				var move := InputEventMouseMotion.new()
				move.position = position
				move.global_position = position
				Input.parse_input_event(move)
				await app.get_tree().process_frame
				if name != "hover":
					var press := InputEventMouseButton.new()
					press.position = position
					press.global_position = position
					press.button_index = MOUSE_BUTTON_LEFT
					press.pressed = true
					press.double_click = name == "dblclick"
					app.window_return.forget() # #1446: a janela da foto pode estar atrás de outra
					Input.parse_input_event(press)
					await app.get_tree().process_frame
					var lift: InputEventMouseButton = press.duplicate() # #1452: sem o soltar, um poder de segurar ficaria aceso
					lift.pressed = false
					Input.parse_input_event(lift)
				await app.get_tree().create_timer(0.3).timeout
				print("hover: ", app.hover_text.replace("\n", " | "))
			"fire": # #210 (só medição e captura): `fire:X,Y[,n[,calor]]` acende n focos (padrão 1, calor 0 a 1000, padrão 900) nos prédios mais perto da célula, com quem está em volta jogando água; não mexe no motor. `fire:off` apaga
				if app.banner != null:
					app.banner.text = "MEDIDA DE DESEMPENHO: fogo de teste. Isto não é o mundo do jogo."
					app.banner.visible = arg != "off"
				for fire_id in app.store.fires.keys():
					if fire_id < 0:
						app.store.fires.erase(fire_id)
				if arg != "off":
					var fire_args := arg.split(",")
					var fire_at := Vector2i(int(fire_args[0]), int(fire_args[1]))
					var lit := light_fires(app.store, fire_at, int(fire_args[2]) if fire_args.size() > 2 else 1, int(fire_args[3]) if fire_args.size() > 3 else 900)
					var hands := 0
					for npc_id in app.world_view.npcs.nodes:
						if hands < lit * 24 and Vector2(app.store.npcs[npc_id].cell - fire_at).length() <= 40.0:
							app.world_view.npcs._apply_body(app.world_view.npcs.nodes[npc_id], {"state": "firefighting", "label": "Apagando o incêndio", "pose": "douse", "with": null})
							hands += 1
					print("fire: focos=", lit, " apagando=", hands)
				app.store.fires_changed.emit()
			"stress", "stress_look", "stress_carry", "stress_carry_before":
				if app.banner != null:
					app.banner.text = "MEDIDA DE DESEMPENHO: pessoas de teste. Isto não é o mundo do jogo."
					app.banner.visible = true
				# Carga sintética: N NPCs andando pelo mapa para medir quadros por segundo. `stress_look` dá a cada um
				# genes de aparência (como um mundo com o bloco Appearance); `stress` mantém o sorteio local de sempre. `stress_carry` (#47) dá a cada
				# um uma peça inventada no tamanho medido, e `stress_carry_before` a mesma peça com a forma genérica de antes.
				var count := int(arg)
				var carrying: bool = name.begins_with("stress_carry")
				if carrying:
					CarryScene.set_up(app, count, name == "stress_carry_before")
					await app.get_tree().create_timer(2.0).timeout # a câmera chega e o detalhe de perto liga antes da montagem
				var mount_clock := FrameClock.new()
				var rng := RandomNumberGenerator.new()
				rng.seed = 7
				for i in count:
					var cell := Vector2i(rng.randi_range(0, 29), rng.randi_range(0, 29))
					if carrying:
						cell = CarryScene.near(cell)
					var look := {}
					if name == "stress_look":
						look = {"skin_tone": rng.randi_range(0, 100), "hair_tone": rng.randi_range(0, 100),
							"hair_curl": rng.randi_range(0, 100), "build": rng.randi_range(0, 100)}
					app.store.npcs[100000 + i] = {"id": 100000 + i, "cell": cell, "action": rng.randi_range(0, 7), "city": "", "look": look}
					if carrying:
						app.store.npcs[100000 + i]["obs"] = CarryScene.observable(i)
				app.world_view._rebuild_npcs()
				# #794: a multidão é montada num quadro só, que pode levar centenas de ms: ele e o primeiro quadro completo dela saem à parte, em
				# `montagem_ms`. Na média, a montagem parecia queda de FPS (o delta do motor a cortava em 133 ms e a escondia).
				await app.get_tree().process_frame
				var stress_clock: FrameClock = await FrameClock.from_next_frame(app.get_tree())
				var mount_ms: float = mount_clock.tick() * 1000.0
				var frames := 0
				var elapsed := 0.0
				var worst := 0.0
				var stress_times: Array[float] = [] # #528: cada quadro, para o p1/p5 do `perf_line`
				var stress_draws := 0.0
				while elapsed < 4.0:
					await app.get_tree().process_frame
					var dt: float = stress_clock.tick()
					elapsed += dt
					worst = maxf(worst, dt)
					frames += 1
					stress_times.append(dt)
					stress_draws = maxf(stress_draws, Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME))
					if frames % 30 == 0:
						for i in count:
							var id := 100000 + i
							var from_cell: Vector2i = app.store.npcs[id].cell
							var to_cell := Vector2i(clampi(from_cell.x + rng.randi_range(-1, 1), 0, 29), clampi(from_cell.y + rng.randi_range(-1, 1), 0, 29))
							app.store.npcs[id].cell = to_cell
							app.store.npc_changed.emit(id, from_cell, to_cell, app.store.npcs[id].action)
				if carrying:
					print("stress_carry: peças levadas à vista=", CarryScene.shown(app), " no chão=", app.store.objects.size())
				print("stress: npcs=", count, " fps=", snappedf(frames / elapsed, 0.1), " pior_quadro_ms=", snappedf(worst * 1000.0, 0.1), " montagem_ms=", snappedf(mount_ms, 0.1), " (monitor ", Performance.get_monitor(Performance.TIME_FPS), ")")
				print("perf[stress]: ", perf_line(stress_times, stress_draws, 0.0, app), " montagem_ms=", snappedf(mount_ms, 0.1)) # #528: média, p1/p5 e draw calls para o client-stress.sh
			"novsync": # #316: tira o vsync e o teto de quadros (medir `fps`/`stress` acima de 60 sem rodar o `bench`)
				DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
				Engine.max_fps = 0
			"vfx": # #1320: `vfx:clouds=0,ssao=2`: o nível de um efeito visual sem gravar nada (custo e foto de cada um)
				for pair in arg.split(",", false):
					VisualLevels.put(pair.get_slice("=", 0), int(pair.get_slice("=", 1)))
				if arg.contains("penumbra"):
					for light in app.get_tree().root.find_children("*", "DirectionalLight3D", true, false):
						light.light_angular_distance = preload("res://Scenes/menu/game_settings.gd").SUN_SIZE if VisualLevels.on("penumbra") else 0.0
				print("vfx: ", arg)
			"gfx": # #574: `gfx:shadows=0..3,scale=0.5..1,res=1280x720,full=0|1,mode=fsr|bilinear`: as opções de Gráficos sem gravar nada (a tabela de FPS por opção)
				var prefs = preload("res://Scenes/menu/game_settings.gd").new()
				for pair in arg.split(",", false):
					var value := pair.get_slice("=", 1)
					match pair.get_slice("=", 0):
						"shadows": prefs.shadows = clampi(int(value), 0, prefs.SHADOW_HIGH)
						"scale": prefs.render_scale = clampf(float(value), 0.25, 1.0)
						"res": prefs.resolution = Vector2i(int(value.get_slice("x", 0)), int(value.get_slice("x", 1)))
						"full": # tela cheia (a resolução do monitor): onde a escala 3D mais pesa
							DisplayServer.window_set_mode(DisplayServer.WINDOW_MODE_FULLSCREEN if value == "1" else DisplayServer.WINDOW_MODE_WINDOWED)
				prefs.apply_render_scale(app.get_viewport())
				if arg.contains("mode=bilinear"):
					app.get_viewport().scaling_3d_mode = Viewport.SCALING_3D_MODE_BILINEAR
				prefs.apply_shadows(app.get_viewport())
				if arg.contains("res=") and DisplayServer.get_name() != "headless":
					prefs.apply_resolution()
				await app.get_tree().create_timer(0.5).timeout
				print("gfx: ", arg, " janela=", DisplayServer.window_get_size(), " escala3d=", app.get_viewport().scaling_3d_scale)
			"fps": # #266: `fps:S` mede os quadros por segundo da cena de agora durante S segundos (a casa do sandbox com a mobília inteira); imprime a média e os nós
				var fps_frames := 0
				var fps_elapsed := 0.0
				var fps_worst := 0.0
				var fps_clock: FrameClock = await FrameClock.from_next_frame(app.get_tree())
				while fps_elapsed < float(arg if arg != "" else "4"):
					await app.get_tree().process_frame
					var fps_dt: float = fps_clock.tick()
					fps_elapsed += fps_dt
					fps_worst = maxf(fps_worst, fps_dt)
					fps_frames += 1
				print("fps: ", snappedf(fps_frames / fps_elapsed, 0.1), " pior_quadro_ms=", snappedf(fps_worst * 1000.0, 0.1), " nos=", Performance.get_monitor(Performance.OBJECT_NODE_COUNT), " objetos_desenhados=", Performance.get_monitor(Performance.RENDER_TOTAL_OBJECTS_IN_FRAME))
			"mapa": # #1447: `mapa:0..3` o tamanho do minimapa (3 = escondido), sem guardar; `mapa:grande` abre ou fecha o mapa grande e `mapa:longe` o afasta todo; `mapa:gira` põe a câmera a girar, para medir com o mapa em movimento; `mapa:custo` imprime o que ele gasta por quadro, parado e andando
				if arg == "grande":
					app.map_window.toggle()
				elif arg == "longe":
					app.map_window.zoom_by(-8)
				elif arg == "volta":
					app.player_frame.return_panel.visible = false
				elif arg == "custo":
					await _map_cost(app)
				elif arg == "gira":
					app.get_tree().process_frame.connect(func(): app.rig.yaw += 0.01)
				else:
					app.play_map.set_level(int(arg), false)
				print("mapa: ", arg, " minimapa=", app.play_map.visible, " grande=", app.map_window.visible, " marcas=", app.play_map.marks.marks.size())
			"perf": # #527: `perf:S[,rótulo]` mede S s da cena de agora: média, p1/p5 (pelo percentil 99/95 do tempo de quadro), pior quadro e draw calls
				var perf_spec := arg if arg != "" else "8"
				var perf_times: Array[float] = []
				var perf_elapsed := 0.0
				var perf_draws := 0.0
				var perf_objs := 0.0
				var perf_vp: RID = app.get_viewport().get_viewport_rid()
				RenderingServer.viewport_set_measure_render_time(perf_vp, true)
				var perf_cost := {"process": 0.0, "physics": 0.0, "render_cpu": 0.0, "gpu": 0.0}
				var perf_clock: FrameClock = await FrameClock.from_next_frame(app.get_tree())
				FrameCost.reset()
				while perf_elapsed < float(perf_spec.get_slice(",", 0)):
					await app.get_tree().process_frame
					var perf_dt: float = perf_clock.tick()
					perf_elapsed += perf_dt
					perf_times.append(perf_dt)
					perf_cost.process += Performance.get_monitor(Performance.TIME_PROCESS) * 1000.0
					perf_cost.physics += Performance.get_monitor(Performance.TIME_PHYSICS_PROCESS) * 1000.0
					perf_cost.render_cpu += RenderingServer.viewport_get_measured_render_time_cpu(perf_vp) + RenderingServer.get_frame_setup_time_cpu()
					perf_cost.gpu += RenderingServer.viewport_get_measured_render_time_gpu(perf_vp)
					perf_draws = maxf(perf_draws, Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME))
					perf_objs = maxf(perf_objs, Performance.get_monitor(Performance.RENDER_TOTAL_OBJECTS_IN_FRAME))
				print("perf[%s]: %s ms/quadro: processo=%.2f física=%.2f render_cpu=%.2f gpu=%.2f" % [perf_spec.get_slice(",", 1) if perf_spec.contains(",") else "",
					perf_line(perf_times, perf_draws, perf_objs, app), perf_cost.process / perf_times.size(), perf_cost.physics / perf_times.size(),
					perf_cost.render_cpu / perf_times.size(), perf_cost.gpu / perf_times.size()])
				print("perf-cost: ", FrameCost.report())
			"clipwatch": # #589: `clipwatch:S[,rótulo[,pasta]]` confere a cada quadro, por S s, todo corpo de perto contra o chão, os móveis e as paredes (clip_probe.gd); imprime os casos (e captura o 1º quadro de cada um na pasta)
				var watch = preload("res://Scenes/clip_watch.gd").new()
				var clip_parts := arg.split(",")
				watch.shot_dir = clip_parts[2] if clip_parts.size() > 2 else ""
				var clip_elapsed := 0.0
				while clip_elapsed < float(clip_parts[0]):
					await RenderingServer.frame_post_draw
					clip_elapsed += app.get_process_delta_time()
					watch.sample(app)
				print(watch.report(clip_parts[1] if clip_parts.size() > 1 else ""))
			"bank": # #611: `bank:x,y[,zoom]` põe na beira do rio em (x, y), só no desenho, gente do escopo andando da trilha à água, parada nela, na quina e dormindo na margem, com uma trilha até a água e dois objetos; a câmera vai junto (captura e `clipwatch`)
				BankScene.start(app, arg)
			"drawstat": # #527: o que cada camada do mundo põe no quadro (geometrias visíveis, superfícies, com sombra)
				print(draw_report(app.world_view))
				var kinds := {}
				for node in app.world_view.buildings.find_children("*", "GeometryInstance3D", true, false):
					if (node as GeometryInstance3D).is_visible_in_tree():
						var kind := "%s:%s" % [node.get_class(), String(node.name).rstrip("0123456789_")]
						kinds[kind] = int(kinds.get(kind, 0)) + 1
				print("drawstat-buildings: lotes=", app.world_view.buildings.batches.chunk_count(), " no_lote=", app.world_view.buildings.batches.batched_count(),
					" refeitos=", app.world_view.buildings.batches.rebuilds, " ", kinds)
				var procs := {}
				for node in app.get_tree().root.find_children("*", "", true, false):
					if node.is_processing() or node.is_physics_processing():
						var key := String(node.get_script().resource_path.get_file()) if node.get_script() != null else node.get_class()
						procs[key] = int(procs.get(key, 0)) + 1
				print("drawstat-process: ", procs)
			"layer": # #527: `layer:NpcRenderer=0` esconde (=1 mostra) uma camada do mundo, para medir quanto ela custa no quadro
				var layer_node = app.world_view.get_node_or_null(NodePath(arg.get_slice("=", 0)))
				if layer_node != null:
					layer_node.visible = arg.get_slice("=", 1) != "0"
				else: # `layer:Smoke=0`: todo nó com esse nome dentro do mundo (as peças de um tipo)
					for named in app.world_view.find_children(arg.get_slice("=", 0), "", true, false):
						named.visible = arg.get_slice("=", 1) != "0"
			"merge": # #527: `merge:0` desenha os prédios peça a peça (como antes), `merge:1` mesclados; redesenha a cidade (medida na mesma sessão)
				var renderer = app.world_view.buildings
				renderer.merged = arg != "0"
				renderer._info_signature.clear()
				renderer.rebuild(app.store, app.rig.target)
				while renderer.pending_count() > 0:
					await app.get_tree().process_frame
				print("merge: ", renderer.merged, " prédios=", renderer.nodes.size())
			"bench", "benchbig":
				# quem olha a janela durante a medida precisa saber que isto não é o mundo: é carga sintética local
				if app.banner != null:
					app.banner.text = "MEDIDA DE DESEMPENHO: pessoas e prédios de teste, colocados em grade. Isto não é o mundo do jogo."
					app.banner.visible = true
				await _bench(app, int(arg) if arg != "" else 500, name == "benchbig")
			"playstreet": # só captura (AD-197o): encarna um morador que está na rua (o mesmo do passo "near")
				var id := _street_npc(app)
				if id >= 0:
					await app.select_npc(id)
					await app.incarnate(id)
			"playopen": # só captura (AD-197s2): encarna o morador mais longe de qualquer prédio (rua aberta de verdade)
				var open_id := _open_npc(app)
				if open_id >= 0:
					await app.select_npc(open_id)
					await app.incarnate(open_id)
			"playwall": # só captura (AD-197s4): encarna um morador da rua e o põe a 1 m da quina de um prédio, com a câmera virada para a quina atrás
				var wall_id := _street_npc(app)
				if wall_id >= 0:
					await app.select_npc(wall_id)
					await app.incarnate(wall_id)
					var wall_body: Node3D = app.world_view.npc_nodes.get(wall_id)
					if wall_body != null:
						var spot := _corner_spot(app, wall_body.position)
						if spot.size() == 2:
							wall_body.position = spot[0]
							app.rig.yaw = spot[1]
							app.rig.follow(wall_body)
			"playhome": # só captura (AD-197s): encarna um morador e o põe no meio do prédio mais próximo (só o desenho; o motor não muda)
				var home_id := _street_npc(app)
				if home_id >= 0:
					await app.select_npc(home_id)
					await app.incarnate(home_id)
					var body: Node3D = app.world_view.npc_nodes.get(home_id)
					if body != null:
						var inside := _nearest_box_center(app, body.position, arg == "big")
						if inside != Vector3.INF:
							body.position = inside
							app.rig.follow(body)
			"crowd": # só captura (AD-197r): câmera perto do ponto com mais gente a menos de 0,6 unidade umas das outras
				var best_id := -1
				var best_count := 0
				for id in app.world_view.npc_nodes:
					var at: Vector3 = app.world_view.npc_nodes[id].position
					var count := 0
					for other in app.world_view.npc_nodes.values():
						if Vector2(at.x, at.z).distance_to(Vector2(other.position.x, other.position.z)) < 0.6:
							count += 1
					if count > best_count:
						best_count = count
						best_id = id
				if best_id >= 0:
					print("crowd: ", best_count, " pessoas perto de ", app.world_view.npc_nodes[best_id].position)
					app.rig.focus(app.world_view.npc_nodes[best_id].position)
					app.rig.set_zoom(float(arg) if arg != "" else 4.0)
			"praca": # #564: `praca[:raio_m[,iso|zoom[,largo]]]` câmera de gente (3ª pessoa, sem encarnar) em quem tem mais gente a menos de raio_m (20 m), pelo estado do motor
				var plaza_reach := Grid.units(float(arg.get_slice(",", 0)) if arg != "" else 20.0)
				var in_square := arg.get_slice(",", 2) == "largo" # #641: só quem está no largo da cidade (o raio sozinho pegava um quintal entre casas)
				var plaza_houses: Array = app.world_view.buildings.nodes.values().map(func(node): return node.get_meta("box", AABB()))
				var plaza := square_spot(app.world_view.npc_nodes, app.store.roads, plaza_reach, plaza_houses) if in_square else PlazaScene.open(app, float(arg.get_slice(",", 0)) if arg != "" else 20.0)
				if not in_square:
					print(plaza[1])
				if plaza[0] >= 0:
					var plaza_body: Node3D = app.world_view.npc_nodes[plaza[0]]
					if in_square:
						print("praca: ", plaza[1], " pessoas perto de ", plaza_body.position, " largo=%s hora=%s" % [plaza[2], app.time_label.text])
					if arg.get_slice(",", 1) == "iso": # isométrica de perto em cima da praça
						app.rig.set_mode(app.rig.ISO)
						app.rig.follow(null)
						app.rig.focus(plaza_body.position)
						app.rig.set_zoom(8.0)
					else: # a câmera do jogador que entrou no corpo ali (`praca:20,30`: vinha da isométrica com zoom 30; sem número, o de agora)
						if arg.get_slice(",", 1) != "":
							app.rig.set_zoom(float(arg.get_slice(",", 1)))
						app.rig.follow(plaza_body)
						app.rig.set_mode(app.rig.THIRD)
						if in_square and (plaza[3] as Vector3).distance_to(plaza_body.position) > Grid.units(0.5): # de costas para a rua, de frente para a gente do largo
							var toward: Vector3 = plaza[3] - plaza_body.position
							app.rig.yaw = atan2(-toward.x, -toward.z)
							app.rig._snap_view()
							app.rig._snap = true
			"anda": # #1320: `anda[:limite_s]` espera o mundo andar (o client-stress.sh o solta quando lê a linha da praça)
				var still: String = await PlazaScene.moving(app, float(arg if arg != "" else "30"))
				if still != "":
					print("praca: FALHOU: ", still)
			"camdump": # só diagnóstico (AD-197s): onde estão corpo e câmera, e em que caixas de prédio cada um está
				print(camera_report(app))
			"stacks": # só medida (AD-197r): quantas pessoas ficam a menos de 0,25 unidade de outra e o maior bolo (com onde e o que fazem)
				print(stacks_report(app.world_view.npc_nodes))
			"cam": # só captura (AD-197o): troca o modo da câmera (`cam:first|third|iso`) sem trocar quem ela segue
				app.rig.set_mode({"first": app.rig.FIRST, "third": app.rig.THIRD}.get(arg, app.rig.ISO))
			"third", "first": # só medida (AD-197d): câmera do modo jogador (3ª/1ª pessoa) colada num morador, sem encarnar
				var ids: Array = app.world_view.npc_nodes.keys()
				ids.sort()
				if not ids.is_empty():
					app.rig.follow(app.world_view.npc_nodes[ids[0]])
				app.rig.set_mode(app.rig.THIRD if name == "third" else app.rig.FIRST)
			"unsub": # só medida (AD-188): para de receber deltas (separa o custo do cliente do da máquina dividida com o servidor)
				app.stream.close()
			"rain": # só medida/captura (AD-188): tempo sintético local (`rain:heavy|moderate|light`, `rain:snow`); o motor não muda
				var snow := arg == "snow"
				var fake := {"precipitation": "snow" if snow else "rain", "intensity": "heavy" if snow else (arg if arg != "" else "heavy"),
					"storm": not snow, "wind": 9.0, "ground": "snow" if snow else "mud", "snow_cm": 12.0 if snow else 0.0, "now_c": -3.0 if snow else 9.0,
					"feels_c": -7.0 if snow else 6.0, "min_c": -5.0 if snow else 7.0, "max_c": 0.0 if snow else 11.0, "mm": 12.0, "daylight": 10.0, "wet_pm": 800, "lost_days": 0, "sunrise": 7.0, "sunset": 17.0}
				app.store.climate = app.store.climate.duplicate()
				app.store.climate.weather = fake
				for cell in app.store.roads:
					app.store.roads[cell].ground = fake.ground if int(app.store.roads[cell].surface) < 2 else ("snow" if snow else "wet")
					app.store.roads[cell].snow_cm = fake.snow_cm
				app.store.climate_changed.emit()
				app.world_view._mark_ground()
			"air": # só captura (#926): o ar do tempo de agora: `air:VENTO_MS,DE_GRAUS,MOLHADO_PM` (ex.: `air:0,0,700` névoa parada; `air:8,270,0` vento de oeste)
				var air := arg.split(",")
				app.store.climate = app.store.climate.duplicate()
				app.store.climate.weather = (app.store.climate.get("weather", {}) as Dictionary).duplicate()
				app.store.climate.weather.merge({"wind": float(air[0]), "wind_from": float(air[1]) if air.size() > 1 else 0.0,
					"wet_pm": int(air[2]) if air.size() > 2 else 0, "drought": false, "heat_wave": false}, true)
				app.store.climate_changed.emit()
				await app.get_tree().process_frame
				print("air: névoa=", app.world_view.mist.level, " fumaça=", app.world_view.buildings.smoke_push)
			"mist": # só medida (#926): quantos lençóis de névoa se pintam (`mist:1` ou `mist:2`)
				app.world_view.mist.material.set_shader_parameter("one_sheet", arg != "2")
			"drawall": # só captura (#1505): daqui em diante cada fatia de desenho vai até o fim; sem placa de vídeo, um prédio por quadro levaria minutos
				FrameCost.unbounded_slices = arg != "0"
			"streeteye": # só captura e medida (#926): `streeteye:X,Z,GRAUS[,ALTURA em m[,INCLINAÇÃO]]` põe o olho de uma pessoa na rua, na célula X,Z, virado GRAUS (0 = norte)
				var spot := arg.split(",")
				var walker: Camera3D = app.get_node_or_null("StreetEye")
				if walker == null:
					walker = Camera3D.new()
					walker.name = "StreetEye"
					app.add_child(walker)
				walker.position = Grid.on_ground(Vector3((float(spot[0]) + 0.5) * Grid.CELL, 0.0, (float(spot[1]) + 0.5) * Grid.CELL), (float(spot[3]) if spot.size() > 3 else 1.65) / Grid.cell_meters)
				walker.rotation = Vector3(deg_to_rad(float(spot[4]) if spot.size() > 4 else -6.0), -deg_to_rad(float(spot[2])), 0)
				walker.current = true
			"near": # câmera bem perto de um morador na rua (LOD "perto": ferramenta, objeto e rosto)
				var id := _street_npc(app)
				if id >= 0:
					app.rig.focus(app.world_view.npc_nodes[id].position)
					app.rig.set_zoom(float(arg) if arg != "" else 5.0)
			"selectfirst": # ficha de um morador na rua (o mesmo do passo "near")
				var id := _street_npc(app)
				if id >= 0:
					await app.select_npc(id)
			"building": # ficha do primeiro prédio
				var ids: Array = app.store.buildings.keys()
				ids.sort()
				if not ids.is_empty():
					await app.inspect({"kind": "building", "id": int(ids[0])})
			"next":
				app.next_event()
			"watch":
				app.toggle_watch()
			"hold": # #222: `hold:W=2` segura a tecla (W, A, S, D, SHIFT, SPACE, E) por N s, como o teclado de verdade
				var key_name := arg.get_slice("=", 0)
				if key_name == "CLICK": # #1452: `hold:CLICK=3` segura o botão esquerdo no meio da tela
					var down := InputEventMouseButton.new()
					down.button_index = MOUSE_BUTTON_LEFT
					down.pressed = true
					down.position = app.get_viewport().get_final_transform() * app.aim_point()
					down.global_position = down.position
					app.window_return.forget()
					Input.parse_input_event(down)
					await app.get_tree().create_timer(float(arg.get_slice("=", 1)) if "=" in arg else 0.1).timeout
					var up: InputEventMouseButton = down.duplicate()
					up.pressed = false
					Input.parse_input_event(up)
					continue
				var code := OS.find_keycode_from_string(key_name)
				var press := InputEventKey.new()
				press.keycode = code
				press.physical_keycode = code
				press.pressed = true
				Input.parse_input_event(press)
				await app.get_tree().create_timer(float(arg.get_slice("=", 1)) if "=" in arg else 0.1).timeout
				var release: InputEventKey = press.duplicate()
				release.pressed = false
				Input.parse_input_event(release)
			"barra": # #1452: `barra[:rótulo]` imprime os espaços, o que está na mão, o que ela diz e os usos que o motor mostra no corpo
				var bar = app.player_hud.hotbar
				var acting: Dictionary = app.store.npcs.get(app.player_hud.npc_id, {}).get("power", {})
				print("barra ", arg, ": ", bar.slots, " na mão=", bar.current(), " diz=", bar.said, " energia=", acting.get("energy"), " ar=", acting.get("air", {}).get("height"),
					" usos=", acting.get("casts", []).map(func(c): return [c.effect, c.duration, c.target, c.cell]))
			"walkshot": # #238: `walkshot:W=2,caminho.png` anda 2 s e fotografa o cartão com o corpo em movimento (e imprime o rótulo do chão)
				var spec := arg.get_slice(",", 0)
				var walk_key := OS.find_keycode_from_string(spec.get_slice("=", 0))
				var walk_press := InputEventKey.new()
				walk_press.keycode = walk_key
				walk_press.physical_keycode = walk_key
				walk_press.pressed = true
				Input.parse_input_event(walk_press)
				await app.get_tree().create_timer(float(spec.get_slice("=", 1)) * 0.6).timeout
				print("ground: ", app.player_frame.action_label.text, " | ", app.player_frame._ground)
				await RenderingServer.frame_post_draw
				app.get_viewport().get_texture().get_image().save_png(arg.get_slice(",", 1))
				await app.get_tree().create_timer(float(spec.get_slice("=", 1)) * 0.4).timeout
				var walk_release: InputEventKey = walk_press.duplicate()
				walk_release.pressed = false
				Input.parse_input_event(walk_release)
			"walkraw": # #237: um passo cru ao motor (`walkraw:-707,-707`) e a resposta inteira
				var raw: Dictionary = await app.api.player_walk(app.player_hud.player_id, int(arg.get_slice(",", 0)), int(arg.get_slice(",", 1)), false)
				print("walkraw: status=", raw.get("status"), " body=", raw.get("body"))
			"resume": # #237: retoma o mundo (admin) para medir com o tempo correndo, como o dono joga
				app.clock_panel.asked = true
				var resumed: Dictionary = await app.api.admin_resume("dev")
				print("resume: ok=", resumed.get("ok"), " status=", resumed.get("status"))
			"walkwatch": # #237: `walkwatch:W=4` anda 4 s e, a cada 0,25 s, imprime o corpo, a dica na tela e o escopo (prova de oferta velha / troca de escopo)
				var wspec := arg.get_slice(",", 0)
				if not app.player_hud.warning.is_connected(_print_warning):
					app.player_hud.warning.connect(_print_warning)
				var wkey := OS.find_keycode_from_string(wspec.get_slice("=", 0))
				var wpress := InputEventKey.new()
				wpress.keycode = wkey
				wpress.physical_keycode = wkey
				wpress.pressed = true
				Input.parse_input_event(wpress)
				var left := float(wspec.get_slice("=", 1))
				while left > 0.0:
					await app.get_tree().create_timer(0.25).timeout
					left -= 0.25
					var hud2 = app.player_hud
					var shown: String = app.player_frame.prompt.text if app.player_frame != null and app.player_frame.prompt.visible else ""
					var live_water := ""
					var live: Dictionary = await app.api.player_reach(hud2.player_id) # #237: o que o motor oferece neste instante (verdade)
					if live.ok and live.body is Dictionary:
						for offer in live.body.get("offers", []):
							if String(offer.get("kind", "")) == "water":
								var gap := Vector2(maxf(maxf(float(offer.x) - hud2.fine.x, hud2.fine.x - float(offer.x) - 1.0), 0.0), maxf(maxf(float(offer.y) - hud2.fine.y, hud2.fine.y - float(offer.y) - 1.0), 0.0)).length()
								live_water = "agua@%d,%d folga=%.2f" % [offer.x, offer.y, gap]
					var node = app.world_view.npc_nodes.get(hud2.npc_id)
					print("walkwatch: t=", snappedf(float(wspec.get_slice("=", 1)) - left, 0.01), " escopo=", app.store.kind, " fine=", hud2.fine, " motor_fine=", hud2._last_server, " vel=", snappedf(hud2.speed_cells, 0.001), " corpo=", node.position if node != null and is_instance_valid(node) else "sem corpo",
						" alvo_cam=", app.rig.target, " cam=", app.rig.camera.global_position, " zoom=", snappedf(app.rig.zoom_size, 0.01), " segue=", app.rig.following != null and is_instance_valid(app.rig.following), " apoio=", app.body_scope.anchor != null and is_instance_valid(app.body_scope.anchor), " ator=", app.player_actor() != null, " prompt='", shown, "' motor_agua=", live_water)
					if arg.contains(",") and int(roundf(left * 4.0)) % 2 == 0: # um quadro a cada 0,5 s: `walkwatch:W=8,/caminho/prefixo`
						await RenderingServer.frame_post_draw
						app.get_viewport().get_texture().get_image().save_png("%s-%04d.png" % [arg.get_slice(",", 1), int(roundf((float(wspec.get_slice("=", 1)) - left) * 100.0))])
				var wrelease: InputEventKey = wpress.duplicate()
				wrelease.pressed = false
				Input.parse_input_event(wrelease)
			"walkto": # #241: só captura: `walkto:x,y[,s]` vira o olhar para o ponto (células) e anda de W até ficar a menos de 1,2 m, ou s segundos (padrão 40)
				var goal := Vector2(float(arg.get_slice(",", 0)), float(arg.get_slice(",", 1)))
				var limit := float(arg.get_slice(",", 2)) if arg.count(",") >= 2 else 40.0
				var first = app.world_view.npc_nodes.get(app.player_hud.npc_id)
				if first != null: # o olhar já vai ao ponto antes de apertar W (o motor ainda não deu a posição fina)
					var from_start := goal - Vector2(first.position.x, first.position.z)
					app.rig.yaw = atan2(-from_start.x, -from_start.y)
					app.rig.view_yaw = app.rig.yaw
				var w_press := InputEventKey.new()
				w_press.keycode = KEY_W
				w_press.physical_keycode = KEY_W
				w_press.pressed = true
				Input.parse_input_event(w_press)
				var spent := 0.0
				while spent < limit:
					var here: Vector2 = app.player_hud.fine
					var gap := goal - here
					if here != Vector2.INF and gap.length() * preload("res://Scenes/grid.gd").cell_meters < 1.2:
						break
					if here != Vector2.INF:
						app.rig.yaw = atan2(-gap.x, -gap.y)
						app.rig.view_yaw = app.rig.yaw
					await app.get_tree().create_timer(0.1).timeout
					spent += 0.1
				var w_release: InputEventKey = w_press.duplicate()
				w_release.pressed = false
				Input.parse_input_event(w_release)
				print("walkto: fine=", app.player_hud.fine, " em ", snappedf(spent, 0.1), " s")
			"passage": # #280: só captura: `passage:x,y,arquivo.png` anda até a passagem (porta, corredor estreito), espera a câmera assentar e imprime o braço dela contra o livre (a mola encurta o braço onde há parede) e grava o PNG
				var pspec := arg.split(",")
				if pspec.size() < 2:
					print("passage: use passage:x,y[,arquivo.png]")
					continue
				await run(app, ["walkto:%s,%s" % [pspec[0], pspec[1]], "wait:2"])
				var free_arm: float = app.rig.third_distance() * app.rig.third_scale
				print("passage: braço=", snappedf(app.rig.arm, 0.001), " livre=", snappedf(free_arm, 0.001), " (", snappedf(100.0 * app.rig.arm / maxf(free_arm, 0.001), 1.0), "%) mínimo=", snappedf(app.rig.min_arm(), 0.001), " fine=", app.player_hud.fine)
				if pspec.size() > 2:
					await RenderingServer.frame_post_draw
					app.get_viewport().get_texture().get_image().save_png(pspec[2])
					print("shot ", pspec[2])
			"offers": # #246: imprime as ofertas completas do motor (verbo, usos) para o texto `arg`
				for entry in await app.player_hud._reach_entries():
					if arg == "" or arg.to_lower() in String(entry.text).to_lower():
						print("offer: ", entry)
			"walkperson": # #246: `walkperson:Rafael` anda de W até a pessoa da casa (olhar virado a ela) e para a menos de 1 m; imprime onde ela estava
				if app.player_hud.housemates.is_empty():
					await app.player_hud.refresh_housemates()
				var other_id := -1
				for mate in app.player_hud.housemates:
					if arg.to_lower() in String(mate.get("name", "")).to_lower():
						other_id = int(mate.id)
				var other_node = app._actor_by_id(other_id)
				print("walkperson: ", arg, " id=", other_id, " nó=", other_node != null, " em ", other_node.position if other_node != null else Vector3.ZERO)
				if other_node != null:
					var wp := InputEventKey.new()
					wp.keycode = KEY_W
					wp.physical_keycode = KEY_W
					wp.pressed = true
					Input.parse_input_event(wp)
					var spent_wp := 0.0
					while spent_wp < 30.0:
						var here_wp: Vector2 = app.player_hud.fine
						var gap_wp := Vector2(other_node.position.x, other_node.position.z) - here_wp
						if here_wp != Vector2.INF:
							if gap_wp.length() * preload("res://Scenes/grid.gd").cell_meters < 1.0:
								break
							app.rig.yaw = atan2(-gap_wp.x, -gap_wp.y)
							app.rig.view_yaw = app.rig.yaw
						await app.get_tree().create_timer(0.1).timeout
						spent_wp += 0.1
					var wp_up: InputEventKey = wp.duplicate()
					wp_up.pressed = false
					Input.parse_input_event(wp_up)
					print("walkperson: chegou em ", snappedf(spent_wp, 0.1), " s")
			"clickgo": # #267: `clickgo:Rafael` (pessoa da casa), `clickgo:obj=Sofá` (móvel, pela oferta do motor) ou `clickgo:place=Mercado` (prédio): o clique do jogador (ir até / interagir); espera até 60 s o corpo chegar e imprime
				var cg_hit: Dictionary = {}
				var cg_label := arg
				if arg.begins_with("obj="):
					cg_label = arg.substr(4)
					var cg_reach: Dictionary = await app.player_hud.api.player_reach(app.player_hud.player_id)
					for offer in cg_reach.body.get("offers", []):
						if String(offer.get("kind", "")) == "object" and cg_label.to_lower() in String(offer.get("label", "")).to_lower():
							cg_hit = {"kind": "object", "id": String(offer.label), "cell": Vector2i(int(offer.x), int(offer.y))}
							break
				elif arg.begins_with("place="):
					cg_label = arg.substr(6)
					for bid in app.store.buildings:
						var named: String = app.world_view.building_labels.text_for(app.store.buildings[bid], app.store.building_states.get(bid, {}), app.registry)
						if cg_label.to_lower() in named.to_lower():
							cg_hit = {"kind": "building", "id": int(bid)}
							cg_label = named
							break
				else:
					if app.player_hud.housemates.is_empty():
						await app.player_hud.refresh_housemates()
					for mate in app.player_hud.housemates:
						if arg.to_lower() in String(mate.get("name", "")).to_lower():
							cg_hit = {"kind": "person", "id": int(mate.id)}
							cg_label = String(mate.name)
				print("clickgo: ", arg, " -> ", cg_hit)
				if not cg_hit.is_empty():
					var cg_from: Vector2 = app.player_hud.fine
					await app.player_hud.click_target(cg_hit, cg_label)
					var cg_spent := 0.0
					while cg_spent < 60.0 and (app.player_hud.busy.active() or cg_spent < 0.6):
						await app.get_tree().create_timer(0.1).timeout
						cg_spent += 0.1
					await app.get_tree().create_timer(0.6).timeout
					print("clickgo: de ", cg_from, " a ", app.player_hud.fine, " em ", snappedf(cg_spent, 0.1), " s · roda aberta=", app.player_frame.menu_open(), " linhas=", app.player_frame.entries.map(func(e): return String(e.text)), " prédio=", app.player_hud.building_id)
			"until": # #267/#271: `until:2 07:00` (ou `until:2 07:00 60`) espera o relógio da tela chegar ao dia 2, 07:00. O limite é em HORAS DE MUNDO (padrão 72, o 3º termo muda): o tempo real não conta, então 1×, pausa ou 300× dão o mesmo resultado; só um relógio parado por 600 s reais desiste
				var waited := 0.0
				var stalled := 0.0
				var menu_s := 0.0
				var first_min := -1
				var last_min := -1
				var reason := "chegou"
				while true:
					var now_min := clock_minutes(app.player_frame.clock_label.text)
					if now_min >= 0:
						if first_min < 0:
							first_min = now_min
						var verdict := until_verdict(arg, first_min, now_min)
						if verdict != "":
							reason = verdict
							break
						if now_min != last_min:
							last_min = now_min
							stalled = 0.0
					if stalled > 600.0:
						reason = "relógio parado há 600 s reais"
						break
					if app.player_frame.menu_open():
						menu_s += 0.5
					else:
						menu_s = 0.0
					if auto_close_s > 0.0 and menu_s >= auto_close_s:
						app.player_frame.close_menu()
						print("until: roda fechada depois de ", snappedf(menu_s, 0.1), " s reais aberta (", app.player_frame.clock_label.text, ")")
						menu_s = 0.0
						stalled = 0.0
					if keep_speed > 0 and app.player_hud.is_active and not app.player_frame.menu_open() and not app.player_frame.clock_label.text.contains("×") and int(app.player_hud.time_view.get("speed", 1)) != keep_speed:
						await app.player_hud.set_speed(keep_speed)
					await app.get_tree().create_timer(0.5).timeout
					waited += 0.5
					stalled += 0.5
				var spent_h := snappedf(float(last_min - first_min) / 60.0, 0.1) if first_min >= 0 else 0.0
				print("until: ", arg, " -> ", app.player_frame.clock_label.text, " (", spent_h, " h de mundo, ", snappedf(waited, 0.1), " s reais; ", reason, ")")
			"relinfo": # #267: `relinfo:Rafael` imprime a relação do motor (afeição e confiança dele por quem joga, estado, humor, último fato) pela oferta da pessoa
				var ri_reach: Dictionary = await app.player_hud.api.player_reach(app.player_hud.player_id)
				for offer in ri_reach.body.get("offers", []):
					if String(offer.get("kind", "")) == "person" and arg.to_lower() in String(offer.get("label", "")).to_lower():
						print("relinfo: ", offer.get("label"), " ", offer.get("relation"))
			"closemenu": # #268: fecha a roda do E (o mundo espera enquanto ela está aberta: popup hold, #240)
				app.player_frame.close_menu()
			"hmdebug": # #246 (5º teste): diagnóstico do G após "Continuar": o que o leitor responde para a ficha do corpo e da casa
				var hm_api = app.player_hud.api
				print("hmdebug: api=", hm_api, " entity=", hm_api.has_method("entity"), " ativo=", app.player_hud.is_active, " npc=", app.player_hud.npc_id)
				var hm_me: Dictionary = await hm_api.entity("npc", app.player_hud.npc_id)
				print("hmdebug: ok=", hm_me.ok, " household=", str(hm_me.body.get("state", {}).get("npc", {}).get("household")) if hm_me.ok and hm_me.body is Dictionary else str(hm_me))
			"visit": # #272: `visit:Dona Lúcia` leva o corpo à soleira da casa dela (o "ir até" do clique no prédio), espera chegar (até 120 s) e imprime a roda da porta (a campainha)
				var visit_id := -1
				for pid in app.store.names:
					if String(app.store.names[pid]) == arg:
						visit_id = int(pid)
				var visit_entity: Dictionary = await app.player_hud.api.entity("npc", visit_id)
				var visit_building := -1
				for link in visit_entity.body.get("links", []) if visit_entity.ok and visit_entity.body is Dictionary else []:
					if String(link.get("relation", "")) == "dwelling":
						visit_building = int(link.id)
				await app.player_hud._go({"buildingId": visit_building}, arg, {})
				var visit_waited := 0.0
				while app.player_hud.busy.active() and visit_waited < 120.0:
					await app.get_tree().create_timer(0.5).timeout
					visit_waited += 0.5
				print("visit: ", arg, " casa=", visit_building, " chegou em ", visit_waited, " s, fine=", app.player_hud.fine, " ofertas: ", (await app.player_hud._reach_entries()).map(func(e): return String(e.text)))
			"gonow": # #267: o botão "Ir agora" do turno
				await app.player_hud.go_now()
			"skipreturn": # #267: o botão "Pular para a volta do turno"
				await app.player_hud.skip_to_return()
			"turnui": # #267: imprime os botões do turno e a cena dos dois fora
				print("turnui: ir agora=", app.player_frame.go_now_button.visible, " pular=", app.player_frame.skip_button.visible, " cena=", app.player_frame.away_panel.visible, " texto=", app.player_frame.away_label.text,
					" | relógio=", app.player_frame.clock_label.text)
			"gobuilding": # playtest 9: `gobuilding:8[,s]` o clique no prédio 8: o motor leva o corpo até a porta (rota do chão) e a roda abre sozinha; espera até s s reais (padrão 120)
				var gb_limit := float(arg.get_slice(",", 1)) if "," in arg else 120.0
				var gb_id := int(arg.get_slice(",", 0))
				if arg.get_slice(",", 0) == "far": # #637: `gobuilding:far` o prédio mais perto a 20 m ou mais do corpo (o id fixo muda com a planta do mundo)
					gb_id = _building_away(app, 20.0)
				print("gobuilding: alvo ", gb_id)
				await app.player_hud.click_target({"kind": "building", "id": gb_id}) # #602: o nome do lugar, como o clique (não "prédio 0")
				var gb_waited := 0.0
				while not app.player_hud._go_then.is_empty() and gb_waited < gb_limit:
					await app.get_tree().create_timer(0.5).timeout
					gb_waited += 0.5
				print("gobuilding: ", arg, " em ", gb_waited, " s; relógio ", app.player_frame.clock_label.text)
			"closemenu": # #637: fecha a roda aberta (como o Esc do jogador); nada se não há roda. O reel fecha a roda da chegada antes do Pular
				print("closemenu: roda aberta=", app.player_hud.frame != null and app.player_hud.frame.menu_open())
				app.player_hud.close_menu()
			"holdinfo": # playtest 14: quais popups seguram o tempo agora (o registro do modal) e o relógio do cliente
				var hi_keys := []
				for k in app.modal._open:
					var texts := []
					if k is Node:
						for lab in k.find_children("*", "Label", true, false):
							if (lab as Label).text != "" and texts.size() < 4:
								texts.append((lab as Label).text)
					hi_keys.append((str(k.get_class()) if k is Object else str(k)) + ":" + str(k.get_script().resource_path if k is Node and k.get_script() != null else "-") + " visivel=" + str(k.visible if k is CanvasItem else "-") + " textos=" + str(texts))
				print("holdinfo: ativo=", app.modal.active, " abertos=", hi_keys, " relogio=", app.player_frame.clock_label.text)
			"autoclose": # playtest 14: `autoclose:3` o `until` fecha a roda aberta que segura o relógio (0 desliga)
				auto_close_s = float(arg)
			"keepspeed": # playtest 9: `keepspeed:300` o `until` reaperta essa velocidade quando o motor a desce a 1× (0 desliga)
				keep_speed = int(arg)
			"speed": # #246: `speed:N` (0 a 3) aperta o botão de velocidade do HUD (o motor valida)
				await app.player_hud.set_speed(int(arg))
			"key": # #246: `key:G` ou `key:E=1.5` aperta a tecla (segura por s segundos, padrão 0,1), como o jogador
				var kcode := OS.find_keycode_from_string(arg.get_slice("=", 0))
				var kdown := InputEventKey.new()
				kdown.keycode = kcode
				kdown.physical_keycode = kcode
				kdown.pressed = true
				Input.parse_input_event(kdown)
				await app.get_tree().create_timer(float(arg.get_slice("=", 1)) if "=" in arg else 0.1).timeout
				var kup: InputEventKey = kdown.duplicate()
				kup.pressed = false
				Input.parse_input_event(kup)
			"pad": # #1308: `pad:2` ou `pad:0=1.5` aperta o botão do controle (número do Godot), como o jogador
				var button := InputEventJoypadButton.new()
				button.button_index = int(arg.get_slice("=", 0))
				button.pressed = true
				button.pressure = 1.0
				Input.parse_input_event(button)
				await app.get_tree().create_timer(float(arg.get_slice("=", 1)) if "=" in arg else 0.1).timeout
				var let_go: InputEventJoypadButton = button.duplicate()
				let_go.pressed = false
				Input.parse_input_event(let_go)
			"walkstats": # #248: imprime a medida do passo (puxões > 0,3 m, saltos, pior deslocamento extra); `walkstats:reset` zera
				if arg == "reset":
					app.player_hud.walk_stats = {"frames": 0, "pulls": 0, "pull_m": 0.0, "replies": 0, "snaps": 0, "worst_m": 0.0, "back_m": 0.0, "back_events": 0, "gap_mean_m": 0.0, "gap_worst_m": 0.0}
				print("walkstats: ", app.player_hud.walk_stats, " fine=", app.player_hud.fine)
			"speed": # #258: `speed:N` a velocidade do tempo do jogador (0 pausa, 1, 2, 3), pelo mesmo botão do HUD
				await app.player_hud.set_speed(int(arg))
			"delta": # #258: `delta:MS` o admin troca o Δ do tick (ms de mundo por tick; divide a hora): 1000 = 20 s de mundo por s real; `delta:50` volta ao tempo real
				var reply: Dictionary = await app.api.transport.request("POST", "/simulation/tick-delta", {"deltaMs": int(arg)})
				print("delta: ", arg, " ms -> ", reply.get("status"))
			"skip": # #258: `skip:S` o admin acelera o mundo por S s reais (uma hora de mundo por tick) e imprime a hora; o jogador fica onde está (a prova do parceiro fora de casa)
				await app.api.transport.request("POST", "/simulation/accelerate", {"on": true})
				await app.get_tree().create_timer(float(arg if arg != "" else "1")).timeout
				await app.api.transport.request("POST", "/simulation/accelerate", {"on": false})
				print("skip: relógio=", app.player_frame.clock_label.text if app.player_frame != null else app.day_cycle.clock_text())
			"skiptil": # #529: `skiptil:day|night` o admin acelera o mundo até o sol nascer (dia claro) ou se pôr (noite), no máximo 60 s reais
				var want_night := arg == "night"
				var limit := Time.get_ticks_msec() + 60000
				if app.day_cycle._night() != want_night or (not want_night and app.day_cycle.daylight() < 0.5):
					await app.api.transport.request("POST", "/simulation/accelerate", {"on": true})
					while (app.day_cycle._night() != want_night or (not want_night and app.day_cycle.daylight() < 0.5)) and Time.get_ticks_msec() < limit:
						await app.get_tree().create_timer(0.1).timeout
					await app.api.transport.request("POST", "/simulation/accelerate", {"on": false})
				await app.clock_panel.refresh()
				print("skiptil: relógio=", app.day_cycle.clock_text(), " noite=", app.day_cycle._night(), " luz=", snappedf(app.day_cycle.daylight(), 0.01))
			"golocal": # #264: `golocal:X,Y` anda até a célula X,Y da planta da casa em foco (converte para a do mundo e usa `goto`)
				var origin: Vector2i = app.stage.interior_view.origin
				await run(app, ["goto:%d,%d" % [origin.x + int(arg.get_slice(",", 0)), origin.y + int(arg.get_slice(",", 1))]])
			"goto": # #258: `goto:X,Y` anda com W até a célula X,Y (até 120 s): o olhar vira para ela a cada 0,1 s e o passo para a ~0,3 célula; imprime onde parou
				var goal := Vector2(float(arg.get_slice(",", 0)) + 0.5, float(arg.get_slice(",", 1)) + 0.5)
				var go_press := InputEventKey.new()
				go_press.keycode = KEY_W
				go_press.physical_keycode = KEY_W
				go_press.pressed = true
				Input.parse_input_event(go_press)
				var walked := 0.0
				while walked < 120.0:
					var here: Vector2 = app.player_hud.fine
					if here != Vector2.INF:
						var delta_cells := goal - here
						if delta_cells.length() < 0.3:
							break
						app.rig.yaw = atan2(-delta_cells.x, -delta_cells.y) - app.rig.swing() # #453: W segue a câmera com o giro para o lado aberto
						app.rig.view_yaw = app.rig.yaw
					await app.get_tree().create_timer(0.1).timeout
					walked += 0.1
				var go_release: InputEventKey = go_press.duplicate()
				go_release.pressed = false
				Input.parse_input_event(go_release)
				print("goto: ", arg, " em ", snappedf(walked, 0.1), " s, parou em ", app.player_hud.fine, " prédio=", app.player_hud.building_id)
			"walkloop": # #248: `walkloop:S` anda S s com W segurado, virando o olhar a cada ~2,5 s (reta, curva, parada) e imprime a medida
				var span := float(arg) if arg != "" else 30.0
				app.player_hud.walk_stats = {"frames": 0, "pulls": 0, "pull_m": 0.0, "replies": 0, "snaps": 0, "worst_m": 0.0, "back_m": 0.0, "back_events": 0, "gap_mean_m": 0.0, "gap_worst_m": 0.0}
				var loop_press := InputEventKey.new()
				loop_press.keycode = KEY_W
				loop_press.physical_keycode = KEY_W
				loop_press.pressed = true
				var turns := RandomNumberGenerator.new()
				turns.seed = 248
				var spent2 := 0.0
				var next_turn := 0.0
				var held := false
				while spent2 < span:
					if spent2 >= next_turn:
						next_turn = spent2 + turns.randf_range(1.5, 3.5)
						if turns.randf() < 0.18 and held: # pára um instante
							var up: InputEventKey = loop_press.duplicate()
							up.pressed = false
							Input.parse_input_event(up)
							held = false
							next_turn = spent2 + 0.6
						else:
							app.rig.yaw += deg_to_rad(turns.randf_range(-80.0, 80.0))
							app.rig.view_yaw = app.rig.yaw
							if not held:
								Input.parse_input_event(loop_press)
								held = true
					await app.get_tree().create_timer(0.1).timeout
					spent2 += 0.1
				var loop_release: InputEventKey = loop_press.duplicate()
				loop_release.pressed = false
				Input.parse_input_event(loop_release)
				print("walkloop: ", span, " s ", app.player_hud.walk_stats, " fine=", app.player_hud.fine)
			"busy": # #241: só captura: `busy:gather,60` finge a pose do motor com a ação em andamento (60 s, 40% feitos), para ver a barra, o gesto e o bloqueio do WASD
				var seconds := float(arg.get_slice(",", 1)) if "," in arg else 60.0
				var scale: float = float(app.player_hud.time_view.get("timeScale", 1.0)) if app.player_hud.time_view.get("timeScale") != null else 1.0
				app.player_hud.apply_pose({"busy": {"action": arg.get_slice(",", 0), "untilMs": 0, "totalMs": int(seconds * 1000.0 * scale), "remainingMs": int(seconds * 600.0 * scale)}})
			"gesture": # #224: `gesture:reach` toca um gesto no corpo do jogador (captura das animações)
				var own = app.world_view.npc_nodes.get(app.player_hud.npc_id)
				if own != null:
					own.play_gesture(arg, 1.6)
			"pitch": # #224: `pitch:-40` inclina o olhar do jogador (graus)
				app.rig.pitch = deg_to_rad(float(arg))
				app.rig._apply()
			"nochannel": # #222: depuração: comandos do jogador pela rota HTTP em vez do canal
				app.api.close_player_channel()
			"money": # #222: o que a ficha do motor diz agora (dinheiro), lida na hora
				var detail: Dictionary = await app.api.npc_detail(app.player_hud.npc_id)
				print("money: ok=", detail.ok, " status=", detail.status, " money=", detail.body.get("money") if detail.body is Dictionary else null, " erros=", detail.get("errors", []))
			"sizes": # #222: tamanhos da ficha (depuração de layout)
				var ins = app.inspector
				print("sizes: inspector ", ins.size, " min ", ins.get_combined_minimum_size(), " side ", app.side_panel.size)
				for child in ins.get_child(0).get_children():
					print("sizes:   ", child.get_class(), " ", child.size, " min ", child.get_combined_minimum_size(), " vis ", child.visible)
			"reach": # #237: a dica do E que o cliente mostra agora × o que o motor oferece agora (prova da água de longe)
				var hud = app.player_hud
				var live: Dictionary = await app.api.player_reach(hud.player_id)
				var kinds: Array = []
				if live.ok and live.body is Dictionary:
					for offer in live.body.get("offers", []):
						kinds.append("%s:%s@%s,%s" % [offer.get("kind"), ",".join(offer.get("verbs", [])), offer.get("x"), offer.get("y")])
				print("reach: fine=", hud.fine, " dica='", hud.reach_hint.text, "' prompt='", app.player_frame.prompt.text if app.player_frame != null else "", "' vis=", app.player_frame.prompt.visible if app.player_frame != null else false, " motor=", kinds)
			"pos": # #222: onde o corpo do jogador está (motor e desenho)
				var own = app.world_view.npc_nodes.get(app.player_hud.npc_id)
				print("pos: escopo=", app.store.kind, " segue=", app.rig.following != null and is_instance_valid(app.rig.following), " apoio=", app.body_scope.anchor != null and is_instance_valid(app.body_scope.anchor), " ator=", app.player_actor() != null, " ativo=", app.player_hud.is_active, " fine=", app.player_hud.fine, " speed=", app.player_hud.speed_cells,
					" corpo=", own.position if own != null else "sem corpo", " modo=", app.rig.mode, " braço=", app.rig.arm, " subida=", app.rig.lift,
					" ombro=", app.rig.shoulder, " dentro=", app.rig.opened_ids().keys(), " cartão=", app.player_frame.purse_label.text if app.player_frame != null else "", " leitura=", app.player_hud._body_pending, "/", snappedf(app.player_hud._body_clock, 0.1), " rpg=", app.player_hud.rpg, " npc=", app.player_hud.npc_id, " menu1=", app.player_frame.entries[0].text if app.player_frame != null and not app.player_frame.entries.is_empty() else "")
				var actor = app.player_actor()
				print("pos: ator=", actor.position if actor != null else "sem ator", " alvo=", app.rig.target, " camera=", app.rig.camera.global_position, " yaw=", snappedf(app.rig.view_yaw, 0.01), " dentro_da_casa=", app.stage.active, " predio_do_motor=", app.player_hud.building_id, " visivel=", actor.visible if actor != null else "-", " tela=", app.rig.camera.unproject_position(actor.position + Vector3(0, 0.7, 0)) if actor != null else "-", " atras=", app.rig.camera.is_position_behind(actor.position) if actor != null else "-", " rot=", app.rig.camera.global_rotation_degrees, " cams=", app.get_viewport().get_camera_3d() == app.rig.camera, " ocupantes=", app.stage.interior_view.occupant_nodes.keys(), " npcs_store=", app.store.interior.get("occupants", []).size(), " ator_pai=", actor.get_parent().name if actor != null else "-")
				if own != null:
					var eye: Vector3 = app.rig.target + Vector3(0, app.rig.eye_height() + app.rig.shoulder_height(), 0)
					for entry in app.camera_blockers():
						if (entry[1] as AABB).has_point(eye) or (entry[2] as AABB).has_point(eye):
							print("pos: olho na caixa ", entry[0], " ", entry[1], " paredes=", (entry[3] as Array).size())
			"wv": # #227: estado do mundo desenhado (prédios visíveis, modo de processo, nós de transparência)
				var shown := 0
				var faded := 0
				for bid in app.world_view.buildings.nodes:
					var bnode: Node3D = app.world_view.buildings.nodes[bid]
					if bnode.is_visible_in_tree():
						shown += 1
					if app.world_view.buildings.faded.has(bid):
						faded += 1
				print("wv: prédios=", app.world_view.buildings.nodes.size(), " visíveis=", shown, " translúcidos=", faded, " mundo_visivel=", app.world_view.visible, " processo=", app.world_view.process_mode, " opened=", app.rig.opened_ids().keys(), " escopo=", app.store.kind, " casa=", app.stage.active, " cena=", app.store.cities.size())
			"meter": # #249: `meter:rótulo` imprime a medida do trecho (quadros, pior quadro, > 100 ms, salto da câmera, quadros sem figura) e começa outro
				var meter = app.get_node_or_null("FrameMeter")
				if meter == null:
					meter = preload("res://Scenes/frame_meter.gd").new()
					meter.name = "FrameMeter"
					meter.app = app
					app.add_child(meter)
				else:
					print(meter.report(arg))
					meter.reset()
			"cost": # #249: custo somado desde o último `cost` (snapshot por escopo e cada camada do redesenho) em ms/vezes
				print("cost[", arg, "]: ", FrameCost.report())
				FrameCost.reset()
			"scopeinfo": # #249: onde está cada coisa agora (escopo desenhado, casa, assinatura do interior, figura do jogador)
				var own2 = app.world_view.npc_nodes.get(app.player_hud.npc_id) if app.player_hud.is_active else null
				print("scopeinfo: escopo=", app.store.kind, " casa=", app.stage.active, " mundo_visivel=", app.world_view.visible, " interior_assinado=", app.get("interior_stream").ref_id if app.get("interior_stream") != null else "-",
					"/", app.get("interior_stream").state if app.get("interior_stream") != null else "-", " figura=", own2.get_instance_id() if own2 != null else 0, " ator=", app.player_actor().get_instance_id() if app.player_actor() != null else 0,
					" npcs=", app.world_view.npc_nodes.size(), " predio_do_motor=", app.player_hud.building_id if app.player_hud.is_active else -2, " ocupantes_casa=", app.stage.interior_view.occupant_nodes.keys())
			"quit":
				if not app.quit_requested.get_connections().is_empty(): # #542: o caminho do "Sair" do jogo (boot.quit_gracefully): retira a fonte, encerra a conversa e fecha
					app.quit_requested.emit()
					return
				await app.release_observation() # como fechar a janela: retira a fonte e encerra a conversa
				app.get_tree().quit()
			"pausequit": # #1384: sai como o jogador: abre a pausa e aperta "Sair do jogo"
				await app.pause_menu.open()
				await app.get_tree().create_timer(0.5).timeout
				for button in app.pause_menu.find_children("*", "Button", true, false):
					if button.text == "Sair do jogo":
						button.pressed.emit()
				return
			"tomenu": # #542: volta ao menu principal (como a pausa → Menu principal); os passos seguintes são do menu (menu_steps.gd)
				var boot := app.get_parent()
				var rest := steps.slice(steps.find(step) + 1)
				app.menu_requested.emit()
				for _i in 100:
					if boot.get("menu") != null:
						break
					await boot.get_tree().create_timer(0.1).timeout
				await load(boot.MENU_STEPS).run(boot, rest)
				return
			"cosmos": # #689: `cosmos:planeta`, `cosmos:sistema`, `cosmos:galaxia`, `cosmos:multiverso`… (Scenes/cosmos/cosmos_steps.gd)
				await preload("res://Scenes/cosmos/cosmos_steps.gd").run(app, arg)
			"screens": # #1442: `screens:<pasta>,<rótulo>[,tela+tela[,LxA+LxA]]` (Scenes/dev/screen_steps.gd)
				await load("res://Scenes/dev/screen_steps.gd").run(app, arg)
			"scale": # #214: `scale:<arquivo.json>`: as medidas do que está desenhado, em metros (Scenes/dev/scale_probe.gd)
				await load("res://Scenes/dev/scale_probe.gd").run(app, arg)
			"scaleshot": # #214: `scaleshot:<foto>,<prédio>[,<veículo>[,<distância>]]`: a pessoa de 1,70 m à porta, para ver a escala
				await load("res://Scenes/dev/scale_probe.gd").shot(app, arg)
			"lensshot": # #214: `lensshot:<prefixo>,<still|walk|run|fast>,<s>[,<giro>]`: a câmera do jogo atrás de quem se joga
				await load("res://Scenes/dev/scale_probe.gd").lens(app, arg)
			"photosky": # #1320: `photosky:hora,estação,clear|rain|fog|snow` (Scenes/dev/photo_steps.gd)
				preload("res://Scenes/dev/photo_steps.gd").sky(app, arg)
			"photoeye": # #1320: `photoeye:lake|forest|hill|street|x/y[,distância,altura,giro]`, `photoeye:off`
				preload("res://Scenes/dev/photo_steps.gd").eye(app, arg)
			"photohitch": # #1320: `photohitch:start`, `photohitch:<nome>`: o pior quadro desde a última vez
				preload("res://Scenes/dev/photo_steps.gd").hitch(app, arg)
			"skyfall": # #904: a queda e a chuva vistas do chão (Scenes/sky/sky_steps.gd)
				await preload("res://Scenes/sky/sky_steps.gd").run(app, arg)
			"mvopen", "mvpick", "mvfact", "mvask", "mvhome", "mvback", "mvclose", "mvinfo", "mvphoto", "mvcancel", "mvgo", "mvname", "mvtab", "mvline", "mvpin", "mventer", "mvdelete", "mvyes", "mvwalk", "mvdoor", "mvmeans", "mvhold", "mvdiary", "mvplace", "mvother", "mvcollide", "mvmend", "mvswept": # #695: a viagem no tempo
				if await MultiverseSteps.run_step(app, name, arg, steps.slice(steps.find(step) + 1)):
					return
			_: # #591: os passos da gravação (scripts/gameplay-reel.sh) moram em Scenes/dev/reel_steps.gd
				await ReelSteps.run_step(app, name, arg)



## #527: linha do passo `perf`: média, p1 e p5 (FPS do percentil 99/95 do tempo de quadro), pior quadro, quadros > 33 ms, pico de
## draw calls e de objetos no quadro, nós e escopo.
static func perf_line(times: Array[float], draws: float, objs: float, app: Node) -> String:
	if times.is_empty():
		return "sem quadros"
	var sorted := times.duplicate()
	sorted.sort()
	var total := 0.0
	var slow := 0
	var slow50 := 0 # #528: travadas > 50 e > 100 ms e a memória, para o client-stress.sh
	var slow100 := 0
	for t in times:
		total += t
		slow += 1 if t > 0.0333 else 0
		slow50 += 1 if t > 0.05 else 0
		slow100 += 1 if t > 0.1 else 0
	var p99: float = sorted[mini(sorted.size() - 1, int(floor(sorted.size() * 0.99)))]
	var p95: float = sorted[mini(sorted.size() - 1, int(floor(sorted.size() * 0.95)))]
	var npcs: int = app.store.npcs.size() if app.store != null else 0
	return "frames=%d avg_fps=%.1f p1_fps=%.1f p5_fps=%.1f worst_ms=%.1f hitch33=%d draws=%d objs=%d nodes=%d npcs=%d scope=%s hitch50=%d hitch100=%d mem_mb=%d vmem_mb=%d dentro=%d" % [
		times.size(), times.size() / total, 1.0 / p99, 1.0 / p95, sorted[-1] * 1000.0, slow, int(draws), int(objs),
		int(Performance.get_monitor(Performance.OBJECT_NODE_COUNT)), npcs, String(app.store.kind) if app.store != null else "?",
		slow50, slow100, roundi(Performance.get_monitor(Performance.MEMORY_STATIC) / 1048576.0),
		roundi(Performance.get_monitor(Performance.RENDER_VIDEO_MEM_USED) / 1048576.0), HouseScene.inside(app)]


## #527: por camada do mundo (filho do world_view), quantas geometrias visíveis, quantas superfícies elas desenham e quantas fazem sombra.
static func draw_report(root: Node) -> String:
	var lines: Array[String] = []
	for layer in root.get_children():
		var geometries := 0
		var surfaces := 0
		var shadows := 0
		for node in layer.find_children("*", "GeometryInstance3D", true, false):
			var geometry := node as GeometryInstance3D
			if not geometry.is_visible_in_tree():
				continue
			geometries += 1
			var count := 1
			if geometry is MeshInstance3D and (geometry as MeshInstance3D).mesh != null:
				count = (geometry as MeshInstance3D).mesh.get_surface_count()
			surfaces += count
			if geometry.cast_shadow != GeometryInstance3D.SHADOW_CASTING_SETTING_OFF:
				shadows += count
		if geometries > 0:
			lines.append("%s geo=%d sup=%d sombra=%d" % [layer.name, geometries, surfaces, shadows])
	return "drawstat: " + " | ".join(lines)


## Medida recalibrada (ADR-0047): sem vsync, na cidade aberta (prédios e NPCs reais do servidor), com a ficha do
## primeiro morador aberta e a multidão completada até `total` NPCs andando dentro da cidade. Imprime FPS médio e o
## tempo de quadro p95 de 6 s, depois de 1 s de aquecimento. Uso: `--steps "wait:3;city;wait:3;bench:500;quit"`.
## Morador na rua (fora da planta dos prédios), de preferência trabalhando ou conversando; -1 se não há.
## #641: [id, quantos, no largo, para onde olhar] de quem está no largo (`roads`: as ruas do motor) com mais gente ao ar livre (em célula de rua) a
## menos de `radius`; com o largo vazio, quem está na rua mais perto do meio dele. [-1, 0, 0, INF] sem largo ou sem ninguém na rua.
static func square_spot(nodes: Dictionary, roads: Dictionary, radius: float, houses: Array = []) -> Array:
	var middle := Vector3.ZERO
	var cells := 0
	for cell: Vector2i in roads:
		if bool(roads[cell].get("square", false)):
			middle += Grid.to_world(cell)
			cells += 1
	if cells == 0:
		return [-1, 0, 0, Vector3.INF]
	middle /= cells
	var outside := []
	var inside := []
	for id in nodes:
		var node: Node3D = nodes[id]
		var road: Variant = roads.get(Grid.to_cell(node.position))
		if not node.is_visible_in_tree() or road == null or bool(road.get("planned", false)):
			continue
		if houses.any(func(box: AABB): return box.has_point(node.position + Vector3(0, 0.5, 0))): # célula de rua com casa em cima: está em casa
			continue
		outside.append(id)
		if bool(road.get("square", false)):
			inside.append(id)
	outside.sort()
	inside.sort()
	var best := [-1, 0, inside.size(), middle]
	if inside.is_empty():
		var gap := INF
		for id in outside:
			var far: float = nodes[id].position.distance_to(middle)
			if far < gap:
				gap = far
				best = [id, 1, 0, middle]
		return best
	for id in inside:
		var at: Vector3 = nodes[id].position
		var sum := Vector3.ZERO
		var count := 0
		for other in outside:
			var there: Vector3 = nodes[other].position
			if other != id and at.distance_to(there) <= radius:
				sum += there
				count += 1
		if count + 1 > int(best[1]):
			best = [id, count + 1, inside.size(), sum / count if count > 0 else middle]
	return best


static func stacks_report(nodes: Dictionary, limit: float = 0.25) -> String:
	var cells := {}
	for id in nodes:
		var at: Vector3 = nodes[id].position
		cells.get_or_add(Vector2i(floori(at.x / limit), floori(at.z / limit)), []).append(id)
	var close := {}
	var best: Array = []
	for id in nodes:
		var at: Vector3 = nodes[id].position
		var group: Array = []
		for dx in [-1, 0, 1]:
			for dz in [-1, 0, 1]:
				for other in cells.get(Vector2i(floori(at.x / limit) + dx, floori(at.z / limit) + dz), []):
					if other != id and Vector2(at.x, at.z).distance_to(Vector2(nodes[other].position.x, nodes[other].position.z)) < limit:
						group.append(other)
		if not group.is_empty():
			close[id] = true
			if group.size() + 1 > best.size():
				best = group + [id]
	var detail := ""
	if not best.is_empty():
		var first = nodes[best[0]]
		detail = " maior=%d em %s ações=%s andando=%s" % [best.size(), first.position, best.map(func(i): return nodes[i].action),
			best.map(func(i): return nodes[i].walk != null)]
	return "stacks: npcs=%d sobrepostos=%d%s" % [nodes.size(), close.size(), detail]


## [posição a 1 m da quina mais próxima, giro para a quina ficar atrás da câmera] ou [].
static func _corner_spot(app: Node, from: Vector3) -> Array:
	var best: Array = []
	var best_distance := INF
	for node in app.world_view.buildings.nodes.values():
		var box: AABB = node.get_meta("box", AABB())
		if box.size == Vector3.ZERO:
			continue
		var center := Vector3(box.get_center().x, 0.0, box.get_center().z)
		for corner: Vector3 in [Vector3(box.position.x, 0, box.position.z), Vector3(box.end.x, 0, box.position.z), Vector3(box.position.x, 0, box.end.z), Vector3(box.end.x, 0, box.end.z)]:
			var outward: Vector3 = (corner - center).normalized()
			if from.distance_to(corner) < best_distance:
				best_distance = from.distance_to(corner)
				best = [corner + outward * Grid.units(1.5), atan2(-outward.x, -outward.z)]
	return best


static func _open_npc(app: Node) -> int:
	var boxes: Array = []
	for node in app.world_view.buildings.nodes.values():
		var box: AABB = node.get_meta("box", AABB())
		if box.size != Vector3.ZERO:
			boxes.append(box.grow(0.0))
	var best := -1
	var best_gap := -1.0
	var ids: Array = app.world_view.npc_nodes.keys()
	ids.sort()
	for id in ids:
		var at: Vector3 = app.world_view.npc_nodes[id].position
		var gap := INF
		for box in boxes:
			var b: AABB = box
			var dx := maxf(maxf(b.position.x - at.x, at.x - b.end.x), 0.0)
			var dz := maxf(maxf(b.position.z - at.z, at.z - b.end.z), 0.0)
			gap = minf(gap, sqrt(dx * dx + dz * dz))
		if gap > best_gap:
			best_gap = gap
			best = int(id)
	return best


static func _nearest_box_center(app: Node, from: Vector3, largest: bool = false) -> Vector3:
	var best := Vector3.INF
	var best_distance := INF
	for node in app.world_view.buildings.nodes.values():
		var box: AABB = node.get_meta("box", AABB())
		if box.size == Vector3.ZERO:
			continue
		var center := Vector3(box.get_center().x, 0.0, box.get_center().z)
		var score := from.distance_to(center) if not largest else -box.size.x * box.size.z
		if score < best_distance:
			best_distance = score
			best = center
	return best


static func camera_report(app: Node) -> String:
	var rig = app.rig
	var cam: Vector3 = rig.camera.global_position if rig.camera.is_inside_tree() else Vector3.INF
	var body: Vector3 = rig.following.position if rig.following != null and is_instance_valid(rig.following) else Vector3.INF
	var around: Array = []
	for entry in app.camera_blockers():
		var box: AABB = entry[1]
		if box.has_point(body + Vector3(0, 0.5, 0)):
			around.append("caixa=%s paredes=%d na_parede=%s" % [box, (entry[3] as Array).size(), (entry[3] as Array).any(func(w): return (w as AABB).has_point(body + Vector3(0, 1.3, 0)))])
		around.append("%s:%s%s%s" % [entry[0], "C" if box.has_point(cam) else "-", "B" if box.has_point(body + Vector3(0, 0.5, 0)) else "-", "F" if app.world_view.buildings.faded.has(entry[0]) else "-"])
	var roofs: Array = []
	for id in rig.seen_ids():
		var node = app.world_view.buildings.nodes.get(id)
		if node != null:
			for child in node.find_children("Roof*", "GeometryInstance3D", true, false):
				roofs.append(snappedf((child as GeometryInstance3D).transparency, 0.01))
	around.append("vistos=%s abertos=%s faded=%s kind=%s stage=%s teto=%s" % [rig.seen_ids().keys(), app.world_view.buildings.opened.keys(), app.world_view.buildings.faded.keys(), app.store.kind, app.stage.active, roofs])
	var own = app.world_view.npc_nodes.get(app.player_hud.npc_id)
	var near_ids: Array = []
	if own != null:
		near_ids = app.world_view.npcs.cell_members.get(Grid.to_cell(own.position), [])
	around.append("jogador=%s ativo=%s escondidos=%s mesma_celula=%s marcado=%s" % [app.player_hud.npc_id, app.player_hud.is_active, app._eye_hidden.keys(), near_ids, app._marked])
	return "camdump: mode=%s following=%s body=%s cam=%s arm=%s lift=%s shoulder=%s caixas=%s" % [rig.mode, rig.following != null, body, cam, snappedf(rig.arm, 0.01), snappedf(rig.lift, 0.01), snappedf(rig.shoulder, 0.01), around]


## #454: a pessoa como o motor a entrega ao criador (sexo, idade, fase pela regra padrão do cenário, altura e genes), para a fileira.
static func lineup_people() -> Array:
	var people: Array = []
	for row in [["Female", 8, 1.27], ["Male", 8, 1.29], ["Female", 25, 1.64], ["Male", 25, 1.76], ["Female", 45, 1.63], ["Male", 45, 1.75],
			["Female", 70, 1.58], ["Male", 70, 1.70]]:
		var age: int = row[1]
		people.append({"sex": row[0], "ageYears": age, "lifeStage": "Child" if age <= 14 else ("Adult" if age <= 64 else "Elder"),
			"professionId": 1, "profession": "Lavrador", "look": {"skinTone": 35, "hairTone": 85, "hairCurl": 20, "build": 50, "eyeTone": 30,
			"faceShape": 50, "outfit": 2 + people.size() % 2, "heightM": row[2]}}) # trajes sem chapéu: o cabelo aparece
	return people


static func _lineup(app: Node, where: String) -> void:
	var CharacterPreview = preload("res://Scenes/character_preview.gd")
	var people := lineup_people()
	var actors: Array = []
	if where == "preview":
		var layer := CanvasLayer.new()
		layer.layer = 50
		var grid := GridContainer.new()
		grid.columns = 4
		var back := ColorRect.new()
		back.color = Color(0.12, 0.13, 0.16)
		back.set_anchors_preset(Control.PRESET_FULL_RECT)
		layer.add_child(back)
		layer.add_child(grid)
		app.add_child(layer)
		for person in people:
			var preview = CharacterPreview.new()
			preview.spin = false
			grid.add_child(preview)
			preview.show_character(person) # a prévia anima o próprio boneco
	else:
		var NpcActor = preload("res://Scenes/npc_actor.gd")
		var center: Vector3 = Grid.to_world(_open_cell(app))
		var row := Node3D.new()
		row.name = "Lineup"
		app.world_view.add_child(row)
		var cam: Vector3 = app.rig.camera.global_position
		var facing := Vector3(cam.x - center.x, 0, cam.z - center.z).normalized()
		var side := Vector3.UP.cross(facing).normalized()
		for i in people.size():
			var person: Dictionary = people[i]
			var look: Dictionary = person.look
			var actor = NpcActor.new()
			row.add_child(actor)
			actor.setup(9000 + i, Vector2i.ZERO, -1, null, {"skin_tone": look.skinTone, "hair_tone": look.hairTone, "hair_curl": look.hairCurl,
				"build": look.build, "eye_tone": look.eyeTone, "face_shape": look.faceShape, "outfit": look.outfit})
			actor.full_rig = true
			actor.apply_observable(CharacterPreview.body_of(person))
			actor.position = center + side * Grid.units(0.75) * (float(i) - 3.5)
			actor.rotation.y = atan2(facing.x, facing.z)
			actors.append(actor)
		app.rig.focus(center)
		app.rig.set_zoom(4.6)
		app.get_viewport().warp_mouse(Vector2(4, 4)) # nenhuma dica sobre a fileira
	app.get_tree().process_frame.connect(func():
		for actor in actors:
			if is_instance_valid(actor):
				actor.animate(app.get_process_delta_time()))
	await app.get_tree().create_timer(0.8).timeout


## #454: a célula de rua mais longe de prédio (a fileira não fica atrás de um telhado).
static func _open_cell(app: Node) -> Vector2i:
	var covered: Array = []
	for building in app.store.buildings.values():
		for entry in building.footprint:
			covered.append(building.cell + entry.cell)
	var best := Vector2i.ZERO
	var best_gap := -1
	var cells: Array = app.store.roads.keys()
	cells.sort()
	for cell in cells:
		var gap := 99
		for other in covered:
			gap = mini(gap, maxi(absi(other.x - cell.x), absi(other.y - cell.y)))
		if gap > best_gap:
			best_gap = gap
			best = cell
	return best


static func _street_npc(app: Node) -> int:
	var covered := {}
	for building in app.store.buildings.values():
		for entry in building.footprint:
			covered[building.cell + entry.cell] = true
	var ids: Array = app.store.npcs.keys()
	ids.sort()
	var best := -1
	for id in ids:
		if not app.world_view.npc_nodes.has(id) or covered.has(app.store.npcs[id].cell):
			continue
		if best < 0 or int(app.store.npcs[id].action) in [2, 3]:
			best = int(id)
			if int(app.store.npcs[id].action) in [2, 3]:
				break
	return best


## Cidade maior para o bench (`benchbig`): 40 prédios 2x2 a mais em grade dentro dos limites; no cliente com a projeção do
## observável (AD-171) também estado de prédio, 30 lavouras e 20 animais. Só carga sintética local, nada vai ao servidor.
static func _enlarge_city(app: Node, bounds: Rect2i, rng: RandomNumberGenerator) -> void:
	var observable: bool = "crops" in app.store
	for i in 40:
		var id := 900000 + i
		var cell := bounds.position + Vector2i((i % 8) * 3, (i / 8) * 3)
		var footprint: Array = []
		for c in [Vector2i(0, 0), Vector2i(1, 0), Vector2i(0, 1), Vector2i(1, 1)]:
			footprint.append({"cell": c, "material": 2 if c == Vector2i.ZERO else i % 2})
		app.store.buildings[id] = {"id": id, "type": i % 6, "cell": cell, "orientation": 0, "floors": 1 + i % 3,
			"footprint": footprint, "value": 100, "lodging": null}
		if observable:
			app.store.building_states[id] = {"building_id": id, "type": i % 6, "type_name": "", "function": ["dwelling", "workplace", "lodging"][i % 3],
				"workplace_id": id, "location_type_id": i % 5, "location_type_name": ["Fazenda", "Ferraria", "Padaria", "Mercado", "Taverna"][i % 5],
				"owner_id": -1, "households": [], "residents": [], "workers": [], "stock": [], "pantry": 0, "closed": i % 7 == 0}
	if observable:
		var stages := ["unsown", "planted", "growing", "mature", "harvested", "fallow"]
		for i in 30:
			app.store.crops[800000 + i] = {"id": 800000 + i, "cell": bounds.position + Vector2i(rng.randi_range(0, bounds.size.x - 1), rng.randi_range(0, bounds.size.y - 1)),
				"resource_id": i % 4, "resource_name": ["Trigo", "Milho", "Feijão", "Batata"][i % 4], "status": "", "stage": stages[i % 6],
				"fraction": rng.randf(), "thirsty": i % 5 == 0, "sown": 1.0, "arable": 2.0, "standing": 0, "farm_id": -1, "owner_id": -1, "expected": 10}
		for i in 20:
			app.store.animals[700000 + i] = {"id": 700000 + i, "species": ["rabbit", "wolf", "sheep", "chicken"][i % 4],
				"cell": bounds.position + Vector2i(rng.randi_range(0, bounds.size.x - 1), rng.randi_range(0, bounds.size.y - 1)),
				"energy": 50, "disease": false, "predator_of": ""}
		app.store.crops_changed.emit()
		app.store.fauna_changed.emit()
	app.world_view.buildings.rebuild(app.store)


## Corpo sintético pelo estado (cliente AD-171): ofício, idade, gravidez, carga e luto variados, como o escopo manda.
static func _synthetic_observable(i: int) -> Dictionary:
	var ages := [1, 8, 15, 30, 45, 70]
	var age: int = ages[i % ages.size()]
	return {"name": "Sintético %d" % i, "sex": "Female" if i % 2 == 0 else "Male", "age": age,
		"stage": "Child" if age < 13 else ("Elder" if age >= 60 else "Adult"), "profession_id": i % 6,
		"profession_name": ["Lavrador", "Ferreiro", "Padeiro", "Mercador", "Lenhador", "Guarda"][i % 6],
		"height_cm": [75, 125, 160, 170, 168, 162][i % ages.size()], "growth": 1.0, "pregnancy": 0.6 if i % 17 == 0 else 0.0,
		"babies": 1, "ill": i % 13 == 0, "symptomatic": i % 13 == 0, "bedridden": false, "disease_id": -1, "emotions": {},
		"dominant": ["", "joy", "grief", "fear", "anger"][i % 5], "mourning": i % 11 == 0,
		"carried": [{"resource_id": 2, "quantity": 4, "name": "Trigo"}] if i % 4 == 0 else [], "held": {}}


static func _bench(app: Node, total: int, big: bool = false) -> void:
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	Engine.max_fps = 0
	var real: Array = app.store.npcs.keys()
	real.sort()
	if not real.is_empty():
		await app.select_npc(int(real[0]))
	var bounds: Rect2i = app.store.city.get("bounds", Rect2i(0, 0, 30, 30)) if app.store.kind == "City" else Rect2i(0, 0, 30, 30)
	var rng := RandomNumberGenerator.new()
	rng.seed = 11
	if big and app.store.kind == "City":
		_enlarge_city(app, bounds, rng)
	var observable: bool = "crops" in app.store
	var synthetic: Array = []
	for i in maxi(total - real.size(), 0):
		var id := 200000 + i
		var cell := Vector2i(bounds.position.x + rng.randi_range(0, bounds.size.x - 1), bounds.position.y + rng.randi_range(0, bounds.size.y - 1))
		app.store.npcs[id] = {"id": id, "cell": cell, "action": rng.randi_range(0, 9), "city": "", "look": {}}
		if observable:
			app.store.npcs[id]["obs"] = _synthetic_observable(i)
		app.store.npc_changed.emit(id, cell, cell, app.store.npcs[id].action)
		if observable:
			app.store.npc_observed.emit(id)
		synthetic.append(id)
	var frame_ms: Array = []
	var clock := 0.0
	var next_step := 0.5
	var costed := false
	var last := Time.get_ticks_usec()
	while clock < 7.0:
		await app.get_tree().process_frame
		var now := Time.get_ticks_usec()
		var dt := (now - last) / 1000.0
		last = now
		clock += dt / 1000.0
		if clock >= 1.0:
			frame_ms.append(dt)
			if not costed:
				costed = true
				FrameCost.reset()
			FrameCost.usec["~process"] = int(FrameCost.usec.get("~process", 0)) + int(Performance.get_monitor(Performance.TIME_PROCESS) * 1000000.0)
			FrameCost.count["~process"] = int(FrameCost.count.get("~process", 0)) + 1
			FrameCost.usec["~draws"] = int(FrameCost.usec.get("~draws", 0)) + int(Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME)) * 1000
			FrameCost.count["~draws"] = int(FrameCost.count.get("~draws", 0)) + 1
		if clock >= next_step:
			next_step += 0.5
			for id in synthetic:
				if not app.store.npcs.has(id):
					continue
				var from_cell: Vector2i = app.store.npcs[id].cell
				var to_cell := Vector2i(clampi(from_cell.x + rng.randi_range(-1, 1), bounds.position.x, bounds.end.x - 1),
					clampi(from_cell.y + rng.randi_range(-1, 1), bounds.position.y, bounds.end.y - 1))
				app.store.npcs[id].cell = to_cell
				app.store.npc_changed.emit(id, from_cell, to_cell, app.store.npcs[id].action)
	var sorted := frame_ms.duplicate()
	sorted.sort()
	var total_ms := 0.0
	for value in frame_ms:
		total_ms += value
	var p95: float = sorted[mini(int(sorted.size() * 0.95), sorted.size() - 1)] if not sorted.is_empty() else 0.0
	print("%s: scope=%s npcs=%d buildings=%d fps_avg=%.1f p95_ms=%.2f frames=%d vsync=%d" % ["benchbig" if big else "bench", app.store.kind, app.store.npcs.size(),
		app.store.buildings.size(), frame_ms.size() / (total_ms / 1000.0) if total_ms > 0 else 0.0, p95, frame_ms.size(),
		DisplayServer.window_get_vsync_mode()])
	print("bench-cost: ", FrameCost.report(), " walkers=", app.world_view.npc_nodes.values().filter(func(a): return a.walk != null).size(),
		" nodes=", Performance.get_monitor(Performance.OBJECT_NODE_COUNT))


## Janelas com dados de exemplo (só para capturas de tela): `demo:biografia|cronica|crencas|relatos|tecnologias|tesouro|vendas`.
static func _demo(app: Node, which: String) -> void:
	app._exclusive(null)
	var ok := func(body: Variant) -> Dictionary: return {"ok": true, "status": 200, "body": body}
	var claims := [{"text": "Birth (evento 3): nasceu na vila", "eventIds": [3]}, {"text": "Marriage (evento 9): casou com Ana", "eventIds": [9, 11]},
		{"text": "Death (evento 14): perdeu o irmão numa praga", "eventIds": [14]}]
	match which:
		"biografia":
			app.narrative.mode = "biography"; app.narrative.subject_name = "Beto"; app.narrative.is_open = true; app.narrative.visible = true
			app.narrative._title.text = "Biografia de Beto"
			app.narrative._render(ok.call({"npcId": 7, "prose": "Beto cresceu na vila, casou cedo e viu a praga levar a família.", "claims": claims}))
		"cronica":
			app.narrative.mode = "chronicle"; app.narrative.subject_name = "Alfa"; app.narrative.is_open = true; app.narrative.visible = true
			app.narrative.period_option.visible = true; app.narrative._title.text = "Crônica de Alfa"
			app.narrative._render(ok.call({"id": 1, "prose": "O ano foi marcado pela praga e pela recuperação da colheita.", "claims": claims}))
		"crencas":
			app.narrative.mode = "beliefs"; app.narrative.subject_name = "Alfa"; app.narrative.is_open = true; app.narrative.visible = true
			app.narrative._title.text = "O que Alfa acredita"
			app.narrative._render(ok.call([{"reportId": 1, "distortedMagnitude": 0.83, "distortedAtMs": 300 * 3600000, "seed": "A praga foi castigo dos vizinhos do norte", "distanceFromFact": 0.62},
				{"reportId": 2, "distortedMagnitude": 0.41, "distortedAtMs": 900 * 3600000, "seed": "O rei morreu de fome", "distanceFromFact": 0.15}]))
		"relatos":
			app.narrative.mode = "reports"; app.narrative.is_open = true; app.narrative.visible = true
			app.narrative._title.text = "Relatos que circulam"
			app.narrative._render(ok.call([{"reportId": 1, "originFactId": 5, "medium": "Song", "confidence": 0.82}, {"reportId": 2, "originFactId": 8, "medium": "Book", "confidence": 0.25}]))
		"tecnologias":
			app.technology.is_open = true; app.technology.visible = true
			app.technology._render(ok.call([{"designId": 4, "function": "crossing", "works": true, "origin": "Invented", "inventorId": 12, "parentId": 0, "discoveredAtMs": 500 * 3600000, "knowers": 3, "cities": 2, "items": 1, "lost": false},
				{"designId": 9, "function": "", "works": false, "origin": "", "inventorId": 12, "parentId": 0, "discoveredAtMs": 300 * 3600000, "knowers": 0, "cities": 0, "items": 0, "lost": true, "lostAtMs": 800 * 3600000}]))
		"tesouro":
			app.economy.mode = "treasury"; app.economy.is_open = true; app.economy.visible = true; app.economy._title.text = "Tesouro de Alfa"
			app.economy._render(ok.call({"cityId": "x", "balance": 1902, "fromDay": 0, "toDay": 359, "months": [{"month": 0, "revenue": 46, "spending": 0}, {"month": 1, "revenue": 52, "spending": 30}, {"month": 2, "revenue": 40, "spending": 80}]}))
		"vendas":
			app.economy.mode = "trades"; app.economy.is_open = true; app.economy.visible = true; app.economy._title.text = "Vendas de local 0"
			app.economy._render(ok.call({"workplaceId": 0, "fromDay": 0, "toDay": 29, "days": [{"day": 3, "resourceId": 1, "quantity": 30, "value": 30, "purchases": 2}, {"day": 4, "resourceId": 2, "quantity": 20, "value": 20, "purchases": 1}]}))


## AD-197t: preenche o criador (`campo=valor` separados por vírgula): name, sex (0 sortear, 1 mulher, 2 homem), age, profession (índice),
## role (newcomer, child, sibling, spouse, relative), family (índice da lista), origin (índice), money, health, height, outfit (índice),
## look.<gene> e trait.<traço>. Espera a prévia do motor ao fim.
static func _creator_set(app: Node, text: String) -> void:
	var designer = app.creator.designer
	for pair in text.split(",", false):
		var key: String = pair.get_slice("=", 0)
		var value: String = pair.get_slice("=", 1)
		match key:
			"name":
				designer.name_edit.text = value
			"sex":
				designer.sex_select.select(int(value))
			"profession":
				designer.profession_select.select(int(value))
			"role":
				for i in designer.ROLES.size():
					if designer.ROLES[i][0] == value:
						designer.role_select.select(i)
				designer._refill_families()
			"family":
				designer.family_select.select(int(value))
				designer._refill_vias()
			"via":
				designer.via_select.select(int(value))
			"origin":
				designer.origin_select.select(int(value))
			"outfit":
				designer.outfit_select.select(int(value))
			"age", "money", "health":
				designer.set_field(key, float(value))
			"height":
				designer.set_field("heightM", float(value))
			_:
				designer.set_field(key, float(value))
	await designer.refresh()


## #637: o prédio mais perto do corpo a `min_m` metros ou mais (a âncora do prédio); 0 se o corpo não está na cena.
## #540: a hora presa é só do desenho: o motor segue no relógio dele e, de dia, manda toda janela apagada (a foto das 21 h saía com a cidade preta e gente em
## casa). Com a hora presa na noite, a janela acende onde há gente acordada debaixo do teto agora, a regra do motor (`ObservableProjector.AwakeInside`).
static func _window_light(app) -> int:
	var held: bool = app.day_cycle._night()
	var awake := {}
	for id in app.store.npcs:
		var npc: Dictionary = app.store.npcs[id]
		if held and int(npc.action if npc.action != null else 0) != 1: # 1 = dormir
			awake[npc.cell] = true
	var lit := 0
	var changed: Array = []
	for id in app.store.building_states:
		var on := false
		var info: Dictionary = app.store.buildings.get(id, {})
		for part in info.get("footprint", []):
			on = on or awake.has(info.cell + part.cell)
		app.store.building_states[id].lit = on
		changed.append(id)
		lit += 1 if on else 0
	app.store.building_states_changed.emit(changed)
	return lit


static func _building_away(app, min_m: float) -> int:
	var Grid := preload("res://Scenes/grid.gd")
	var body = app.world_view.npc_nodes.get(app.player_hud.npc_id) if app.world_view != null else null
	if body == null:
		return 0
	var best := 0
	var best_d := INF
	for id in app.store.buildings:
		var cell = app.store.buildings[id].get("cell")
		if not (cell is Vector2i):
			continue
		var at: Vector3 = Grid.to_world(cell)
		var d: float = Vector2(at.x - body.global_position.x, at.z - body.global_position.z).length() * Grid.cell_meters
		if d >= min_m and d < best_d:
			best_d = d
			best = int(id)
	return best

## #210: focos de teste (id negativo) nos `count` prédios mais perto de `at`, na forma de `Parse.fire`. Devolve quantos acendeu.
static func light_fires(store, at: Vector2i, count: int, heat: int) -> int:
	var near: Array = store.buildings.values()
	near.sort_custom(func(a, b): return (a.cell - at).length_squared() < (b.cell - at).length_squared())
	var lit := mini(count, near.size())
	for i in lit:
		var rect := Rect2i(near[i].cell, Vector2i.ONE)
		for entry in near[i].footprint:
			rect = rect.merge(Rect2i(near[i].cell + entry.cell, Vector2i.ONE))
		store.fires[-1 - i] = FireParse.fire({"id": -1 - i, "kind": "building", "location": {"x": rect.position.x, "y": rect.position.y}, "width": rect.size.x, "height": rect.size.y,
			"heatPm": heat, "burntPm": 300, "cause": "teste", "crew": 24, "buildingId": int(near[i].id)})
	return lit


## #1447: o custo do minimapa por quadro, só dele (não depende do resto da máquina como o FPS): 300 quadros parado e 300 andando de verdade (W), em cada tamanho.
static func _map_cost(app) -> void:
	await _small_map_cost(app)
	app.map_window.open()
	for zoom in [4, 3, 2, 0]:
		app.map_window.zoom = zoom
		app.map_window.canvas.queue_redraw()
		FrameCost.reset()
		await app.get_tree().create_timer(3.0).timeout
		print("mapa-custo: grande px_por_celula=", app.map_window.ZOOMS[zoom], " pintando ", _map_report(app, 1.0))
		FrameCost.reset()
		for _i in 300: # como quem arrasta: redesenha em todo quadro
			app.map_window.canvas.queue_redraw()
			await app.get_tree().process_frame
		print("mapa-custo: grande px_por_celula=", app.map_window.ZOOMS[zoom], " arrastando ", _map_report(app, 300.0))
	app.map_window.close()


static func _map_report(app, frames: float) -> String:
	var parts := PackedStringArray()
	for stage in FrameCost.usec:
		if String(stage).begins_with("minimap.") or String(stage).begins_with("mapwindow."):
			parts.append("%s=%.4fms/chamada(%d)=%.4fms%s" % [stage, FrameCost.usec[stage] / 1000.0 / FrameCost.count[stage], FrameCost.count[stage], FrameCost.usec[stage] / 1000.0 / frames, "/quadro" if frames > 1.0 else " ao todo"])
	var overview = app.map_window.overview.texture
	return "%s | quadrados=%d (%.2f MB) imagem_unica=%s video_total=%.1f MB" % [" ".join(parts), app.play_map.tiles.tiles.size(), app.play_map.tiles.bytes / 1048576.0,
		str(overview.get_size()) if overview != null else "não", Performance.get_monitor(Performance.RENDER_VIDEO_MEM_USED) / 1048576.0]


static func _small_map_cost(app) -> void:
	for level in 4:
		app.play_map.set_level(level, false)
		await app.get_tree().create_timer(2.0).timeout
		for walking in [false, true]:
			var key := InputEventKey.new()
			key.keycode = KEY_W if level % 2 == 0 else KEY_S # vai e volta: sempre para a frente, ele para na parede
			key.physical_keycode = key.keycode
			key.pressed = walking
			Input.parse_input_event(key)
			var from: Vector2 = app.play_map.body
			FrameCost.reset()
			for _i in 300:
				await app.get_tree().process_frame
			print("mapa-custo: nivel=", level, " andando=", walking, " celulas=", snappedf(from.distance_to(app.play_map.body), 0.1), " ", _map_report(app, 300.0))
			key = key.duplicate()
			key.pressed = false
			Input.parse_input_event(key)
