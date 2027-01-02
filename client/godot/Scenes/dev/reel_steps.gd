extends RefCounted
## #591 (AD-400): passos da gravação de gameplay (`scripts/gameplay-reel.sh`). O vídeo sai do `--write-movie` do Godot (quadro fixo);
## estes passos marcam no vídeo onde cada cena começa e acaba (o script corta o AVI nesses quadros: carregamento e preparo ficam fora),
## tiram as fotos, movem a câmera em passos suaves e prendem o mundo ao vídeo. O `dev_steps.gd` (jogo) e o `menu_steps.gd` (menu)
## chamam aqui o passo que não é deles. Não é usado em produção (sem --steps nada roda).
##   rec:<cena>[,s]      espera a cena pronta (sem cortina, carregamento nem prewarm) e mais s segundos (1); marca o início
##   cut                 marca o fim da cena e imprime o que ela mostrou de defeito (salto do relógio, gente teleportando, câmera)
##   snap:<arquivo>|<descrição>  foto PNG em $LW_REEL_DIR (padrão user://reel) e a linha dela no index.md
##   orbit:<graus>,<s>   gira a câmera em volta do alvo em s segundos (começo e fim suaves)
##   dolly:<fator>,<s>   aproxima (< 1) ou afasta (> 1) a câmera em s segundos (isométrica: zoom; 3ª pessoa: braço)
##   tilt:<graus>,<s>    inclina o olhar (1ª/3ª pessoa) em s segundos
##   walk:<tecla[+tecla]>,<s>[,<graus>]  segura a tecla (ou `Shift+W`) s segundos virando o olhar <graus> no total (curva suave)
##                       com um 4º campo, `walk:<teclas>,<s>,<graus>,<foto>` tira a foto a três quartos do tempo, com a tecla ainda apertada
##   pace:<velocidade>|off  o mundo anda no tempo do VÍDEO: mede o tempo real de um quadro gravado, fixa o quadro em k× o tempo real e
##                       pede ao motor o mesmo k (Δ do degrau, k× os ticks); o relógio do cliente divide o ritmo por k (`pace`)
##   creatorlook:<semente>  o "Tudo aleatório" do criador com sorteio semeado · audit  a aba Auditoria do admin · closeall  fecha janelas
##   workfollow[:n[,período]]  a câmera segue o n-ésimo morador que está trabalhando agora; com o período, o relatório leva o turno da
##                       Lavoura (o dado do ritmo e o nascer do sol do motor) e quantos lavradores trabalham na hora (#632) · economy  o Tesouro da cidade
##   tohour:<min>|<HH>h<min>  o mundo corre (fora do corte) até faltar <min> minutos para a hora cheia ou para as HH:00, no ritmo de antes
##   inside[:s]          (#630) espera s segundos de jogo e imprime se a vista está dentro da casa do corpo: o modo, o telhado e
##                       quantos moradores estão no quadro (`reel-dentro`, no relatorio.md)
##   worldseed:<semente>[,<nome>]  (menu) a semente e o nome do Novo mundo
##   skin:<foto>         #642: mede a pele dos rostos à vista no quadro de agora (luminância; máscara em <foto>-pele.png)
##   fx:<id>[,s]         #692: toca o efeito (ou veste a forma) do bloco `Presentation` no corpo conduzido, ou em quem está mais perto do
##                       alvo da câmera; sem o bloco no servidor, o catálogo de exemplo · fxstress:<n>  n efeitos vivos à vista (0 limpa)
##   power:<id>[,s] · form:<id>[,s]  #692: o corpo conduzido usa o poder ou troca de forma (vazio = o de sempre) pelo jogo, como a tecla, e
##                       espera s segundos (2,5). Estes e o `fx:` dão erro (push_error) quando nada acontece
##   film                #1369: passa de novo os filmes do cenário (`Presentation.films`); os passos seguintes seguem dentro do filme
##   createplay          (menu) cria o mundo do assistente; os passos seguintes são do jogo

const FRAME_US := 33333 ## um quadro do vídeo (30 qps fixos)
const SAMPLE_FRAMES := 45 ## quadros medidos antes de fixar o ritmo
const TELEPORT_M := 1.0 ## folga fixa do passo de um quadro (m)
const RUN_MPS := 3.0 ## correndo: passo de um quadro acima de TELEPORT_M + isto × os segundos de mundo do quadro = teleporte
const CAMERA_JUMP_M := 3.0 ## câmera que anda mais que isto num quadro saltou
const CLOCK_JUMP_S := 0.5 ## relógio do mundo que pula mais que isto além do ritmo num quadro (segundos de mundo)
const HELD_RATE := 0.5 ## #617: segundos de mundo por segundo de vídeo; abaixo disto o motor segura o mundo e m/s de mundo não diz nada
const Grid := preload("res://Scenes/grid.gd")
const PowerWire := preload("res://Scenes/power/power_wire.gd")
const CLOSE_M := 0.3 ## #638: dois corpos a menos disto (m, no chão) estão um dentro do outro
const CLOSE_S := 2.0 ## #638: ... e colados por mais que isto (s de vídeo) é defeito
const WallProbe := preload("res://Scenes/dev/camera_wall_probe.gd") ## #598: o plano perto da câmera dentro de parede

const ReelPace := preload("res://Scenes/dev/reel_pace.gd")
static var pace: float: ## #591: k (tempo de jogo por tempo real) da gravação; o `app.hours_per_second` divide por ele. 1 fora da gravação
	get:
		return ReelPace.pace
	set(value):
		ReelPace.pace = value
static var pacer: Node
static var asked_period := "" ## #670: o que o `period:` pediu; o `createplay` confere
static var watch: Node
static var scene_name := ""
static var gap: Node ## #598: entre as cenas (entrar, sair, carregar) o jogo segue: conta os quadros com a câmera na parede fora do corte também


## Os nomes dos passos daqui (o test-gameplay-reel.sh confere o roteiro contra eles e os do dev_steps/menu_steps).
const GAME_STEPS := ["rec", "gocell", "cut", "snap", "orbit", "dolly", "tilt", "walk", "pace", "creatorlook", "audit", "workfollow", "economy", "tohour", "closeall", "inside", "skin", "fx", "fxstress", "power", "form", "film"]
const MENU_STEPS := ["rec", "cut", "snap", "worldseed", "createplay"]


