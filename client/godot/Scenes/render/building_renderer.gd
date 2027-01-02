extends Node3D
## Prédios da cidade (paredes, telhado, janelas, porta, poste, chaminé). Um nó por prédio; delta de prédio novo ou
## movido redesenha só aquele (sem recarregar a cidade). Lê a WorldStore; nunca fala com o servidor.

const Grid := preload("res://Scenes/grid.gd")
const Cost := preload("res://Contract/frame_cost.gd")
const Palette := preload("res://Scenes/render/palette.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const WallPanels := preload("res://Scenes/wall_panels.gd")
const Dress := preload("res://Scenes/render/building_dress.gd")
const Works := preload("res://Store/work_book.gd")
const Site := preload("res://Scenes/render/work_site.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")
const Batches := preload("res://Scenes/render/building_batches.gd")
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const NightMarks := preload("res://Scenes/render/night_marks.gd")
const Damage := preload("res://Scenes/power/structure_damage.gd")
const LampGlow := preload("res://Scenes/render/lamp_glow.gd")
const Forms := preload("res://Scenes/render/house_forms.gd")
const Arcane := preload("res://Scenes/render/arcane_look.gd") ## #1371: castelo, loja torta, cofre... do mundo mágico
const Reach := preload("res://Scenes/render/view_reach.gd") ## #1616
const PartyWalls := preload("res://Scenes/render/party_walls.gd")
const Tower := preload("res://Scenes/render/tower_front.gd") ## #1369
const Urban := preload("res://Scenes/render/urban_front.gd") ## #1369
const Country := preload("res://Scenes/render/country_front.gd")
const SurfaceTextures := preload("res://Scenes/render/surface_textures.gd")

const MATERIAL_WALL_STONE := 0
const MATERIAL_WALL_WOOD := 1
const MATERIAL_DOOR := 2
const PANE_FLUSH := 0.0005 ## #965: quanto o vidro da divisa passa da linha: quase nada, a parede é que recua (`Forms.SETBACK`)
const PLACEHOLDER_FOOTPRINT := [Vector2i(0, 0), Vector2i(1, 0), Vector2i(0, 1), Vector2i(1, 1)]

var nodes: Dictionary = {} ## id -> Node3D
## #1616: o modelo completo do prédio entrou na tela (`building_shown`) ou saiu dela (`building_hidden`): quem guarda o lugar dele com a versão
## simples (#1600) troca por estes dois. Redesenhar não avisa; a casa aberta, que o interior substitui, também não.
signal building_shown(id: int)
signal building_hidden(id: int)
signal broke(node: Node3D, info: Dictionary, steps: int) ## #1320: o motor feriu mais o prédio já desenhado (os blocos que caem)
var revision := 0 ## #641: muda a cada prédio desenhado, redesenhado ou removido (quem guarda a lista dos prédios perto sabe quando refazê-la)
var dressed: Dictionary = {} ## id -> assinatura do estado desenhado (estilo, placa, fechado): só redesenha se mudar
var work_of: Callable = func(_id: int) -> Dictionary: return {} ## AD-193: obra do canteiro (o world_view liga à store)
var posts := LampPosts.new() ## #636: os postes de lampião desenhados, por célula (o corpo do jogador e o dos moradores não os atravessam)


## #249: aplica a diferença: o prédio que continua igual (mesma planta e mesmo estado desenhado) fica na mesma instância. O que falta
## desenhar entra por fatias de ~`SLICE_MS` por quadro, do mais perto de `center` para o mais longe: trocar de escopo não custa um quadro
## de centenas de ms numa cidade grande (a cidade aparece em poucos quadros, o que importa primeiro).
const SLICE_MS := 8.0
var _pending: Array = []
var _store
var glow := LampGlow.new() ## #540: a luz dos lampiões na rua
var batches: Node3D ## #527: os prédios opacos desenhados por quadrado (building_batches.gd)


func _init() -> void:
	batches = Batches.new()
	batches.name = "Batches"
	batches.window_material = window_material
	batches.dark_window_material = dark_window_material
	batches.lamp_material = lamp_material
	batches.smoke_factory = _smoke_at
	add_child(batches)
	glow.posts = posts
	add_child(glow)


## #1369: as ruas de quem este desenhista desenha; sem cidade (prévia, cena solta), nenhuma: não as da última cidade aberta.
func _use_roads() -> void:
	Urban.roads = _store.roads if _store != null and (_store.kind == "City" or not _store.near_buildings.is_empty()) else {}


func rebuild(store, center: Vector3 = Vector3.INF) -> void:
	_store = store
	_use_roads()
	var all: Dictionary = store.seen_buildings()
	Country.learn(store.buildings if not store.buildings.is_empty() else all)
	Country.learn_each(all, store.city_of)
	_pending.clear()
	_unplotted.clear()
	_gone.clear()
	_recheck.clear()
	_leaving.clear()
	if center != Vector3.INF:
		focus = Vector2(center.x, center.z)
	glow.in_city = store.kind == "City" or not all.is_empty()
	if all.is_empty() and store.kind != "City":
		for id in _floors.keys():
			_drop_floor(id)
		for id: int in nodes: # #536: a cidade inteira (600 prédios na metrópole) some aos poucos, não num quadro só (200 ms)
			var node = nodes[id]
			if is_instance_valid(node) and node.is_inside_tree():
				_hiding.append([id, node])
			else:
				if is_instance_valid(node):
					node.free()
				building_hidden.emit(id)
		nodes.clear()
		_piece_cache.clear()
		revision += 1
		_info_signature.clear()
		_drawn_info.clear()
		batches.clear()
		posts.clear() # #540: a luz e o esbarrão dos postes desta cidade não ficam para a próxima
		for known: Variant in [_plotted, _lots, _beside, _stale, _unplotted, _stands, _blind]: # #845
			known.clear()
		return
	for id in nodes:
		if not all.has(id):
			_gone.append(id)
	if Cost.unbounded_slices:
		for id in _gone:
			remove(id)
		_gone.clear()
		_pending.clear() # #845: os vizinhos de quem saiu entram pela varredura, com os outros
	for id in all: # a planta que já se conhece não muda nada
		if not store.plan_hash.has(id) or _plotted.get(id) != store.plan_hash[id]:
			_unplotted.append(id)
	_sift(all, true)
	if Cost.unbounded_slices:
		_recheck_step(0.0)
		step(SLICE_MS * 1.5)
	# #536: no jogo, a fila começa no `_process` deste mesmo quadro (com a fatia dele): antes eram duas fatias no quadro da troca de vista


# --- #1616: a cidade em volta de quem anda ------------------------------------------------------------------------------------

var focus := Vector2.INF ## onde está quem olha (células)
var heading := Vector2.ZERO ## para onde vai, de 0 (parado) a 1 (a rua passa depressa)
var speed := 0.0 ## células por segundo de tela
var _sifted_at := Vector2.INF ## onde e com que rumo foi a última triagem
var _sifted_way := Vector2.ZERO
var _sifted_level := -1
var _sift_s := 0.0
var near_on := true ## os de perto que não são da cidade em foco também se desenham (na vista de cima, não: lá se vê uma cidade por vez)
var _near_was := true
var _plotted: Dictionary = {} ## id -> hash da planta já posta em `_lots`
var _gone: Array = [] ## já fora do retrato: saem aos poucos
var _recheck: Array = [] ## de pé, à espera de se ver se o retrato novo os mudou
const RECHECK_MS := 3.0
var _leaving: Array = [] ## ainda no retrato, mas longe demais
const SIFT_S := 0.25 ## de quanto em quanto tempo a fila se refaz, com quem anda
const SIFT_CELLS := 3.0 ## e só se andou isto, ou virou
const LEAVE_MS := 2.0 ## por quadro, para tirar o que ficou para trás
const CLOSE_CELLS := 60.0 ## daqui para dentro a casa que falta tem a fatia inteira do quadro; além, a menor
const FAR_MS := 4.0


var rushed := false ## atrás da cortina da entrada: ninguém anda, e a rua em volta precisa ficar pronta logo
const RUSH_MS := 40.0


## Ainda falta casa a até `cells` de quem olha? (a cortina da entrada espera)
func missing_around(cells: float) -> bool:
	if _store == null or focus == Vector2.INF:
		return false
	return _pending.any(func(id: Variant) -> bool: return not nodes.has(id) and _store.plan_middle.get(id, Vector2.INF).distance_to(focus) < cells)


## O app diz a cada quadro onde está quem olha e a que velocidade a rua passa.
func look_from(at: Vector2, way: Vector2, delta: float) -> void:
	focus = at
	speed = way.length()
	heading = way / maxf(speed, 4.0)
	_sift_s += delta
	if _store == null or _sift_s < SIFT_S or Cost.unbounded_slices:
		return
	if _sifted_level == Reach.level and _near_was == near_on and _sifted_at.distance_to(at) < SIFT_CELLS and _sifted_way.distance_to(heading) < 0.3:
		return
	_sift(_store.seen_buildings())


func _middle_of(id: Variant, info: Dictionary) -> Vector2:
	if not _store.plan_middle.has(id):
		_store.plan_middle[id] = _store.middle_of(info)
	return _store.plan_middle[id]


func _in_reach(id: Variant, info: Dictionary) -> bool:
	var own: bool = _store.buildings.has(id)
	return focus == Vector2.INF or (own or near_on) and _middle_of(id, info).distance_to(focus) <= Reach.cells(own, speed)


## Quem entra na fila e em que ordem, e quem sai por estar longe. A cidade em foco tem o alcance dela; a vizinha, o dela (`view_reach.gd`).
func _sift(all: Dictionary, fresh := false) -> void:
	var started := Time.get_ticks_usec()
	_sift_s = 0.0
	_sifted_at = focus
	_sifted_way = heading
	_sifted_level = Reach.level
	var queue: Array = []
	var asked := {} # o que um delta mudou e ainda espera a vez
	for id in _pending:
		asked[id] = true
	_leaving.clear()
	_near_was = near_on
	var own := Reach.cells(true, speed)
	var near := Reach.cells(false, speed) if near_on else -1.0
	var ranks: Array = []
	for id in all:
		var away := _middle_of(id, all[id]) - focus if focus != Vector2.INF else Vector2.ZERO
		var reach := own if _store.buildings.has(id) else near
		ranks.append([Reach.turn_of(away, heading), id, away.length() <= reach, away.length() <= reach * Reach.SLACK])
	ranks.sort()
	var most := Reach.most(_store.buildings.size()) if near_on and not _store.near_buildings.is_empty() else INF
	var placed := 0
	for one: Array in ranks:
		var id: int = one[1]
		var up := nodes.has(id)
		if one[2] or up and one[3]:
			placed += 1
		if up and (not one[3] or placed > most * 1.1):
			_leaving.push_front([one[0], id])
		elif up and not asked.has(id) and not _stale.has(id):
			if fresh:
				_recheck.append(id)
		elif up or one[2] and placed <= most:
			queue.append(one)
	_pending = queue.map(func(one: Array) -> Variant: return one[1])
	Cost.add("building_sift", started)


## A casa de pé que veio no retrato novo: se mudou, entra na fila; senão só a luz, a fumaça e a ferida. Aos poucos: a cidade toda custava um quadro.
func _recheck_step(budget_ms: float) -> void:
	var started := Time.get_ticks_usec()
	while not _recheck.is_empty():
		var id: Variant = _recheck.pop_back()
		var info: Dictionary = _store.plan_of(id)
		if nodes.has(id) and not info.is_empty():
			if _needs_drawing(_store, id, info):
				if not _pending.has(id):
					_pending.append(id)
			else:
				var state: Dictionary = _store.building_states.get(id, {})
				set_lit(int(id), bool(state.get("lit", false)))
				set_heated(int(id), bool(state.get("heated", true)))
				_hurt(int(id), info)
		if not Cost.unbounded_slices and (Time.get_ticks_usec() - started) / 1000.0 >= budget_ms:
			break


## Tira aos poucos quem saiu do retrato e quem ficou longe, do mais longe.
func _leave_step() -> void:
	var started := Time.get_ticks_usec()
	while not _gone.is_empty() or not _leaving.is_empty():
		var id: int = _gone.pop_back() if not _gone.is_empty() else _leaving.pop_front()[1]
		if not _store.plan_of(id).is_empty() and nodes.has(id): # a planta fica: o vizinho continua sabendo dele
			_erase(id)
			_drop_floor(id)
			building_hidden.emit(id)
		else:
			remove(id)
		if (Time.get_ticks_usec() - started) / 1000.0 >= LEAVE_MS:
			break


## As paredes perto de `center` (células) do prédio que se conhece e ainda não está de pé: barram o corpo como barrarão depois. [[Rect2, altura]].
func walls_to_come(center: Vector2, reach: float) -> Array:
	var out: Array = []
	if _pending.is_empty() and _unplotted.is_empty() or _store == null:
		return out
	var seen := {}
	var base := Vector2i(center.floor())
	var far := ceili(reach)
	var all: Dictionary = _store.seen_buildings() if not _unplotted.is_empty() else {} # as plantas ainda entram: procura em todas
	for id in all:
		if not nodes.has(id) and _middle_of(id, all[id]).distance_to(center) < reach + 24.0:
			seen[id] = true
	for x in range(-far, far + 1):
		for y in range(-far, far + 1):
			var id: int = _lots.owner_of(base + Vector2i(x, y))
			if id >= 0 and not nodes.has(id):
				seen[id] = true
	for id in seen:
		var info: Dictionary = _store.plan_of(id)
		if info.is_empty() or not info.get("work", {}).is_empty():
			continue
		var cells := {}
		for entry in info.footprint:
			cells[info.cell + entry.cell] = entry.material
		for panel in WallPanels.panels(info.get("walls", []), cells, info.cell):
			var rect: Rect2 = panel.rect
			if rect.grow(reach).has_point(center):
				out.append([rect, int(info.floors) * Grid.floor_height()])
	return out


## #1504: a cara dos bairros chegou depois dos prédios: todos entram outra vez na fila, do mais perto.
func repaint(store) -> void:
	if store == null or nodes.is_empty():
		return
	for id in nodes:
		_stale[id] = true
	rebuild(store, get_viewport().get_camera_3d().global_position if is_inside_tree() and get_viewport().get_camera_3d() != null else Vector3.INF)


## #308: o chão mudou de altura (um lote novo foi nivelado): só o prédio que ficou fora do patamar dele é redesenhado.
func settle(store) -> void:
	for id in nodes.keys():
		var info: Dictionary = store.plan_of(id)
		if info.is_empty() or info.footprint.is_empty():
			continue
		if absf(float(nodes[id].get_meta("level", 0.0)) - PartyWalls.level_of(info)) > 0.01:
			upsert(info, store.building_states.get(id, {}))


func _needs_drawing(store, id: Variant, info: Dictionary) -> bool:
	var state: Dictionary = store.building_states.get(id, {})
	return _stale.has(id) or not (nodes.has(id) and (is_same(_drawn_info.get(id), info) or _info_signature.get(id, -1) == (store.plan_hash[id] if store.plan_hash.has(id) else info.hash())) \
		and String(dressed.get(id, "")) == signature(state, work_of.call(int(id))))


signal veiled(id: int) ## #1338: a translucidez ou o recorte deste prédio mudou (o fogo e a fuligem dele acompanham)
signal all_drawn() ## #695: a fila esvaziou: a placa de quem nasceu por fatia já pode entrar


## Desenha da fila até `budget_ms`; o resto fica para os próximos quadros.
func step(budget_ms: float = SLICE_MS) -> void:
	if (_pending.is_empty() and _unplotted.is_empty()) or _store == null:
		return
	var started := Time.get_ticks_usec()
	budget_ms = RUSH_MS if rushed else Cost.slice_ms(budget_ms) # #561: com o que as outras fatias já gastaram no quadro
	while not _unplotted.is_empty(): # #845: as plantas antes: a casa já nasce sabendo dos vizinhos (não se desenha duas vezes)
		var id = _unplotted.pop_back()
		var plan: Dictionary = _store.plan_of(id)
		if not plan.is_empty():
			_restage(_lots.put(int(id), plan))
			_plotted[id] = _store.plan_hash.get(id)
		if not Cost.unbounded_slices and (Time.get_ticks_usec() - started) / 1000.0 >= budget_ms:
			return
	if speed > 2.0 and not rushed and not _pending.is_empty() and focus != Vector2.INF and _store.plan_middle.get(_pending[0], focus).distance_to(focus) > CLOSE_CELLS + speed * 1.5:
		budget_ms = minf(budget_ms, FAR_MS) # #1616: o que ainda está longe não tira quadro de quem anda
	while not _pending.is_empty():
		var id = _pending.pop_front()
		var info: Dictionary = _store.plan_of(id)
		if not info.is_empty() and (nodes.has(id) or _in_reach(id, info)) and _needs_drawing(_store, id, info):
			upsert(info, _store.building_states.get(id, {}))
		if not Cost.unbounded_slices and (Time.get_ticks_usec() - started) / 1000.0 >= budget_ms:
			break
	if _pending.is_empty():
		all_drawn.emit()


func _process(_delta: float) -> void:
	if not _gone.is_empty() or not _leaving.is_empty():
		_leave_step()
	if not _recheck.is_empty():
		_recheck_step(RECHECK_MS)
	step()
	_reap()
	batches.flush(Batches.FLUSH_MS)


func pending_count() -> int:
	return _pending.size()


var _drawn_info: Dictionary = {} ## id -> a planta desenhada: a mesma (o mesmo dicionário) dispensa a conta do hash
var _info_signature: Dictionary = {} ## id -> hash da planta desenhada (a diferença do `rebuild`)
var _lots := PartyWalls.new() ## #845: as plantas da cidade: quem está colado em quem
var _unplotted: Array = [] ## ids cuja planta ainda não entrou em `_lots`
var _beside: Dictionary = {} ## id -> as células de vizinho com que o prédio foi desenhado
var _stale: Dictionary = {} ## id -> true: o vizinho mudou de planta, o desenho se refaz na próxima fatia


## #965: a forma de cada prédio (`PartyWalls.stand`) e as janelas que os vizinhos lhe tapam, como foi desenhado: id -> [info, `blind`].
var _stands: Dictionary = {}
var _blind: Dictionary = {}


func _stand_of(id: int) -> Dictionary:
	if not _stands.has(id) and _store != null and not _store.plan_of(id).is_empty():
		_stands[id] = PartyWalls.stand(_store.plan_of(id), _store.building_states.get(id, {}), _lots.plan_of(id))
	return _stands.get(id, {})


## O prédio mudou de altura (andares, função, patamar)? Dos colados nele, refaz-se só quem ganha ou perde janela com isso.
func _restand(info: Dictionary, state: Dictionary) -> void:
	var before: Dictionary = _stands.get(int(info.id), {})
	if PartyWalls.still(before, info, Dress.style_of(state), Dress.roof_craft(state), Dress.Looks.key(state)):
		return
	var now := PartyWalls.stand(info, state, _lots.plan_of(int(info.id)))
	_stands[int(info.id)] = now
	if before.is_empty() or (not now.is_empty() and before.lo == now.lo and before.height == now.height and before.plain == now.plain and before.made == now.made and before.lift == now.lift):
		return
	for id in _lots.around(int(info.id)).values():
		if nodes.has(id) and _blind.has(id) and not _stale.has(id) and PartyWalls.blind(_blind[id][0], _lots.around(id), _stand_of, _lots.plan_of(id).get("cells", {})) != _blind[id][1]:
			_stale[id] = true
			_pending.append(id)


## #845: um prédio nasceu, mudou de planta ou saiu; dos que encostam nele (`touched`), refaz-se só quem ficou com outra vizinhança.
func _restage(touched: Dictionary) -> void:
	for id in touched:
		if nodes.has(id) and not _stale.has(id) and _lots.around(id) != _beside.get(id, {}):
			_stale[id] = true
			_pending.append(id)


## Desenha (ou redesenha) um prédio. Sem planta (veio por delta e o snapshot ainda não chegou), usa um canteiro
## de obra 2x2 de madeira no lugar certo até a planta chegar.
static func signature(state: Dictionary, work: Dictionary = {}) -> String:
	if not work.is_empty(): # AD-193: canteiro — muda de forma com o décimo da obra e com o material no lote
		return "site|%d|%d" % [Works.stage(work), int(round(Works.pile_fraction(work) * 4.0))]
	return "%s|%s|%s|%s|%s|%s" % [Dress.style_of(state), Dress.sign_text(state), bool(state.get("closed", false)), Dress.use_key(state), Dress.craft_key(state), Dress.Looks.key(state)]


## AD-193: a obra andou (fração, turma, material): redesenha o canteiro só quando a forma desenhada muda.
func rework(info: Dictionary, state: Dictionary) -> void:
	var work: Dictionary = work_of.call(int(info.id))
	if String(dressed.get(int(info.id), "")) != signature(state, work):
		redraw(info, state)


## #695: a casa que um delta mudou se faz numa das próximas fatias (a que está de pé segue como está até lá): duas ou três dentro do delta
## custavam 50 a 80 ms num quadro.
func redraw(info: Dictionary, state: Dictionary) -> void:
	if _store == null or Cost.unbounded_slices:
		upsert(info, state)
		return
	if not _pending.has(info.id):
		_pending.append(info.id)
	if not _unplotted.has(info.id): # #845: a planta entra antes, para o vizinho saber dela
		_unplotted.append(info.id)


## Estado novo do prédio (função, placa, fechado) só redesenha quando a aparência muda (dono e estoque não mudam a forma);
## a luz (AD-189, `lit` do motor) só troca o material das janelas.
func restyle(info: Dictionary, state: Dictionary) -> void:
	if not work_of.call(int(info.id)).is_empty():
		return # canteiro: o estado de prédio (função, luz) não muda a obra
	_hurt(int(info.id), info)
	if String(dressed.get(int(info.id), "")) != signature(state):
		redraw(info, state)
	else:
		set_lit(int(info.id), bool(state.get("lit", false)))
		set_heated(int(info.id), bool(state.get("heated", true)))


## #692: o dano de agora no prédio já desenhado; a ferida nova nasce tão translúcida quanto a peça que ela cobre.
func _hurt(id: int, info: Dictionary) -> void:
	var was := int(nodes[id].get_meta("damage", 0)) if nodes.has(id) else 0
	if nodes.has(id) and Damage.level(info) > was:
		broke.emit(nodes[id], info, Damage.level(info) - was)
	if Damage.dress(nodes.get(id), info, WALL_COLORS) and (xray or faded.has(id) or opened.has(id)):
		_fade(id, FADE if faded.has(id) else 0.0)


var steady := false ## #1466: tempo corrido: nenhuma janela acende e a fumaça fica como está


func set_steady(on: bool, states: Dictionary) -> void:
	steady = on
	for id in nodes:
		set_lit(int(id), bool(states.get(id, {}).get("lit", false)))
		set_heated(int(id), bool(states.get(id, {}).get("heated", true)))


## AD-189: acende ou apaga as janelas do prédio pelo dado do motor, sem redesenhar. #527: as janelas do prédio são uma malha só
## (troca um material); no desenho peça a peça (`Detail`, translucidez da 3ª pessoa) cada janela troca o seu.
func set_lit(id: int, wanted: bool) -> void:
	var lit := wanted and not steady
	var node: Node3D = nodes.get(id)
	if node == null or bool(node.get_meta("lit", false)) == lit:
		return
	node.set_meta("lit", lit)
	_light_windows(node, lit)
	batches.set_lit(id, lit)


## #189: a chaminé só fuma na casa com o fogo aceso (`heated` do motor); troca a fumaça do quadrado, sem redesenhar o prédio.
func set_heated(id: int, heated: bool) -> void:
	if nodes.has(id) and not steady:
		batches.set_smoking(id, heated)


func _light_windows(node: Node3D, lit: bool) -> void:
	var merged := node.get_node_or_null(Merge.WINDOWS) as GeometryInstance3D
	if merged != null:
		merged.material_override = window_material if lit else dark_window_material
	var detail := node.get_node_or_null(DETAIL)
	if detail != null:
		for window in detail.find_children("Window*", "GeometryInstance3D", true, false):
			window.material_override = window_material if lit else dark_window_material
			window.name = "Window" if lit else "WindowDark"


## Quantas janelas acesas o prédio tem agora (testável).
func lit_count(id: int) -> int:
	var node: Node3D = nodes.get(id)
	if node == null:
		return 0
	if node.has_meta("drawn"): # mesclado: todas acesas ou todas apagadas, pelo `lit` do motor
		return int(node.get_meta("window_count", 0)) if bool(node.get_meta("lit", false)) else 0
	return (node.get_meta("windows", []) as Array).filter(func(w): return is_instance_valid(w) and w.material_override == window_material).size()


func upsert(info: Dictionary, state: Dictionary = {}) -> Node3D:
	var fresh := not nodes.has(int(info.id))
	var was_faded := faded.has(int(info.id)) # AD-197s: redesenhar (a pessoa nova mudou o estado do prédio) não pode apagar a translucidez
	_restage(_lots.put(int(info.id), info))
	_restand(info, state)
	_erase(int(info.id))
	if was_faded:
		faded[int(info.id)] = true
	var node := _draw(info, state)
	if xray or was_faded or opened.has(int(info.id)):
		_fade(int(info.id), FADE if was_faded else 0.0)
		veiled.emit(int(info.id))
	_sync_floor(int(info.id))
	if fresh:
		building_shown.emit(int(info.id))
	return node


func _draw(info: Dictionary, state: Dictionary) -> Node3D:
	var work: Dictionary = work_of.call(int(info.id))
	dressed[int(info.id)] = signature(state, work)
	_info_signature[int(info.id)] = info.hash()
	_drawn_info[int(info.id)] = info
	_beside[int(info.id)] = _lots.around(int(info.id))
	_blind[int(info.id)] = [info, PartyWalls.blind(info, _beside[int(info.id)], _stand_of, _lots.plan_of(int(info.id)).get("cells", {}))]
	if not work.is_empty() and not info.footprint.is_empty():
		var site := Site.make(info, work, Grid.floor_height())
		PartyWalls.trim(site, _beside[int(info.id)])
		raise(site, info) # #308: depois do corte, que só olha a planta
		add_child(site)
		nodes[int(info.id)] = site
		revision += 1
		posts.put(int(info.id), PackedVector2Array(), site.get_meta("props", []), site.get_meta("door_out", Vector3(0, 0, 1))) # #669
		return site
	var drawn := info
	if info.footprint.is_empty():
		drawn = info.duplicate()
		drawn.footprint = []
		for cell in PLACEHOLDER_FOOTPRINT:
			drawn.footprint.append({"cell": cell, "material": MATERIAL_DOOR if cell == Vector2i.ZERO else MATERIAL_WALL_WOOD})
	var started := Time.get_ticks_usec()
	var node := make_building(drawn, state)
	Cost.add("building_make", started)
	started = Time.get_ticks_usec()
	var parts := _merge(node, drawn, state)
	Cost.add("building_merge", started)
	add_child(node)
	Damage.dress(node, info, WALL_COLORS)
	nodes[int(info.id)] = node
	revision += 1
	posts.put(int(info.id), node.get_meta("lamp_posts", PackedVector2Array()), node.get_meta("props", []), node.get_meta("door_out", Vector3(0, 0, 1)))
	if not parts.is_empty():
		batches.put(int(info.id), node, parts, node.get_meta("chimneys", PackedVector3Array()), bool(node.get_meta("lit", false)))
		batches.set_smoking(int(info.id), bool(state.get("heated", true)))
	Arcane.dress(node, info)
	NightMarks.dress(node, info, String(Dress.body_of(state).name)) # #1504: o farol e o esconderijo, de noite
	return node


# --- #527: o prédio em poucas malhas (corpo, telhado, janelas, lâmpadas) --------------------------------------------------------

const DETAIL := "Detail" ## o mesmo prédio peça a peça, feito só quando a translucidez da 3ª pessoa precisa de cada peça
var merged := true ## desligado = um nó por peça, como antes (medida e comparação)


## Mescla as peças do prédio recém-desenhado (ele aparece sozinho até o lote do quadrado ser refeito) e troca a fumaça de cada chaminé
## pela do lote. Guarda a planta desenhada para refazer o prédio peça a peça se precisar. Devolve os grupos ({} desligado).
func _merge(node: Node3D, drawn: Dictionary, state: Dictionary) -> Dictionary:
	if not merged:
		return {}
	node.set_meta("window_count", (node.get_meta("windows", []) as Array).size())
	node.set_meta("windows", [])
	node.set_meta("drawn", [drawn, state])
	return Merge.collapse(node)


## O prédio peça a peça (só malhas; sem colisão, partícula nem rótulo), escondido até a translucidez da 3ª pessoa pedir.
func _detail(node: Node3D) -> Node3D:
	var detail := node.get_node_or_null(DETAIL) as Node3D
	if detail != null or not node.has_meta("drawn"):
		return detail
	var drawn: Array = node.get_meta("drawn")
	detail = make_building(drawn[0], drawn[1])
	detail.name = DETAIL
	for child in detail.find_children("*", "", true, false):
		if is_instance_valid(child) and not (child is MeshInstance3D) and child.find_children("*", "MeshInstance3D", true, false).is_empty():
			child.get_parent().remove_child(child)
			child.free()
	for meta in detail.get_meta_list():
		detail.remove_meta(meta)
	detail.visible = false
	node.add_child(detail)
	_light_windows(node, bool(node.get_meta("lit", false)))
	return detail


## Como o prédio aparece: no lote do quadrado (opaco, o normal), sozinho em poucas malhas (translucidez do prédio inteiro, raio-x,
## telhado aberto) ou peça a peça (3ª pessoa: só o que tapa a linha da câmera ao corpo fica translúcido).
func _present(id: int, node: Node3D, alone: bool, piecewise: bool) -> void:
	if piecewise:
		_detail(node)
	batches.set_mode(id, alone, piecewise, not _bulk)


## Peças desenhadas agora (testes e medida): as do desenho peça a peça, feito na hora se ainda não existe.
func pieces(id: int) -> Node3D:
	var node: Node3D = nodes.get(id)
	if node == null:
		return null
	return _detail(node) if node.has_meta("drawn") else node


# --- prédio que cobre fica translúcido (pedido do dono, AD-171 item 14) ---------------------------------------

const FADE := 0.72 ## `GeometryInstance3D.transparency` por instância: sem material novo nem malha duplicada
const XRAY := 0.88 ## raio-x (AD-177): paredes de todos os prédios translúcidas
const XRAY_ROOF := 0.96 ## e o telhado quase some
const LIT_VEIL := 0.25 ## #641: no prédio translúcido, o vidro e o globo do lampião ficam com esta parte da opacidade da parede: acesos, com a mesma, eram placas amarelas no ar
const ROOF_EAVE_M := 0.3 ## beiral do telhado de cada lado (metros)
const ROOF_OPEN := 1.0 ## AD-197s: o telhado do prédio em que o corpo seguido está (3ª pessoa de cima) some; #641: de todo (nenhum véu entre a câmera e o corpo)
var faded: Dictionary = {} ## id -> true (translúcidos agora)
var _piece_cache: Dictionary = {} ## #641: id -> {pieces, boxes, roles, hosts, held, sign} (`_pieces_of`, `_plan_cut`)
var opened: Dictionary = {} ## AD-197s: id -> true (o corpo do jogador está dentro: telhado aberto)
var xray := false
var _bulk := false ## #527: troca em massa (raio-x): os lotes se refazem uma vez no fim


## AD-197s: prédios em que o corpo do jogador está: o telhado some para a câmera olhar de cima.
func set_opened(ids: Dictionary) -> void:
	var changed := {}
	for id in opened:
		if not ids.has(id):
			changed[id] = true
	for id in ids:
		if not opened.has(id):
			changed[id] = true
	opened = ids.duplicate()
	for id in changed:
		_fade(id, FADE if faded.has(id) else 0.0)
		_sync_floor(id)


## #1002: o piso de tábuas da casa aberta (o prédio do mundo não tem piso: por dentro via-se a terra, a neve e a rua). Existe só enquanto ela
## está aberta, fora do nó do prédio: o recorte e a translucidez não o tocam.
const FLOOR_Y := 0.012 ## acima da terra, sem engolir o pé
var _floors: Dictionary = {} ## id -> MeshInstance3D
static var _floor_material: StandardMaterial3D


func _sync_floor(id: int) -> void:
	_drop_floor(id)
	if not opened.has(id) or not nodes.has(id) or _store == null or not work_of.call(id).is_empty():
		return
	var info: Dictionary = _store.plan_of(id)
	if info.is_empty() or info.footprint.is_empty():
		return
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	tool.set_normal(Vector3.UP)
	for entry in info.footprint:
		var at: Vector2i = info.cell + entry.cell
		for corner: Vector2i in [Vector2i(0, 0), Vector2i(1, 0), Vector2i(1, 1), Vector2i(0, 0), Vector2i(1, 1), Vector2i(0, 1)]:
			tool.add_vertex(Vector3(at.x + corner.x, 0, at.y + corner.y))
	if _floor_material == null:
		_floor_material = StandardMaterial3D.new()
		_floor_material.albedo_color = Color("c9b896")
		_floor_material.roughness = 0.7
		SurfaceTextures.apply(_floor_material, "planks", 1.0, true)
	var boards := MeshInstance3D.new()
	boards.name = "OpenFloor_%d" % id
	boards.mesh = tool.commit()
	boards.material_override = _floor_material
	boards.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	boards.position.y = (nodes[id].get_meta("box", AABB()) as AABB).position.y + FLOOR_Y # no patamar do lote, como as paredes
	add_child(boards)
	_floors[id] = boards


func _drop_floor(id: int) -> void:
	if _floors.has(id):
		_floors[id].free()
		_floors.erase(id)


## Raio-x: todos os prédios translúcidos (telhado quase sumido) para ver ruas, lotes e quem anda entre as casas.
func set_xray(on: bool) -> void:
	if on == xray:
		return
	xray = on
	_bulk = true
	for id in nodes:
		_fade(id, FADE if faded.has(id) else 0.0)
	_bulk = false
	if on: # todos saem dos lotes já (translúcidos); ao desligar, voltam aos lotes aos poucos (seguem desenhados sozinhos até lá)
		batches.flush()


## Prédios entre a câmera (direção `view_dir`, ortográfica) e algum dos pontos. `points` = [[ponto, id de prédio a ignorar]]
## (o próprio prédio em foco não cobre a si mesmo).
func occluders(points: Array, view_dir: Vector3) -> Dictionary:
	var out := {}
	for id in nodes:
		var box: AABB = nodes[id].get_meta("box", AABB())
		if box.size == Vector3.ZERO:
			continue
		box = box.grow(-0.04)
		for entry in points:
			var point: Vector3 = entry[0]
			if int(entry[1]) == int(id) or box.has_point(point):
				continue
			if box.intersects_segment(point - view_dir * 200.0, point - view_dir * 0.05):
				out[id] = true
				break
	return out


## Aplica a translucidez só no que mudou (volta ao normal ao sair).
func set_faded(ids: Dictionary) -> void:
	for id in faded.keys():
		if not ids.has(id):
			faded.erase(id)
			_fade(id, 0.0)
	for id in ids:
		if not faded.has(id) and nodes.has(id):
			faded[id] = true
			_fade(id, FADE)


## #227: com a câmera da 3ª pessoa e o corpo conhecidos, só as peças que cortam a linha entre eles ficam translúcidas (e mais, para
## quem olha através); o resto do prédio fica opaco, em vez de lajes pálidas inteiras. Sem segmento, o prédio inteiro (iso e raio-x).
## #641: a peça que tapa é recortada (some de todo: nenhum véu azul entre a câmera e o corpo), e a janela e a porta presas a ela vão junto
## (antes a janela acesa ficava no ar, um quadro bege solto por cima do corpo).
const COVER_FADE := 1.0
const MOUNT_GROW := 0.03 ## a janela fica 5 mm à frente da face da parede: esta folga a prende à parede em que está
const COVER_GROW := 0.12
const COVER_KEEP := 0.24
var _cover: Array = [] ## [de, até] ou vazio


## A peça recortada fica recortada CUT_HOLD_S depois de deixar de tapar: a câmera que gira passa por uma quina e a fachada não pisca. `delta` =
## o tempo do quadro (tempo de jogo: vale também na gravação); sem ele, a chamada vale como tempo passado.
const CUT_HOLD_S := 0.6
var _cover_s := 0.0 ## o relógio do recorte
var cut_checks := 0 ## quantas vezes o recorte de um prédio foi refeito (os testes conferem que a câmera parada não refaz nenhum)
var _cut_due := INF ## quando a primeira peça segura pode voltar


func set_cover_segment(from: Vector3, to: Vector3, delta := 0.0) -> void:
	_cover_s += delta if delta > 0.0 else CUT_HOLD_S * 2.0
	if _cover_s < _cut_due and not _cover.is_empty() and (_cover[0] as Vector3).distance_to(from) < 0.02 and (_cover[1] as Vector3).distance_to(to) < 0.02:
		return
	var again := not _cover.is_empty() and not xray
	_cover = [from, to]
	_cut_due = INF
	for id in faded:
		if not again or not _same_cut(id):
			_fade(id, FADE)


## #641: a linha andou e o recorte do prédio segue o mesmo? Quase todo quadro é assim: nada a repintar.
func _same_cut(id: int) -> bool:
	var known: Dictionary = _piece_cache.get(id, {})
	if not nodes.has(id) or known.is_empty() or (known.cut as PackedByteArray).is_empty() or known.sign != _sign_of(nodes[id]):
		return false
	return _cut_of(nodes[id], known) == known.cut


func clear_cover_segment() -> void:
	if _cover.is_empty():
		return
	_cover = []
	_cut_due = INF
	for id in faded:
		_fade(id, FADE)


func _fade(id: int, amount: float) -> void:
	if not nodes.has(id):
		return
	var node: Node3D = nodes[id]
	if node.has_meta("drawn"): # #527: no lote só opaco; peça a peça só quando cada peça tem a sua translucidez
		_present(id, node, xray or amount > 0.0 or opened.has(id), amount > 0.0 and not _cover.is_empty() and not xray)
	var known := _pieces_of(id, node)
	var pieces: Array = known.pieces
	var cutting := amount > 0.0 and not _cover.is_empty()
	known.open = opened.has(id)
	var cut := _cut_of(node, known) if cutting else PackedByteArray()
	known.cut = cut if not xray else PackedByteArray()
	if not cutting:
		known.held = PackedByteArray()
		known.until = PackedFloat32Array()
	var changed := false
	for i in pieces.size():
		var child: GeometryInstance3D = pieces[i]
		var value := amount
		if cutting:
			value = COVER_FADE if cut[i] == 1 else 0.0
		if xray:
			value = maxf(amount, XRAY_ROOF if child.name.begins_with("Roof") else XRAY)
		if opened.has(id) and child.name.begins_with("Roof"):
			value = maxf(value, ROOF_OPEN)
		if value > 0.0 and value < 1.0 and _glows(child):
			value = 1.0 - (1.0 - value) * LIT_VEIL
		if is_equal_approx(child.transparency, value):
			continue
		child.transparency = value
		changed = true
		child.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF if value > 0.0 or not child.get_meta("casts", true) \
			else GeometryInstance3D.SHADOW_CASTING_SETTING_ON # aberto não faz sombra sobre a rua; #527: janela e lâmpada nunca fazem
	if changed:
		veiled.emit(id)


## #1338: quanto se vê (1 = opaco) da parede ou do telhado mais perto de `at`: o que se desenha por fora do prédio (chama, vidro aceso, fuligem) some com
## o pedaço em que está. `lit` = vidro aceso, que some mais, como a janela de noite.
func opacity_at(id: int, at: Vector3, lit := false) -> float:
	if not nodes.has(id) or not (xray or faded.has(id) or opened.has(id)):
		return 1.0
	var known := _pieces_of(id, nodes[id])
	if (known.roles as PackedByteArray).is_empty():
		_plan_cut(nodes[id], known)
	var near: Dictionary = known.near
	if not near.has(at):
		var best := INF
		near[at] = -1
		for i in known.roles.size():
			if known.roles[i] == PART_WALL:
				var box: AABB = known.boxes[i]
				var away := at.distance_squared_to(at.clamp(box.position, box.end))
				if away < best:
					best = away
					near[at] = i
	var piece: int = near[at]
	var seen := 1.0 - (known.pieces[piece] as GeometryInstance3D).transparency if piece >= 0 else 1.0
	return seen * LIT_VEIL if lit and seen < 1.0 else seen


## A peça que acende à noite: janela (acesa ou não: o vidro não muda de peso quando a luz muda) e globo do lampião, peça a peça ou no grupo mesclado.
static func _glows(piece: Node) -> bool:
	var part := part_name(piece)
	return part.begins_with("Window") or part == "Lamp" or part == Merge.LAMPS


## #641: as peças do prédio, guardadas: o recorte refaz a translucidez a cada quadro em que a câmera ou o corpo andam, e procurar as
## peças na árvore a cada vez custava quadro. Refeitas quando o prédio é redesenhado ou ganha ou perde nós (o desenho peça a peça, os
## grupos mesclados). `held` = o que está recortado agora (histerese do `_cut_of`).
func _pieces_of(id: int, node: Node3D) -> Dictionary:
	var sign := _sign_of(node)
	var known: Dictionary = _piece_cache.get(id, {})
	if known.is_empty() or known.sign != sign:
		known = {"sign": sign, "pieces": node.find_children("*", "GeometryInstance3D", true, false), "roles": PackedByteArray(), "held": PackedByteArray(), "until": PackedFloat32Array(), "cut": PackedByteArray(), "near": {}, "open": false}
		_piece_cache[id] = known
	return known


func _sign_of(node: Node3D) -> Vector3i:
	var detail := node.get_node_or_null(DETAIL)
	return Vector3i(node.get_instance_id() & 0x7fffffff, node.get_child_count(), detail.get_child_count() if detail != null else -1)


# O papel da peça no recorte (`_plan_cut`).
const PART_WALL := 0 ## parede, verga, ombreira, telhado, degrau: some quando tapa a linha
const PART_MOUNT := 1 ## presa a uma delas (`mounted`): some quando tapa ou quando a peça em que está some
const PART_POST := 2 ## poste de lampião (#636): é da rua, não do prédio; fica quando a parede atrás dele some
const PART_OTHER := 3 ## os grupos mesclados (escondidos no desenho peça a peça) e a fumaça: não contam


## #641: as caixas das peças no mundo, o papel de cada uma e em quais peças cada presa está (`hosts`). Uma vez por desenho do prédio.
func _plan_cut(node: Node3D, known: Dictionary) -> void:
	var root: Node3D = node.get_node_or_null(DETAIL)
	if root == null:
		root = node
	var pieces: Array = known.pieces
	var boxes: Array[AABB] = []
	var roles := PackedByteArray()
	var walls := PackedInt32Array()
	var mounts := PackedInt32Array()
	var board := -1
	var label := -1
	var wounds := PackedInt32Array()
	for i in pieces.size():
		var piece: GeometryInstance3D = pieces[i]
		var part := part_name(piece)
		boxes.append(piece.global_transform * piece.get_aabb())
		if part == "SignText": # o nome fica fora do desenho peça a peça; anda com a tábua da placa
			roles.append(PART_MOUNT)
			label = i
		elif piece.get_parent().name == Damage.NODE and piece.name != "Rubble": # #692: a ferida é uma malha só por prédio; o entulho é do chão e fica
			roles.append(PART_MOUNT)
			wounds.append(i)
		elif not root.is_ancestor_of(piece) or not (piece is MeshInstance3D):
			roles.append(PART_OTHER)
		elif part.begins_with("Lamp"):
			roles.append(PART_POST)
		elif mounted(piece):
			roles.append(PART_MOUNT)
			mounts.append(i)
			if part == "Sign":
				board = i
		else:
			roles.append(PART_WALL)
			walls.append(i)
	var hosts: Array[PackedInt32Array] = []
	hosts.resize(pieces.size())
	for i in mounts:
		hosts[i] = _hosts_of(boxes[i], walls, boxes)
	for i in mounts: # pregada noutra peça presa (as tábuas de fechado na porta): some com o que segura aquela
		if hosts[i].is_empty():
			for other in mounts:
				if other != i and boxes[other].grow(MOUNT_GROW).intersects(boxes[i]):
					hosts[i].append_array(hosts[other])
	if label >= 0 and board >= 0:
		boxes[label] = boxes[board]
		hosts[label] = hosts[board]
	for i in wounds: # some com qualquer parede (ou água do telhado) recortada: trinca no ar é pior que parede sem trinca por um instante
		for w in walls:
			if part_name(pieces[w]).begins_with("Roof") == (pieces[i].name == "Roof"):
				hosts[i].append(w)
	var tested := PackedInt32Array()
	var carried := PackedInt32Array()
	for i in roles.size():
		if roles[i] == PART_OTHER:
			continue
		if roles[i] == PART_MOUNT:
			carried.append(i)
			if wounds.has(i): # a caixa dela é o prédio todo: só vai com a parede
				continue
			if part_name(pieces[i]) == "Trim" and not hosts[i].is_empty():
				continue # colado na parede dele: ela tapa antes
		tested.append(i)
	known.roofs = PackedInt32Array(Array(walls).filter(func(w): return part_name(pieces[w]).begins_with("Roof")))
	known.tested = tested ## as peças que se testam contra a linha
	known.carried = carried ## as presas, que vão com as de `hosts`
	known.boxes = boxes
	known.roles = roles
	known.hosts = hosts


## Em que peças `box` está presa: a que contém o centro dela (a janela, o rodapé e o friso na sua parede, não na do canto); se nenhuma,
## as que ela toca (a folha da porta no vão, a placa na verga).
static func _hosts_of(box: AABB, walls: PackedInt32Array, boxes: Array[AABB]) -> PackedInt32Array:
	var around := PackedInt32Array()
	var touching := PackedInt32Array()
	var center := box.get_center()
	for w in walls:
		var grown := boxes[w].grow(MOUNT_GROW)
		if grown.has_point(center):
			around.append(w)
		elif grown.intersects(box):
			touching.append(w)
	return touching if around.is_empty() else around


## #641: que peças do prédio somem agora (1) para o corpo aparecer. A peça recortada só volta quando a linha se afasta dela COVER_KEEP
## (mais que os COVER_GROW que a tiram): na beira dela, a câmera que respira não faz a parede piscar.
func _cut_of(node: Node3D, known: Dictionary) -> PackedByteArray:
	cut_checks += 1
	if (known.roles as PackedByteArray).is_empty():
		_plan_cut(node, known)
	var boxes: Array[AABB] = known.boxes
	var roles: PackedByteArray = known.roles
	var hosts: Array[PackedInt32Array] = known.hosts
	var held: PackedByteArray = known.held
	var tested: PackedInt32Array = known.tested
	var cut := PackedByteArray()
	cut.resize(roles.size())
	var on_post := false
	var from: Vector3 = _cover[0]
	var to: Vector3 = _cover[1]
	var span := AABB(from, Vector3.ZERO).expand(to).grow(COVER_KEEP) # quase nenhuma peça está perto da linha: uma conta barata tira o resto
	var before := not held.is_empty()
	var now := PackedByteArray()
	now.resize(roles.size())
	var until: PackedFloat32Array = known.until
	if until.is_empty():
		until.resize(roles.size())
	for i in tested:
		if not span.intersects(boxes[i]):
			if until[i] > _cover_s:
				cut[i] = 1
				_cut_due = minf(_cut_due, until[i])
			continue
		if roles[i] == PART_POST:
			on_post = on_post or boxes[i].grow(COVER_GROW).has_point(from)
			continue
		var grown := boxes[i].grow(COVER_KEEP if before and held[i] == 1 else COVER_GROW)
		if grown.has_point(from) or grown.intersects_segment(from, to) != null:
			now[i] = 1
			cut[i] = 1
			until[i] = _cover_s + CUT_HOLD_S
		elif until[i] > _cover_s:
			cut[i] = 1
			_cut_due = minf(_cut_due, until[i])
	if known.open: # a casa aberta não tem telhado nem empena: a janela do sótão, a chaminé e o tirante vão junto (ficavam acesos no ar)
		for i: int in known.roofs:
			cut[i] = 1
	known.held = now
	known.until = until
	for i: int in known.carried:
		if cut[i] == 0:
			for w in hosts[i]:
				if cut[w] == 1:
					cut[i] = 1
					break
	if on_post: # a câmera em cima do poste: ele encheria a tela
		for i in roles.size():
			if roles[i] == PART_POST:
				cut[i] = 1
	return cut


## #641: a peça presa à parede ou ao telhado (anda com ela no recorte): janela acesa ou apagada, folha da porta, rodapé, friso, chaminé e
## os enfeites da fachada (`Dress`: placa, toldo, tábuas de fechado).
static func mounted(piece: Node) -> bool:
	var part := part_name(piece)
	return part.begins_with("Window") or part.begins_with("Door") or part == "Trim" or part == "RoofBeam" or part == "Chimney" \
		or (piece.get_parent() != null and piece.get_parent().name == "Dress")


## O que a peça é: o que o desenho anotou (`part`: peças que se repetem) ou o nome dela.
static func part_name(piece: Node) -> String:
	return String(piece.get_meta("part", piece.name))


## Translúcido agora: coberto pelo foco, empurrado pela alternância (Tab) ou raio-x ligado.
func is_faded(id: int) -> bool:
	return xray or faded.has(id)


## O mouse atravessa só o que cobre o foco ou foi empurrado (no raio-x o prédio continua clicável).
func passes_mouse(id: int) -> bool:
	return faded.has(id)


func remove(id: int) -> void:
	var was := nodes.has(id)
	_erase(id)
	_drop_floor(id)
	_restage(_lots.drop(id))
	_plotted.erase(id)
	_stands.erase(id)
	if was:
		building_hidden.emit(id)


## O desenho do prédio sai; a planta dele fica (redesenhar não mexe com os vizinhos).
func _erase(id: int) -> void:
	_beside.erase(id)
	_blind.erase(id)
	_stale.erase(id)
	batches.drop(id)
	dressed.erase(id)
	_info_signature.erase(id)
	_drawn_info.erase(id)
	faded.erase(id)
	_piece_cache.erase(id)
	posts.drop(id)
	if nodes.has(id):
		_dispose(nodes[id])
		nodes.erase(id)
		revision += 1


## #249: o prédio que sai some do desenho na hora, mas o nó só é liberado aos poucos (uma cidade inteira de uma vez custava um quadro).
const REAP_PER_FRAME := 6
var _dying: Array = []


func _dispose(node: Node) -> void:
	if node.is_inside_tree():
		if node is Node3D:
			(node as Node3D).visible = false
		_dying.append(node)
	else:
		node.free()


## #536: a saída da cidade (para o mapa-múndi) esconde os prédios por fatias de `HIDE_MS` por quadro: esconder um prédio avisa cada peça
## dele (~0,2 ms), e a metrópole inteira de uma vez parava a tela 200 ms. Escondido, vai para a fila de liberar.
const HIDE_MS := 4.0
var _hiding: Array = []


func _hide_step() -> void:
	var started := Time.get_ticks_usec()
	while not _hiding.is_empty():
		var last: Array = _hiding.pop_back()
		if is_instance_valid(last[1]):
			(last[1] as Node3D).visible = false
			_dying.append(last[1])
		if not nodes.has(last[0]): # a cidade pode ter voltado: o prédio de agora já está de pé
			building_hidden.emit(last[0])
		if not Cost.unbounded_slices and (Time.get_ticks_usec() - started) / 1000.0 >= HIDE_MS:
			break


## Prédios da cidade de antes ainda à vista (saindo aos poucos), testável.
func hiding_count() -> int:
	return _hiding.size()


func _reap() -> void:
	_hide_step()
	var count := 0
	while not _dying.is_empty() and count < REAP_PER_FRAME:
		var node = _dying.pop_front()
		if is_instance_valid(node):
			node.queue_free()
		count += 1


const WALL_COLORS := { # #452: da paleta única (render/palette.gd)
	0: Palette.WALL_STONE,
	1: Palette.WALL_WOOD,
}
const ROOF_COLORS: Array[Color] = Palette.ROOFS
const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]

