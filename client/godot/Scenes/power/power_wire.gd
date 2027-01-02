extends RefCounted
## #692: liga os poderes ao jogo. O bloco `Presentation` do cenário (`GET /extraordinary/presentation`) cria a camada de efeitos, o som e o
## diretor; sem o bloco (404, servidor antigo) nada nasce: nenhum nó, nenhum quadro. O painel do jogador vem com o corpo que porta poder.

const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const PowerSound := preload("res://Scenes/power/power_sound.gd")
const PowerPlay := preload("res://Scenes/power/power_play.gd")
const Indoors := preload("res://Scenes/power/power_indoors.gd")
const Room := preload("res://Scenes/power/power_room.gd")
const ClimbSkin := preload("res://Scenes/power/climb_skin.gd")
const FxKit := preload("res://Scenes/power/fx_kit.gd")
const Grid := preload("res://Scenes/grid.gd")
const Prewarm := preload("res://Scenes/render/prewarm.gd")
const Registry := preload("res://Store/entity_registry.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const ArcaneWire := preload("res://Scenes/power/arcane_wire.gd") ## #1371: os lugares e o trem do mundo mágico

const DEV_CATALOG := "res://tests/fixtures/power_presentation.json" ## só para os passos `fx:` de desenvolvimento
const FlightFeel := preload("res://Scenes/power/flight_feel.gd")
const SenseView := preload("res://Scenes/power/sense_view.gd")
const FormFeel := preload("res://Scenes/power/form_feel.gd")
const HighwayLayer := preload("res://Scenes/render/highway_layer.gd")
const FieldLayer := preload("res://Scenes/render/field_layer.gd")
const StoneLayer := preload("res://Scenes/render/stone_layer.gd")
const PlotLayer := preload("res://Scenes/render/plot_layer.gd")
const RailLayer := preload("res://Scenes/render/rail_layer.gd")
const EmergencyLayer := preload("res://Scenes/render/emergency_layer.gd")
const WeakView := preload("res://Scenes/power/weak_view.gd")
const SpeedFeel := preload("res://Scenes/speed/speed_feel.gd")
const AIM_HELP := 0.14 ## da altura da tela
const AIM_M := 14.0 ## sem ninguém sob a mira, o poder vai para a célula a esta distância à frente


## Pede o bloco e liga o que ele descreve. Nunca trava a entrada: sem resposta o mundo segue sem poderes à vista.
static func load_into(app, mine: int) -> void:
	var response: Dictionary = await app.api.power_presentation()
	if mine != app._starts:
		return
	if app.get_node_or_null("VeilSync") == null: # com lugar escondido, é ele quem pede, dizendo com que corpo se olha
		ArcaneWire.learn(app, response.body if response.ok else null)
	var catalog = Presentation.parse(response.body if response.ok else null)
	for line in catalog.errors:
		push_warning("Presentation: " + line)
	attach(app, catalog)
	HighwayLayer.open(app, response.body if response.ok else null) # #1369: e as rodovias
	EmergencyLayer.open(app) # #1369
	PlotLayer.open(app, response.body if response.ok else null) # #1505: as praças e os terrenos sem prédio
	preload("res://Scenes/render/urban_district.gd").open(app, response.body if response.ok else null) # #1504: a cara de cada bairro
	RailLayer.open(app, response.body if response.ok else null) # #1505: o trem
	StoneLayer.open(app, response.body if response.ok else null) # #1369: os cacos que enfraquecem
	FieldLayer.plant(app, response.body if response.ok else null) # #1369: as plantações do mesmo bloco


## `asked`: o que já se pediu de novo ao servidor e ele também não conhece (#1368); vale enquanto o mundo for o mesmo.
static func attach(app, catalog, asked := {}) -> void:
	detach(app)
	SpeedFeel.looks = catalog.runs
	app.player_hud.powers_changed = func(has: bool) -> void: _player_panel(app, has)
	var asking := {"on": false}
	app.world_view.npcs.powers_heard = func(id: int) -> void:
		_learn(app, id, catalog, asked)
		_heard(app, id, asking)
	if catalog.is_empty(): # nada nasce até alguém sair do chão por poder
		app.world_view.npcs.powers_wanted = func() -> void: _build(app, catalog)
		return
	_build(app, catalog)
	if not FrameCost.unbounded_slices:
		_warm(app)


static func _build(app, catalog) -> void:
	var layer := PowerLayer.new()
	layer.catalog = catalog
	layer.ground_at = app.world_view.ground_at
	layer.eye = func() -> Vector3: return app.rig.camera.global_position
	layer.clock_ms = func() -> float: return app.world_view.npcs.clock.tick * 3600000.0
	layer.shake_cb = func(amount: float) -> void:
		app.rig.shake_enabled = app.settings == null or app.settings.shake
		app.rig.add_shake(amount)
	layer.fov_cb = func(degrees: float) -> void: app.rig.fx_fov = degrees
	layer.bits = func(at: Vector3, out: Vector3, color: Color, size: float) -> void: app.world_view.ground_life.bits(at, out, color, size) # #1320
	layer.calm_of = func() -> bool: return app.settings != null and app.settings.reduce_flash
	layer.daylight = func() -> float: return app.day_cycle.daylight()
	layer.look = func(from: Vector3) -> Variant: return look_point(app, from)
	app.world_view.add_child(layer)
	if not catalog.is_empty():
		var sound := PowerSound.new()
		sound.name = "PowerSound"
		sound.setup(layer)
		layer.add_child(sound)
	var director := PowerDirector.new(layer)
	director.open_side = func() -> bool: return app.rig.ots_side > 0.0 # sobre o ombro direito, quem se vê é a mão direita
	director.thread_of = func(id: int, path: Array, wish: Variant) -> Dictionary: return Room.thread(app.world_view.building_nodes, id, path, wish)
	director.building_at = func(id: int) -> Variant: return app.world_view.building_nodes.get(id)
	director.roof_at = func(at: Vector3) -> float: return ClimbSkin.roof_under(app.world_view.building_nodes, at)
	director.carried = func(id: int, cells: Vector2, until_ms: float) -> void: _carry(app, id, cells, until_ms)
	app.world_view.npcs.powers = director
	var own: Array = [FlightFeel.attach(app, layer), SenseView.attach(app, layer), WeakView.attach(app, layer)] # #1369: o voo e a visão de quem joga
	director.woke = func(on: bool) -> void:
		for one in own:
			one.wake(on)
		app.world_view.npcs.powers_on = on
		app.rig.fx_lifts = on
	app.power_layer = layer
	for id in app.world_view.npc_nodes: # quem já estava na cena
		app.world_view.npcs.apply_observable(id)
	Indoors.attach(app, layer, director)


## #1504: a posição de quem joga vai com o arco, e a câmera com ela; até `until_ms` a pose do motor, ainda no ponto de partida, não o puxa de volta.
static func _carry(app, id: int, cells: Vector2, until_ms: float) -> void:
	var hud = app.player_hud
	if hud == null or id != hud.npc_id or hud.body == null:
		return
	hud.led_until_ms = until_ms
	if until_ms > 0.0:
		hud.body.place(cells)
		hud.fine = cells
		hud.glided.emit(cells)


static func detach(app) -> void:
	Indoors.detach(app)
	SpeedFeel.looks = {}
	if app.world_view.npcs != null:
		app.world_view.npcs.powers_heard = Callable()
		app.world_view.npcs.powers_wanted = Callable()
	if app.world_view.npcs != null and app.world_view.npcs.powers != null:
		app.world_view.npcs.powers.clear()
		app.world_view.npcs.powers = null
	if app.power_layer != null and is_instance_valid(app.power_layer):
		app.power_layer.clear()
		app.power_layer.queue_free()
	app.power_layer = null
	app.rig.fx_fov = 0.0
	app.rig.fx_lifts = false


static func _warm(app) -> void:
	var holder := Prewarm.booth(app.rig.camera, "PowerPrewarm")
	Prewarm._drive(holder, FxKit.prewarm_steps(holder))


static func _player_panel(app, has: bool) -> void:
	var hud = app.player_hud
	if hud.power_play != null and is_instance_valid(hud.power_play):
		if has:
			hud.power_play.wake(true)
			return
		hud.power_play.queue_free()
		app.player_frame.power_panel = null
	hud.power_play = null
	if not has:
		return
	var play := PowerPlay.new()
	play.catalog = func() -> Variant: return app.power_layer.catalog if app.power_layer != null else null
	play.live = func() -> Dictionary: return app.store.npcs.get(hud.npc_id, {}).get("power", {}) if app.store != null else {}
	play.aim = func(power: Dictionary) -> Dictionary: return aim_of(app, power)
	play.sight = func(_power: Dictionary) -> float: return sight_of(app)
	play.clock_changed = app.clock_panel.refresh
	play.calm = func() -> bool: return app.settings != null and app.settings.reduce_flash
	play.setup(hud, app.player_frame)
	play.view.wheel_shown.connect(app.on_power_wheel)
	hud.power_play = play
	hud.add_child(play)
	FormFeel.attach(app, play) # #1370: o relógio no pulso, a batida e o aviso do fim


## #1368: alguém ganhou (ou nasceu com) um poder que este mundo não tinha: a aparência dele chegou ao mundo depois de a tela ler o bloco. Um efeito ou
## uma forma desconhecidos fazem ler de novo, uma vez por nome; quem não tem poder à vista custa uma pergunta ao dicionário.
static func _learn(app, id: int, catalog, asked: Dictionary) -> void:
	if app.store == null:
		return
	var unknown := false
	for who in app.store.npcs.keys() if id < 0 else [id]:
		var power: Variant = app.store.npcs.get(who, {}).get("power")
		if not power is Dictionary or power.is_empty():
			continue
		var wants: Array = power.casts.filter(func(c): return not catalog.effects.has(c.effect)).map(func(c): return c.effect)
		if power.form != "" and not catalog.forms.has(power.form):
			wants.append(power.form)
		var run: String = app.store.npcs[who].get("obs", {}).get("run", "")
		if run != "" and not catalog.runs.has(run):
			wants.append(run)
		for want in wants:
			unknown = unknown or not asked.has(want)
			asked[want] = true
	if not unknown:
		return
	var mine: int = app._starts
	var response: Dictionary = await app.api.power_presentation()
	if mine != app._starts or not response.ok:
		return
	var fresh = Presentation.parse(response.body)
	if asked.keys().any(func(want): return fresh.effects.has(want) or fresh.forms.has(want) or fresh.runs.has(want)):
		attach(app, fresh, asked)


## O observável do corpo conduzido chegou: acorda o painel. Quem ganha (ou perde) poder no meio do jogo não passa pela entrada no corpo, que
## é onde a ficha é lida: aqui ela é lida de novo, uma vez por mudança, e o painel nasce ou some.
static func _heard(app, id: int, asking: Dictionary) -> void:
	var hud = app.player_hud
	if hud == null or not hud.is_active or (id != hud.npc_id and id >= 0) or app.store == null or not app.store.npcs.has(hud.npc_id):
		return
	var has: bool = app.store.npcs[hud.npc_id].has("power")
	var air: Dictionary = app.store.npcs[hud.npc_id].power.get("air", {}) if has else {}
	hud.scale_house(ClimbSkin.house_of(app.world_view.building_nodes, air), air.get("kind", "") == "roof") # #953
	var play = hud.power_play if hud.power_play != null and is_instance_valid(hud.power_play) else null
	if play != null:
		play.wake()
		if has:
			play.set_meta("seen", true) # motor antigo não manda `power`: a falta dele só quer dizer algo depois de ter vindo
	if asking.on or (has if play != null else not has) or (play != null and not play.has_meta("seen")):
		return
	asking.on = true
	app.api.invalidate_npc(hud.npc_id) # a ficha fica guardada até o minuto do mundo virar: a de antes ainda diria o contrário
	await app._load_powers(hud.npc_id)
	asking.on = false


const LOOK_M := 70.0 ## até onde vai o raio que se vê sem o motor dizer o alcance
const EYE_M := 1.2 ## a altura de que o motor mede a inclinação (o peito, `PowerShots.MuzzleM`)


## #1361: o ponto sob a mira visto de `from`: o que a câmera acerta dali para a frente (gente, parede, chão) ou o céu naquela direção, até o
## alcance do poder na mão; parede entre `from` e o ponto segura. Nulo = ninguém conduzido.
static func look_point(app, from: Vector3) -> Variant:
	var hud = app.player_hud
	var camera: Camera3D = app.rig.camera
	if hud == null or not hud.is_active or not camera.is_inside_tree():
		return null
	var at: Vector2 = app.get_viewport().get_visible_rect().size / 2.0 if Input.mouse_mode == Input.MOUSE_MODE_CAPTURED else app.get_viewport().get_mouse_position()
	var origin := camera.project_ray_origin(at)
	var way := camera.project_ray_normal(at)
	var reach := Grid.units(LOOK_M)
	var play = hud.get("power_play")
	if play != null and is_instance_valid(play) and play.grip != "":
		var said := float(play.view.find(play.grip).get("range_m", 0.0))
		reach = Grid.units(said) if said > 0.0 else reach
	var start := origin + way * maxf((from - origin).dot(way), 0.0) # o que está entre a câmera e o corpo não conta
	var point := _first_solid(camera, start, start + way * reach * 20.0) # longe: visto do corpo, o céu tem a inclinação da mira
	var other: int = app.selection.nearest_npc(at)
	if other >= 0 and other != hud.npc_id:
		var along: float = (app.world_view.npc_nodes[other].global_position + Vector3(0, 0.6, 0) - origin).dot(way)
		if along > 0.0 and origin.distance_to(point) > along:
			point = origin + way * along
	var line := point - from
	return _first_solid(camera, from, from + line.limit_length(reach))


static func _first_solid(camera: Camera3D, from: Vector3, to: Vector3) -> Vector3:
	var hit := camera.get_world_3d().direct_space_state.intersect_ray(PhysicsRayQueryParameters3D.create(from, to))
	return hit.get("position", to)


## O feixe pede a célula à frente e quanto a mira sobe: o motor segue essa inclinação, e para o céu não acerta ninguém no chão.
static func pitched(body: Vector3, muzzle: Vector3, point: Vector3, reach: float) -> Dictionary:
	var line := point - muzzle
	var flat := Vector2(line.x, line.z).length()
	var pitch := rad_to_deg(atan2(line.y, flat))
	var way := Vector3(line.x, 0, line.z).normalized() if flat > 0.01 else Vector3.FORWARD
	var far := clampf(reach * cos(deg_to_rad(pitch)), Grid.units(3.0), Grid.units(30.0)) # longe: o centro da célula desvia pouco o rumo
	return {"cell": cell_toward(body, body + way * far, reach), "pitch": pitch}


## O que o poder mira agora: a pessoa ou o chão sob a mira, sempre dentro do alcance que o motor diz (`power.range_m`).
static func aim_of(app, power: Dictionary = {}) -> Dictionary:
	var hud = app.player_hud
	var body = app.world_view.npc_nodes.get(hud.npc_id)
	if body == null:
		return {}
	var at: Vector2 = app.get_viewport().get_visible_rect().size / 2.0 if Input.mouse_mode == Input.MOUSE_MODE_CAPTURED else app.get_viewport().get_mouse_position()
	var hit: Dictionary = app.selection.hit_at(at)
	var look: Vector2 = hud.heading.call()
	if not hit.is_empty() and String(hit.kind) == Registry.PERSON and int(hit.id) != hud.npc_id:
		var other = Indoors.body_of(app, int(hit.id))
		return aim_at(body.position, look, power, int(hit.id), other.position if other != null else null)
	if hud.run_mps > SpeedFeel.FAST_MPS and hud.world_scale >= 1.0: # #1163 (ADR-0089): corre muito e o mundo não desacelera
		var closest := near_aim(app.rig.camera, at, app.world_view.npc_nodes, hud.npc_id)
		if closest >= 0:
			return aim_at(body.position, look, power, closest, app.world_view.npc_nodes[closest].position)
	if power.get("aims_pitch", false):
		var muzzle: Vector3 = body.position + Vector3(0, Grid.units(EYE_M) + (body.power.lift * body.scale.y if body.power != null else 0.0), 0)
		var seen: Variant = look_point(app, muzzle)
		if seen != null:
			var said := float(power.get("range_m", 0.0))
			return pitched(body.position, muzzle, seen, Grid.units(said if said > 0.0 else LOOK_M))
	var ground: Dictionary = {} if app.stage != null and app.stage.active else app.selection.raycast(at)
	return aim_at(body.position, look, power, -1, ground.get("position"))


## #1452: a quantos metros está o que se aponta (a pessoa ou o chão); -1 = o céu, ou nada que a mira alcance.
static func sight_of(app) -> float:
	var body = app.world_view.npc_nodes.get(app.player_hud.npc_id)
	if body == null:
		return -1.0
	var at: Vector2 = app.aim_point()
	var hit: Dictionary = app.selection.hit_at(at)
	if not hit.is_empty() and String(hit.kind) == Registry.PERSON:
		var other = Indoors.body_of(app, int(hit.id))
		return _flat(body.position, other.position) / Grid.units(1.0) if other != null and other != body else -1.0
	var ground: Dictionary = {} if app.stage != null and app.stage.active else app.selection.raycast(at)
	return _flat(body.position, ground.position) / Grid.units(1.0) if ground.has("position") else -1.0


## A pessoa à vista mais perto da mira, até AIM_HELP da altura da tela; -1 = nenhuma.
static func near_aim(camera: Camera3D, at: Vector2, nodes: Dictionary, me: int) -> int:
	var best := -1
	var far: float = camera.get_viewport().get_visible_rect().size.y * AIM_HELP
	for id in nodes:
		var node = nodes[id]
		if id == me or not is_instance_valid(node) or not node.is_visible_in_tree() or camera.is_position_behind(node.global_position):
			continue
		var apart := camera.unproject_position(node.global_position + Vector3(0, 0.6, 0)).distance_to(at)
		if apart < far:
			far = apart
			best = int(id)
	return best


## `point`: onde está a pessoa `npc` (ou o ponto do chão, sem ela) sob a mira; nulo = nada ali. O motor diz em que o poder mira (`aim`: npc,
## cell, any ou nada), até onde (`range_m`) e se sai sem alvo (`needs_target`). Longe demais, o que se lança vai na mesma direção até onde
## alcança e o que pode sair sem alvo (a explosão) sai em volta de quem usa. Motor que não diz ("?"): a pessoa ou a célula a AIM_M à frente.
static func aim_at(body: Vector3, look: Vector2, power: Dictionary, npc: int, point: Variant) -> Dictionary:
	var aims: String = power.get("aim", "?")
	if aims == "":
		return {}
	var said: float = power.get("range_m", 0.0)
	var reach := Grid.units(said) if said > 0.0 else INF
	var near: bool = point != null and _flat(body, point) <= reach
	if npc >= 0 and aims != "cell" and (near or reach == INF):
		return {"npc": npc}
	if aims == "npc":
		return {}
	if near:
		return {"cell": cell_toward(body, point, reach)}
	if not power.get("needs_target", true):
		return {}
	var way: Vector3 = (point - body) * Vector3(1, 0, 1) if point != null else Vector3.ZERO
	if way.length() < 0.01:
		way = Vector3(look.x, 0, look.y)
	return {"cell": cell_toward(body, body + way.normalized() * minf(reach, Grid.units(AIM_M) if reach == INF else reach), reach)}


static func _flat(a: Vector3, b: Vector3) -> float:
	return Vector2(a.x - b.x, a.z - b.z).length()


## A célula de `to`, recuada até o centro dela (é ele que o motor mede) caber em `reach`.
static func cell_toward(from: Vector3, to: Vector3, reach: float) -> Vector2i:
	var steps := maxi(1, ceili(_flat(from, to) * 4.0))
	for i in range(steps, 0, -1):
		var cell := Grid.to_cell(from.lerp(to, float(i) / steps))
		if _flat(from, Grid.to_world(cell)) <= reach:
			return cell
	return Grid.to_cell(from)


## Passo de desenvolvimento `fx:<id>[,s]`: toca o efeito do catálogo (ou veste a forma daquele id) no corpo conduzido, ou na pessoa mais
## perto do alvo da câmera, com o gesto dele. Sem o bloco no servidor usa o de exemplo. Devolve o que tocou (o passo imprime); o que não
## apareceria (ninguém à vista, camada cheia) é erro, para o roteiro não gravar uma cena vazia.
static func dev_play(app, id: String) -> String:
	if app.power_layer == null:
		attach(app, Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(DEV_CATALOG))))
	var catalog = app.power_layer.catalog
	if not catalog.effects.has(id) and not catalog.forms.has(id):
		return _failed("fx:%s não existe; há: %s" % [id, ", ".join(catalog.effects.keys() + catalog.forms.keys())])
	var actor: Node3D = nearest(app, app.player_hud.npc_id if app.player_hud.is_active else -1)
	if actor == null:
		return _failed("fx:%s não tocou: nenhum corpo à vista" % id)
	var ahead := actor.position + Vector3(sin(actor.rotation.y), 0, cos(actor.rotation.y)) * Grid.units(9.0)
	if catalog.forms.has(id):
		var kinds: Array = catalog.effects.values().filter(func(e: Dictionary) -> bool: return e.kind == "transform")
		app.world_view.npcs.powers.observe(-2, actor, {"manifested": true, "form": id, "charge": 0.0, "energy": 1.0, "energy_max": 1.0, "air": {},
			"casts": [{"effect": kinds[0].id, "start": Time.get_ticks_msec(), "duration": 0.0, "target": -1, "has_cell": false, "cell": Vector2i.ZERO}] if not kinds.is_empty() else []}, 0.0)
	else:
		var effect: Dictionary = catalog.effects[id]
		var spec := {"actor": actor, "to": ahead + Vector3(0, 0.0 if effect.kind in ["ground", "portal"] else 0.6, 0)}
		if effect.kind == "tether":
			spec.merge(_dev_hook(app, actor), true)
		app.world_view.npcs.powers.gesture(actor, effect.kind, effect.durationMs / 1000.0 if effect.kind == "beam" else 0.0)
		if app.power_layer.play(id, spec) == 0:
			return _failed("fx:%s não tocou: a camada está cheia" % id)
	return "%s em %s" % [id, actor.name]