## O passo do jogo; false se não é daqui.
static func run_step(app: Node, name: String, arg: String) -> bool:
	match name:
		"rec":
			await _rec(app, arg, func() -> bool: return _game_ready(app))
			watch = Watch.new()
			watch.app = app
			watch.scene = scene_name
			app.add_child(watch)
			if gap == null or not is_instance_valid(gap):
				gap = Gap.new()
				gap.app = app
				app.add_child(gap)
			gap.close(scene_name)
		"cut":
			var motor := await _status(app.api.transport, "cut")
			if motor.is_empty():
				_cut(app)
				return true
			var route_clock = app.world_view.npcs.clock if app.world_view != null and app.world_view.get("npcs") != null else null
			var ahead_s: float = (route_clock.tick - float(motor.get("atMs", 0)) / 3600000.0) * 3600.0 if route_clock != null else 0.0
			print("reel-motor: %s ritmo=%s pausado=%s acelerado=%s Δ=%s ticks/s=%s cliente_a_frente_s=%.0f" % [scene_name, motor.get("rhythm"),
				motor.get("isPaused"), motor.get("accelerated"), motor.get("tickDeltaMs"), motor.get("ticksPerSecond"), ahead_s])
			var sky = app.day_cycle # #644: o nascer e o pôr do motor, e o rótulo do relógio contra a luz da cena (Amanhecer/Entardecer com luz plena é defeito)
			print("reel-motor: %s sol: nascer=%.2f pôr=%.2f hora=%.2f fase=%s luz=%.2f rotulo_incoerente=%d" % [scene_name, sky.sunrise, sky.sunset, sky.hour,
				sky.phase_name(), sky.daylight(), 1 if (sky.phase_name() in ["Amanhecer", "Entardecer"] and sky.daylight() >= sky.GOLDEN_LIGHT) else 0])
			_cut(app)
		"snap":
			await _snap(app, arg)
			print("reel-poste: %s %s" % [scene_name, post_report(app)])
			print("reel-enfeite: %s %s" % [scene_name, prop_report(app)])
		"orbit":
			var rad := deg_to_rad(float(arg.get_slice(",", 0)))
			await _ease(app, float(arg.get_slice(",", 1)), func(step: float): app.rig.orbit(rad * step))
		"dolly":
			var factor := float(arg.get_slice(",", 0))
			var zoom: Callable = app.rig.zoom_by if app.rig.mode == app.rig.ISO else app.rig.zoom_third
			await _ease(app, float(arg.get_slice(",", 1)), func(step: float): zoom.call(pow(factor, step)))
		"tilt":
			var lift := deg_to_rad(float(arg.get_slice(",", 0)))
			await _ease(app, float(arg.get_slice(",", 1)), func(step: float): app.rig.pitch = clampf(app.rig.pitch + lift * step, app.rig.pitch_floor(), app.rig.MAX_PITCH))
		"walk":
			var parts := arg.split(",")
			var held: Array = []
			for one in parts[0].split("+"): # #1361: `walk:Shift+W,3` corre; `walk:Shift+Shift+W,3` dá os dois toques e pede o poder
				for old: InputEventKey in held:
					if old.keycode == OS.find_keycode_from_string(one):
						for down in [false, true]:
							var again: InputEventKey = old.duplicate()
							again.pressed = down
							Input.parse_input_event(again) # #1369: no mesmo quadro: com poucos quadros por segundo o segundo toque chegaria tarde
						one = ""
						break
				if one == "":
					continue
				var key := InputEventKey.new()
				key.keycode = OS.find_keycode_from_string(one)
				key.physical_keycode = key.keycode
				key.pressed = true
				Input.parse_input_event(key)
				held.push_front(key)
			var turn := deg_to_rad(float(parts[2])) if parts.size() > 2 else 0.0
			if parts.size() > 3:
				app.get_tree().create_timer(float(parts[1]) * 0.75).timeout.connect(func() -> void: _snap(app, "%s|%s" % [parts[3], parts[0]]))
			await _ease(app, float(parts[1]) if parts.size() > 1 else 1.0, func(step: float): app.rig.orbit(turn * step))
			for key: InputEventKey in held:
				var release: InputEventKey = key.duplicate()
				release.pressed = false
				Input.parse_input_event(release)
		"gocell": # #1369: `gocell:X,Y[,s]`: a ordem "ir até ali" do jogo, pelas portas, e espera chegar (até s segundos de relógio, padrão 90)
			var end := Time.get_ticks_msec() + int(float(arg.get_slice(",", 2)) * 1000.0 if arg.get_slice_count(",") > 2 else 90000.0)
			var goal := Vector2i(int(arg.get_slice(",", 0)), int(arg.get_slice(",", 1)))
			while Time.get_ticks_msec() < end and Vector2i(app.player_hud.fine.floor()) != goal: # o que ele fazia por conta própria para, e a ordem se repete se outra a tomou
				await app.player_hud.interrupt()
				var sent: Dictionary = await app.player_hud.api.player_go(app.player_hud.player_id, {"x": goal.x, "y": goal.y}, "")
				if not sent.ok:
					print("gocell: ", sent.get("status"), " ", str(sent.get("body")).left(160))
				var again := Time.get_ticks_msec() + (25000 if sent.ok else 2000)
				while Time.get_ticks_msec() < mini(end, again) and Vector2i(app.player_hud.fine.floor()) != goal:
					await app.get_tree().process_frame
			print("gocell: ", goal, " parou em ", app.player_hud.fine)
		"pace":
			await _pace(app, arg)
		"observerspeed": # #615: `observerspeed:<n>`: o degrau da régua de quem observa, sem o ritmo da gravação (`pace`)
			await app.api.transport.request("POST", "/simulation/observer-speed", {"speed": int(arg)})
			await resume(app)
			await app.clock_panel.refresh()
		"bodies": # #615: `bodies:<s>[,rótulo]`: a distância entre onde cada um está desenhado e onde o motor o tem
			await preload("res://Scenes/dev/body_probe.gd").run(app, arg)
		"slowwalk": # #615: `slowwalk:<s>[,rótulo]`: quanto tempo alguém anda a menos de 0,8 m/s, e por quê
			await preload("res://Scenes/dev/body_probe.gd").slow(app, arg)
		"creatorlook": # `creatorlook:<semente>`: o "Tudo aleatório" do criador com o sorteio semeado (a mesma pessoa em toda gravação)
			var designer = app.creator.designer
			designer._rng.seed = int(arg)
			designer.random_look()
			await designer.refresh()
		"audit": # a aba Auditoria do console do admin (o que o admin fez no mundo), lida do motor
			app.admin_window.open()
			for i in app.admin_window.tabs.get_tab_count():
				if app.admin_window.tabs.get_tab_title(i) == "Auditoria":
					app.admin_window.tabs.current_tab = i
			await app.admin_window.load_audit()
		"workfollow": # `workfollow[:n]` a câmera segue o n-ésimo (0) morador que o motor diz que está trabalhando agora (a lista filtrada)
			var panel = app.list_panel
			panel.visible = true
			panel.state_select.select(2) # STATES[2] = Trabalhando (ação 2 do motor)
			await panel.search("")
			panel.visible = false
			var nth := int(arg.get_slice(",", 0)) if arg != "" else 0
			if panel.rows.size() > nth:
				await app.select_npc(int(panel.rows[nth].id))
				app.follow_selected()
			print("workfollow: ", panel.rows.size(), " trabalhando; seguindo ", panel.rows[nth].name if panel.rows.size() > nth else "ninguém")
			if "," in arg:
				print("reel-motor: trabalho %s" % await _shift_report(app, arg.get_slice(",", 1), panel.total))
		"economy": # o Tesouro da cidade (a janela de economia do observador) sem trocar de escopo
			var city_ids: Array = app.store.cities.keys()
			if not city_ids.is_empty():
				await app.open_treasury(String(city_ids[0]))
		"tohour": # `tohour:<min>|<HH>h<min>` o mundo corre sem gravar até faltar <min> minutos para a hora cheia (a virada que põe a gente a andar) ou para as HH:00
			await _to_hour(app, arg)
		"skin": # #642: `skin:<foto>` a pele do rosto à vista (nenhum pixel abaixo de SKIN_DARK além dos olhos), fora do corte
			await _skin(app, arg)
		"closeall": # fecha as janelas abertas (economia, admin, ficha), como o Esc
			app.economy.close()
			app.admin_window.close()
			app.inspector.close()
		"fx": # #692: `fx:<id>[,s]` toca o efeito (ou veste a forma) e espera s segundos (2,5)
			print("fx: %s" % PowerWire.dev_play(app, arg.get_slice(",", 0)))
			await app.get_tree().create_timer(float(arg.get_slice(",", 1)) if "," in arg else 2.5).timeout
		"power", "form": # #692: usa o poder ou troca de forma pelo caminho do jogo; o que o motor recusa é erro
			var id: String = arg.get_slice(",", 0)
			print("%s: %s" % [name, await PowerWire.game_use(app, id) if name == "power" else await PowerWire.game_form(app, id)])
			await app.get_tree().create_timer(float(arg.get_slice(",", 1)) if "," in arg else 2.5).timeout
		"fxstress": # #692: `fxstress:50` mantém 50 efeitos vivos à vista (para o `perf:` seguinte); `fxstress:0` limpa
			print("fxstress: %s" % PowerWire.dev_stress(app, int(arg)))
		"film": # #1369: passa de novo os filmes do cenário, sem esperar o fim (os `wait:` e `snap:` seguintes são de dentro dele)
			preload("res://Scenes/film/film_wire.gd").open(app, true)
		"inside": # #630: `inside[:s]` s segundos de jogo depois, a vista está dentro da casa do corpo? (o Aceite: modo, telhado, moradores no quadro)
			if arg != "":
				await app.get_tree().create_timer(float(arg)).timeout
			print("reel-dentro: %s" % inside_report(app))
		_:
			return false
	return true