const NIGHT_LUMINANCE := 0.25 ## #540: parede mais escura que isto some à noite; sobe até aqui, na mesma cor


## A cor da parede de material `key`: a da casa (`finish`) ou a da função (`form`, `building_dress.body_of`).
static func wall_color_of(form: Dictionary, key: int, finish: String, id: int) -> Color:
	var color: Color = WALL_COLORS[key]
	if finish != "":
		color = Forms.wall_color(finish, color, key == 0, id)
	if form.wall != null: # a função ou, na casa, a técnica (#218)
		color = Palette.muted(color.lerp(Color(form.wall), 0.55))
	return Palette.at_least(color, NIGHT_LUMINANCE)


const Solid := preload("res://Scenes/render/solid_material.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")


## #1320: a camada da parede pelo material do motor e pelo acabamento da casa; a do telhado pela cor da forma (palha, telha, ardósia).
## `craft`: a técnica da parede ou do telhado (#218, `Dress.crafted`); feita, é ela que diz a matéria: barro e rebocado lisos, tijolo assentado.
static func wall_kind(key: int, finish: String, craft := 0) -> int:
	if craft > 0:
		return Detail.STONE if craft == 2 else Detail.PLASTER
	if finish in ["plaster", "timber", "modern"]:
		return Detail.PLASTER if key != 0 or finish == "modern" else Detail.STONE
	return Detail.STONE if key == 0 else Detail.PLANKS