static func _failed(why: String) -> String:
	push_error(why)
	return "ERRO: " + why


## Onde o fio de um `fx:` prende: a parede do prédio mais perto com linha livre até a mão. Vazio = nenhum por perto.
static func _dev_hook(app, actor: Node3D) -> Dictionary:
	var near := {}
	for id in app.world_view.building_nodes:
		var shell: AABB = app.world_view.building_nodes[id].get_meta("shell", AABB())
		if shell.size.y > 0.0:
			near[id] = shell.get_center().distance_to(actor.position)
	var ids := near.keys()
	ids.sort_custom(func(a, b) -> bool: return near[a] < near[b])
	for id in ids.slice(0, 4):
		var hand := actor.position + Vector3(0, 0.8 * actor.scale.y, 0)
		var found := Room.thread(app.world_view.building_nodes, id, [hand])
		if found.get("at") != null and not Room.blocked(hand, found.at, found.solids):
			return {"to": found.at, "normal": found.normal, "room": found.room}
	return {}


const READY_S := 6.0 ## s que os passos do jogo esperam o painel nascer ou a forma chegar ao corpo
static var wait_s := READY_S ## os testes encurtam


## Passo `power:<id>`: o corpo conduzido usa o poder pelo caminho do jogo (o mesmo da tecla). Não aconteceu = erro, com o porquê.
static func game_use(app, id: String) -> String:
	var play = await _game_play(app)
	if play == null:
		return _failed("power:%s não foi usado: o corpo conduzido não porta poder" % id)
	if play.view.find(id).is_empty():
		return _failed("power:%s não existe neste corpo; há: %s" % [id, ", ".join(play.view.powers.map(func(p: Dictionary) -> String: return p.id))])
	await play._turn()
	var why: String = await play.use(id)
	return "%s usado" % play.view.find(id).get("name", id) if why == "" else _failed("power:%s não foi usado: %s" % [id, why])