## #630: o que a tela mostra do lado de dentro: `modo` (interior com a casa em foco, ou rua), a câmera, o prédio da pose do corpo e o da
## casa em foco, o telhado (o prédio do mundo e o telhado da casa fora do desenho) e os moradores (fora o corpo) dentro do quadro.
static func inside_report(app: Node) -> String:
	var stage = app.stage
	var view = stage.interior_view
	var house: int = stage.covered_building if stage.active else -1
	var roof_hidden := false
	if stage.active:
		var node = app.world_view.buildings.nodes.get(house) if app.world_view != null else null
		roof_hidden = (node == null or not node.visible) and (view.roof == null or not view.roof.visible)
	var camera: Camera3D = app.rig.camera
	var seen := 0
	var total := 0
	var own: int = app.player_hud.npc_id if app.player_hud != null else -1
	var people: Array = [] # quem a casa desenha (ocupantes do interior) e quem o mundo desenha dentro da planta dela
	if stage.active:
		people.append_array(view.occupant_nodes.keys().map(func(id): return [int(id), view.occupant_nodes[id]]))
		var info: Dictionary = app.store.buildings.get(house, {})
		for id in app.world_view.npc_nodes if not info.is_empty() else {}:
			var node: Node3D = app.world_view.npc_nodes[id]
			if is_instance_valid(node) and app.session.building_distance(info, Vector2(node.position.x, node.position.z)) <= 0.0:
				people.append([int(id), node])
	var counted := {}
	for entry in people:
		var actor: Node3D = entry[1]
		if int(entry[0]) == own or int(entry[0]) == view.guided_id or counted.has(entry[0]) or not is_instance_valid(actor):
			continue
		counted[entry[0]] = true
		total += 1
		if actor.is_visible_in_tree() and camera.is_position_in_frustum(actor.global_position + Vector3.UP * 0.5 * Grid.floor_height()):
			seen += 1
	return "modo=%s camera=%s corpo_no_predio=%d casa=%d telhado_oculto=%s moradores_no_quadro=%d/%d" % ["interior" if stage.active else "rua",
		app.rig.mode, app.player_hud.building_id if app.player_hud != null else -1, house, roof_hidden, seen, total]


## #636: a distância (m, no chão) do corpo seguido (o da câmera; sem ele, o do jogador) ao poste de lampião mais perto, e quantos corpos
## desenhados estão com o centro a menos de 0,3 m (o raio do corpo) do eixo de um poste (um atravessando o outro).
static func post_report(app: Node) -> String:
	if app.world_view == null or app.world_view.buildings == null:
		return "sem_mundo"
	var index = app.world_view.buildings.posts
	var body: Node3D = app.rig.following if app.rig != null and is_instance_valid(app.rig.following) else app.player_actor()
	var nearest := INF
	var at := "-"
	if body != null and is_instance_valid(body):
		var p := Vector2(body.global_position.x, body.global_position.z) / Grid.CELL
		nearest = index.nearest_m(p, index.all())
		at = "%.2f,%.2f" % [p.x, p.y]
	var through := 0
	for id in app.world_view.npc_nodes:
		var node: Node3D = app.world_view.npc_nodes[id]
		if is_instance_valid(node) and node.is_visible_in_tree():
			var q := Vector2(node.global_position.x, node.global_position.z) / Grid.CELL
			if index.nearest_m(q, index.all()) < 0.3:
				through += 1
	return "corpo=%s poste_mais_perto_m=%s corpos_no_poste=%d postes=%d" % [at, ("%.2f" % nearest) if nearest < INF else "-", through, index.all().size()]


## #669: a distância (m) do corpo seguido à borda do enfeite de chão mais perto (cerca, barril, caixote, pilha do canteiro), quantos
## corpos desenhados estão a menos de 0,3 m de um, e, na cidade inteira, a menor distância de um enfeite ao eixo da porta e à calçada.
static func prop_report(app: Node) -> String:
	if app.world_view == null or app.world_view.buildings == null:
		return "sem_mundo"
	var index = app.world_view.buildings.posts
	var rects: Array = []
	var axis := INF
	var lane := INF
	for id in index.props:
		var node: Node3D = app.world_view.buildings.nodes[id]
		for rect: Rect2 in index.props[id]:
			rects.append(rect)
			var gaps: Vector2 = index.way_gaps(rect, node.get_meta("door_at"), node.get_meta("door_out"))
			axis = minf(axis, gaps.x)
			lane = minf(lane, gaps.y)
	var body: Node3D = app.rig.following if app.rig != null and is_instance_valid(app.rig.following) else app.player_actor()
	var nearest := INF
	if body != null and is_instance_valid(body):
		nearest = index.nearest_prop_m(Vector2(body.global_position.x, body.global_position.z) / Grid.CELL, rects)
	var through := 0
	for id in app.world_view.npc_nodes:
		var other: Node3D = app.world_view.npc_nodes[id]
		if is_instance_valid(other) and other.is_visible_in_tree() \
				and index.nearest_prop_m(Vector2(other.global_position.x, other.global_position.z) / Grid.CELL, rects) < 0.3:
			through += 1
	return "enfeite_mais_perto_m=%s corpos_no_enfeite=%d enfeites=%d predios=%d eixo_da_porta_min_m=%s calcada_min_m=%s pessoas=%d" % [
		("%.2f" % nearest) if nearest < INF else "-", through, rects.size(), index.props.size(), ("%.2f" % axis) if axis < INF else "-",
		("%.2f" % lane) if lane < INF else "-", app.world_view.npc_nodes.size()]


