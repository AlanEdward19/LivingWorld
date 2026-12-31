extends RefCounted
## Seleção e dica: o que está sob o cursor, no mundo e dentro do interior. Pessoas, marcadores de evento,
## processos e objetos são pequenos: valem pela distância na tela (pixels); prédio e cidade, pelo raio físico.
## Devolve sempre um "acerto" {kind, id} que o inspetor sabe abrir; nunca fala com o servidor.

const Registry := preload("res://Store/entity_registry.gd")
const Look := preload("res://Scenes/npc_look.gd")
const Grid := preload("res://Scenes/grid.gd")
const Style := preload("res://Scenes/render/street_style.gd")
const Works := preload("res://Store/work_book.gd")
const Wells := preload("res://Store/well_book.gd")

const NEAR_PIXELS := 32.0

var app ## o App (store, world_view, stage, rig, labels, registry)


func _init(p_app) -> void:
	app = p_app


## Ponto da lista `points` (id -> Vector3) mais perto de `screen` em pixels, ou null.
static func nearest(points: Dictionary, camera: Camera3D, screen: Vector2, max_distance: float = NEAR_PIXELS) -> Variant:
	var best = null
	var best_distance := max_distance
	for id in points:
		var point: Vector3 = points[id]
		if camera.is_position_behind(point):
			continue
		var distance := camera.unproject_position(point).distance_to(screen)
		if distance < best_distance:
			best_distance = distance
			best = id
	return best


## NPC visível mais próximo do clique, -1 se nenhum: o raio costuma acertar o telhado ao lado de um NPC pequeno.
func nearest_npc(screen: Vector2, max_distance: float = NEAR_PIXELS) -> int:
	var points := {}
	for id in app.world_view.npc_nodes:
		var actor: Node3D = app.world_view.npc_nodes[id]
		if actor.visible:
			points[id] = actor.global_position + Vector3(0, 0.6, 0)
	var found = nearest(points, app.rig.camera, screen, max_distance)
	return int(found) if found != null else -1


## O que está sob o ponto da tela: {kind, id} ou vazio.
func hit_at(screen: Vector2) -> Dictionary:
	if app.stage.active:
		return _interior_hit(screen)
	var camera: Camera3D = app.rig.camera
	var npc := nearest_npc(screen)
	if npc >= 0:
		return Registry.ref(Registry.PERSON, npc)
	var event = nearest(app.world_view.events.positions, camera, screen)
	if event != null:
		return Registry.ref(Registry.EVENT, int(event))
	var process = nearest(app.world_view.processes.positions, camera, screen, 18.0)
	if process != null:
		return Registry.ref(Registry.PROCESS, int(process))
	var animal = nearest(app.world_view.fauna.positions, camera, screen, 20.0)
	if animal != null:
		return Registry.ref(Registry.ANIMAL, int(animal))
	var group = nearest(app.world_view.fauna.group_positions, camera, screen, 26.0)
	if group != null:
		return Registry.ref(Registry.FAUNA, String(group))
	var thing = nearest(app.world_view.items.positions, camera, screen, 18.0)
	if thing != null:
		var parts := String(thing).split(":")
		return Registry.ref(Registry.LEAVING if parts[0] == "leaving" else Registry.ITEM, int(parts[1]))
	var mine = nearest(app.world_view.mines.mines, camera, screen, 26.0) # #308: vazios no mundo plano
	if mine != null:
		return {"kind": "mine", "id": int(mine)}
	var cave = nearest(app.world_view.mines.caves, camera, screen, 26.0)
	if cave != null:
		return {"kind": "cave", "id": int(cave)}
	var well = nearest(app.world_view.wells.positions, camera, screen, 22.0) # #194: o poço pronto ou a cova dele
	if well != null:
		var named := String(well).split(":")
		return Registry.ref(Registry.WELL if named[0] == "well" else Registry.WORK, int(named[1]))
	var crop = nearest(app.world_view.crops.positions, camera, screen, 22.0)
	if crop != null:
		return Registry.ref(Registry.CROP, int(crop))
	return from_hit(raycast(screen))