static func roof_kind(made: Dictionary, craft := 0) -> int:
	if craft > 0 and (made.is_empty() or float(made.rise) >= 0.05):
		return Detail.THATCH if craft == 1 else Detail.TILES
	if made.is_empty():
		return Detail.TILES
	if made.roof == Forms.THATCH:
		return Detail.THATCH
	if made.roof == Forms.SHINGLE:
		return Detail.PLANKS
	return Detail.PLAIN if float(made.rise) < 0.05 else Detail.TILES


var window_material: StandardMaterial3D = _make_window_material()
var dark_window_material: StandardMaterial3D = _flat_material(Color("2b3a4a")) ## janela sem ninguém dentro (AD-188)
var lamp_material: StandardMaterial3D = _make_lamp_material()


func _make_lamp_material() -> StandardMaterial3D:
	var material := StandardMaterial3D.new()
	material.albedo_color = Color("fff1c4")
	material.emission_enabled = true
	material.emission = Color("ffc860")
	material.emission_energy_multiplier = 0.0
	return material


func _make_window_material() -> StandardMaterial3D:
	var material := StandardMaterial3D.new()
	material.albedo_color = Color("2b3a4a")
	material.emission_enabled = true
	material.emission = Color("ffd27a")
	material.emission_energy_multiplier = 0.0
	material.roughness = 0.2
	return material