## O passo do menu; o retorno diz se o jogo abriu (`createplay`): quem chama segue com os passos seguintes no jogo.
static func run_menu_step(boot: Node, name: String, arg: String) -> bool:
	match name:
		"rec":
			await _rec(boot, arg, func() -> bool: return boot.menu == null or not boot.menu.loading.visible)
		"cut":
			_cut(boot)
		"snap":
			await _snap(boot, arg)
		"worldseed": # `worldseed:<semente>[,<nome>]` no Novo mundo (a mesma semente = o mesmo mundo em toda gravação)
			var wizard = boot.menu.wizard
			wizard.seed_edit.text = arg.get_slice(",", 0)
			wizard.commit_seed()
			if "," in arg:
				wizard.name_edit.text = arg.get_slice(",", 1)
				wizard.world_name = wizard.name_edit.text
		"createplay": # o mundo nasce pausado (a hora da criação, não a do tempo que o computador levou); o `pace` o põe para andar
			if not period_ok(boot):
				return false
			boot.menu.wizard.start_running = false
			boot.menu.wizard.create()
			for _i in 3000: # o mundo nasce no servidor (até ~100 s de vídeo); o carregamento não entra no corte
				if boot.app != null and boot.app.is_inside_tree():
					break
				await boot.get_tree().create_timer(0.1).timeout
			await boot.get_tree().create_timer(0.2).timeout
			if boot.app == null:
				_refuse(boot, "o mundo não abriu: %s" % boot.menu.wizard.message_label.text)
			return boot.app != null
	return false


## #670: o `period:` do roteiro. Espera a lista (ao chegar, o assistente escolhe o 1º período e passava por cima do pedido),
## escolhe e confere; false = recusado, o jogo fecha com erro.
static func choose_period(boot: Node, id: String) -> bool:
	asked_period = id
	var wizard = boot.menu.wizard
	for _i in 600: # até 60 s de jogo
		if not wizard.every.is_empty():
			break
		await boot.get_tree().create_timer(0.1).timeout
	if wizard.knows(id):
		for _i in 10: # #615: a escolha do 1º período, ainda à espera do rascunho, podia terminar por cima desta: pede de novo
			await wizard.select_period(id)
			if wizard.selected_period == id and wizard.draft != "":
				break
			await boot.get_tree().create_timer(0.5).timeout
	return period_ok(boot)


static func period_ok(boot: Node) -> bool:
	var wizard = boot.menu.wizard
	if asked_period == "" or (wizard.selected_period == asked_period and wizard.draft != ""):
		return true
	_refuse(boot, "periodo pedido=%s escolhido=%s lista=%s" % [asked_period, wizard.selected_period, wizard.period_ids])
	return false


## Gravação inválida: a linha `reel-erro:` (o gameplay-reel.sh sai com 1 ao vê-la) e o jogo fecha com código 1.
static func _refuse(boot: Node, why: String) -> void:
	print("reel-erro: ", why)
	boot.quit_fn = boot.get_tree().quit.bind(1)
	boot.quit_gracefully()


## #679: o estado do motor, ou {} se ele não respondeu (máquina lenta, API fora): a linha `reel-erro:` faz a gravação sair com 1 e a cena
## fecha assim mesmo, em vez de o passo morrer num erro de script e o roteiro perder o resto.
static func _status(api: Object, step: String) -> Dictionary:
	var reply: Dictionary = await api.request("GET", "/simulation/status")
	if reply.body is Dictionary and not reply.body.is_empty():
		return reply.body
	print("reel-erro: %s %s: /simulation/status sem resposta do motor (status %s)" % [step, scene_name, reply.status])
	return {}


static func _game_ready(app: Node) -> bool:
	if app.curtain != null and app.curtain.visible:
		return false
	if app.rig == null or app.rig.camera == null or app.rig.camera.get_node_or_null("Prewarm") != null:
		return false
	return app.interior_stream == null or String(app.interior_stream.get("state")) != "loading"


## Espera a cena pronta (até 60 s de jogo) e mais `s` segundos, e marca o quadro em que ela começa no vídeo.
static func _rec(host: Node, arg: String, ready: Callable) -> void:
	scene_name = arg.get_slice(",", 0)
	var settle := float(arg.get_slice(",", 1)) if "," in arg else 1.0
	for _i in 1800:
		if ready.call():
			break
		await host.get_tree().process_frame
	host.get_viewport().warp_mouse(Vector2(4, 4)) # o ponteiro parado no meio da tela abriria a dica de quem está embaixo dele a cena toda
	await host.get_tree().create_timer(settle).timeout
	print("reel-mark: start %s %d" % [scene_name, Engine.get_frames_drawn()])


static func _cut(host: Node) -> void:
	print("reel-mark: end %s %d" % [scene_name, Engine.get_frames_drawn()])
	if watch != null and is_instance_valid(watch):
		print("reel-check: %s %s" % [scene_name, watch.report()])
		for pair in watch.overlaps:
			var seen: Array = watch.overlaps[pair]
			print("reel-encostados: %s %s quadros=%d menor_m=%.2f q=%d %s" % [scene_name, pair, seen[0], seen[1], seen[2], seen[3]])
		if watch.held_frames > 0:
			print("reel-parado: %s %s" % [scene_name, watch.held_report()])
		watch.queue_free()
	watch = null
	if gap != null and is_instance_valid(gap):
		gap.after = scene_name
	if pacer != null and is_instance_valid(pacer):
		print("reel-ritmo: %s k=%.2f quadro_real=%d ms atrasados=%d" % [scene_name, pace, int(pacer.budget_us / 1000), pacer.late])
		pacer.late = 0


const SKIN_DARK := 0.10 ## #642: pele de rosto mais escura que isto (luminância 0–1 do pixel) lê como "rosto preto"


## #642: a pele dos rostos à vista. A cena para (`paused`); um quadro normal e outro com a pele da cabeça (cabeça, nariz, orelhas) num
## magenta sem luz: os pixels magenta do 2º (menos a borda de 1 px) são a pele que se vê, medida no 1º. Olhos, boca, sobrancelhas, barba,
## cabelo e chapéu não são pele (e o que cobre o rosto cobre a máscara também). Imprime `reel-pele` e grava a máscara ao lado da foto.
static func _skin(app: Node, arg: String) -> void:
	var dir := OS.get_environment("LW_REEL_DIR")
	if dir == "":
		dir = OS.get_user_data_dir().path_join("reel")
	DirAccess.make_dir_recursive_absolute(dir)
	var was_paused: bool = app.get_tree().paused
	app.get_tree().paused = true # corpo e câmera param: a foto e a máscara são do mesmo instante
	for i in 2:
		await RenderingServer.frame_post_draw
	var shot := app.get_viewport().get_texture().get_image()
	var mask := StandardMaterial3D.new()
	mask.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mask.albedo_color = Color(1, 0, 1)
	var swapped: Array = []
	var people: Array = app.world_view.npc_nodes.values()
	if app.stage != null and app.stage.active:
		people.append_array(app.stage.interior_view.occupant_nodes.values())
	for actor in people:
		if not is_instance_valid(actor) or actor.get("_skin_mesh") == null:
			continue
		var skin: Material = actor._skin_mesh.material_override
		for node in actor._head.find_children("*", "GeometryInstance3D", true, false):
			if (node as GeometryInstance3D).material_override == skin:
				swapped.append([node, skin])
				(node as GeometryInstance3D).material_override = mask
	for i in 2:
		await RenderingServer.frame_post_draw
	var masked := app.get_viewport().get_texture().get_image()
	for entry in swapped:
		if is_instance_valid(entry[0]):
			entry[0].material_override = entry[1]
	app.get_tree().paused = was_paused
	masked.save_png(dir.path_join(arg + "-pele.png"))
	if not FileAccess.file_exists(dir.path_join(arg + ".png")): # medida sem `snap` antes (fora de cena): a foto medida fica ao lado
		shot.save_png(dir.path_join(arg + ".png"))
	shot.convert(Image.FORMAT_RGB8)
	masked.convert(Image.FORMAT_RGB8)
	var w := shot.get_width()
	var h := shot.get_height()
	var photo := shot.get_data()
	var paint := masked.get_data()
	var flag := PackedByteArray()
	flag.resize(w * h)
	flag.fill(0)
	for i in w * h: # o magenta sai do tonemap como (254, 82, 239)
		if paint[i * 3] > 200 and paint[i * 3 + 2] > 200 and paint[i * 3 + 1] < 120:
			flag[i] = 1
	var pixels := 0
	var dark := 0
	var darkest := 1.0
	var at := Vector2i(-1, -1)
	for y in range(1, h - 1):
		for x in range(1, w - 1):
			var i := y * w + x
			if flag[i] == 0 or flag[i - 1] == 0 or flag[i + 1] == 0 or flag[i - w] == 0 or flag[i + w] == 0:
				continue
			var lum := (0.2126 * photo[i * 3] + 0.7152 * photo[i * 3 + 1] + 0.0722 * photo[i * 3 + 2]) / 255.0
			pixels += 1
			if lum < SKIN_DARK:
				dark += 1
			if lum < darkest:
				darkest = lum
				at = Vector2i(x, y)
	print("reel-pele: %s pixels=%d abaixo_%d=%d min=%.3f em=%s" % [arg, pixels, int(SKIN_DARK * 100), dark, darkest if pixels > 0 else 0.0, at])