## O acerto do raio (colisor + ponto) como entidade: corpo, prédio, cidade ou o chão (rua/lote pela célula).
func from_hit(hit: Dictionary) -> Dictionary:
	if hit.is_empty():
		return {}
	var collider: Object = hit.collider
	if collider.has_meta("npc_id"):
		return Registry.ref(Registry.PERSON, int(collider.get_meta("npc_id")))
	if collider.has_meta("building_id"):
		return Registry.ref(Registry.BUILDING, int(collider.get_meta("building_id")))
	if collider.has_meta("city_id"):
		return Registry.ref(Registry.CITY, String(collider.get_meta("city_id")))
	if collider.has_meta("ground"): # chão: rua da camada `Roads` ou lote de um prédio (AD-177); terreno comum = nada
		return app.world_view.ground.entity_at(Grid.to_cell(hit.position))
	return {}


func _interior_hit(screen: Vector2) -> Dictionary:
	var view = app.stage.interior_view
	var camera: Camera3D = app.stage.camera()
	if camera == null or not camera.is_inside_tree():
		return {}
	var people := {}
	for id in view.occupant_nodes:
		var actor: Node3D = view.occupant_nodes[id]
		if actor.visible:
			people[id] = actor.global_position + Vector3(0, 0.6, 0)
	var person = nearest(people, camera, screen)
	if person != null:
		return Registry.ref(Registry.PERSON, int(person))
	var objects := {}
	var points: Array = view.visible_objects()
	for index in points.size():
		objects[index] = points[index].position
	var object = nearest(objects, camera, screen, 26.0)
	if object != null:
		var ref := Registry.ref(Registry.OBJECT, String(points[int(object)].id))
		var spot: Vector3 = points[int(object)].position
		ref["cell"] = Vector2i(Grid.to_cell(spot)) # #267: a célula do móvel clicado (o motor oferece cada peça na sua célula)
		return ref
	return {}


func raycast(screen: Vector2) -> Dictionary:
	var camera: Camera3D = app.rig.camera
	if not camera.is_inside_tree():
		return {}
	var origin := camera.project_ray_origin(screen)
	var end := origin + camera.project_ray_normal(screen) * 400.0
	var query := PhysicsRayQueryParameters3D.create(origin, end)
	var space := camera.get_world_3d().direct_space_state
	var hit: Dictionary = space.intersect_ray(query)
	for _i in 4: # prédio translúcido não segura o mouse: o raio passa para o que está atrás
		if hit.is_empty() or not hit.collider.has_meta("building_id") or not app.world_view.buildings.passes_mouse(int(hit.collider.get_meta("building_id"))):
			break
		query.exclude = query.exclude + [hit.rid]
		hit = space.intersect_ray(query)
	return hit