func make_building(info: Dictionary, state: Dictionary = {}) -> Node3D:
	return raise(Arcane.strip(_assemble(info, state), info), info)


## #308: o prédio pronto (montado no plano) sobe para o patamar do lote dele: as peças, o corpo que o clique acerta e as caixas que a câmera
## e o corpo do jogador leem. O motor nivela o chão da planta (`/world/relief`), então a altura é uma só. No mundo plano, nada a fazer.
static func raise(root: Node3D, info: Dictionary) -> Node3D:
	var level := PartyWalls.level_of(info)
	if level == 0.0:
		return root
	root.set_meta("level", level)
	var up := Vector3(0, level, 0)
	for child in root.get_children():
		(child as Node3D).position += up
	for key in ["box", "shell"]:
		if root.has_meta(key):
			var box: AABB = root.get_meta(key)
			box.position += up
			root.set_meta(key, box)
	for key in ["walls", "solid"]:
		if root.has_meta(key):
			root.set_meta(key, (root.get_meta(key) as Array).map(func(box: AABB) -> AABB: return AABB(box.position + up, box.size)))
	if root.has_meta("chimneys"):
		var tops: PackedVector3Array = root.get_meta("chimneys")
		for i in tops.size():
			tops[i] += up
		root.set_meta("chimneys", tops)
	if root.has_meta("door_at"):
		root.set_meta("door_at", Vector3(root.get_meta("door_at")) + up)
	if root.has_meta("panes"): # #869: o clarão do fogo nos vidros
		root.set_meta("panes", (root.get_meta("panes") as Array).map(func(pane: Array) -> Array: return [Vector3(pane[0]) + up, pane[1], pane[2], pane[3]]))
	return root