static func _snap(host: Node, arg: String) -> void:
	var dir := OS.get_environment("LW_REEL_DIR")
	if dir == "":
		dir = OS.get_user_data_dir().path_join("reel")
	DirAccess.make_dir_recursive_absolute(dir)
	var file := arg.get_slice("|", 0) + ".png"
	await RenderingServer.frame_post_draw
	host.get_viewport().get_texture().get_image().save_png(dir.path_join(file))
	print("reel-snap: %s | %s | %s" % [scene_name, file, arg.get_slice("|", 1) if "|" in arg else file])


## Move algo ao longo de `seconds` de jogo com começo e fim suaves: `apply` recebe a fração de cada quadro (a soma dá 1).
static func _ease(host: Node, seconds: float, apply: Callable) -> void:
	var done := 0.0
	var t := 0.0
	while t < seconds:
		await host.get_tree().process_frame
		t = minf(t + host.get_process_delta_time(), seconds)
		var now := smoothstep(0.0, 1.0, t / seconds) if seconds > 0.0 else 1.0
		apply.call(now - done)
		done = now


## `pace:<velocidade>`: o degrau da régua (o do jogador ou o do observador), o tempo real de um quadro gravado e o mesmo k no motor.
static func _pace(app: Node, arg: String) -> void:
	if pacer == null or not is_instance_valid(pacer):
		pacer = Pacer.new()
		app.get_tree().root.add_child(pacer)
	var api = app.api.transport
	if arg == "off":
		pacer.budget_us = 0
		pace = 1.0
		await api.request("POST", "/simulation/tick-delta", {"deltaMs": 0})
		await api.request("POST", "/simulation/speed", {"ticksPerSecond": pacer.base_tps})
		await app.clock_panel.refresh()
		print("reel-ritmo: solto")
		return
	var speed := int(arg) if arg != "" else 1
	if app.player_hud != null and app.player_hud.is_active:
		await app.player_hud.set_speed(speed)
	else:
		await api.request("POST", "/simulation/observer-speed", {"speed": speed})
	await api.request("POST", "/simulation/tick-delta", {"deltaMs": 0}) # o Δ do degrau, não o da cena anterior
	pacer.budget_us = 0
	pace = 1.0
	pacer.samples.clear()
	while pacer.samples.size() < SAMPLE_FRAMES:
		await app.get_tree().process_frame
	var status := await _status(api, "pace")
	if status.is_empty():
		return
	pacer.budget_us = frame_budget_us(pacer.samples)
	pace = float(FRAME_US) / float(pacer.budget_us)
	if not pacer.paced:
		pacer.base_tps = float(status.get("ticksPerSecond", 1.0))
	pacer.paced = true
	await api.request("POST", "/simulation/tick-delta", {"deltaMs": int(status.tickDeltaMs), "followRun": true}) # #1505: quem corre por poder vê o mundo devagar também no vídeo
	await api.request("POST", "/simulation/speed", {"ticksPerSecond": float(status.loopTicksPerSecond) * pace})
	await resume(app)
	await app.clock_panel.refresh()
	print("reel-ritmo: k=%.3f quadro_real=%d ms delta=%s ms ticks/s=%.2f" % [pace, pacer.budget_us / 1000, status.tickDeltaMs, float(status.loopTicksPerSecond) * pace])


## #1033: o roteiro solta o mundo e diz que foi ele: sem isso o vídeo mostra "O tempo voltou a andar sem você pedir".
static func resume(app: Node) -> void:
	app.clock_panel.asked = true
	await app.api.transport.request("POST", "/simulation/resume", {})


## `tohour:<min>` ou `tohour:<HH>h<min>`: corre o mundo até faltar <min> minutos para a próxima hora cheia (ou para as HH:00 seguintes),
## 5 min por tick até 20 min antes, 1 min por tick depois e 1 tick/s nos últimos 10 min (chega com ~1 min de sobra), e volta ao ritmo de antes (o do `pace`
## em curso, sem medir de novo). Fora do corte: o roteiro grava depois.
static func _to_hour(app: Node, arg: String) -> void:
	var api = app.api.transport
	var hour := 3600000.0
	var before := await _status(api, "tohour")
	if before.is_empty():
		return
	var paced: bool = pacer != null and is_instance_valid(pacer) and pacer.budget_us > 0
	var budget: int = pacer.budget_us if paced else 0
	var kept := pace
	if paced:
		pacer.budget_us = 0
	pace = 1.0
	var at := float(before.get("atMs", 0))
	var target := (floorf(at / hour) + 1.0) * hour - float(arg.get_slice("h", 1) if "h" in arg else arg) * 60000.0
	if "h" in arg: # a próxima HH:00 do relógio do mundo
		var day := 24.0 * hour
		target = floorf(at / day) * day + float(arg.get_slice("h", 0)) * hour - float(arg.get_slice("h", 1)) * 60000.0
	while target <= at:
		target += 24.0 * hour if "h" in arg else hour
	var gear := -1
	var limit := Time.get_ticks_msec() + 240000
	while at < target and Time.get_ticks_msec() < limit:
		var left := target - at # longe: 5 min por tick; perto: 1 min; nos últimos 10 min, 1 tick/s (a máquina carregada atrasa a leitura)
		var want := 0 if left > 1200000.0 else (1 if left > 600000.0 else 2)
		if want != gear:
			gear = want
			await api.request("POST", "/simulation/tick-delta", {"deltaMs": 300000 if gear == 0 else 60000})
			await api.request("POST", "/simulation/speed", {"ticksPerSecond": 1.0 if gear == 2 else 4.0})
			await resume(app)
		await app.get_tree().create_timer(0.05).timeout
		var now: Variant = (await api.request("GET", "/simulation/status")).body
		at = float(now.get("atMs", at)) if now is Dictionary else at # uma leitura perdida: a próxima volta lê de novo
	await api.request("POST", "/simulation/tick-delta", {"deltaMs": int(before.tickDeltaMs) if paced else 0, "followRun": paced})
	await api.request("POST", "/simulation/speed", {"ticksPerSecond": float(before.ticksPerSecond)})
	if paced:
		pacer.budget_us = budget
		pace = kept
	await app.clock_panel.refresh()
	var route_clock = app.world_view.npcs.clock if app.world_view != null and app.world_view.get("npcs") != null else null
	if route_clock != null: # o avanço rápido daqui não é do jogo: o relógio de rota não fica para trás dele (senão salta já na cena gravada)
		route_clock.tick = maxf(route_clock.tick, at / hour)
	print("tohour: ", app.day_cycle.clock_text())