## Texto da dica para um acerto (testável sem mouse). Aceita também o formato antigo {npc_id|building_id|city_id}.
func describe(hit: Dictionary) -> String:
	var entity := hit
	if hit.has("npc_id"):
		entity = Registry.ref(Registry.PERSON, int(hit.npc_id))
	elif hit.has("building_id"):
		entity = Registry.ref(Registry.BUILDING, int(hit.building_id))
	elif hit.has("city_id"):
		entity = Registry.ref(Registry.CITY, String(hit.city_id))
	if entity.is_empty():
		return ""
	var store = app.store
	var id = entity.id
	match String(entity.kind):
		"cave":
			return "Boca de gruta · %s\nclique: andar por dentro" % app.world_view.mines.shelter_text(int(id), store.npcs, store.names)
		"mine":
			return app.world_view.mines.describe(int(id)) + "\nclique: ver o corte do chão"
		Registry.PERSON:
			var npc = store.npcs.get(int(id))
			var action := -1 if npc == null else int(npc.action)
			if npc == null and app.stage.active and app.stage.interior_view.occupant_nodes.has(int(id)):
				action = int(app.stage.interior_view.occupant_nodes[int(id)].action)
			var name: String = Registry.unnamed.get(int(id), store.names.get(int(id), "NPC %d" % int(id)))
			var label: String = app.labels.label_for(action) if action >= 0 else ""
			if label != "" and npc != null and npc.get("target", {}).get("kind", "") == "npc":
				label += " com %s" % app.registry.person_name(int(npc.target.id))
			elif label != "" and npc != null and npc.get("target", {}).get("kind", "") == "work": # AD-193: no lote de uma obra
				label += " na obra (%s)" % app.registry.title_of(Registry.ref(Registry.WORK, int(npc.target.id))).trim_prefix("Obra: ")
			var text := name if label == "" else "%s\n%s" % [name, label]
			var hint := Look.hint_of(npc.get("obs", {})) if npc != null else ""
			return text if hint == "" else "%s\n%s" % [text, hint]
		Registry.BUILDING:
			var building = store.buildings.get(int(id))
			var floors: int = building.floors if building != null else 1
			var state: Dictionary = store.building_states.get(int(id), {})
			# #225: o nome que o jogador entende ("Casa dos Morrenow", "Lavoura"), sem "Prédio tipo 2 · Edifício 3"
			var text := "%s · %d andar%s" % [app.registry.building_name(int(id)), floors, "es" if floors > 1 else ""]
			var site: Dictionary = Works.of_building(store, int(id))
			if not site.is_empty(): # AD-193: canteiro — a dica diz que é obra, quanto falta e se parou
				text = "Obra: %s · %d%% feita · %d no lote agora%s" % [Works.what(site), int(round(float(site.progress) * 100.0)),
					site.get("on_site", []).size(), (" · parada (%s)" % String(site.halt)) if String(site.get("halt", "")) != "" else ""]
			if int(state.get("owner_id", -1)) >= 0:
				text += "\npertence a %s" % app.registry.person_name(int(state.owner_id)) # #593: sem supor o gênero de quem é dono
			if not state.get("residents", []).is_empty():
				text += " · %d morador(es)" % state.residents.size()
			return text + _price_lines(building) + _lot_hint(building) + "\nclique: ficha · duplo clique: entrar · de novo no mesmo ponto: o de trás"
		Registry.CITY:
			var city = store.cities.get(String(id))
			if city != null:
				var detail: String = app.world_view.cities.detail_text(city) if app.world_view != null else "" # #225: o detalhe saiu da placa
				return "%s · %d hab.%s\nclique: ficha · duplo clique: entrar" % [city.name if city.name != "" else "Cidade", city.population,
					("\n" + detail) if detail != "" else ""]
		Registry.PROCESS:
			var process = store.processes.get(int(id))
			if process != null:
				return "%s · %d%%" % [app.registry.process_name(process), int(round(float(process.progress) * 100.0))]
		Registry.EVENT:
			return app.registry.event_title(app.registry.events.get(int(id), {})) + "\nclique: ficha do evento"
		Registry.CROP:
			var crop = store.crops.get(int(id))
			if crop != null:
				return "%s · %s\ncolheita esperada %d · clique: ficha" % [app.registry.title_of(entity),
					Registry.STAGE_NAMES.get(String(crop.stage), String(crop.stage)), int(crop.expected)]
		Registry.ANIMAL, Registry.FAUNA, Registry.LEAVING, Registry.ITEM:
			return "%s\nclique: ficha" % app.registry.title_of(entity)
		Registry.WELL:
			var well = store.wells.get(int(id))
			if well != null:
				return "%s · %s\nclique: ficha" % [app.registry.title_of(entity), Wells.summary(well)]
		Registry.WORK: # #194: a cova do poço (a obra com canteiro é dica do prédio)
			var work = store.works.get(int(id))
			if work != null:
				return "%s · %d%% feita%s\nclique: ficha" % [app.registry.title_of(entity), int(round(float(work.progress) * 100.0)),
					(" · parada (%s)" % String(work.halt)) if String(work.halt) != "" else ""]
		Registry.OBJECT:
			return "%s\nclique: ficha do objeto" % app.registry.title_of(entity)
		Registry.STREET:
			var road = store.roads.get(Registry.street_cell(String(id)))
			if road != null:
				var users := int(road.users)
				var work := Style.work_of(road)
				var doing := "\nem obra: %s · %d%%" % [Style.surface_name(int(work.surface)), int(work.progress)] if not work.is_empty() else ""
				if int(road.get("use_band", -1)) >= 0: # AD-176: `users` = passagens do último mês
					return "%s · %d passage%s no último mês%s\nclique: ficha da rua" % [Style.title_of(road), users, "m" if users == 1 else "ns", doing]
				return "%s · %d pessoa%s passa%s por aqui%s\nclique: ficha da rua" % [Style.title_of(road), users,
					"" if users == 1 else "s", "" if users == 1 else "m", doing]
	return ""