func _assemble(info: Dictionary, state: Dictionary) -> Node3D:
	_use_roads()
	var root := Node3D.new()
	root.name = "Building_%d" % info.id
	root.set_meta("building_id", info.id)
	var floors: int = info.floors
	var height: float = floors * Grid.floor_height()
	var cells := {}
	var min_cell := Vector2i(1 << 20, 1 << 20)
	var max_cell := Vector2i(-(1 << 20), -(1 << 20))
	for entry in info.footprint:
		var at: Vector2i = info.cell + entry.cell
		cells[at] = entry.material
		min_cell = Vector2i(mini(min_cell.x, at.x), mini(min_cell.y, at.y))
		max_cell = Vector2i(maxi(max_cell.x, at.x), maxi(max_cell.y, at.y))
	var span := max_cell - min_cell + Vector2i.ONE
	var rectangular: bool = cells.size() == span.x * span.y
	var beside: Dictionary = _beside.get(int(info.id), {}) # #845: as células de vizinho em volta (vazio = casa isolada)
	var form := Dress.body_of(state) # AD-188: corpo pela função; AD-189: a luz das janelas é o `lit` do motor
	Country.fit(info, form) # #1369: a cara de cidade grande (`urban`) ou de cidade pequena e campo (`country`)
	if form.wall == null or not form.urban.is_empty() or form.style == "structure":
		form.wall = Urban.wall_of(info, form)
	var roof_color: Color = ROOF_COLORS[info.type % ROOF_COLORS.size()] if info.type >= 0 else ROOF_COLORS[0]
	if form.roof != null:
		roof_color = Color(form.roof)
	var trim := _shared_flat(Color("5d4a3a"), Detail.PLANKS)
	var door := _shared_flat(Color("3b2a20"), Detail.BOARDS)
	var step := _shared_flat(Color("8d8579"), Detail.STONE)
	var wall_materials := {}
	var home := _is_home(info, form) # #540: casa varia de forma e de cor; o resto, a cor da função
	var made := {} # #540: a forma do telhado e das paredes (vazio = planta recortada: uma pirâmide por célula)
	if rectangular:
		var known: Dictionary = _stands.get(int(info.id), {})
		made = known.made.duplicate() if PartyWalls.still(known, info, form.style, Dress.roof_craft(state), Dress.Looks.key(state)) else PartyWalls.made_of(info, form, span) # #965: a mesma já feita
		made.flush = PartyWalls.flush(made, min_cell, span, beside, info.get("walls", []).is_empty())
		if home:
			roof_color = Forms.toned(made.roof if form.roof == null else Color(form.roof), int(info.id), 1) # #218: a cor da técnica, se há
	if not form.country.is_empty():
		roof_color = form.country.tiles
	for key in WALL_COLORS:
		wall_materials[key] = _shared_flat(form.country.wall, form.country.matter) if not form.country.is_empty() else _shared_flat(wall_color_of(form, key, "", int(info.id)), wall_kind(key, "", int(form.wall_craft)))
		if home and form.country.is_empty() and not made.is_empty():
			wall_materials[key] = _shared_flat(wall_color_of(form, key, made.finish, int(info.id)), wall_kind(key, made.finish, int(form.wall_craft)))
	if String(form.urban.get("kind", "")) == "gazette": # #1504: o térreo é da mesma pedra escura, seja qual for o material da parede
		trim = Urban.Gazette.stone(_shared_flat, -0.2)
		for key in wall_materials:
			wall_materials[key] = Urban.Gazette.stone(_shared_flat)
	var windows: Array = []
	var door_at := Vector3.INF
	var door_out := Vector3(0, 0, 1)
	var solid: Array = [] # #229/#226: painéis finos de parede (sem a porta): o que o corpo do jogador não atravessa
	var walls: Array = [] # AD-197s2: as caixas sólidas das células de parede (a câmera do jogador fica no cômodo, fora delas)
	var legacy: bool = info.get("walls", []).is_empty() # #226: sem arestas do motor (servidor antigo, placeholder), a parede é a célula de material de parede
	for cell in cells:
		if not legacy:
			break
		var material: int = cells[cell]
		match material:
			MATERIAL_WALL_STONE, MATERIAL_WALL_WOOD:
				walls.append(AABB(Vector3(cell.x, 0, cell.y), Vector3(1, height, 1)))
				_box(root, Vector3(1.0, height, 1.0), Grid.flat(cell, height / 2.0), wall_materials[material])
				_box(root, Vector3(1.04, 0.12, 1.04), Grid.flat(cell, 0.06), trim, 0, "Trim") # rodapé
				for level in range(1, floors):
					_box(root, Vector3(1.03, 0.07, 1.03), Grid.flat(cell, level * Grid.floor_height()), trim, 0, "Trim") # friso entre andares
				for dir in DIRS:
					if cells.has(cell + dir):
						continue
					for level in floors:
						if Scenery.cell_hash(cell, level * 4 + DIRS.find(dir) + 11) < 0.5:
							var outward := Vector3(dir.x, 0, dir.y) * 0.505
							var pane := Grid.units(Grid.window_meters * float(form.pane)) # ADR-0052: janela e peitoril em metros do motor; #218: a técnica a aumenta
							var window := _box(root, Vector3(pane if dir.x == 0 else 0.04, pane, pane if dir.y == 0 else 0.04),
								Grid.flat(cell, level * Grid.floor_height() + Grid.units(Grid.window_sill_meters) + pane / 2.0) + outward, window_material)
							window.name = "Window"
							windows.append(window)
			MATERIAL_DOOR:
				walls.append(AABB(Vector3(cell.x, 0, cell.y), Vector3(1, height, 1)))
				_box(root, Vector3(1.0, height, 1.0), Grid.flat(cell, height / 2.0), wall_materials[0])
				for dir in DIRS:
					if not cells.has(cell + dir):
						var outward := Vector3(dir.x, 0, dir.y)
						if door_at == Vector3.INF:
							door_at = Grid.flat(cell) + outward * 0.5
							door_out = outward
						var door_w := Grid.units(Grid.door_width_meters) # ADR-0052: porta em metros do motor
						var door_h := Grid.units(Grid.door_meters)
						var size := Vector3(door_w if dir.x == 0 else 0.1, door_h, door_w if dir.y == 0 else 0.1)
						_box(root, size, Grid.flat(cell, door_h / 2.0) + outward * 0.5, door).name = "Door"
						_box(root, Vector3(0.9 if dir.x == 0 else 0.3, 0.06, 0.9 if dir.y == 0 else 0.3),
							Grid.flat(cell, 0.03) + outward * 0.78, step)
						_lamp_post(root, LampPosts.spot(cell, outward, cells)) # #636: encostado na fachada, fora da porta e da calçada
			_:
				pass
	if legacy:
		for panel in WallPanels.legacy_panels(cells): # painel fino a partir de células de parede (contorno rente à borda de fora)
			var rect: Rect2 = panel.rect
			solid.append(AABB(Vector3(rect.position.x, 0, rect.position.y), Vector3(rect.size.x, height, rect.size.y)))
	else:
		var edged := _edge_walls(root, info, cells, height, wall_materials, trim, door, step, window_material, windows, walls, solid, made, min_cell, home and form.urban.is_empty() and form.country.is_empty(), float(form.pane), form)
		if not form.country.is_empty():
			windows.append_array(Country.raise(root, form, min_cell, span, float(made.wall_top), edged.door_at, edged.door_out, window_material))
		if edged.door_at != Vector3.INF:
			door_at = edged.door_at
			door_out = edged.door_out
	var lit := 0 if steady else Dress.lit_windows(state, windows.size())
	for i in range(lit, windows.size()):
		windows[i].material_override = dark_window_material
		windows[i].name = "WindowDark"
	for i in range(0, lit):
		windows[i].material_override = window_material
	root.set_meta("windows", windows)
	root.set_meta("lit", lit > 0)
	var roof := _shared_flat(roof_color, roof_kind(made, Dress.roof_craft(state)))
	if rectangular and form.country.get("roof", "-") == "":
		pass # #1369: o silo e a torre d'água trazem a própria tampa
	elif rectangular:
		_roof(root, made, min_cell, roof, wall_materials[_main_wall(info, cells)], legacy)
		var share: float = root.get_meta("tower_top", 1.0) # #1369: a cobertura da torre com recuo é a do último trecho
		if share < 1.0:
			for node in root.get_children():
				if String(node.name).begins_with("Roof") and node is MeshInstance3D:
					node.scale *= Vector3(share, 1.0, share)
	else:
		for cell in cells:
			var pyramid := CylinderMesh.new()
			pyramid.top_radius = 0.0
			pyramid.bottom_radius = 0.705 if PartyWalls.touches(cell, beside) else 0.78 # #845: sem beiral junto do vizinho
			pyramid.height = 0.62
			pyramid.radial_segments = 4
			var node := MeshInstance3D.new()
			node.mesh = pyramid
			node.material_override = roof
			node.rotation.y = PI / 4.0
			node.position = Grid.flat(cell, height + 0.31)
			node.name = "Roof"
			root.add_child(node, true) # #845: nome legível (Roof2...): sem ele, da segunda pirâmide em diante a peça deixava de ser telhado
	if info.type == -1:
		var chimney_cell: Vector2i = min_cell
		var foot := _roof_y(made, min_cell, Vector2(chimney_cell) + Vector2(0.5, 0.5), height) # #540: a chaminé sai do telhado desta casa
		var flue := Dress.u(0.22) * (1.0 + 0.18 * int(form.hearth)) # #218: a chaminé da técnica é mais larga e de tijolo
		_box(root, Vector3(flue, Dress.u(0.7), flue), Grid.flat(chimney_cell, foot + Dress.u(0.25)) + Vector3(Dress.u(0.1), 0, Dress.u(0.1)), _shared_flat(Color("7a6a5c") if int(form.hearth) == 0 else Color("9a5a44"), Detail.STONE), 0, "Chimney")
		var chimney_top := Grid.flat(chimney_cell, foot + Dress.u(0.65)) + Vector3(Dress.u(0.1), 0, Dress.u(0.1))
		root.set_meta("chimneys", PackedVector3Array([chimney_top])) # #527: mesclado, a fumaça é a do lote do quadrado
		if not merged and bool(state.get("heated", true)):
			root.add_child(_smoke(chimney_top))
	if not state.is_empty():
		var center := Vector3(min_cell.x + span.x / 2.0, height, min_cell.y + span.y / 2.0)
		if door_at == Vector3.INF:
			door_at = Vector3(center.x, 0, max_cell.y + 1.0)
		var dress_state := state
		if info.type == -1 and Dress.style_of(state) == "dwelling":
			dress_state = state.duplicate()
			dress_state.function = "" # a casa padrão já tem chaminé com fumaça
		var foot := _roof_y(made, min_cell, Vector2(min_cell) + Vector2(0.5, 0.5), height)
		Dress.dress(root, dress_state, Vector3(min_cell.x + 0.5, foot, min_cell.y + 0.5), door_at, door_out, height,
			LampPosts.free_runs(cells, door_at, door_out, root.get_meta("lamp_posts", PackedVector2Array())))
		var dress := root.get_node_or_null("Dress") as Node3D
		if dress != null: # #669: onde os enfeites de chão estão (o índice `posts` e a gravação)
			root.set_meta("props", LampPosts.ground_rects(dress))
			root.set_meta("door_at", door_at)
			root.set_meta("door_out", door_out)
	if int(form.drain) > 0 and door_at != Vector3.INF: # #218: a calha de pedra ao pé da fachada, rente ao chão, que leva o despejo embora
		var along := Vector3(absf(door_out.z), 0, absf(door_out.x))
		var run := float(span.x if door_out.x == 0.0 else span.y)
		var middle := Vector3(min_cell.x + span.x / 2.0, 0.0, min_cell.y + span.y / 2.0)
		var front := Vector3(door_at.x, 0.012, door_at.z) if door_out.x != 0.0 else Vector3(middle.x, 0.012, door_at.z)
		if door_out.x != 0.0:
			front.z = middle.z
		_box(root, along * run + Vector3(absf(door_out.x), 0, absf(door_out.z)) * 0.1 + Vector3(0, 0.024, 0), front + door_out * 0.08, _shared_flat(Color("6f7378"), Detail.STONE)).name = "Drain"
	PartyWalls.trim(root, beside)
	var body := StaticBody3D.new()
	body.set_meta("building_id", info.id)
	var shape := CollisionShape3D.new()
	var collider := BoxShape3D.new()
	collider.size = Vector3(span.x, height + 0.6, span.y)
	shape.shape = collider
	shape.position = Vector3(min_cell.x + span.x / 2.0, (height + 0.6) / 2.0, min_cell.y + span.y / 2.0)
	body.add_child(shape)
	root.add_child(body)
	# #540: até a cumeeira desta casa (a empena alta também tapa quem está atrás)
	var top := maxf(height + Dress.u(0.9), Forms.top_of(made) if rectangular else 0.0)
	root.set_meta("box", AABB(Vector3(min_cell.x, 0, min_cell.y), Vector3(span.x, top, span.y)))
	root.set_meta("walls", walls)
	root.set_meta("solid", solid)
	# AD-197s: a casca que a câmera não toca: o beiral do telhado (0,2 de cada lado) e a cumeeira (acima da caixa nos telhados altos)
	root.set_meta("roof", _tops(root, cells, height, roof, wall_materials.values()))
	var roof_top: float = (float(made.wall_top) + float(made.rise) + float(made.thick) * 2.4) if rectangular else height + 0.62
	var eave_shell := maxf(Grid.units(ROOF_EAVE_M), float(made.get("eave", 0.0))) # #540: a palha e as quatro águas saem mais
	root.set_meta("shell", AABB(Vector3(min_cell.x - eave_shell, 0, min_cell.y - eave_shell), Vector3(span.x + eave_shell * 2.0, maxf(height + Dress.u(0.9), roof_top + Dress.u(0.1)), span.y + eave_shell * 2.0)))
	return root