## #632: a hora do mundo, quem trabalha, quantos lavradores trabalham agora e o turno da Lavoura pelo dado do período (`Rhythm.Shifts` do tipo de
## lugar chamado "Lavoura") e o nascer do sol do motor: o começo de quem é do meio (nascer + StartHour) e a folga do cronotipo (± FlexHours).
static func _shift_report(app: Node, period: String, working: int) -> String:
	var api = app.api.transport
	var body = (await api.request("GET", "/periods/%s" % period)).body
	var scenario = body.get("periodDefinition", {}) if body is Dictionary else {}
	if scenario is String:
		scenario = JSON.parse_string(scenario)
	var farm_type := -1
	for kind in (scenario.get("Descriptors", {}) if scenario is Dictionary else {}).get("LocationType", []):
		if String(kind.get("Name", "")) == "Lavoura":
			farm_type = int(kind.get("Id", -1))
	var shift := {}
	for s in (scenario.get("Rhythm", {}) if scenario is Dictionary else {}).get("Shifts", []):
		if int(s.get("LocationTypeId", -2)) == farm_type:
			shift = s
	var hhmm := func(h: float) -> String: return "%02d:%02d" % [int(floorf(h)), int(roundf((h - floorf(h)) * 60.0)) % 60]
	var rise: float = app.day_cycle.sunrise
	var text := "hora=%s trabalhando=%d nascer=%s" % [app.day_cycle.clock_text(), working, hhmm.call(rise)]
	if shift.is_empty():
		return text + " turno_lavoura=-"
	var start: float = (rise if bool(shift.get("FromSunrise", false)) else 0.0) + float(shift.get("StartHour", 0.0))
	var flex := float(shift.get("FlexHours", 0.0))
	var farmers: Dictionary = await app.api.npc_page("", 0, 1, "", {"action": "2", "professionId": int(shift.get("ProfessionId", -1))})
	return text + " lavradores_trabalhando=%d turno_lavoura=%s (%s–%s, %d h)" % [int(farmers.body.get("total", 0)) if farmers.get("ok", false) else -1,
		hhmm.call(start), hhmm.call(start - flex), hhmm.call(start + flex), int(shift.get("Hours", 0))]


## O tempo real fixo de um quadro gravado: o percentil 90 do que os quadros levaram, com 15% de folga (o quadro mais lento que isso
## atrasa e o relógio do cliente alcança o do motor), nunca menos que um quadro do vídeo (o mundo não passa do tempo real).
static func frame_budget_us(samples: Array) -> int:
	if samples.is_empty():
		return FRAME_US
	var sorted := samples.duplicate()
	sorted.sort()
	return maxi(FRAME_US, int(sorted[mini(sorted.size() - 1, int(sorted.size() * 0.9))] * 1.15))


## Fixa o tempo real de cada quadro (dorme o que sobra do orçamento): o mundo do motor anda k× o tempo real e o vídeo também.
class Pacer extends Node:
	var budget_us := 0
	var last_us := 0
	var late := 0
	var samples: Array = []
	var base_tps := 1.0
	var paced := false

	func _init() -> void:
		process_mode = Node.PROCESS_MODE_ALWAYS
		process_priority = 100000

	func _process(_delta: float) -> void:
		var now := Time.get_ticks_usec()
		if last_us > 0:
			if budget_us == 0:
				if samples.size() < SAMPLE_FRAMES: # solto (`pace:off`) não guarda mais que a amostra
					samples.append(now - last_us)
			elif now < last_us + budget_us:
				OS.delay_usec(last_us + budget_us - now)
				now = last_us + budget_us
			elif now > last_us + budget_us * 2:
				late += 1
		last_us = now