## Uma linha curta do lote na dica do prédio (AD-177): quintal, caminho e rua, como o motor disse.
static func _lot_hint(building) -> String:
	var parcel: Dictionary = building.get("lot", {}) if building != null else {}
	if parcel.is_empty():
		return ""
	var parts: Array[String] = ["quintal de %d célula%s" % [parcel.croft.size(), "" if parcel.croft.size() == 1 else "s"]
		if not parcel.croft.is_empty() else "sem quintal"]
	if not parcel.front_path.is_empty():
		parts.append("caminho de %d até a rua" % parcel.front_path.size())
	elif parcel.street != null:
		parts.append("porta na rua")
	var access := Style.access_of(parcel)
	if access not in ["", "street", "path"]:
		parts.append(("⚠ " if access == "none" else "") + "acesso: %s" % Style.access_style(access).name)
	return "\nlote: " + " · ".join(parts)


## Preço do imóvel como o servidor calculou hoje: hospedagem mostra vagas, aluguel e diária.
static func _price_lines(building) -> String:
	if building == null:
		return ""
	var lodging = building.get("lodging")
	if lodging is Dictionary:
		var line := "\nHospedagem · %d/%d vagas · aluguel %d/mês" % [int(lodging.occupied), int(lodging.units), int(lodging.rentPerMonth)]
		if int(lodging.nightlyRate) > 0:
			line += " · diária %d" % int(lodging.nightlyRate)
		return line + ("\nvalor %d" % int(building.value) if int(building.get("value", 0)) > 0 else "")
	if int(building.get("value", 0)) > 0:
		return "\nvalor estimado %d" % int(building.value)
	return ""


## Pontos que não podem ficar escondidos atrás de um prédio: o que está sob o mouse, a pessoa selecionada e o alvo seguido.
## Cada um é [ponto, id do prédio a ignorar] (o próprio prédio em foco não cobre a si mesmo).
func focus_points(hovered: Dictionary) -> Array:
	var points: Array = []
	var entities: Array = [hovered]
	if app.selected_npc >= 0:
		entities.append(Registry.ref(Registry.PERSON, app.selected_npc))
	if app.director.active():
		entities.append(app.director.target)
	for entity in entities:
		if entity.is_empty():
			continue
		match String(entity.kind):
			Registry.PERSON:
				var node = app.world_view.npc_nodes.get(int(entity.id))
				if node != null:
					points.append([node.position + Vector3(0, 0.6 * node.scale.y, 0), -1])
			Registry.BUILDING:
				var center: Vector3 = app.world_view.building_center(int(entity.id))
				if center != Vector3.INF:
					points.append([center + Vector3(0, 0.5, 0), int(entity.id)])
			_:
				var point: Vector3 = app.point_of(entity)
				if point != Vector3.INF:
					points.append([point, -1])
	if app.director.active() and String(app.director.target.get("kind", "")) != Registry.PERSON and app.director.last_point != Vector3.INF:
		points.append([app.director.last_point + Vector3(0, 0.5, 0), -1])
	return points