## Passo `form:<id>` (vazio = o corpo de sempre): troca pelo jogo e espera o motor mostrar a forma no corpo.
static func game_form(app, id: String) -> String:
	var play = await _game_play(app)
	if play == null:
		return _failed("form:%s não trocou: o corpo conduzido não porta poder" % id)
	if id != "" and not play.view.forms.any(func(f: Dictionary) -> bool: return f.id == id):
		return _failed("form:%s não existe neste corpo; há: %s" % [id, ", ".join(play.view.forms.map(func(f: Dictionary) -> String: return f.id).filter(func(f: String) -> bool: return f != ""))])
	await play._turn()
	var why: String = await play.change_form(id)
	if why != "":
		return _failed("form:%s não trocou: %s" % [id, why])
	if not await _until(app, func() -> bool: return String(play.live.call().get("form", "")) == id):
		return _failed("form:%s não trocou: o motor aceitou e a forma não chegou ao corpo em %d s" % [id, int(READY_S)])
	return "forma %s" % (id if id != "" else "de sempre")


## O painel de poderes com a lista do motor já lida, ou nulo se o corpo não porta poder.
static func _game_play(app) -> Variant:
	if not await _until(app, func() -> bool: return app.player_hud.power_play != null and is_instance_valid(app.player_hud.power_play)):
		return null
	var play = app.player_hud.power_play
	if play.view.body.is_empty():
		await play.refresh()
	return play