## O que a cena mostrou de defeito, quadro a quadro: o relógio do mundo pulando além do ritmo, gente que anda > 1 m num quadro e a
## câmera que salta > 3 m. Não esconde nada: o script põe no relatório.
class Watch extends Node:
	var app: Node
	var frames := 0
	var clock_jumps := 0
	var teleports := 0
	var worst_m := 0.0
	var camera_jumps := 0
	var _last_tick := -1.0
	var _first_tick := -1.0 ## a hora do mundo no primeiro quadro (o quanto o mundo andou na cena)
	var _last: Dictionary = {}
	var _last_cam := Vector3.INF
	var _seen := {} ## quem apareceu na cena
	var _walking := {} ## quem andou nela (mais de 1 cm num quadro)
	var _paces := PackedFloat32Array() ## #597: a velocidade desenhada (m/s de mundo) de cada passo de quem andava, para p50/p95/máx
	var held_frames := 0 ## #617: quadros com o mundo quase parado (HELD_RATE) ou o relógio voltando
	var _held := false ## este quadro é um deles
	var _delta := 0.0 ## a duração do quadro (s de vídeo)
	var _held_paces := PackedFloat32Array() ## #617: a velocidade na tela (m/s de vídeo) de cada passo dado nesses quadros
	var _held_walking := {} ## #617: quem se mexeu neles
	var _in_spring := {} ## #637: quem teve o centro dentro da água desenhada de uma fonte (pisando nela) em algum quadro
	var _springs: Dictionary = {} ## #637: as células de fonte (trecho pequeno de água do motor)
	var _rivers_size := -1
	var water_pieces := 0 ## #637: trechos de água separados que o motor diz (o que se desenha: rio, lago e cada fonte)
	var longest_link_m := 0.0 ## #640: a linha de conversa mais longa desenhada na cena (m)
	const SPRING_WATER_CELLS := 0.46 ## o raio da água desenhada de uma fonte de uma célula (water_renderer: limiar 0,75, alcance 1,25)
	var _close := {} ## #638: par "chave menor|chave maior" -> segundos de vídeo seguidos a menos de CLOSE_M
	var stuck := {} ## #638: os pares que ficaram colados mais que CLOSE_S
	var overlaps := {} ## #653: par -> [quadros a menos de CLOSE_M, menor distância (m), quadro dela, quem são]
	var worst_cluster := 0 ## #638: o maior grupo de corpos encadeados a menos de CLOSE_M num quadro (1 = ninguém colado)
	var wall_frames := 0 ## #598: quadros com o plano perto da câmera dentro de parede, verga ou prédio (`camera_wall_probe.gd`)
	var wall_first := "" ## o primeiro deles (o que tocou, o modo e onde estava a câmera), para o relatório
	var see_frames := 0 ## #641: quadros com peça translúcida de prédio entre a câmera e o corpo seguido
	var loose_frames := 0 ## #641: quadros com janela ou porta mais opaca que a parede em que está (quadro de luz no ar)
	var room_frames := 0 ## #641: quadros com a câmera no cômodo do prédio do mundo em que o corpo seguido está (não é entrada)
	var blinks := 0 ## #641: peças de prédio que sumiram e voltaram (ou o contrário) em menos de BLINK_FRAMES quadros
	var _cut := {} ## #641: as peças recortadas no quadro passado
	var _cut_at := {} ## #641: peça -> o quadro da última troca
	const BLINK_FRAMES := 15 ## meio segundo de vídeo
	var scene := "" ## a cena gravada
	var _fastest := {} ## #627: pessoa -> a maior velocidade desenhada dela na cena (m/s de mundo)
	var clock_back := 0 ## #653: quadros em que o relógio do mundo voltou (mais de 1 ms de mundo)
	var worst_back_s := 0.0 ## #653: a maior volta num quadro, em segundos de mundo

	func _process(delta: float) -> void:
		frames += 1
		var grid := preload("res://Scenes/grid.gd")
		var clock = app.world_view.npcs.clock if app.world_view != null and app.world_view.get("npcs") != null else null
		var world_s := 0.0
		_delta = delta
		if clock != null:
			world_s = clock.rate * delta * 3600.0 # o que o mundo anda num quadro no ritmo; o relógio que salta não alarga a folga do passo
			if _last_tick >= 0.0 and clock.tick - _last_tick > clock.rate * delta + CLOCK_JUMP_S / 3600.0:
				clock_jumps += 1
			if _last_tick >= 0.0 and (_last_tick - clock.tick) * 3600.0 > 0.001:
				clock_back += 1
				worst_back_s = maxf(worst_back_s, (_last_tick - clock.tick) * 3600.0)
			_held = world_s < HELD_RATE * delta or clock.tick < _last_tick
			held_frames += 1 if _held else 0
			_last_tick = clock.tick
			if _first_tick < 0.0:
				_first_tick = clock.tick
		var now := {}
		_note_water()
		if app.world_view != null:
			_follow(app.world_view.npc_nodes, "", now, world_s)
		var stage = app.get("stage")
		if stage != null and stage.get("interior_view") != null:
			_follow(stage.interior_view.occupant_nodes, "casa:", now, world_s) # #627: quem mora na casa em foco (bonecos da casa, não os da rua)
		_last = now
		if app.world_view != null and app.world_view.get("npcs") != null:
			var npcs = app.world_view.npcs
			for pair in npcs.link_pairs:
				if npcs.nodes.has(pair[0]) and npcs.nodes.has(pair[1]):
					longest_link_m = maxf(longest_link_m, (npcs.nodes[pair[0]].position - npcs.nodes[pair[1]].position).length() * grid.cell_meters)
		_crowding(now, delta, grid.cell_meters)
		var cam: Camera3D = app.get_viewport().get_camera_3d()
		if cam != null:
			if _last_cam != Vector3.INF and (cam.global_position - _last_cam).length() * grid.cell_meters > CAMERA_JUMP_M:
				camera_jumps += 1
			_last_cam = cam.global_position
			var touched := WallProbe.camera_hit(app, cam)
			if touched != "":
				wall_frames += 1
				if wall_first == "":
					wall_first = "quadro %d: %s" % [frames, touched]
					print("reel-wall: %s %s" % [scene, wall_first])
					WallProbe.shoot(app, "parede-%s" % scene)
			var through := WallProbe.see_through_hit(app, cam)
			if through != "":
				see_frames += 1
				if see_frames == 1:
					print("reel-wall: %s quadro %d: %s" % [scene, frames, through])
			if WallProbe.loose_mounts(app, cam) > 0:
				loose_frames += 1
			if WallProbe.room_hit(app, cam):
				room_frames += 1
			_blinking(WallProbe.cut_pieces(app))

	func _blinking(cut: Dictionary) -> void:
		for piece in cut.keys() + _cut.keys():
			if cut.has(piece) == _cut.has(piece):
				continue
			if _cut_at.has(piece) and _cut_at[piece] != frames and frames - int(_cut_at[piece]) < BLINK_FRAMES:
				blinks += 1
			_cut_at[piece] = frames
		_cut = cut

	func _follow(nodes: Dictionary, prefix: String, now: Dictionary, world_s: float) -> void:
		for id in nodes:
			var node: Node3D = nodes[id]
			if node == null or not is_instance_valid(node) or not node.is_visible_in_tree():
				continue
			var key := prefix + str(id)
			now[key] = node.global_position
			_seen[key] = true
			if prefix == "": # #637: quem pisa na água desenhada de uma fonte (na rua; dentro de casa não há fonte)
				var grid := preload("res://Scenes/grid.gd")
				var at: Vector2i = grid.to_cell(node.global_position)
				if _springs.has(at) and Vector2(node.global_position.x - (at.x + 0.5) * grid.CELL, node.global_position.z - (at.y + 0.5) * grid.CELL).length() < SPRING_WATER_CELLS * grid.CELL:
					_in_spring[key] = true
			if not _last.has(key):
				continue
			var moved: float = (now[key] - _last[key]).length() * preload("res://Scenes/grid.gd").cell_meters
			worst_m = maxf(worst_m, moved)
			if moved > 0.01:
				_walking[key] = true
				if _held: # #617: dividir pelo tempo de mundo quase zero dava 1 700–2 900 m/s na conversa
					_held_paces.append(moved / _delta)
					_held_walking[key] = true
				elif world_s > 0.0:
					_paces.append(moved / world_s)
					_fastest[key] = maxf(float(_fastest.get(key, 0.0)), moved / world_s)
			if moved > TELEPORT_M + RUN_MPS * world_s: # mais que correr no tempo de mundo de um quadro no ritmo (60×: 2 s de mundo por quadro)
				teleports += 1
				if teleports <= 20: # #637: quem saltou e de onde para onde (célula do motor), para achar a causa no log
					var g := preload("res://Scenes/grid.gd")
					print("reel-teleporte: ", scene, " ", key, " ", g.to_cell(_last[key]), " -> ", g.to_cell(now[key]), " ", snappedf(moved, 0.01), " m q=", frames, " ", _state_of(node), " mundo_quadro_s=", snappedf(world_s, 0.01))

	## #638: quem está a menos de CLOSE_M de outro no chão (balde de CLOSE_M: só os 9 vizinhos), o tempo seguido de cada par e o maior
	## grupo encadeado do quadro. Só a figura desenhada (o que o vídeo mostra), em metros de mundo.
	func _crowding(now: Dictionary, delta: float, cell_m: float) -> void:
		var near := CLOSE_M / cell_m
		var buckets := {}
		for id in now:
			var p: Vector3 = now[id]
			var key := Vector2i(floori(p.x / near), floori(p.z / near))
			if not buckets.has(key):
				buckets[key] = []
			buckets[key].append(id)
		var touching := {}
		var parent := {}
		for id in now:
			var p: Vector3 = now[id]
			var key := Vector2i(floori(p.x / near), floori(p.z / near))
			for dx in [-1, 0, 1]:
				for dz in [-1, 0, 1]:
					for other in buckets.get(key + Vector2i(dx, dz), []):
						if str(other) <= str(id): # a chave é "id" (rua) ou "casa:id" (#627)
							continue
						var q: Vector3 = now[other]
						if absf(p.y - q.y) * cell_m > 1.0 or Vector2(p.x - q.x, p.z - q.z).length() >= near:
							continue
						var pair := "%s|%s" % [id, other]
						touching[pair] = _close.get(pair, 0.0) + delta
						_note_pair(pair, Vector2(p.x - q.x, p.z - q.z).length() * cell_m, str(id), str(other))
						if touching[pair] > CLOSE_S:
							if not stuck.has(pair) and stuck.size() < 20: # #653: quem são e o que cada um fazia, para achar a causa no log
								print("reel-colados: %s %s q=%d %s | %s" % [scene, pair, frames, _who(str(id)), _who(str(other))])
							stuck[pair] = true
						parent[_root(parent, id)] = _root(parent, other)
		_close = touching
		var sizes := {} # raiz -> quantos no grupo (todo corpo encadeado está em `parent`, a raiz também)
		for id in parent.keys():
			var r = _root(parent, id)
			sizes[r] = sizes.get(r, 0) + 1
			worst_cluster = maxi(worst_cluster, sizes[r])
		worst_cluster = maxi(worst_cluster, 1)

	## #653: cada par que ficou a menos de CLOSE_M, ainda que num quadro só: por quantos quadros, a menor distância e o que os dois faziam nela.
	func _note_pair(pair: String, m: float, a: String, b: String) -> void:
		var seen: Array = overlaps.get_or_add(pair, [0, INF, frames, ""])
		seen[0] += 1
		if m < seen[1]:
			seen[1] = m
			seen[2] = frames
			seen[3] = "%s | %s" % [_who(a), _who(b)]

	## #653: o boneco de uma chave da medida ("id" na rua, "casa:id" dentro de casa) e o que ele faz: andando pela rota, à espera, num passo ou parado.
	func _who(key: String) -> String:
		if key.begins_with("casa:"):
			return "casa"
		var node = app.world_view.npc_nodes.get(int(key))
		return "-" if node == null else "%s em %s pose=%s" % [_state_of(node), preload("res://Scenes/grid.gd").to_cell(node.global_position), node.get("_last_effective")]

	static func _state_of(node: Node3D) -> String:
		var walk = node.get("walk")
		if walk != null:
			return "chegou" if walk.done else ("espera" if walk.get("waiting") == true else "rota")
		var t = node.get("_t")
		return "?" if t == null else ("passo %.2f de %.2f s" % [t, node.get("_duration")] if t < 1.0 else "parado")

	static func _root(parent: Dictionary, id) -> Variant:
		if not parent.has(id):
			parent[id] = id
		while parent[id] != id:
			parent[id] = parent[parent[id]]
			id = parent[id]
		return id

	func report() -> String:
		var sorted := _paces.duplicate()
		sorted.sort()
		return ("quadros=%d mundo_s=%.1f pessoas=%d andando=%d saltos_relogio=%d teleportes=%d maior_passo_m=%.2f saltos_camera=%d camera_na_parede=%d vel_mps=%s vel_max_pessoa=%s colados_2s=%d maior_aglomerado=%d" +
			" agua_trechos=%d celulas_fonte=%d pisando_fonte=%d feixe_max_m=%.1f camera_translucido=%d janela_solta=%d camera_no_comodo=%d recorte_pisca=%d relogio_volta=%d volta_max_s=%.2f encostados=%d") % [frames, (_last_tick - _first_tick) * 3600.0 if _first_tick >= 0.0 else 0.0, _seen.size(), _walking.size(),
			clock_jumps, teleports, worst_m, camera_jumps, wall_frames, pace_spread(sorted), fastest(_fastest), stuck.size(), worst_cluster, water_pieces, _springs.size(), _in_spring.size(), longest_link_m, see_frames, loose_frames, room_frames, blinks, clock_back, worst_back_s, overlaps.size()]


	## #617: os quadros com o mundo quase parado, quantos se mexeram neles e a que velocidade na tela (p50/p95/máx).
	func held_report() -> String:
		var sorted := _held_paces.duplicate()
		sorted.sort()
		return "quadros=%d/%d andando=%d vel_video_mps=%s" % [held_frames, frames, _held_walking.size(), pace_spread(sorted)]


	## #637: a água que o motor diz agora (trechos e fontes), refeita só quando a lista de células muda.
	func _note_water() -> void:
		var store = app.store if app.get("store") != null else null
		if store == null or store.rivers.size() == _rivers_size:
			return
		_rivers_size = store.rivers.size()
		var parts: Dictionary = preload("res://Scenes/render/water_renderer.gd").split(store.rivers)
		_springs = parts.springs
		water_pieces = 0
		var seen := {}
		for start: Vector2i in store.rivers:
			if seen.has(start):
				continue
			water_pieces += 1
			var queue: Array = [start]
			seen[start] = true
			while not queue.is_empty():
				var at: Vector2i = queue.pop_back()
				for dy in range(-1, 2):
					for dx in range(-1, 2):
						var next := at + Vector2i(dx, dy)
						if store.rivers.has(next) and not seen.has(next):
							seen[next] = true
							queue.append(next)


	## #627: as 3 pessoas mais rápidas da cena ("id:m/s", "casa:id" para quem está na casa em foco), da maior para a menor; "-" sem ninguém.
	static func fastest(by_person: Dictionary) -> String:
		var keys := by_person.keys()
		if keys.is_empty():
			return "-"
		keys.sort_custom(func(a, b): return float(by_person[a]) > float(by_person[b]))
		var out := PackedStringArray()
		for key in keys.slice(0, 3):
			out.append("%s:%.2f" % [key, float(by_person[key])])
		return ",".join(out)


	## #597: "p50/p95/máx" das velocidades desenhadas (já em ordem), em m/s de mundo; "-" sem ninguém andando.
	static func pace_spread(sorted: PackedFloat32Array) -> String:
		if sorted.is_empty():
			return "-"
		var at := func(q: float) -> float: return sorted[mini(sorted.size() - 1, int(sorted.size() * q))]
		return "%.2f/%.2f/%.2f" % [at.call(0.5), at.call(0.95), sorted[sorted.size() - 1]]