## Prédio que cobre o que importa fica translúcido enquanto cobrir (só a cidade). #249: com a casa em foco a cidade continua desenhada
## em volta: os vizinhos que ficam entre a câmera e a casa (ou o corpo dentro dela) ficam translúcidos; a própria casa não é um deles.
func update_fade(hovered: Dictionary) -> void:
	if app.store.kind != "City":
		app.world_view.buildings.set_faded({})
		return
	if app.stage.active:
		var neighbors: Dictionary = {}
		if app.rig.mode != app.rig.ISO:
			neighbors = app.rig.seen_ids().duplicate()
		elif app.rig.camera.is_inside_tree():
			var looking: Vector3 = -app.rig.camera.global_transform.basis.z
			neighbors = app.world_view.buildings.occluders([[app.stage.interior_view.center() + Vector3(0, 0.5, 0), app.stage.covered_building]], looking)
		neighbors.erase(-1)
		neighbors.erase(app.stage.covered_building)
		app.world_view.buildings.set_faded(neighbors)
		return
	if app.rig.mode != app.rig.ISO: # AD-197s: encarnado, quem cobre o corpo é a conta do braço de mola (não a das ortográficas, que apagava a dela)
		var seen: Dictionary = app.rig.seen_ids()
		if app.reading != null:
			seen = seen.duplicate()
			seen.merge(app.reading.pushed)
		app.world_view.buildings.set_faded(seen)
		return
	var camera: Camera3D = app.rig.camera
	var view_dir := -camera.global_transform.basis.z if camera.is_inside_tree() else Vector3(-0.5, -0.7, -0.5).normalized()
	var covering: Dictionary = app.world_view.buildings.occluders(focus_points(hovered), view_dir)
	if app.reading != null:
		covering.merge(app.reading.pushed) # Tab/Alt+roda: os da frente da pilha sob o cursor abrem
	app.world_view.buildings.set_faded(covering)


## #641: o que está sob o mouse só abre os prédios da frente por HOVER_FADE_S depois do último movimento. Mouse parado (ou que nunca se mexeu)
## não é interesse: a casa ficava transparente à toa. Pessoa selecionada, alvo seguido e a pilha do Tab não dependem disto.
## #919: prédio sob o mouse nunca abre os vizinhos; quem quer ver o de trás usa Tab ou Alt+roda.
const HOVER_FADE_S := 2.0
var _mouse_at := Vector2.INF
var _mouse_still := INF ## segundos desde o último movimento


func _mouse_moved(mouse: Vector2, delta: float) -> bool:
	if _mouse_at != Vector2.INF and mouse != _mouse_at:
		_mouse_still = 0.0
	else:
		_mouse_still += delta
	_mouse_at = mouse
	return _mouse_still < HOVER_FADE_S


func update_hover(delta: float) -> void:
	if app.stage == null or not app.rig.camera.is_inside_tree():
		card_person = -1
		app.tooltip.visible = false
		sync_card()
		return
	var mouse: Vector2 = app.get_viewport().get_mouse_position()
	if app.reading != null and app.reading.plan_open():
		card_person = -1 # a dica é a da planta, não o cartão de alguém
		app.reading.plan.update_tooltip(mouse)
		sync_card()
		return
	hover_at(mouse, delta)


## A dica do que está sob o ponto `mouse` da tela (o mouse de agora em `update_hover`); `delta` = o tempo desde a leitura anterior.
func hover_at(mouse: Vector2, delta := 0.0) -> void:
	if app.reading != null:
		app.reading.on_hover(mouse)
	var hit: Dictionary = hit_at(mouse)
	var moved := _mouse_moved(mouse, delta)
	update_fade(hit if moved and String(hit.get("kind", "")) != Registry.BUILDING else {}) # #919: passar por uma casa não abre as da frente
	app.hover_text = describe(hit)
	card_person = int(hit.id) if not hit.is_empty() and hit.kind == Registry.PERSON else -1
	app.world_view.hover_npc(card_person if not app.stage.active else -1)
	var hovered: Control = app.get_viewport().gui_get_hovered_control() # #436: mouse sobre qualquer painel: sem dica da cena
	app.tooltip.visible = app.hover_text != "" and not app.list_panel.get_global_rect().has_point(mouse) and hovered == null and not app.hover_held(mouse)
	if app.tooltip.visible:
		app.tooltip_label.text = app.hover_text
		app.tooltip.position = mouse + Vector2(16, 18)
	sync_card()