## #692: o que está de pé para o corpo em voo, o fio e as feridas, tirado do que foi desenhado: até onde a parede sobe e as peças do telhado.
static func _tops(root: Node3D, cells: Dictionary, height: float, roof: Material, walls: Array) -> Dictionary:
	var tiles: Array = []
	var stacks: Array = [] # #953: a chaminé e o que mais há acima da parede: quem anda no telhado dá a volta
	var fronts: Array = [] # e o que está encostado na fachada: quem sobe por ela passa por fora
	var base := 0.0
	var dress := root.get_node_or_null("Dress")
	for child in root.get_children() + (dress.get_children() if dress != null else []):
		if not child is MeshInstance3D:
			continue
		if child.material_override == roof and not child.mesh is BoxMesh: # pelo material: o Godot troca o nome das peças repetidas
			tiles.append([child.mesh, child.transform])
		elif child.material_override in walls and child.mesh is BoxMesh:
			base = maxf(base, (child.transform * child.get_aabb()).end.y)
		elif child.material_override in walls:
			continue # a empena
		else:
			var box: AABB = child.transform * child.get_aabb()
			var over := cells.has(Vector2i(floori(child.position.x), floori(child.position.z)))
			if over and child.position.y > height * 0.5:
				stacks.append(box)
			if not over and child.get_parent() == dress or box.position.y < height and _stands_out(box, cells):
				fronts.append(box)
	return {"cells": cells, "base": base if base > 0.0 else height, "tiles": tiles, "top": height, "stacks": stacks, "fronts": fronts}


const FLUSH := 0.06 ## u: o friso, o vidro e a folha da porta saem até isto da parede, e quem escala tem folga para eles
## #1067: a peça posta direto na casa (o poste, a lâmpada, a veneziana que passa da quina) sai de alguma parede e é mais alta que o degrau?
static func _stands_out(box: AABB, cells: Dictionary) -> bool:
	if box.end.y < 0.15:
		return false
	for corner in 4:
		var at := Vector2(box.position.x if corner & 1 else box.end.x, box.position.z if corner & 2 else box.end.z)
		var cell := Vector2i(at.floor())
		if cells.has(cell):
			continue
		for step: Vector2i in DIRS:
			var face := (Vector2(cell) + Vector2(0.5, 0.5) - Vector2(step) * 0.5).dot(Vector2(step))
			if cells.has(cell - step) and at.dot(Vector2(step)) - face > FLUSH:
				return true
	return false