static func _until(app, done: Callable) -> bool:
	var limit := Time.get_ticks_msec() + int(wait_s * 1000.0)
	while not done.call():
		if Time.get_ticks_msec() > limit:
			return false
		await app.get_tree().process_frame
	return true


## O corpo está desenhado e dentro do quadro da câmera (quem está dentro de casa não está).
static func in_sight(app, node: Node3D) -> bool:
	return node.is_visible_in_tree() and app.rig.camera.is_position_in_frustum(node.global_position + Vector3(0, 0.6 * node.scale.y, 0))


static func nearest(app, own: int) -> Node3D:
	if own >= 0 and app.world_view.npc_nodes.get(own) != null:
		return app.world_view.npc_nodes[own]
	var best: Node3D = null
	for node in app.world_view.npc_nodes.values():
		if in_sight(app, node) and (best == null or node.position.distance_squared_to(app.rig.target) < best.position.distance_squared_to(app.rig.target)):
			best = node
	return best


## O cômodo da casa aberta em que a câmera mira (o mais perto dela), ou nada na rua.
static func _stress_room(app) -> AABB:
	var best := AABB()
	if app.stage == null or not app.stage.active:
		return best
	var gap := INF
	for box: AABB in app.stage.interior_view.room_boxes():
		var off: Vector3 = app.rig.target - app.rig.target.clamp(box.position, box.end)
		if off.length_squared() < gap:
			gap = off.length_squared()
			best = box
	return best