var card_person := -1 ## #642: a pessoa sob o mouse (a dica dela é o cartão: nome, ação, ofício e humor)
var _card_node: Node3D


## #642 (AD-417): a etiqueta do nome sobre a pessoa e o cartão (a dica do mouse) não aparecem juntos para a mesma pessoa: com o cartão à
## vista, a etiqueta dela some (o cartão já diz o nome e a ação, e mais); o cartão fecha (janela aberta, mouse fora), ela volta. A dica
## chama aqui a cada mudança de visibilidade (`visibility_changed`) e `hover_at` a cada leitura do mouse.
func sync_card() -> void:
	if not is_instance_valid(app) or not app.is_inside_tree(): # o jogo saindo: nada a esconder
		_card_node = null
		return
	var open: bool = card_person >= 0 and app.tooltip != null and app.tooltip.visible and app.director != null
	var node: Node3D = app.director.person_node(card_person) if open else null
	if node == _card_node:
		return
	if is_instance_valid(_card_node) and _card_node.has_method("set_card"):
		_card_node.set_card(false)
	_card_node = node
	if node != null and node.has_method("set_card"):
		node.set_card(true)


var _name_node: Node3D ## a pessoa cujo nome saiu de trás da ficha


## #1225: o nome sobre a pessoa escolhida sai de trás da ficha aberta. Sem ficha de pessoa à vista não há conta nenhuma.
func keep_name_clear() -> void:
	var open: bool = app.inspector != null and app.inspector.npc_panel.is_visible_in_tree()
	var node: Node3D = app.director.person_node(app.selected_npc) if open and app.director != null else null
	if is_instance_valid(_name_node) and _name_node != node:
		_name_node.name_clear_of(Rect2())
	_name_node = node if node != null and node.has_method("name_clear_of") else null
	if _name_node != null:
		_name_node.name_clear_of(app.inspector.get_global_rect().intersection(app.side_panel.get_global_rect()))


## Clique simples abre a ficha; duplo clique entra (prédio ou cidade).
const SAME_SPOT := 6.0 ## px: até aqui é o mesmo ponto
const AGAIN_MS := 500 ## antes disto o segundo clique ainda pode ser o duplo
var _picked_at := Vector2.INF
var _picked_ms := 0


## #1308: o clique repetido no mesmo ponto pega o prédio de trás do que já está na ficha.
func _behind(at: Vector2, double_click: bool) -> void:
	var now := Time.get_ticks_msec()
	if not double_click and at.distance_to(_picked_at) <= SAME_SPOT and now - _picked_ms > AGAIN_MS and app.inspector.is_open():
		app.reading.cycle(at, 1)
	_picked_at = at
	_picked_ms = now


var _centered := {} ## o que o A do controle escolheu por último


## #1308: no controle, o ponto do meio da tela; de novo no mesmo alvo, entra.
func pick_center() -> void:
	var at: Vector2 = app.aim_point()
	var hit: Dictionary = hit_at(at)
	var again: bool = not hit.is_empty() and hit.get("kind") == _centered.get("kind") and str(hit.get("id")) == str(_centered.get("id")) and app.inspector.is_open()
	_centered = hit
	pick(at, again)


func pick(screen_position: Vector2, double_click: bool) -> void:
	_behind(screen_position, double_click)
	var hit: Dictionary = hit_at(screen_position)
	if hit.is_empty():
		app.inspector.close() # #1190: clicar no chão vazio fecha a ficha
		return
	match String(hit.kind):
		"cave":
			app.underground.explore(int(hit.id))
		"mine":
			app.underground.toggle_section(app.world_view.mines.line_of(int(hit.id)))
		Registry.BUILDING:
			if double_click:
				app.enter_building(int(hit.id))
			else:
				app.inspect(hit)
		Registry.CITY:
			if double_click:
				app.enter_scope("City", String(hit.id))
			elif app.store.kind == "World":
				app.inspect(hit)
		_:
			app.inspect(hit)