## #226: a parede de fora desenhada onde o motor diz (uma por aresta da borda, painel fino rente à borda por dentro) e a porta no vão que o motor
## deixa aberto (verga, laterais e folha). Devolve onde a porta abre ({door_at, door_out}; INF sem porta). Preenche `windows`, `walls` e `solid`.
func _edge_walls(root: Node3D, info: Dictionary, cells: Dictionary, height: float, wall_materials: Dictionary, trim: Material, door: Material,
		step: Material, window_mat: Material, windows: Array, walls: Array, solid: Array, made: Dictionary, corner: Vector2i, home: bool, pane_scale := 1.0, form := {}) -> Dictionary:
	var tall: bool = Tower.takes(info, form) and not made.is_empty() # #1369: só o térreo por peça; do primeiro andar para cima, uma caixa só
	var floors: int = 1 if tall else int(info.floors)
	var chosen: Dictionary = form.get("windows", {}) # #1365
	var found := {"door_at": Vector3.INF, "door_out": Vector3(0, 0, 1)}
	var wall_top: float = Urban.ground(int(info.floors), String(form.get("urban", {}).get("kind", ""))) if tall else float(made.get("wall_top", height)) # #540: a parede desenhada vai até o beiral; a colisão segue a altura do motor
	var finish: String = made.get("finish", "plain") if home else "plain"
	var beam: Material = _shared_flat(Forms.TIMBER, Detail.PLANKS) if finish == "timber" else trim
	var shutter: Material = _shared_flat(Forms.shutter_color(int(info.id)), Detail.BOARDS) if finish in ["planks", "plaster"] else null
	var blind: Dictionary = _blind[int(info.id)][1] if _blind.has(int(info.id)) else {} # #965
	var panels := WallPanels.panels(info.walls, cells, info.cell)
	var sides := {} # os painéis de fachada: a tampa entre dois vizinhos ninguém vê
	for panel in panels:
		sides[[panel.cell, panel.outward]] = true
	for panel in panels:
		var rect: Rect2 = panel.rect
		var center := Vector3(rect.get_center().x * Grid.CELL, 0.0, rect.get_center().y * Grid.CELL)
		var inner: Vector2i = panel.cell
		var outward: Vector2i = panel.outward
		var material: int = int(panel.material)
		var size := Vector3(rect.size.x * Grid.CELL, height, rect.size.y * Grid.CELL)
		var next := Vector2i(absi(outward.y), absi(outward.x)) # a vizinha ao longo da fachada
		var ends := 0
		if outward != Vector2i.ZERO:
			for side: Vector2i in [next, -next]:
				if sides.has([inner + side, outward]):
					ends |= face_bit(Vector3(side.x, 0, side.y))
		walls.append(AABB(Vector3(rect.position.x * Grid.CELL, 0, rect.position.y * Grid.CELL), size))
		solid.append(AABB(Vector3(rect.position.x, 0, rect.position.y), Vector3(rect.size.x, height, rect.size.y)))
		var free_level: int = blind.get(Vector4i(inner.x, inner.y, outward.x, outward.y), -1) # #965: abaixo dele, a janela está tapada pelo prédio colado
		var shared := free_level >= 0
		var back := Vector3(outward.x, 0, outward.y) * (Forms.SETBACK if shared and free_level < floors else 0.0)
		_box(root, Vector3(size.x, wall_top, size.z) - back.abs(), center + Vector3(0, wall_top / 2.0, 0) - back / 2.0, wall_materials.get(material, wall_materials[0]))
		_box(root, Vector3(size.x + 0.04, 0.12, size.z + 0.04), center + Vector3(0, 0.06, 0), trim, ends | BELOW, "Trim") # rodapé
		for level in range(1, floors):
			if finish != "modern" and level * Grid.floor_height() < wall_top - 0.1:
				_box(root, Vector3(size.x + 0.03, 0.07, size.z + 0.03), center + Vector3(0, level * Grid.floor_height(), 0), beam, ends, "Trim") # friso entre andares
		if outward == Vector2i.ZERO:
			continue
		var face := Vector3(outward.x, 0, outward.y)
		var thickness: float = size.x if outward.x != 0 else size.z
		var along := Vector3(absf(face.z), 0, absf(face.x))
		if finish == "timber" and material != 0: # enxaimel: o esteio na emenda dos painéis e a viga do beiral
			var post_at := center + face * (thickness / 2.0 - 0.025) + Vector3(0, wall_top / 2.0, 0)
			var reach := along * (size.x + size.z - thickness) / 2.0
			_box(root, Vector3(0.09, wall_top, 0.09), post_at - reach, beam, face_bit(-face) | BELOW | ABOVE, "Trim")
			if not cells.has(inner + Vector2i(int(along.x), int(along.z))): # a última da fachada fecha o canto
				_box(root, Vector3(0.09, wall_top, 0.09), post_at + reach, beam, face_bit(-face) | BELOW | ABOVE, "Trim")
			_box(root, Vector3(size.x + 0.03, 0.1, size.z + 0.03), center + Vector3(0, wall_top - 0.05, 0), beam, ends | ABOVE, "Trim")
		var on_gable: bool = not made.is_empty() and (outward.x != 0) == bool(made.axis_x)
		var v := 0.0 if made.is_empty() else (center.z - corner.y - float(made.span) / 2.0 if made.axis_x else float(made.span) / 2.0 - (center.x - corner.x))
		if tall and Urban.sells(form) and not shared: # #1369: a vitrine corrida no térreo
			var high: float = Urban.sign_low(int(info.floors), String(form.urban.kind)) - 0.06 - Grid.units(0.35) # do rodapé ao letreiro
			var glass := _box(root, along * (size.x + size.z - thickness - 0.1) + Vector3(0, high, 0) + face.abs() * 0.04,
				center + Vector3(0, Grid.units(0.35) + high / 2.0, 0) + face * (thickness / 2.0 + 0.005), Urban.vitrine(form))
			glass.name = "ShopWindow"
			continue
		if tall and String(form.get("urban", {}).get("kind", "")) == "gazette": # #1504: os arcos no lugar da vitrine
			if not shared:
				Urban.Gazette.arches(root, center + face * thickness / 2.0, face, size.x + size.z - thickness, wall_top - 0.15, _shared_flat)
			continue
		if not form.get("country", {}).is_empty(): # #1369: as janelas são as de `country_front.gd`
			continue
		for level in range(maxi(free_level, 0), floors):
			var pane := Grid.units(Grid.window_meters * pane_scale) # ADR-0052: janela e peitoril em metros do motor; #218: a técnica a aumenta
			var lintel_y := level * Grid.floor_height() + Grid.units(Grid.window_sill_meters) + pane
			if finish == "timber" and lintel_y > wall_top and lintel_y - pane < wall_top: # #575: a viga do beiral não cruza a janela do sótão
				lintel_y = wall_top + pane + 0.03
			var attic := lintel_y > wall_top # #540: o andar do sótão só tem janela na empena, onde ela cabe sob o telhado
			if attic and (not on_gable or minf(Forms.wall_reach(made, true, v - pane * 0.5), Forms.wall_reach(made, true, v + pane * 0.5)) < lintel_y + 0.08):
				continue
			if Dress.Looks.wants(chosen, level, String(panel.get("edge", "")), (attic and absf(v) <= 0.55) or Scenery.cell_hash(inner, level * 4 + DIRS.find(outward) + 11) < 0.5): # #1365
				if shutter != null and not attic and not shared: # venezianas abertas dos dois lados (na divisa não: abririam sobre o vizinho)
					for side: float in [-1.0, 1.0]:
						_box(root, along * pane * 0.42 + Vector3(0, pane * 1.08, 0) + face.abs() * 0.05,
							center + Vector3(0, lintel_y - pane / 2.0, 0) + face * (thickness / 2.0 + 0.01) + along * side * pane * 0.74, shutter, face_bit(-face), "Trim")
				var window := _box(root, Vector3(pane if outward.x == 0 else 0.04, pane, pane if outward.y == 0 else 0.04),
					center + Vector3(0, lintel_y - pane / 2.0, 0) + face * (thickness / 2.0 + (PANE_FLUSH - 0.02 if shared else 0.012 if attic else 0.005)), window_mat)
				window.name = "Window"
				windows.append(window)
				if not root.has_meta("panes"): # #869: onde estão os vidros, para o clarão do fogo (sobrevive à junção das peças)
					root.set_meta("panes", [])
				root.get_meta("panes").append([window.position, face, pane, level])
	for opening in WallPanels.openings(info.doors, cells, info.cell):
		var span: Rect2 = opening.rect
		var cell: Vector2i = opening.cell
		var outward: Vector2i = opening.outward
		if outward == Vector2i.ZERO:
			continue
		var face := Vector3(outward.x, 0, outward.y)
		var door_w := Grid.units(Grid.door_width_meters) # ADR-0052: porta em metros do motor
		var door_h := Grid.units(Grid.door_meters)
		var middle := Vector3(span.get_center().x * Grid.CELL, 0.0, span.get_center().y * Grid.CELL)
		var along := Vector3(absf(face.z), 0, absf(face.x)) # eixo do vão
		var open_w := span.size.x * Grid.CELL if outward.y != 0 else span.size.y * Grid.CELL
		var depth := span.size.y * Grid.CELL if outward.y != 0 else span.size.x * Grid.CELL
		var wall_material: Material = wall_materials[_main_wall(info, cells)] # #540: a parede acima da porta é da mesma cor da vizinha (era sempre pedra)
		_box(root, Vector3(open_w if outward.y != 0 else depth, wall_top - door_h, depth if outward.y != 0 else open_w),
			middle + Vector3(0, door_h + (wall_top - door_h) / 2.0, 0), wall_material).name = "Lintel" # verga: a parede acima da porta
		for level in range(1, floors):
			var y := level * Grid.floor_height()
			if finish != "modern" and y < wall_top - 0.1 and y > door_h: # #540: o friso passa por cima da porta (era cortado no vão)
				_box(root, along * (open_w + 0.03) + face.abs() * (depth + 0.03) + Vector3(0, 0.07, 0), middle + Vector3(0, y, 0), beam, 0, "Trim")
		if finish == "timber" and _main_wall(info, cells) != 0:
			_box(root, along * (open_w + 0.03) + face.abs() * (depth + 0.03) + Vector3(0, 0.1, 0), middle + Vector3(0, wall_top - 0.05, 0), beam, 0, "Trim")
			for end: float in [-1.0, 1.0]: # os esteios da porta
				_box(root, Vector3(0.09, wall_top, 0.09), middle + along * end * (open_w / 2.0) + face * (depth / 2.0 - 0.025) + Vector3(0, wall_top / 2.0, 0), beam, 0, "Trim")
		var side := (open_w - door_w) / 2.0
		if side > 0.01:
			for lateral in [-1.0, 1.0]:
				_box(root, Vector3(side if outward.y != 0 else depth, door_h, depth if outward.y != 0 else side),
					middle + along * (lateral * (door_w + side) / 2.0) + Vector3(0, door_h / 2.0, 0), wall_material) # ombreira
		var outer := middle + face * (depth / 2.0)
		if found.door_at == Vector3.INF:
			found.door_at = outer
			found.door_out = face
		_box(root, Vector3(door_w if outward.x == 0 else 0.1, door_h, door_w if outward.y == 0 else 0.1), middle + Vector3(0, door_h / 2.0, 0) + face * (depth / 2.0), door).name = "Door"
		_box(root, Vector3(0.9 if outward.x == 0 else 0.3, 0.06, 0.9 if outward.y == 0 else 0.3), Grid.flat(cell, 0.03) + face * 0.78, step)
		_lamp_post(root, LampPosts.spot(cell, face, cells)) # #636: encostado na fachada, fora da porta e da calçada
	if tall:
		var plot := Vector2i(made.along, made.span) if made.axis_x else Vector2i(made.span, made.along)
		Tower.raise(root, info, form, corner, plot, height, found.door_out)
		Urban.hang(self, root, form, corner, plot, found.door_at, found.door_out, int(info.floors))
	return found


## #540: o material da maior parte da parede (motor: `material` de cada aresta; sem arestas, o das células).
static func _main_wall(info: Dictionary, cells: Dictionary) -> int:
	var count := {}
	for wall in info.get("walls", []):
		count[int(wall.get("material", 0))] = int(count.get(int(wall.get("material", 0)), 0)) + 1
	if count.is_empty():
		for cell in cells:
			count[cells[cell]] = int(count.get(cells[cell], 0)) + 1
	return MATERIAL_WALL_WOOD if int(count.get(MATERIAL_WALL_WOOD, 0)) > int(count.get(MATERIAL_WALL_STONE, 0)) else MATERIAL_WALL_STONE


static func _is_home(info: Dictionary, form: Dictionary) -> bool:
	return form.style == "dwelling" or (form.style == "" and info.type == -1)


## #540: o telhado (nó `Roof`) e a empena (`RoofGable`: cor da parede, mas abre e fica translúcida junto com o telhado).
func _roof(root: Node3D, made: Dictionary, corner: Vector2i, roof: Material, wall: Material, legacy: bool) -> void:
	var shapes := Forms.meshes(made)
	var span := Vector2(made.along, made.span) if made.axis_x else Vector2(made.span, made.along)
	for part: Array in [["Roof", shapes.roof, roof], ["RoofGable", shapes.gable, wall]]:
		if part[1] == null:
			continue
		var node := MeshInstance3D.new()
		node.name = part[0]
		node.mesh = part[1]
		node.material_override = part[2]
		node.position = Vector3(corner.x + span.x / 2.0, made.wall_top, corner.y + span.y / 2.0)
		if not made.axis_x:
			node.rotation.y = -PI / 2.0 # leva o eixo x da malha ao z do mundo e o vão (z) a -x: o mesmo sinal que `_roof_y` usa
		root.add_child(node)
	if legacy or made.finish != "timber" or shapes.gable == null:
		return
	var beam := _shared_flat(Forms.TIMBER, Detail.PLANKS) # enxaimel na empena: o tirante a meia altura
	for side: float in [-1.0, 1.0]:
		var y: float = float(made.rise) * 0.45
		var reach := Forms.width_at(made, y)
		var at := Vector2(side * (float(made.along) / 2.0 + 0.005), 0.0)
		var bar := _box(root, Vector3(0.05, 0.09, reach) if made.axis_x else Vector3(reach, 0.09, 0.05),
			Vector3(corner.x + span.x / 2.0, float(made.wall_top) + y, corner.y + span.y / 2.0) + (Vector3(at.x, 0, 0) if made.axis_x else Vector3(0, 0, at.x)), beam, 0, "RoofBeam")
		bar.name = "RoofBeam"