## Passo `fxstress:<n>`: mantém n efeitos vivos em volta do alvo da câmera (em laço) até `fxstress:0`.
static func dev_stress(app, count: int) -> String:
	if app.power_layer == null:
		attach(app, Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(DEV_CATALOG))))
	app.power_layer.clear()
	var ids: Array = app.power_layer.catalog.effects.keys().filter(func(id: String) -> bool: return not app.power_layer.catalog.effects[id].kind in ["eyes", "sky"])
	var room := _stress_room(app)
	for i in count:
		var way := Vector3.FORWARD.rotated(Vector3.UP, i * 2.39996)
		var at: Vector3 = app.rig.target + way * sqrt(i + 1.0) * 1.1
		at.y = app.power_layer.height_under(at) + 0.6
		var to := at + Vector3(3, 0, 1)
		if room.size != Vector3.ZERO: # com a casa aberta, todos no cômodo que se vê, virados para o meio dele
			to = Vector3(room.get_center().x, room.position.y + 0.6, room.get_center().z)
			at = to + way * sqrt((i + 0.5) / count) * (room.size * 0.5 - Vector3(0.5, 0, 0.5))
		app.power_layer.play(ids[i % ids.size()], {"from": at, "to": to, "loop": true})
	return "%d efeitos vivos, %d desenhos (orçamento %d), %d nós criados" % [app.power_layer.active(), app.power_layer.draws(), PowerLayer.MAX_DRAWS, app.power_layer.nodes_made()]