## #598: fora das cenas gravadas (entre o `cut` de uma e o `rec` da outra: entrar e sair de casa, carregar) o jogo segue desenhando; conta
## os quadros com o plano perto da câmera dentro de parede ali também e imprime o trecho (`reel-wall-trecho`) quando a cena seguinte começa.
class Gap extends Node:
	var app: Node
	var after := "" ## a cena que acabou ("" dentro de uma cena e antes da primeira: o carregamento do jogo não conta)
	var frames := 0
	var wall_frames := 0
	var wall_first := ""

	func _process(_delta: float) -> void:
		if after == "": # dentro de uma cena quem conta é o Watch
			return
		frames += 1
		var cam: Camera3D = app.get_viewport().get_camera_3d()
		var touched := WallProbe.camera_hit(app, cam)
		if touched != "":
			wall_frames += 1
			if wall_first == "":
				wall_first = "quadro %d: %s" % [frames, touched]
				WallProbe.shoot(app, "parede-depois-de-%s" % after)

	func close(next: String) -> void:
		if after != "":
			print("reel-wall-trecho: %s->%s quadros=%d camera_na_parede=%d%s" % [after, next, frames, wall_frames, (" primeiro=" + wall_first) if wall_first != "" else ""])
		after = ""
		frames = 0
		wall_frames = 0
		wall_first = ""