## A altura da face de cima do telhado num ponto da planta (chaminé e enfeite de telhado nascem dela); sem forma, a da parede.
static func _roof_y(made: Dictionary, corner: Vector2i, point: Vector2, height: float) -> float:
	if made.is_empty():
		return height
	var size := Vector2(made.along, made.span) if made.axis_x else Vector2(made.span, made.along)
	var from := point - Vector2(corner) - size / 2.0
	return float(made.wall_top) + float(made.thick) * 0.5 + (Forms.roof_at(made, from.x, from.y) if made.axis_x else Forms.roof_at(made, from.y, -from.x))


## #527: poste e lâmpada com malha compartilhada e poucas faces (a esfera padrão tinha 64x32 segmentos: 2 mil vértices numa lâmpada
## de 10 cm; mesclada ao prédio, pesava mais que o prédio inteiro).
static var _pole_mesh: CylinderMesh
static var _bulb_mesh: SphereMesh
var _post_material: StandardMaterial3D = _flat_material(Color("3d3a36"))


func _lamp_post(parent: Node3D, at: Vector3) -> void:
	if _pole_mesh == null:
		_pole_mesh = CylinderMesh.new()
		_pole_mesh.top_radius = 0.025
		_pole_mesh.bottom_radius = 0.035
		_pole_mesh.height = Grid.units(LampPosts.POLE_TALL_M)
		_pole_mesh.radial_segments = 10
		_pole_mesh.rings = 1
		_bulb_mesh = SphereMesh.new()
		_bulb_mesh.radius = Grid.units(LampPosts.BULB_M) # #636: cabe entre o poste e a parede
		_bulb_mesh.height = Grid.units(LampPosts.BULB_M) * 2.0
		_bulb_mesh.radial_segments = 16
		_bulb_mesh.rings = 8
		_pole_mesh.set_meta(Merge.SHARED, true)
		_bulb_mesh.set_meta(Merge.SHARED, true)
	var post := MeshInstance3D.new()
	post.mesh = _pole_mesh
	post.material_override = _post_material
	post.position = at + Vector3(0, Grid.units(LampPosts.POLE_TALL_M) / 2.0, 0)
	post.name = "LampPost"
	post.set_meta("part", "LampPost")
	parent.add_child(post)
	var spots: PackedVector2Array = parent.get_meta("lamp_posts", PackedVector2Array())
	spots.append(Vector2(at.x, at.z))
	parent.set_meta("lamp_posts", spots) # #636: onde o poste está (o índice `posts` e a gravação)
	var bulb := MeshInstance3D.new()
	bulb.mesh = _bulb_mesh
	bulb.material_override = lamp_material
	bulb.position = at + Vector3(0, LampPosts.bulb_y(), 0)
	bulb.name = "Lamp"
	bulb.set_meta("part", "Lamp")
	parent.add_child(bulb)


## `hidden` = as faces que ninguém vê (`face_bit`): a caixa nasce sem elas. `part` = o que a peça é, para o recorte (`part_name`).
func _box(parent: Node3D, size: Vector3, at: Vector3, material: Material, hidden := 0, part := "") -> MeshInstance3D:
	var node := MeshInstance3D.new()
	if part != "":
		node.set_meta("part", part) # #641: o nome repetido o Godot troca por "@MeshInstance3D@7"
	node.mesh = _box_mesh(size) if hidden == 0 else _open_box_mesh(size, hidden)
	node.material_override = material
	node.position = at
	parent.add_child(node)
	return node


## #527: uma fumaça para várias chaminés (o lote do quadrado): as partículas nascem em qualquer uma delas, na mesma conta de 12 por
## chaminé; a caixa de visibilidade cobre todas (a padrão, de 8 m em volta da origem, sumiria a fumaça longe da origem).
static func _smoke_at(points: PackedVector3Array) -> GPUParticles3D:
	var particles := _smoke(Vector3.ZERO)
	particles.amount = 12 * points.size()
	var image := Image.create(points.size(), 1, false, Image.FORMAT_RGBF)
	var box := AABB(points[0], Vector3.ZERO)
	for i in points.size():
		image.set_pixel(i, 0, Color(points[i].x, points[i].y, points[i].z))
		box = box.expand(points[i])
	var process := _smoke_process().duplicate() as ParticleProcessMaterial # rasa: a curva, a rampa e o desenho seguem os da cidade
	process.emission_shape = ParticleProcessMaterial.EMISSION_SHAPE_POINTS
	process.emission_point_texture = ImageTexture.create_from_image(image)
	process.emission_point_count = points.size()
	particles.process_material = process
	particles.visibility_aabb = AABB(box.position - Vector3(6.0, 0.5, 6.0), box.size + Vector3(12.0, 5.0, 12.0)) # #926: o vento forte leva a fumaça a ~6 unidades
	return particles


## #536: a fumaça é a mesma em toda chaminé: o material das partículas (com a curva e a rampa) e a bolinha desenhada nascem uma vez
## para a cidade. Antes cada lote e cada chaminé criava os seus (15–20 ms por lote ao entrar na cidade: texturas da curva e da rampa).
## O material das partículas fica por referência fraca: quem o mantém vivo são as fumaças e o desenho dos prédios (`_smoke_keep`). Preso
## num `static` forte ele sobrevivia ao fim do jogo e era solto depois de o Godot desligar os materiais de partícula (o Linux abortava).
static var _smoke_shared: WeakRef
static var _puff: WeakRef
var _smoke_keep: Array = [_smoke_process(), _smoke_puff()] ## entrar na cidade não refaz material nem bolinha (enquanto o desenho existe)


static func _smoke_process() -> ParticleProcessMaterial:
	var shared: ParticleProcessMaterial = _smoke_shared.get_ref() if _smoke_shared != null else null
	if shared == null:
		var process := ParticleProcessMaterial.new()
		process.direction = Vector3.UP # #926: sem vento a fumaça sobe reta; `blow` a inclina pelo vento do motor
		process.spread = 12.0
		process.initial_velocity_min = 0.25
		process.initial_velocity_max = 0.45
		process.gravity = Vector3(0, SMOKE_LIFT, 0)
		process.scale_min = 0.5
		process.scale_max = 1.1
		var curve := Curve.new()
		curve.add_point(Vector2(0, 0.3))
		curve.add_point(Vector2(1, 1.6))
		var scale_texture := CurveTexture.new()
		scale_texture.curve = curve
		process.scale_curve = scale_texture
		var fade := Gradient.new()
		fade.set_color(0, Color(0.85, 0.85, 0.85, 0.55))
		fade.set_color(1, Color(0.85, 0.85, 0.85, 0.0))
		var ramp := GradientTexture1D.new()
		ramp.gradient = fade
		process.color_ramp = ramp
		_smoke_shared = weakref(process)
		shared = process
	return shared


const SMOKE_LIFT := 0.05
const SMOKE_NIGHT := 0.35 ## o brilho da fumaça à noite (de dia, 1): ela não tem luz própria
var smoke_push := Vector2.ZERO ## testável: para onde o vento do motor leva a fumaça (`Look.wind_push`)


## #926: o vento do motor na fumaça de todas as chaminés: ela sai inclinada e é levada. Só uniformes; nada é refeito.
func blow(push: Vector2) -> void:
	if push.is_equal_approx(smoke_push):
		return
	smoke_push = push
	for process: ParticleProcessMaterial in [_smoke_process()] + batches.smoke_processes():
		lean(process, push)


static func lean(process: ParticleProcessMaterial, push: Vector2) -> void:
	process.direction = Vector3(push.x * 2.0, 1.0, push.y * 2.0).normalized()
	process.gravity = Vector3(push.x, SMOKE_LIFT, push.y)


## A luz do dia (0 a 1): a fumaça escurece com a rua.
func set_smoke_light(light: float) -> void:
	var puff_material := _smoke_puff().material as StandardMaterial3D
	var now := snappedf(lerpf(SMOKE_NIGHT, 1.0, clampf(light * 2.0, 0.0, 1.0)), 0.02)
	if not is_equal_approx(puff_material.albedo_color.r, now):
		puff_material.albedo_color = Color(now, now, now)


static func _smoke_puff() -> SphereMesh:
	var puff: SphereMesh = _puff.get_ref() if _puff != null else null
	if puff == null:
		puff = SphereMesh.new()
		puff.radius = 0.12
		puff.height = 0.24
		puff.radial_segments = 8
		puff.rings = 4
		var puff_material := StandardMaterial3D.new()
		puff_material.vertex_color_use_as_albedo = true
		puff_material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		puff_material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		puff.material = puff_material
		_puff = weakref(puff)
	return puff


static func _smoke(at: Vector3) -> GPUParticles3D:
	var particles := GPUParticles3D.new()
	particles.name = "Smoke"
	particles.position = at
	particles.amount = 12
	particles.lifetime = 3.5
	particles.local_coords = false
	particles.process_material = _smoke_process()
	particles.draw_pass_1 = _smoke_puff()
	return particles


## #527: material de cor lisa das peças do prédio, um por cor para a cidade inteira (antes, seis materiais novos por prédio).
static var _flats: Dictionary = {}
static var _boxes: Dictionary = {}


## #1320: com `kind` (camada de `material_detail.gd`) a peça tem o relevo do material dela.
static func _shared_flat(color: Color, kind := 0) -> Material:
	if kind > 0:
		return Solid.of(color, kind)
	if not _flats.has(color):
		if _flats.size() >= Solid.KEPT:
			_flats.clear()
		var material := StandardMaterial3D.new()
		material.albedo_color = color
		material.roughness = 0.9
		_flats[color] = material
	return _flats[color]


## #527: caixa por tamanho, compartilhada (cada peça criava a sua BoxMesh: um recurso do servidor de render por janela).
static func _box_mesh(size: Vector3) -> BoxMesh:
	if not _boxes.has(size):
		var mesh := BoxMesh.new()
		mesh.size = size
		mesh.set_meta(Merge.SHARED, true)
		_boxes[size] = mesh
	return _boxes[size]


const ABOVE := 4 ## `face_bit(Vector3.UP)`
const BELOW := 8
static var _open_boxes: Dictionary = {} ## [medida, faces tiradas] -> ArrayMesh


## O bit da face da caixa que olha para `dir` (um eixo).
static func face_bit(dir: Vector3) -> int:
	return (1 if dir.x > 0.5 else 0) | (2 if dir.x < -0.5 else 0) | (4 if dir.y > 0.5 else 0) | (8 if dir.y < -0.5 else 0) \
		| (16 if dir.z > 0.5 else 0) | (32 if dir.z < -0.5 else 0)


## #540: a caixa sem as faces encostadas noutra peça ou no chão (rodapé, friso, viga, esteio, veneziana: metade dos vértices deles).
static func _open_box_mesh(size: Vector3, hidden: int) -> ArrayMesh:
	var key := [size, hidden]
	if not _open_boxes.has(key):
		var whole := MeshArrays.loose(_box_mesh(size))
		var v := PackedVector3Array()
		var n := PackedVector3Array()
		for i in whole[0].size():
			if face_bit(whole[1][i]) & hidden == 0:
				v.append(whole[0][i])
				n.append(whole[1][i])
		var arrays := []
		arrays.resize(Mesh.ARRAY_MAX)
		arrays[Mesh.ARRAY_VERTEX] = v
		arrays[Mesh.ARRAY_NORMAL] = n
		var mesh := MeshArrays.mesh_from(arrays)
		mesh.set_meta(Merge.SHARED, true)
		_open_boxes[key] = mesh
	return _open_boxes[key]


func _flat_material(color: Color) -> StandardMaterial3D:
	var material := StandardMaterial3D.new()
	material.albedo_color = color
	material.roughness = 0.9
	return material
