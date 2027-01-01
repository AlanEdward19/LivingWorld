extends Node3D
## NPCs do escopo: um NpcActor por pessoa, movido e posado pelo que a store recebe. Anima só o que se vê (LOD):
## dentro do raio da câmera monta a pose completa (alternando metades em multidões); fora só interpola a posição.
## Corpo pelo estado (ADR-0047 etapa 3): o `observable` do escopo (idade, altura, ofício, gravidez, doença, luto, carga)
## vai para TODOS os NPCs, não só para quem teve a ficha lida. Ação com alvo: quem conversa vira para o outro e uma linha
## discreta liga os dois (um MultiMesh, refeito 4x por segundo); quem trabalha vira para a oficina.
## Rota (AD-181): quem viaja anda célula a célula pela `npc.route`, chegando no `routeArrivalTick` pelo relógio do mundo
## (`clock`); enquanto anda, sai do espalhamento da célula de partida e entra no da chegada quando o motor o move.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const LyingPeople := preload("res://Scenes/render/lying_people.gd")
const HouseRoom := preload("res://Scenes/render/house_room.gd")
const NpcFigure := preload("res://Scenes/npc_figure.gd")
const Grid := preload("res://Scenes/grid.gd")
const CombatPose := preload("res://Scenes/combat_pose.gd")
const SpeedNotice := preload("res://Scenes/speed/speed_notice.gd")
const RouteClock := preload("res://Scenes/route_clock.gd")
const RouteWalk := preload("res://Scenes/route_walk.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const FarMerge := preload("res://Scenes/render/npc_far_merge.gd")
const PoseLod := preload("res://Scenes/render/pose_lod.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")
const LoadSpot := preload("res://Scenes/load_spot.gd")
const SideRoom := preload("res://Scenes/render/side_room.gd")
const GiveWay := preload("res://Scenes/render/give_way.gd")
const CavePlaces := preload("res://Scenes/cave_places.gd")
const SkipVeil := preload("res://Scenes/skip_veil.gd")
const SkinLight := preload("res://Scenes/people/skin_light.gd")
const DesignMesh := preload("res://Scenes/render/design_mesh.gd")

const OVER_FLOOR := 1.0 ## altura de um andar (a mesma do `building_renderer.gd`): quem passa por cima anda no telhado
const STEP_SECONDS := 1.0 ## duração visual de um passo; o servidor decide a posição, o cliente só interpola
const WALK_MPS := 1.4 ## #597: o passo de referência do motor (`WorldScale.ReferenceWalkMps`) para quem muda de célula sem rota conhecida
const LINK_SECONDS := 0.25
const WORK := 2
const SLEEP := 1
const SOCIALIZE := 3
## #640 (AD-411): a linha de conversa só liga quem está ao alcance da voz de conversa (3 m). O motor diz "conversando com fulano" também
## de quem ainda vai até ele (ou com o cônjuge do outro lado da vila): a linha entre os dois virava um feixe de centenas de metros
## cruzando casas e a câmera. Longe, nada se desenha (quem conversa já se vira para o outro quando chega).
const TALK_REACH_M := 3.0
static func talk_reach() -> float: return Grid.units(TALK_REACH_M)

var store
var labels
var catalog ## AssetCatalog (modelo por profissão e idade); nulo = corpo base
var model_of: Callable = func(_id: int) -> Dictionary: return {} ## {profession, age} conhecidos, vazio se não
var design_of: Callable = func(_id: int) -> Variant: return null ## corpo de /designs/{id} já lido (cor do recipiente)
var request_design: Callable = func(_id: int) -> void: pass ## pede o design uma vez (o reader guarda para sempre)
var building_point: Callable = func(_id: int) -> Vector3: return Vector3.INF ## centro do prédio (alvo "oficina")
var clock = RouteClock.new() ## hora do mundo contínua (o app sincroniza pelo relógio; a store, pelo tick do delta)
var nodes: Dictionary = {} ## id -> NpcActor (o WorldView expõe o mesmo dicionário como npc_nodes)
var selected := -1
var detail_zoom := false ## LOD "perto": o app liga quando a câmera está bem próxima
var _frame := 0
var far_merge := FarMerge.new() ## #527: de longe, na multidão, cada pessoa é uma malha só
var pose_lod := PoseLod.new() ## #564: quem posa em cada quadro, pelo tamanho na tela
var _beat := 1.0 / 60.0 ## #1188: quanto dura um quadro, na média
var full_posed := 0 ## testável: poses completas (perto da câmera) no último quadro
var lod_posed := 0 ## testável: poses de quem não está perto no último quadro (no máximo PoseLod.BUDGET)
var _lod_cursor := -1
var _hovered := -1
var _links: MultiMeshInstance3D
var _link_clock := 0.0
var link_pairs: Array = [] ## [[a, b]] desenhados agora (testável)
var cell_members: Dictionary = {} ## célula -> [ids] (quem divide a célula se espalha dentro dela)
## #637 (AD-411): quem o motor põe na célula de uma fonte (buscar água, beber) fica na beira dela, do lado seco, não em pé dentro da água
## desenhada. Só desenho: a célula é a do motor. `BANK_M` = a fonte com a margem desenhada (~0,54 célula, 0,8 m) mais meio corpo.
const BANK_M := 1.05
var _springs: Dictionary = {} ## célula de fonte -> direção (Vector2i) da vizinha seca onde se fica
var _springs_key := -1
const PERSONAL_M := 0.9 ## AD-197r: distância mínima entre dois corpos parados desenhados (a largura do boneco com os braços); AD-197s4: em metros do motor
const AVOID_RADIUS_M := 1.05 ## quem anda contorna o parado que passa a menos disto (metros)
const AVOID_MAX_M := 1.2
const REACT_CELLS := 0.13 ## #660: em células de desvio, o tempo entre duas olhadas (STEER_EVERY quadros a 30 qps, 0,27 s, a AVOID_MPS)
static func personal() -> float: return Grid.units(PERSONAL_M)
static func avoid_radius() -> float: return Grid.units(AVOID_RADIUS_M)
static func avoid_max() -> float: return Grid.units(AVOID_MAX_M)
const SETTLE := 0.3 ## #653: células que o corpo ainda anda enquanto acaba de chegar ao desvio (o fim dele é amortecido)
const STILL_EVERY := 16 ## quadros entre refazer o índice de quem está parado, a 30 qps (duas voltas de `_every`, e nunca mais que estes)
const STEER_EVERY := 8 ## cada pessoa andando reavalia o desvio a cada tantos quadros (escalonado por id), a 30 qps
var _every := STEER_EVERY ## #653: ... no ritmo de agora: 4, 8 ou 16 quadros, para olhar a cada LOOK_S segundos, e não a cada tantos quadros
var _rhythm := 1.0 / 30.0 ## segundos por quadro, amaciado
var _ids: Array = [] ## ids na hora de refazer o índice (a fatia de cada quadro)
var _still: Dictionary = {} ## (célula de 0,5) -> [posições de quem está parado e desenhado]
const PASS_M := 0.7 ## #653: quem anda no mesmo rumo a menos disto (m) de outro passa pela esquerda dele (menos que FILE_M: a fila não se abre)
const BODY_M := 0.45 ## #653: a largura de um corpo com folga: com outro à frente nesta faixa, espera abrir FOLLOW_M antes de seguir
const FOLLOW_M := 0.8
const OVERTAKE_M := 1.1 ## #653: quem é mesmo mais rápido (5%) começa a passar antes de FOLLOW_M: senão seguia atrás para sempre
const MEET_MIN_M := 0.414 ## na rua reta a faixa já deixa 0,42 m entre os dois: a partir disto (m) ninguém sai dela
const MEET_SPARE := 0.06 ## células: a folga além de um corpo (na virada a faixa some por um instante)
const MEET_AHEAD := 1.8 ## quantos corpos de desvio ainda cabem fazer até o encontro mais distante que se olha
const MEET_TAIL_S := 0.05 ## segundos reais que o desvio, amortecido, chega depois da conta
const MEET_SIDE := 1.3 ## células para cada lado do caminho em que se procura quem vem (a ida e a volta na diagonal distam uma)
const MEET_MAX_X := 30.0 ## #1125: acima disto (segundos de mundo por segundo real) o cruzamento dura menos de um quadro: não se procura quem vem de frente
const STEER_MAX_X := 300.0 ## #653: acima da velocidade mais alta da régua (o pulo do tempo) quem anda faz mais de 7 m por quadro: não há desvio que se veja
const MEET_CLOSE_M := 0.35 ## com menos que isto (m) entre os dois, já abertos, um espera o outro passar
const PASS_LEFT_M := 0.55 ## ... para o meio da rua: a faixa da direita (LANE) menos isto ainda é dentro da própria célula
const LEVEL_M := 1.5 ## quem está mais alto ou mais baixo que isto (o telhado, a laje, quem voa) não é estorvo nem fila
const ONCOMING_M := 20.0 ## até onde se olha quem vem de frente antes de tomar a faixa dele, e a folga (m) para voltar à sua
const ONCOMING_SPARE_M := 3.0
const PASS_BUCKET := 2.0 ## células: o balde de quem anda (maior que PASS_M: quase sempre só um ou dois a olhar)
static var _blocker := INF ## #653: de quem o último `steer_away` desviou: a que distância de lado e à frente está (INF = ninguém), e quem é
static var _blocker_along := 0.0
static var _blocker_id := -1
const ASIDE_M := 0.55 ## #653: quem dá passagem fica a isto (m) do caminho de quem passa: o corpo com folga
const ASIDE_NEAR := 2.5 ## ... e só volta quando ninguém que ainda vai passar pelo lugar dele está a menos disto (células)
const ASIDE_AGAIN := 64 ## quadros até procurar lugar de novo para quem não tinha para onde ir
const LOOK_S := 0.27 ## segundos reais entre duas olhadas de quem anda (`_every` quadros)
const REACT_MAX := 3.0 ## células: até onde o ritmo do mundo alonga o olhar (a 10×, 2,5); mais depressa que isso o corpo salta metros por quadro
const STAND_S := 0.6 ## quem espera fica de pé este tanto (s reais) a cada olhada: cobre a próxima mesmo a 15 qps
var _aside: Dictionary = {} ## #653: id -> o lugar (Vector2) de quem deu um passo para o lado
var _no_aside: Dictionary = {} ## id -> quadro em que se volta a procurar
var _view_center := Vector3.ZERO ## a vista deste quadro (`_in_view`)
var _view_radius := INF
var _walkers: Dictionary = {} ## #653: balde de PASS_BUCKET -> bonecos que andam por rota (refeito com `_still`)
const FILE_M := 0.9 ## #653: entre duas pessoas que saem juntas da mesma porta (m): um corpo e meio
var _leaving: Dictionary = {} ## #653: porta e instante da saída -> ids que ganharam rota neste quadro, para entrarem na fila (`_line_up`)
var _files: Dictionary = {} ## #653: porta e instante da saída -> a caminhada do último da fila (quem chega depois vai atrás dele)
var _finishing: Dictionary = {} ## #597: id -> célula de chegada de quem o motor já pôs no destino e ainda anda o fim da rota no passo dele
var ground_probe := Callable() ## #611: (ponto do mundo) -> altura do chão desenhado ou NAN (o plano); o world_view liga
var ground_zone = null ## #611: as células com relevo: fora delas ninguém pergunta o chão
var posts = null ## #636: os postes de lampião (LampPosts do building_renderer; o world_view liga)
var nature := Callable() ## #1188: (célula) -> Array[Rect2], os troncos e as pedras em volta (o world_view liga)
var room := SwingRoom.new() ## #673: as cercas e paredes em volta de quem trabalha
var _left: Dictionary = {} ## #782: id -> onde estava à vista quem saiu do desenho neste quadro (o retrato novo o refaz noutro lugar)
var _skip_left := 0.0 ## #782: o pulo do tempo ainda vale por tantos segundos (`skip_veil.gd`)
var _pace: Dictionary = {} ## #597: id -> m/s de mundo da última perna (o passo da pessoa: corpo, idade, carga) para o passo sem rota


## Lugar de cada um numa célula dividida, SÓ no desenho (a célula é a do motor): sozinho no centro; em grupo, até 6 num anel que deixa
## `PERSONAL` entre vizinhos; acima disso, o centro e anéis hexagonais (6, 12, 18...) também a `PERSONAL` ou mais. A vaga preferida é
## `id % vagas`; conflito vai para a próxima livre, na ordem dos ids: estável enquanto o grupo é o mesmo. Nada aleatório.
static func spread_offsets(ids: Array) -> Dictionary:
	var out := {}
	if ids.size() <= 1:
		for id in ids:
			out[id] = Vector3.ZERO
		return out
	var sorted := ids.duplicate()
	sorted.sort()
	var count := sorted.size()
	var taken := {}
	for id in sorted:
		var slot := posmod(int(id), count)
		while taken.has(slot):
			slot = (slot + 1) % count
		taken[slot] = true
		out[id] = slot_point(count, slot)
	return out


## #637: a beira da fonte na célula (a direção da vizinha seca, em ordem fixa: sul, leste, norte, oeste), ou nulo se a célula não é fonte.
func spring_bank(cell: Vector2i) -> Variant:
	if store == null:
		return null
	var key: int = int(store.terrain_rev) * 1000003 + store.rivers.size()
	if key != _springs_key:
		_springs_key = key
		_springs = {}
		var springs: Dictionary = Water.split(store.rivers).springs
		for at: Vector2i in springs:
			for side in [Vector2i(0, 1), Vector2i(1, 0), Vector2i(0, -1), Vector2i(-1, 0)]:
				if not store.rivers.has(at + side):
					_springs[at] = side
					break
	return _springs.get(cell)


## #637: na fonte, um ao lado do outro na beira seca (a `PERSONAL` entre vizinhos), de frente para a água; a ordem é a dos ids.
static func bank_offsets(ids: Array, side: Vector2i) -> Dictionary:
	var out := {}
	var sorted := ids.duplicate()
	sorted.sort()
	var out_dir := Vector3(side.x, 0, side.y)
	var along := Vector3(-side.y, 0, side.x)
	for k in sorted.size():
		out[sorted[k]] = out_dir * Grid.units(BANK_M) + along * (float(k) - (sorted.size() - 1) * 0.5) * personal()
	return out


## #788: a fila diante da mesa de uma barraca da feira (`side` = o lado da mesa): dois à frente, um atrás deles, dois, um… Ninguém fica a menos de 0,6 m
## de outro, nem de quem está na barraca da célula vizinha. Quem compra vem antes de quem só parou ali; em cada grupo, a ordem é a dos ids.
const QUEUE_SIDE_M := 0.375
const QUEUE_ROW_M := 0.5
static func queue_offsets(buyers: Array, others: Array, side: Vector2i) -> Dictionary:
	var first := buyers.duplicate()
	first.sort()
	var rest := others.duplicate()
	rest.sort()
	var sorted := first + rest
	var out := {}
	var back := Vector3(-side.x, 0, -side.y)
	var along := Vector3(-side.y, 0, side.x)
	var row := 0
	var at := 0
	while at < sorted.size():
		if row % 2 == 1 or sorted.size() == 1: # um só, no meio
			out[sorted[at]] = back * Grid.units(QUEUE_ROW_M) * row
			at += 1
		else:
			for k in mini(2, sorted.size() - at):
				out[sorted[at + k]] = back * Grid.units(QUEUE_ROW_M) * row + along * Grid.units(QUEUE_SIDE_M) * (1.0 if k == 1 else -1.0)
			at += 2
		row += 1
	return out


## #788: os lugares de quem está numa célula de barraca da feira, ou nulo se ninguém ali está comprando nela.
func stall_offsets(cell: Vector2i, members: Array) -> Variant:
	if store == null:
		return null
	var side := Vector2i.ZERO
	var buyers: Array = []
	var others: Array = []
	for id in members:
		var target: Variant = store.npcs.get(id, {}).get("target")
		if target is Dictionary and target.get("kind") == "stall":
			var parts := String(target.id).split(",")
			side = Vector2i(int(parts[0]), int(parts[1])) - cell if parts.size() == 2 else side
			buyers.append(id)
		else:
			others.append(id)
	return queue_offsets(buyers, others, side) if side != Vector2i.ZERO else null


## Posição da vaga `slot` de um grupo de `count`: anel único até 6; depois centro + anéis de 6, 12, 18... (hexagonal).
static func slot_point(count: int, slot: int) -> Vector3:
	if count <= 6:
		var radius := personal() * 0.5 / sin(PI / count)
		var angle := TAU * float(slot) / count + PI / 6.0 * (count % 2)
		return Vector3(cos(angle), 0, sin(angle)) * radius
	if slot == 0:
		return Vector3.ZERO
	var ring := 1
	var first := 1
	while slot >= first + 6 * ring:
		first += 6 * ring
		ring += 1
	var in_ring := 6 * ring
	var theta := TAU * float(slot - first) / in_ring
	return Vector3(cos(theta), 0, sin(theta)) * (personal() * ring)


static func _key(x: float, z: float) -> Vector2i:
	var radius := avoid_radius()
	return Vector2i(floori(x / radius), floori(z / radius))


## #653: num computador lento, 8 quadros são o dobro do tempo: quem anda via tarde quem vinha de frente e o atravessava. A volta tem 4, 8 ou
## 16 quadros (um dobro do outro: na troca ninguém perde a vez por mais de uma volta), a que fica mais perto de LOOK_S sem passar muito dele.
func _keep_rhythm(delta: float) -> void:
	_rhythm = lerpf(_rhythm, clampf(delta, 0.001, 0.1), 0.1)
	_every = STEER_EVERY / 2 if _rhythm > 1.0 / 24.0 else (STEER_EVERY * 2 if _rhythm < 1.0 / 48.0 else STEER_EVERY)


## AD-197r: quem anda contorna quem está parado (só no desenho). Índice de parados refeito a cada duas voltas; cada pessoa
## andando reavalia a cada `_every` quadros (uma fatia por quadro): o desvio é lateral, do lado oposto ao do obstáculo, e some nas pontas
## do trecho (chega no lugar exato). O estado do motor não é tocado.
func _separate() -> void:
	if _frame % mini(_every * 2, STILL_EVERY) == 0: # quem para de repente entra aqui: a mais quadros por segundo, não mais tarde que antes
		_still.clear()
		_walkers.clear()
		_ids = nodes.keys()
		var radius := avoid_radius() # uma conversão pela volta inteira: a cidade toda passa aqui num quadro só
		for id in _ids:
			var actor = nodes[id]
			if actor.aloft: # quem está no ar não é estorvo de quem anda
				continue
			var at: Vector3 = actor.position
			var walk = actor.walk
			var walks: bool = walk != null and not walk.done and not actor.driven
			if walks:
				_walkers.get_or_add(Vector2i(floori(at.x / PASS_BUCKET), floori(at.z / PASS_BUCKET)), []).append(actor)
			if not walks or walk.waiting: # parado; ou, #653, de pé à espera da vez de sair: quem passa contorna
				_still.get_or_add(Vector2i(floori(at.x / radius), floori(at.z / radius)), []).append(Vector4(at.x, 0.0, at.z, float(id)))
				if walk == null and actor._t < 1.0 and not actor.driven: # #653: no meio de um passo curto: é onde está e onde vai ficar
					_still.get_or_add(_key(actor._to.x, actor._to.z), []).append(Vector4(actor._to.x, 0.0, actor._to.z, float(id)))
		if not _aside.is_empty():
			_return_aside()
		_forget_pairs()
	if _still.is_empty() and _walkers.is_empty():
		return
	var hurry := _world_rate() * 3600.0
	var hasty := hurry > MEET_MAX_X
	var i := _frame % _every # uma fatia dos moradores por quadro (sem varrer todos todo quadro)
	var count := _ids.size()
	while i < count:
		var id: int = _ids[i]
		var actor = nodes.get(id)
		i += _every
		if actor == null:
			continue
		if actor.aloft and actor.walk != null:
			actor.walk.give = 0.0
		if hurry > STEER_MAX_X and actor.walk != null:
			actor.walk.give = 0.0
			actor.walk.meet = 0.0
			actor.walk.meeting = false
		if hurry > STEER_MAX_X or actor.aloft or actor.driven or not (actor._t < 1.0 or (actor.walk != null and not actor.walk.done)):
			if actor.avoid_goal != Vector3.ZERO:
				actor.avoid_goal = Vector3.ZERO
			continue
		if actor.walk != null and (actor.aside_goal != Vector3.ZERO or actor.aside.length() > 0.02): # deu passagem: só segue de volta à linha
			actor.walk.stand(_stand_hours())
			actor.avoid_goal = Vector3.ZERO
			continue
		var lead := float(_pace.get(id, WALK_MPS)) / NpcActor.AVOID_MPS
		var react := _react(lead)
		var side := _passing(id, actor)
		var meeting := 0.0
		if not hasty:
			meeting = _meeting(actor, lead, react)
		elif actor.walk != null: # de volta ao ritmo em que se vê, a olhada seguinte decide do zero; o desvio já aberto fecha aos poucos
			actor.walk.meeting = false
			actor.walk.meet = 0.0
		actor.avoid_goal = _fit(actor, steer_away(actor.base_position(), actor.heading_now(), _still, id, posts, meeting if meeting != 0.0 else side, lead, react), lead, react)
		if meeting != 0.0 and _blocker == INF:
			_open_for(actor, meeting, lead, react)


## #653: o desvio `goal` no que cabe (`SideRoom`) entre as paredes, as cercas e os postes de todo o caminho até o desvio acabar, e não só ao
## lado de onde a pessoa está: na boca da viela e na quina ele começa na rua aberta e ainda está de lado quando a parede começa. Se o
## limite tira a folga de quem está parado, passa pelo outro lado, se lá cabe melhor. Se não cabe dos dois (o vão da porta), quem está
## parado dá passagem (`_give_way`) e quem chega espera de pé (`RouteWalk.stand`) o tempo que for: ninguém atravessa ninguém à vista.
func _fit(actor, goal: Vector3, lead: float, react: float) -> Vector3:
	if goal == Vector3.ZERO or (room.walls.is_empty() and room.fences.is_empty() and not room.water.is_valid()):
		return goal
	var walk = actor.walk if actor.walk != null and not actor.walk.done else null
	var heading: Vector3 = actor.heading_now()
	var ahead := Vector3(heading.x, 0, heading.z).normalized()
	var right := Vector3(-ahead.z, 0, ahead.x)
	var best := goal.dot(right)
	var span := absf(best) * lead + react + SETTLE # o que anda enquanto volta para a linha
	if _blocker != INF:
		span += maxf(_blocker_along, 0.0) + avoid_radius()
	var base: Vector3 = actor.base_position()
	var way: PackedVector3Array
	var shift := 0.0
	if walk != null:
		way = walk.ahead(span)
		shift = (base - way[0]).dot(right)
	else:
		way = PackedVector3Array([base, base + ahead * minf(span, (actor._to - base).length())])
	var half := Grid.units(BODY_M) * 0.5
	var limit := SideRoom.limits(way, shift, half, avoid_max(), room)
	if walk != null and walk.taper < 1.0 and walk.left() > 0.5 and shift != walk.lane: # à saída a faixa ainda está a abrir: cabe também com ela inteira
		var whole := SideRoom.limits(way, walk.lane, half, avoid_max(), room)
		limit = Vector2(maxf(limit.x, whole.x), minf(limit.y, whole.y))
	var kept := clampf(best, limit.x, limit.y)
	if kept == best or _blocker == INF:
		return right * kept
	var body := Grid.units(BODY_M) - 0.001
	if absf(kept - _blocker) < body: # só troca de lado se deste não cabe: por pouca folga a mais, trocava tarde e passava por dentro dele
		var other := clampf(_blocker + (avoid_radius() if best < _blocker else -avoid_radius()), maxf(limit.x, -avoid_max()), minf(limit.y, avoid_max()))
		if absf(other - _blocker) > absf(kept - _blocker):
			kept = other
	if walk != null and absf(kept - _blocker) < body and _blocker_along > 0.0 \
			and walk.left() > _blocker_along + avoid_radius(): # quem está no fim da ida chega ao lugar dele na célula, não passa por ninguém
		_make_room(actor, nodes.get(_blocker_id), _blocker_along, react)
	return right * kept


## #653: `actor` não cabe ao lado de `standing`, `along` células à frente: pede passagem e, perto dele, espera.
func _make_room(actor, standing, along: float, react: float) -> void:
	if _world_rate() * 3600.0 > MEET_MAX_X: # #615: a 60× a espera de uma olhada são 36 s de mundo e o corpo passa num quadro: esperar só o deixava dezenas de metros atrás do motor
		return
	if standing != null:
		var its = standing.walk if standing.walk != null and not standing.walk.done else null
		if its == null:
			_give_way(standing, actor)
		elif its.waiting and its.halt <= 0.0: # espera a vez de sair da porta: é ele quem espera por mim
			return
		elif its.halt > 0.0 and actor.heading_now().dot(its.heading) < 0.0: # os dois a esperar, de frente um para o outro: um só se afasta
			var second = standing if standing.npc_id > actor.npc_id else actor
			var first = actor if second == standing else standing
			if not _give_way(second, first):
				_give_way(first, second)
	if along <= Grid.units(FOLLOW_M) + react and _in_view(actor, _view_center, _view_radius):
		actor.walk.stand(_stand_hours())


## #653: quantas células quem anda faz até a próxima olhada, no ritmo do mundo de agora. Com o alcance de 1×, a 10× passava a 0,02–0,4 m de
## quem estava parado: só o via já ao lado. Olha mais longe, e não mais vezes (o custo por quadro é o mesmo).
func _react(lead: float) -> float:
	return maxf(lead * REACT_CELLS, minf(Grid.units(lead * NpcActor.AVOID_MPS) * _world_rate() * 3600.0 * LOOK_S, REACT_MAX))


## Horas de mundo por segundo real; 0 pausado ou sem leitura do motor (o ritmo do relógio ainda é o de fábrica).
func _world_rate() -> float:
	return clock.rate if clock.server_at >= 0.0 and not clock.paused else 0.0


func _stand_hours() -> float:
	return maxf(_world_rate(), 1.0 / 3600.0) * STAND_S


## #653: `standing` dá um passo para o ponto livre mais perto fora do caminho de `walker`, e volta em `_return_aside`. False se não pode (dorme,
## está sentado, é o corpo do jogador) ou não tem para onde.
func _give_way(standing, walker) -> bool:
	if standing.aside_goal != Vector3.ZERO:
		return true
	var id: int = standing.npc_id
	if not standing.can_step_aside() or int(_no_aside.get(id, 0)) > _frame:
		return false
	_no_aside.erase(id)
	var home := Vector2(standing.position.x - standing.aside.x, standing.position.z - standing.aside.z)
	var far := home.distance_to(Vector2(walker.position.x, walker.position.z)) + ASIDE_NEAR
	var others := PackedVector2Array()
	var at := _key(home.x, home.y)
	for kx in range(at.x - 3, at.x + 4):
		for kz in range(at.y - 3, at.y + 4):
			for other in _still.get(Vector2i(kx, kz), []):
				if int(other.w) != id and int(other.w) != walker.npc_id:
					others.append(Vector2(other.x, other.z))
	var spot := GiveWay.spot(home, walker.walk.ahead(far, true), walker.walk.lane, Grid.units(ASIDE_M), others, Grid.units(BODY_M) * 0.5, room,
		store.rivers if store != null else {}, Vector2(walker.position.x, walker.position.z))
	if spot == Vector2.INF:
		_no_aside[id] = _frame + ASIDE_AGAIN
		return false
	standing.aside_goal = Vector3(spot.x - home.x, 0, spot.y - home.y)
	_aside[id] = home
	return true


## #653: quem deu passagem volta ao lugar quando ninguém por perto ainda vai passar por ele.
func _return_aside() -> void:
	for id in _aside.keys():
		var actor = nodes.get(id)
		if actor == null or actor.aside_goal == Vector3.ZERO:
			_aside.erase(id)
		elif not _wanted(_aside[id], actor):
			actor.aside_goal = Vector3.ZERO
			_aside.erase(id)


func _wanted(home: Vector2, but) -> bool:
	for bx in range(floori((home.x - ASIDE_NEAR) / PASS_BUCKET), floori((home.x + ASIDE_NEAR) / PASS_BUCKET) + 1):
		for bz in range(floori((home.y - ASIDE_NEAR) / PASS_BUCKET), floori((home.y + ASIDE_NEAR) / PASS_BUCKET) + 1):
			for other in _walkers.get(Vector2i(bx, bz), []):
				if other == but or other.aside_goal != Vector3.ZERO or (other.walk.waiting and other.walk.halt <= 0.0):
					continue
				if other.walk.halt > 0.0 and but.walk != null and not but.walk.done and other.walk.heading.dot(but.walk.heading) > 0.0:
					continue # vai no mesmo rumo e está de pé atrás dele: um esperava pelo outro para sempre
				if GiveWay.off(other.walk.ahead(ASIDE_NEAR, true), other.walk.lane, home) < Grid.units(ASIDE_M):
					return true
	return false


## #653: o lado (células, + = direita) por que `actor` passa por quem anda no mesmo rumo, em cima dele: só o mais rápido (no empate, o de id
## maior) sai da linha, antes, durante e depois de passar; o outro segue reto. Sem isto, quem vinha de casas diferentes para a mesma roça
## andava um dentro do outro por vários segundos. Passa-se só pela esquerda (à direita está a parede), e só com ela livre: com alguém já
## nela ou vindo de frente por ela, espera atrás. 0 = ninguém.
func _passing(id: int, actor) -> float:
	var walk = actor.walk
	if walk == null or walk.waiting:
		return 0.0
	var base: Vector3 = walk.position
	var near := Grid.units(PASS_M)
	var reach := Grid.units(FOLLOW_M)
	var wide := Grid.units(OVERTAKE_M)
	var body := Grid.units(BODY_M)
	var level := Grid.units(LEVEL_M)
	var room := reach # o espaço livre à frente, na faixa em que está desenhado
	var ahead := Vector3.ZERO
	var right := Vector3.ZERO
	var past := -1.0 # quanto falta andar a mais que o outro para acabar de passar (o maior), em horas de mundo; -1 = ninguém a passar
	var left_taken := false
	for bx in range(floori((base.x - wide) / PASS_BUCKET), floori((base.x + wide) / PASS_BUCKET) + 1):
		for bz in range(floori((base.z - wide) / PASS_BUCKET), floori((base.z + wide) / PASS_BUCKET) + 1):
			var there = _walkers.get(Vector2i(bx, bz))
			if there == null:
				continue
			for other in there:
				if other == actor or not is_instance_valid(other) or other.walk == null:
					continue
				var its = other.walk
				if its.waiting or absf(other.position.x - actor.position.x) >= wide or absf(other.position.z - actor.position.z) >= wide \
						or absf(_height(other.position) - _height(actor.position)) >= level:
					continue
				if ahead == Vector3.ZERO:
					ahead = Vector3(walk.heading.x, 0, walk.heading.z).normalized()
					right = Vector3(-ahead.z, 0, ahead.x)
				var facing: float = ahead.dot(its.heading) / maxf(its.heading.length(), 0.001)
				var rel: Vector3 = other.position - actor.position
				var along := rel.dot(ahead)
				var before: bool = along > 0.05 or (along > -0.05 and other.npc_id < id)
				if facing > -0.3 and before and absf(rel.dot(right)) < body: # quem vem de frente passa pela outra faixa
					if facing > 0.5 or other.npc_id < id or not _has_ahead(its.heading, -rel, body): # no cruzamento só um dos dois cede
						room = minf(room, maxf(along, 0.0))
				if facing <= 0.5:
					continue
				var side: float = other.avoid_goal.dot(right)
				if side < -0.05 and before and absf(rel.x) < wide and absf(rel.z) < wide:
					left_taken = true
				var side_by := wide if walk.pace > its.pace * 1.05 else near
				if side < -0.05 or absf(its.position.x - base.x) >= side_by or absf(its.position.z - base.z) >= side_by \
						or its.pace > walk.pace or (its.pace == walk.pace and other.npc_id > id):
					continue
				past = maxf(past, (maxf(along + reach, 0.0)) / maxf(walk.pace - its.pace, walk.pace * 0.01))
	walk.give = (reach - room) / walk.pace
	if past < 0.0 or left_taken or _oncoming(actor, ahead, right, past * walk.pace):
		return 0.0
	return -Grid.units(PASS_LEFT_M)


## #653: o desvio (células, + = direita) de `actor` para quem vem de frente. Na rua reta a faixa da direita já os separa em 0,42 m; na estrada
## em diagonal a ida e a volta trocam de célula em pontos diferentes, e um caía em cima do outro. `RouteWalk.closest` diz, pela rota e pelo
## passo de cada um, quando e onde ficarão mais perto. Cada um escolhe o menor desvio que passa a um corpo de TODOS os que vêm, contando o
## desvio que cada um deles já decidiu e o que os dois ainda têm tempo de andar de lado. Ninguém combina lado com ninguém: em grupo, quem
## herdava o lado de um terceiro trocava na frente do outro. Quem olha primeiro abre, e o outro, que já o vê aberto, segue.
## Na quina os dois não vêm de frente: a regra não entra (passam a 0,25 m, como antes dela).
## O corpo do jogador e quem espera de pé estão em `_still` (`steer_away`). Quem não tem ninguém de frente olha uma vez a cada duas.
var _coming: Array = [] ## de `_meeting`, nesta olhada: quem vem de frente
var _coming_n := PackedVector2Array() ## ... o eixo de lado do encontro com cada um
var _coming_at := PackedVector3Array() ## ... e (onde ele passa nesse eixo com o que já desviou até lá, com o desvio inteiro, daqui a quantas horas)
var _buckets: Array = []
func _meeting(actor, lead: float, react: float) -> float:
	_coming.clear()
	var walk = actor.walk
	if walk == null or (walk.waiting and walk.halt <= 0.0) or walk.pace <= 0.0 or walk.heading.length_squared() < 0.0001:
		return 0.0
	if walk.halt > _stand_hours() * LOOK_S * 1.3 / STAND_S: # de pé à espera: fica no lado em que está
		return walk.meet # se a espera acaba antes da olhada seguinte, decide já: andava até lá para cima de quem ainda passava
	if not walk.meeting and (_frame / _every + actor.npc_id) % 2 == 0:
		return 0.0
	_coming_n.clear()
	_coming_at.clear()
	var body := Grid.units(BODY_M)
	var level := Grid.units(LEVEL_M)
	var base: Vector3 = walk.position
	var ahead := Vector3(walk.heading.x, 0, walk.heading.z).normalized()
	var own := body * MEET_AHEAD * lead + react * 3.0 # o que anda enquanto abre, com até duas olhadas e a cauda do movimento
	var hours: float = own / walk.pace
	_near_way(walk, base, own * 2.2 + clampf(react, 0.5, 1.0))
	var soonest := INF
	var right := Vector2.ZERO
	for there in _buckets:
		for other in there:
			if other == actor or not is_instance_valid(other):
				continue
			var its = other.walk
			if its == null or its.done or (its.waiting and its.halt <= 0.0):
				continue
			var facing := ahead.dot(its.heading)
			if facing > 0.0 and facing > 0.5 * its.heading.length(): # a maioria: vai no mesmo rumo
				continue
			var rel: Vector3 = its.position - base
			var near: float = own + its.pace * hours + body
			if rel.x * rel.x + rel.z * rel.z > near * near or absf(_height(other.position) - _height(actor.position)) >= level:
				continue
			var at := _closest(actor, other, hours)
			var when := at.x.z
			if when == INF:
				continue
			var u := Vector2(at.y.x, at.y.y)
			var v := Vector2(at.z.x, at.z.y)
			var gap := Vector2(at.x.x, at.x.y)
			var axis := (u - v).normalized()
			if when <= 0.0 and (gap.dot(axis) < -body or -when * (u * walk.pace - v * its.pace).length() > body): # já passou
				continue
			var n := Vector2(-axis.y, axis.x)
			var line := gap.dot(n)
			var its_goal := Vector2(other.avoid_goal.x, other.avoid_goal.z)
			_coming.append(other)
			_coming_n.append(n)
			_coming_at.append(Vector3(line + _by_then(its_goal, other.avoid, when).dot(n), line + its_goal.dot(n), when))
			if when < soonest:
				soonest = when
				right = Vector2(-u.y, u.x)
	walk.meeting = not _coming.is_empty()
	if not walk.meeting:
		walk.meet = 0.0
		return 0.0
	walk.meet_right = Vector3(right.x, 0, right.y)
	walk.meet = _best_side(actor, 0.0)
	return walk.meet


## #653: o menor desvio que passa por todos os de `_coming`; se nenhum passa, o que fica mais longe do mais perto. `but` = +1 ou -1: só os do
## outro lado (deste há parede).
func _best_side(actor, but: float) -> float:
	var walk = actor.walk
	var right := Vector2(walk.meet_right.x, walk.meet_right.z)
	var clear := Grid.units(MEET_MIN_M) - 0.000001
	var wide := Grid.units(BODY_M) + MEET_SPARE
	var best := 0.0
	var best_cost := INF
	var most := -1.0
	for k in range(-2, _coming.size() * 4):
		var side := 0.0
		if k == -1:
			side = walk.meet
		elif k >= 0:
			var at := _coming_at[k / 4]
			side = ((at.x if k % 4 < 2 else at.y) + (wide if k % 2 == 0 else -wide)) / maxf(right.dot(_coming_n[k / 4]), 0.5)
		if absf(side) > avoid_max() or side * but > 0.0:
			continue
		var cost := absf(side) + absf(side - walk.meet) * 0.25 + (0.02 if side < 0.0 else 0.0) # sem trocar à toa; no empate, pela direita
		if cost >= best_cost: # já há um melhor que passa: a conta com todos os que vêm é a parte cara
			continue
		var gap := _gap_with(actor, side)
		if gap >= clear:
			best_cost = cost
			best = side
		elif best_cost == INF and gap > most:
			most = gap
			best = side
	return best


## #653: a que distância (células), de lado, `actor` passa do mais perto dos de `_coming` com o desvio `side`: com o que dá tempo de andar até
## lá, e com o desvio inteiro (se só o primeiro valesse, soltava o desvio pouco antes de se cruzarem). `_worst` = qual é.
var _worst := 0
func _gap_with(actor, side: float) -> float:
	var goal := Vector2(actor.walk.meet_right.x, actor.walk.meet_right.z) * side
	var least := INF
	for k in _coming.size():
		var at := _coming_at[k]
		var n := _coming_n[k]
		var gap := minf(absf(at.x - _by_then(goal, actor.avoid, at.z).dot(n)), absf(at.y - goal.dot(n)))
		if gap < least:
			least = gap
			_worst = k
	return least


## #653: onde o desvio `now` estará daqui a `hours` horas de mundo, a caminho de `goal` (AVOID_MPS).
func _by_then(goal: Vector2, now: Vector3, hours: float) -> Vector2:
	var from := Vector2(now.x, now.z)
	return from.move_toward(goal, maxf(hours - MEET_TAIL_S * maxf(_world_rate(), 1.0 / 3600.0), 0.0) * 3600.0 * Grid.units(NpcActor.AVOID_MPS))


## #653: o que `_fit` deixou do desvio `asked`, posto no rumo do ponto do encontro (na diagonal o de agora ainda vira até lá). Se a parede
## não deixa passar por este lado, tenta o outro; se por nenhum, ou se já não dá tempo, o de id maior espera de pé e o outro passa por ele
## como por quem está parado. Quem já espera não faz ninguém esperar: a espera de cada um acaba em STAND_S e o primeiro a olhar segue.
func _open_for(actor, asked: float, lead: float, react: float) -> void:
	var walk = actor.walk
	var right := Vector3(-walk.heading.z, 0, walk.heading.x).normalized()
	var kept: float = actor.avoid_goal.dot(right)
	if not _coming.is_empty() and absf(kept - asked) > 0.001:
		var gap := _gap_with(actor, kept)
		if gap < Grid.units(MEET_MIN_M):
			var other := _best_side(actor, signf(asked))
			other = _fit(actor, right * other, lead, react).dot(right)
			if _gap_with(actor, other) > gap:
				kept = other
			gap = _gap_with(actor, kept)
			var its = _coming[_worst]
			if gap < Grid.units(MEET_CLOSE_M) and _coming_at[_worst].z > 0.0 and actor.npc_id > its.npc_id and its.walk.halt <= 0.0 \
					and _in_view(actor, _view_center, _view_radius):
				walk.stand(_stand_hours())
	walk.meet = kept
	actor.avoid_goal = walk.meet_right * kept


## #653: em `_buckets`, os baldes de `_walkers` à volta dos próximos `far` células do caminho (na diagonal o rumo de agora não é o da estrada).
## Com o mundo depressa o alcance cresce: se são mais baldes que os que têm gente, percorre só estes.
func _near_way(walk, base: Vector3, far: float) -> void:
	_buckets.clear()
	var to: Vector3 = walk.points[mini(walk.cursor + 1 + int(far), walk.points.size() - 1)] - base
	to = Vector3(to.x, 0, to.z).normalized()
	var tip := base + to * far
	var low := Vector2i(floori((minf(base.x, tip.x) - MEET_SIDE) / PASS_BUCKET), floori((minf(base.z, tip.z) - MEET_SIDE) / PASS_BUCKET))
	var high := Vector2i(floori((maxf(base.x, tip.x) + MEET_SIDE) / PASS_BUCKET), floori((maxf(base.z, tip.z) + MEET_SIDE) / PASS_BUCKET))
	if (high.x - low.x + 1) * (high.y - low.y + 1) > _walkers.size():
		for key: Vector2i in _walkers:
			if key.x >= low.x and key.x <= high.x and key.y >= low.y and key.y <= high.y:
				_buckets.append(_walkers[key])
		return
	for bx in range(low.x, high.x + 1):
		for bz in range(low.y, high.y + 1):
			var there = _walkers.get(Vector2i(bx, bz))
			if there != null:
				_buckets.append(there)


## #653: `RouteWalk.closest` dos dois, guardado: enquanto nenhum troca de rota, de faixa ou se atrasa, o encontro é o mesmo, e cada um dos dois
## o perguntava de novo a cada olhada. O que foi contado por um lado serve ao outro, virado.
var _pairs: Dictionary = {} ## (id menor, id maior) -> [caminhada do menor, do maior, atraso e faixa de cada um, tick, `closest` do menor]
func _closest(actor, other, hours: float) -> Basis:
	if actor.walk.halt > 0.0: # de pé, a decidir se segue: conta como se já andasse (visto pelo outro, está parado)
		return actor.walk.closest(other.walk, hours)
	var first = actor if actor.npc_id < other.npc_id else other
	var second = other if first == actor else actor
	var key := Vector2i(first.npc_id, second.npc_id)
	var a = first.walk
	var b = second.walk
	var kept = _pairs.get(key)
	var at: Basis
	if kept != null and kept[0] == a and kept[1] == b and kept[2] == a.from_tick and kept[3] == b.from_tick and kept[4] == a.lane + b.lane \
			and a.halt <= 0.0 and b.halt <= 0.0:
		at = kept[6]
		at.x.z -= clock.tick - kept[5]
	else:
		at = a.closest(b, hours)
		if at.x.z < hours * 0.95 and at.x.z > 0.0 and at.y.z == 0.0: # no fim do alcance, ou cortado, o ponto mais perto ainda pode estar adiante
			_pairs[key] = [a, b, a.from_tick, b.from_tick, a.lane + b.lane, clock.tick, at]
		else:
			_pairs.erase(key)
	if first == actor:
		return at
	return Basis(Vector3(-at.x.x, -at.x.y, at.x.z), at.z, at.y)


func _forget_pairs() -> void:
	for key in _pairs.keys():
		var kept: Array = _pairs[key]
		if clock.tick < kept[5] or clock.tick > kept[5] + kept[6].x.z * 2.0 + 0.001: # o relógio voltou, ou já se cruzaram há muito
			_pairs.erase(key)


## #653: quem anda no rumo `heading` tem à sua frente, na sua faixa, quem está a `rel` dele (no cruzamento, os dois podem ter-se à frente).
static func _has_ahead(heading: Vector3, rel: Vector3, body: float) -> bool:
	var its := Vector3(heading.x, 0, heading.z).normalized()
	return rel.dot(its) > 0.05 and absf(rel.dot(Vector3(-its.z, 0, its.x))) < body


## #653: vem alguém de frente pela faixa da esquerda, perto o bastante para se encontrarem antes de `actor` acabar de passar (`run`: as
## células que ele anda até lá)? A faixa de passar fica a 0,13 m da de quem vem: sem isto, quem passava atravessava quem vinha. Só quem
## tem alguém para passar pergunta (a maioria não olha além do próprio balde).
func _oncoming(actor, ahead: Vector3, right: Vector3, run: float) -> bool:
	var walk = actor.walk
	var body := Grid.units(BODY_M)
	var level := Grid.units(LEVEL_M)
	var lane := -Grid.units(PASS_LEFT_M)
	var far := minf(run * 2.0 + Grid.units(ONCOMING_SPARE_M), Grid.units(ONCOMING_M)) # os dois andam: encontram-se a meio
	var base: Vector3 = walk.position
	var tip := base + ahead * far
	for bx in range(floori((minf(base.x, tip.x) - 1.0) / PASS_BUCKET), floori((maxf(base.x, tip.x) + 1.0) / PASS_BUCKET) + 1):
		for bz in range(floori((minf(base.z, tip.z) - 1.0) / PASS_BUCKET), floori((maxf(base.z, tip.z) + 1.0) / PASS_BUCKET) + 1):
			var there = _walkers.get(Vector2i(bx, bz))
			if there == null:
				continue
			for other in there:
				if other == actor or not is_instance_valid(other) or other.walk == null or other.walk.done:
					continue
				var rel: Vector3 = other.position - base
				var along := rel.dot(ahead)
				if along < -body or along > far or absf(_height(other.position) - _height(base)) >= level or absf(rel.dot(right) - lane) >= body:
					continue
				if other.walk.waiting or ahead.dot(other.walk.heading) < -0.3 * other.walk.heading.length():
					return true
	return false


## Desvio lateral de quem anda: `base` é o ponto do trecho SEM o desvio, `heading` o rumo. Cada parado perto do caminho (um alcance à frente,
## `AVOID_RADIUS` atrás e dos lados) pede para passar com `AVOID_RADIUS` de folga, do lado oposto ao dele (no meio da linha, pela direita).
## Alimentação à frente, sem realimentar a posição desenhada: o mesmo caminho dá o mesmo desvio. ZERO se ninguém está perto.
## #636: com `posts` (LampPosts), o desvio nunca leva o corpo até o poste de lampião: fica do lado do poste em que a rota está.
## #660: `lead` é quantas células a pessoa anda enquanto o corpo sai uma de lado (o desvio não muda mais depressa que AVOID_MPS): começa a
## desviar tão antes quanto precisa sair. Com o alcance fixo, a 1,4 m/s o corpo passava a 0,39 m de quem estava parado.
## `react`: as que anda até a próxima vez que olha (`_react`). #653: a parede, a cerca e o batente adiante são com `_fit`.
static func steer_away(base: Vector3, heading: Vector3, still: Dictionary, self_id: int = -1, posts = null, passing := 0.0, lead := 0.0, react := 0.0) -> Vector3:
	_blocker = INF
	if heading.length_squared() < 0.0001:
		return Vector3.ZERO
	var ahead := Vector3(heading.x, 0, heading.z).normalized()
	var right := Vector3(-ahead.z, 0, ahead.x)
	var radius := avoid_radius() # uma conversão por chamada, não uma por vizinho (caminho quente)
	var tip := base + ahead * maxf(radius * lead + react - radius, 0.0)
	var low := _key(minf(base.x, tip.x) - radius, minf(base.z, tip.z) - radius)
	var high := _key(maxf(base.x, tip.x) + radius, maxf(base.z, tip.z) + radius)
	var best := 0.0
	for kx in range(low.x, high.x + 1):
		for kz in range(low.y, high.y + 1):
			var there = still.get(Vector2i(kx, kz))
			if there == null:
				continue
			for other in there:
				if int(other.w) == self_id: # a própria posição de antes de sair não é obstáculo
					continue
				var rel := Vector3(other.x - base.x, 0, other.z - base.z)
				var along := rel.dot(ahead)
				var lat := rel.dot(right)
				if along < -radius or absf(lat) >= radius or along > maxf(radius, (radius - absf(lat)) * lead + react):
					continue
				var need := (1.0 if lat <= 0.0 else -1.0) * (radius - absf(lat))
				if absf(need) > absf(best):
					best = need
					_blocker = lat
					_blocker_along = along
					_blocker_id = int(other.w)
	best = clampf(best, -avoid_max(), avoid_max()) if best != 0.0 else passing # o parado no caminho manda; sem ele, o lado de quem passa (#653)
	if posts != null and best != 0.0:
		var clear := LampPosts.clearance()
		for post: Vector2 in posts.near(Vector2(base.x, base.z)):
			var rel := Vector3(post.x - base.x, 0, post.y - base.z)
			if absf(rel.dot(ahead)) >= clear:
				continue
			var lat := rel.dot(right)
			best = minf(best, lat - clear) if lat > 0.0 else maxf(best, lat + clear)
	return right * best


var _departing: Dictionary = {} ## #653: id -> célula de quem já tem rota e ainda espera nela a vez de sair: continua a contar ali, e quem chega fica ao lado


## #653: quem começou a andar deixa o lugar que ocupava na célula de partida.
func _let_go() -> void:
	for id in _departing.keys():
		var actor = nodes.get(id)
		if actor == null or actor.walk == null or clock.tick >= actor.walk.from_tick:
			var cell: Vector2i = _departing[id]
			_departing.erase(id)
			_leave(id, cell)


func _join(id: int, cell: Vector2i) -> void:
	if _departing.has(id): # a saída foi desfeita antes de andar
		var from: Vector2i = _departing[id]
		_departing.erase(id)
		if from != cell:
			_leave(id, from)
	var members: Array = cell_members.get_or_add(cell, [])
	if not members.has(id):
		members.append(id)
	_respread(cell)


func _leave(id: int, cell: Vector2i) -> void:
	var members: Array = cell_members.get(cell, [])
	members.erase(id)
	var leaving = nodes.get(id)
	for place: String in ["in_cave", "house_bed"]:
		if leaving != null and leaving.has_meta(place):
			leaving.remove_meta(place)
			leaving.rest_yaw = NAN
	if members.is_empty():
		cell_members.erase(cell)
	else:
		_respread(cell)


## #636: a vaga do desenho fora do poste de lampião (o centro do corpo a `LampPosts.CLEAR_M` do eixo); sem poste perto, a mesma.
## #669: com o centro da célula (`center`), a vaga recua para ele até ficar livre: empurrada do enfeite, a do lado da parede entraria nela.
static func clear_of_posts(spot: Vector3, posts, center := Vector3.INF) -> Vector3:
	if posts == null:
		return spot
	var near: PackedVector2Array = posts.near(Vector2(spot.x, spot.z))
	if near.is_empty():
		return spot
	near = posts.around(Vector2(spot.x, spot.z), LampPosts.clearance() * 3.0) # #669: quem sai de um ponto da fileira pode cair no da célula vizinha
	var from := Vector2(spot.x, spot.z)
	if center != Vector3.INF:
		for step in 11:
			var back := from.lerp(Vector2(center.x, center.z), step / 10.0)
			if LampPosts.nearest_m(back, near) >= LampPosts.CLEAR_M:
				return Vector3(back.x, spot.y, back.y)
	var out := LampPosts.push_out(from, near, LampPosts.clearance())
	return Vector3(out.x, spot.y, out.y)


func _respread(cell: Vector2i) -> void:
	var members: Array = cell_members.get(cell, [])
	var bank: Variant = spring_bank(cell)
	var sink := CavePlaces.sink(cell) # #308: o lugar de gruta fica no piso dela
	var stall: Variant = stall_offsets(cell, members) if bank == null else null
	var offsets: Dictionary = stall if stall != null else spread_offsets(members) if bank == null else bank_offsets(members, bank)
	var homes := offsets # #673: quem golpeia parte da vaga de sempre: `_work_spot` já o põe onde a ferramenta e o corpo cabem entre as paredes
	if room.walls.has(cell):
		offsets = _indoors(cell, offsets)
	else: # a casa saiu com alguém dormindo nela
		for id in offsets:
			if nodes.has(id) and nodes[id].has_meta("house_bed"):
				nodes[id].remove_meta("house_bed")
				nodes[id].rest_yaw = NAN
	for id in offsets:
		var actor = nodes.get(id)
		if actor != null and sink != 0.0 and not actor.driven:
			offsets[id] += Vector3(0, sink, 0)
			actor.rest_yaw = CavePlaces.yaw_of(cell)
			actor.set_meta("in_cave", true)
		if actor != null: # #616: o rearranjo anda no passo da pessoa (antes 0,35 s reais fixos: 2,6 m/s a 1×, lento a 300×)
			var spot: Vector3 = Grid.to_world(actor.cell) + offsets[id]
			if stall == null: # #788: a fila da barraca já fica fora da mesa; recuar para o centro juntaria os dois da frente
				spot = clear_of_posts(spot, posts, Grid.to_world(actor.cell))
			if actor.action == WORK:
				var inside := spot
				var home: Vector3 = Grid.to_world(cell) + homes[id]
				if homes != offsets and actor._tool_kind != "" and room.walls.get(Grid.to_cell(home), -1) == room.walls[cell]:
					spot = clear_of_posts(home, posts, Grid.to_world(cell))
				spot = _work_spot(actor, spot, offsets)
				if actor.work_arc == SwingRoom.HANDS:
					spot = inside
			actor.set_spread(spot - Grid.to_world(actor.cell), pace_seconds(id, actor.position, spot, NpcActor.SPREAD_S))
			if _newborn.has(id): # #1111: ninguém ainda o viu: já aparece na vaga, sem sair do centro com os outros
				actor.settle_on_hill()


## #1103: dentro de um prédio o corpo inteiro fica do lado de dentro da parede (`HouseRoom`), e quem dorme deita ao longo da casa.
func _indoors(cell: Vector2i, offsets: Dictionary) -> Dictionary:
	var lying := {}
	var yaw := HouseRoom.lie_yaw(room.walls, cell)
	for id in offsets:
		var actor = nodes.get(id)
		if actor == null or actor.driven:
			continue
		if actor.action == SLEEP:
			lying[id] = true
			actor.rest_yaw = yaw
			actor.set_meta("house_bed", true)
		elif actor.has_meta("house_bed"):
			actor.remove_meta("house_bed")
			actor.rest_yaw = NAN
	var out := HouseRoom.fit(offsets, room.walls, cell, lying, yaw, Grid.CELL)
	for id in offsets:
		if nodes.has(id) and nodes[id].driven: # o corpo do jogador está onde o motor o pôs
			out[id] = offsets[id]
	return out


## O rumo de quem dorme em casa, de volta depois que outra pose (passar mal, o jogador que soltou o corpo) o apagou; NAN para os outros.
func home_yaw(actor) -> float:
	return HouseRoom.lie_yaw(room.walls, actor.cell) if actor.action == SLEEP and room.walls.has(actor.cell) else NAN


var _kept_heights := {} ## #308: id -> alturas acima do chão de antes de o relevo mudar


## #308: antes de o relevo mudar (um lote nivelado): a que altura do chão cada um está.
func keep_heights() -> void:
	_kept_heights.clear()
	for id in nodes:
		_kept_heights[id] = nodes[id].heights_above()


## #308: as alturas do chão mudaram: quem está parado, andando ou no meio de um passo volta à mesma altura do chão de agora.
func reseat() -> void:
	for id in _kept_heights:
		if nodes.has(id):
			nodes[id].stand_above(_kept_heights[id])
	_kept_heights.clear()
	for cell in cell_members.keys():
		if CavePlaces.beds.has(cell):
			_respread(cell) # o piso da gruta não mudou, só a encosta em cima dele


## #673: o quintal ou os prédios mudaram: quem trabalha confere de novo se o golpe cabe onde está.
func use_edges(ground) -> void:
	room.fences = ground.fences
	room.gates = ground.gates
	room.walls = ground.walls
	room.forget()
	room.posts = posts
	if posts != null:
		posts.moved.clear() # todos conferem agora
	_refit_workers(cell_members.keys())


func _refit_workers(cells: Array) -> void:
	for cell in cells:
		if room.walls.has(cell) or cell_members.get(cell, []).any(func(id) -> bool: return nodes.has(id) and (nodes[id].action == WORK or nodes[id].has_meta("house_bed"))):
			_respread(cell)


## #673/#669: um poste ou enfeite de fachada nasceu, mudou ou saiu (o prédio entra por fatias, e o ofício dele pode chegar depois da
## planta): só quem trabalha em volta confere de novo.
func refit_near_posts() -> void:
	if posts == null or posts.moved.is_empty() or room.posts == null: # sem cercas e paredes ainda: o `use_edges` confere todos
		return
	var around := {}
	for cell: Vector2i in posts.moved:
		for dy in [-1, 0, 1]:
			for dx in [-1, 0, 1]:
				around[cell + Vector2i(dx, dy)] = true
	posts.moved.clear()
	_refit_workers(around.keys())


## #673: o lugar (na mesma célula) e o rumo em que a ferramenta de quem trabalha não atravessa cerca, parede, poste nem enfeite de fachada. Em campo aberto, o
## mesmo lugar e o rumo de sempre. O corpo do jogador não sai de onde o motor o pôs: só vira.
func _work_spot(actor, spot: Vector3, offsets: Dictionary) -> Vector3:
	actor.work_yaw = NAN
	actor.work_arc = SwingRoom.FULL
	actor.street_near = room.obstacles
	if actor.driven: # #678: ele confere o golpe a cada rumo da câmera, com os obstáculos daqui
		actor.forget_near()
	if actor._tool_kind == "":
		return spot
	var cell: Vector2i = actor.cell
	var rects := room.obstacles(cell)
	if rects.is_empty():
		return spot
	var toward: Vector3 = actor.face_point - spot if actor.face_point != Vector3.INF else Vector3.ZERO
	var prefer: float = atan2(toward.x, toward.z) if toward.length() > 0.2 else wrapf(actor.npc_id * 2.4, -PI, PI) # sem alvo: sempre o mesmo rumo da pessoa
	var others: Array = []
	for id in offsets:
		if id != actor.npc_id and nodes.has(id):
			var at: Vector3 = Grid.to_world(cell) + offsets[id]
			others.append(Vector2(at.x, at.z))
	var stance := SwingRoom.stance(actor.swing(), Vector2(spot.x, spot.z), prefer, actor.scale.x, rects, [] if actor.driven else SwingRoom.steps_of(cell), others)
	actor.work_yaw = stance.yaw
	actor.work_arc = stance.arc
	return Vector3(stance.spot.x, spot.y, stance.spot.y)


## #1188: as cercas, as paredes, os troncos, as pedras e quem mais está em volta da pessoa, para a carga que ela pousa.
func _around_person(who) -> Dictionary:
	var cell: Vector2i = Grid.to_cell(who.position)
	var things: Array[Rect2] = []
	if nature.is_valid():
		things.append_array(nature.call(cell))
	for dy in [-1, 0, 1]:
		for dx in [-1, 0, 1]:
			for id in cell_members.get(cell + Vector2i(dx, dy), []):
				var other = nodes.get(id)
				if other != null and other != who and other.visible and absf(other.position.y - who.position.y) < 0.5:
					things.append_array(LoadSpot.taken_by(other))
	return {"walls": room.obstacles(cell), "things": things}


## #782: o pulo é deste mundo: fora dele (o menu, outro mundo) ninguém some.
func _notification(what: int) -> void:
	if what == NOTIFICATION_EXIT_TREE or what == NOTIFICATION_PREDELETE:
		NpcActor.world_skips = false
		NpcActor.world_leaps = false


func _init() -> void:
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	var mesh := BoxMesh.new()
	mesh.size = Vector3(1, 1, 1)
	multi.mesh = mesh
	_links = MultiMeshInstance3D.new()
	_links.name = "TalkLines"
	_links.multimesh = multi
	_links.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var material := StandardMaterial3D.new()
	material.albedo_color = Color(1.0, 0.95, 0.7, 0.55)
	material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_links.material_override = material
	add_child(_links)


func rebuild() -> void:
	for node in nodes.values():
		_dispose(node)
	nodes.clear()
	cell_members.clear()
	_hovered = -1
	if lying != null:
		lying.clear()
	sync_lying()
	for id in store.npcs:
		spawn(store.npcs[id])
	if powers_heard.is_valid():
		powers_heard.call(ALL)


## #249: snapshot novo com o escopo já desenhado (reenvio do canal, volta de outra cidade): aplica a DIFERENÇA em vez de refazer todos
## os bonecos. Quem saiu do escopo sai; quem é novo nasce; quem continua fica na mesma instância (posição, passo e figura), só vai à
## célula e à ação que o motor diz agora e redesenha o que mudou (aparência ou sinais visíveis).
func sync(center: Vector3 = Vector3.INF) -> void:
	for id in nodes.keys():
		if not store.npcs.has(id):
			on_removed(id) # (o corpo do jogador atravessa a troca de escopo na mesma figura: `on_removed` o guarda)
	_hovered = -1
	sync_lying()
	_spawn_queue.clear()
	for id in store.npcs:
		var info: Dictionary = store.npcs[id]
		var actor = nodes.get(id)
		if actor == null:
			_spawn_queue.append(id)
			continue
		actor.remove_meta("orphan")
		if actor.look != info.get("look", {}) and not actor.driven:
			on_removed(id) # a aparência mudou de verdade (genes novos): corpo novo
			_spawn_queue.append(id)
			continue
		if actor.cell != info.cell or actor.action != info.action or actor.walk != null or not info.get("route", []).is_empty():
			on_changed(id, actor.cell, info.cell, info.action)
		elif not actor.post_way.is_empty():
			_renew_post(actor, info)
		var obs_signature := _seen_signature(info)
		if int(actor.get_meta("obs_signature", 0)) != obs_signature:
			actor.set_meta("obs_signature", obs_signature)
			apply_observable(int(id))
		if store.names.has(id):
			actor.set_display_name(store.names[id])
		actor.show_if(not interior_hidden.has(id))
	if powers_heard.is_valid():
		powers_heard.call(ALL)
	if center != Vector3.INF:
		_spawn_queue = Grid.nearest_first(_spawn_queue, store.npcs, Vector2(center.x, center.z))
	if FrameCost.unbounded_slices:
		spawn_step(SPAWN_SLICE_MS * 1.5)
	# #536: no jogo, a fila começa no `advance` deste mesmo quadro (com a fatia dele): antes eram duas fatias no quadro da troca de vista



## Quem ainda não nasceu (snapshot grande): nasce por fatias de ~`SPAWN_SLICE_MS` por quadro, do mais perto da câmera para o mais longe.
const SPAWN_SLICE_MS := 6.0
var _spawn_queue: Array = []


func spawn_step(budget_ms: float = SPAWN_SLICE_MS) -> void:
	if _spawn_queue.is_empty():
		return
	var started := Time.get_ticks_usec()
	budget_ms = FrameCost.slice_ms(budget_ms) # #561: com o que as outras fatias já gastaram no quadro
	while not _spawn_queue.is_empty():
		var id = _spawn_queue.pop_front()
		if store.npcs.has(id) and not nodes.has(id):
			spawn(store.npcs[id])
		if not FrameCost.unbounded_slices and (Time.get_ticks_usec() - started) / 1000.0 >= budget_ms:
			break


## #249: gente que está na casa em foco é desenhada pelo interior; o boneco do mundo da mesma pessoa não fica sobreposto.
var interior_hidden: Dictionary = {}


## #1460: saiu a pé da casa aberta: o boneco da rua, que esperava coberto na entrada, segue de onde o de dentro estava. Quem tem rota do motor já anda por ela.
func step_out(id: int, from: Vector3) -> void:
	var actor = nodes.get(id)
	if actor == null or actor.driven or actor.routed or actor.aloft or not store.npcs.get(id, {}).get("route", []).is_empty():
		return
	_finishing.erase(id)
	_departing.erase(id)
	actor.walk = null
	actor.post_way = []
	actor.place(from)
	if not room.walls.has(actor.cell):
		_go(id, actor, null, actor.cell)


func set_interior_hidden(ids: Dictionary) -> void:
	var before := interior_hidden
	interior_hidden = ids
	for id in before:
		if not ids.has(id) and nodes.has(id):
			nodes[id].show_if(true)
			if powers != null or thrown != null: # #722: saiu da casa aberta: o poder dela (e o tranco) volta a ser deste boneco
				apply_observable(id)
	for id in ids:
		if nodes.has(id):
			nodes[id].show_if(false)


## #249: quem sai do escopo some do desenho na hora, mas o boneco (articulado, com muitas peças) só é liberado aos poucos.
const REAP_PER_FRAME := 5
var _dying: Array = []
var powers_wanted := Callable() ## #692: cenário sem `Presentation`: cria o diretor na primeira vez que alguém voa
var powers = null ## #692: `PowerDirector`; null sem o bloco `Presentation`: nenhum custo
var thrown = null ## #1192: `LoosePeople`: quem um impacto move; null até o primeiro
var lying = null ## #1188: `LyingPeople`: os corpos no chão; null até o primeiro
var streaks = null ## #1163: `SpeedStreaks`: o rastro de quem corre rápido demais; null até o primeiro
var streaks_wanted := Callable()
var arms_told := Callable() ## #1361: (id, quem o leva nos braços; -1 = ninguém)
var thrown_wanted := Callable() ## () -> cria-o
var figure_of := Callable() ## #1461: (id) -> o boneco que se vê: na casa aberta é o de dentro, não o da rua
var powers_on := false ## #692: há alguém com poder à vista (o diretor avisa quando muda): sem ninguém, o quadro não pergunta nada a ele
const ALL := -1
var powers_heard := Callable() ## #692: (id, ou ALL num retrato novo) o observável chegou: acorda o painel do corpo do jogador


func _dispose(node: Node) -> void:
	if node.is_inside_tree():
		if node is Node3D:
			(node as Node3D).visible = false
		_dying.append(node)
	else:
		node.free()


func _reap() -> void:
	var count := 0
	while not _dying.is_empty() and count < REAP_PER_FRAME:
		var node = _dying.pop_front()
		if is_instance_valid(node):
			node.queue_free()
		count += 1


## O que se vê da pessoa, para o retrato novo só redesenhar quem mudou. #692: o poder conta (a queda, a forma e a aura acabam mesmo quando o delta
## que as tirava se perdeu com o canal).
static func _seen_signature(info: Dictionary) -> int:
	return [info.get("obs", {}), info.get("power", {})].hash()


func spawn(info: Dictionary) -> void:
	var actor := NpcActor.new()
	add_child(actor)
	actor.setup(info.id, info.cell, info.action, labels, info.get("look", {}))
	actor.set_selected(info.id == selected)
	actor.ground_zone = ground_zone
	actor.ground_probe = ground_probe
	actor.street_around = _around_person # #1188
	if store.names.has(info.id):
		actor.set_display_name(store.names[info.id])
	nodes[info.id] = actor
	if not _apply_route(actor, info):
		actor.post_way = info.get("post_route", []) # #653: quem abre o mundo já no posto aparece nele e sai por este caminho
		_newborn[int(info.id)] = true
		_join(int(info.id), info.cell)
	else: # entrou no escopo no meio da viagem: já no ponto da rota pelo tempo decorrido, sem passar pela célula de partida
		actor.walk.step(clock.tick)
		actor.position = actor.walk.position
	apply_known_model(int(info.id))
	apply_observable(int(info.id))
	actor.set_meta("obs_signature", _seen_signature(info))
	if interior_hidden.has(info.id):
		actor.show_if(false)
	if _left.has(info.id) and actor.position.distance_to(_left[info.id]) > Grid.units(SkipVeil.LIMIT_M):
		SkipVeil.arrive(actor) # #782: o corpo refeito longe de onde estava à vista neste quadro


## Profissão e idade de quem já teve a ficha lida (o corpo deixa de ser o modelo base também depois de trocar de escopo).
## Com o `observable` do escopo (AD-170) o corpo vem do estado, para todos.
func apply_known_model(id: int) -> void:
	var actor = nodes.get(id)
	var npc = store.npcs.get(id)
	if actor == null or catalog == null or (npc != null and not npc.get("obs", {}).is_empty()):
		return
	NpcFigure.dress(actor, id, figure_context())


## O dado que a fábrica de figura (`npc_figure.gd`) usa para vestir o boneco; o interior recebe o mesmo.
func figure_context() -> Dictionary:
	return {"store": store, "catalog": catalog, "model_of": model_of}


## Sinais visíveis chegaram (snapshot ou `npc_observed`): corpo, roupa, carga, doença, emoção e alvo da ação.
func apply_observable(id: int) -> void:
	if powers_heard.is_valid(): # também de quem não está desenhado na rua (o corpo dentro de casa)
		powers_heard.call(id)
	var actor = nodes.get(id)
	var npc = store.npcs.get(id)
	if actor == null or npc == null:
		return
	var obs: Dictionary = npc.get("obs", {})
	if not obs.is_empty():
		NpcFigure.dress(actor, id, figure_context())
		if store.names.has(id):
			actor.set_display_name(store.names[id])
		if actor.has_method("apply_outfit"):
			actor.apply_outfit(obs.get("outfit")) # #316: a roupa de quem está na rua, como a dos ocupantes da casa (só repinta quando a peça muda)
		var held: Dictionary = obs.get("held", {})
		if not held.is_empty():
			_apply_held(actor, int(held.design_id))
	_aim(actor, npc)
	if String(obs.get("combat", "")) != "" or actor.combat_to != null:
		CombatPose.tell(actor, obs, nodes) # #1460: apanhou, ou viu alguém apanhar
		if actor.combat_to == null and lying != null and lying.bodies.has(int(obs.get("combat_with", -1))): # #1461: olha para o corpo
			actor.combat_to = weakref(lying.bodies[int(obs.combat_with)].actor)
	_apply_body(actor, obs.get("body"))
	if not interior_hidden.has(id): # na casa aberta, o boneco de lá é que balança ou cai
		tell_thrown(id, actor, obs.get("thrown", {}))
	if arms_told.is_valid() and (int(obs.get("held_by", -1)) >= 0 or actor.seated):
		arms_told.call(id, int(obs.get("held_by", -1)))
	if not (obs.get("notice", {}) as Dictionary).is_empty(): # #1361: viu passar quem corre
		SpeedNotice.tell(actor.get_parent(), actor, obs.notice)
	if _sprints(id) and not _dashed.has(id) and actor.walk == null and ground_meters(actor.position, Grid.to_world(actor.cell)) > STEP_CELLS * 2.0 * Grid.cell_meters:
		_dash(id, actor, actor.cell) # a célula chegou antes de o motor dizer que ele corre: o corpo já ia no passo de quem caminha
	if obs.get("blur", false) or streaks != null:
		if streaks == null and streaks_wanted.is_valid():
			streaks_wanted.call()
		if streaks != null:
			streaks.observe(id, actor, obs.get("blur", false))
	_lift(actor, npc) # o retrato novo (`sync`) de quem paira sem rota só passa por aqui
	if powers == null and powers_wanted.is_valid() and not (npc.get("power", {}).get("air", {}) as Dictionary).is_empty():
		powers_wanted.call() # reaplica quem está na cena, este corpo também
		return
	if powers != null and not interior_hidden.has(id): # #692: forma, efeitos e pose de poder (só existe com o bloco `Presentation` no cenário)
		powers.observe(id, actor, npc.get("power", {}), clock.tick * 3600000.0)
		if not actor.driven and not (npc.get("power", {}).get("air", {}).get("route", []) as Array).is_empty():
			_apply_route(actor, npc, true)


## #1188: os corpos no chão mudaram (alguém morreu, ou levaram um). Sem nenhum, uma comparação por aviso e nada por quadro.
func sync_lying() -> void:
	if lying == null and store.lying.is_empty():
		return
	_lying_people().sync(store.lying, nodes, labels)


func _lying_people():
	if lying == null:
		lying = LyingPeople.new()
		lying.layer = self
		lying.bearer_of = func(id: int) -> Variant: return figure_of.call(id) if figure_of.is_valid() else nodes.get(id)
		if thrown == null and thrown_wanted.is_valid():
			thrown_wanted.call()
		if thrown != null:
			lying.ground_of = thrown.ground_of
			lying.solids_of = thrown.solids_of
	return lying


## #1192: o impacto que move esta pessoa, como o motor o projeta (na rua ou no andar à vista). Sem ele, uma comparação por aviso e nada por quadro.
func tell_thrown(id: int, actor, path: Dictionary) -> void:
	if thrown == null:
		if path.is_empty() or not thrown_wanted.is_valid():
			return
		thrown_wanted.call()
	thrown.observe(id, actor, path, clock.tick * 3600000.0)


## #322/#320: o corpo de quem está na rua como o motor o tem (`body` do observável: vomitando ali mesmo, caído, acudindo): a pose do dado por cima da
## ação, parado como estava (quem acode, virado para quem caiu) e o rótulo do motor no balão; sem `body`, solta. O corpo do jogador (`driven`) fica com
## o app, que o anima pela tarefa (`busy`). Só roda quando o observável muda (nada por quadro).
func _apply_body(actor, body: Variant) -> void:
	if actor.driven:
		return
	var pose := String(body.get("pose", "")) if body is Dictionary else ""
	if not UseMotion.has(pose):
		pose = ""
	var had := String(actor.get_meta("body_pose", ""))
	if pose == "" and had == "":
		return
	actor.set_meta("body_pose", pose)
	actor.set_use_motion(pose)
	actor.carrying = pose == "carry" # #869
	actor.carrier = nodes.get(int(body.with)) if (pose == "carried" or pose == "riding") and body.get("with") != null else null
	actor.on_back = pose == "riding"
	if pose == "":
		actor.rest_yaw = home_yaw(actor)
		actor.set_thought("", actor.mood_text, actor.mood_color)
		return
	var other = nodes.get(int(body.with)) if body.get("with") != null else null
	var away: Vector3 = other.position - actor.position if other != null and is_instance_valid(other) else Vector3.ZERO
	var at_fire := pose == "douse" or pose == "watch"
	var in_arms: bool = actor.carrying or actor.carrier != null # vê-se quem leva quem: sem texto por cima
	if at_fire:
		away = _to_fire(actor.position, away) # #210: de frente para o fogo
	actor.rest_yaw = atan2(away.x, away.z) if Vector2(away.x, away.z).length() > 0.01 else actor.rotation.y
	# em volta de um incêndio são dezenas: o fogo e o balde já dizem o que fazem, o texto sobre cada um vira um borrão (a ficha o mostra)
	actor.set_thought(String(body.get("label", "")) if body.get("label") != null and not at_fire and not in_arms else "", actor.mood_text, actor.mood_color)


## Do ponto até a borda do foco mais perto (`other` se nada queima).
func _to_fire(from: Vector3, other: Vector3) -> Vector3:
	var best := INF
	var way := other
	for fire in store.fires.values():
		var rect: Rect2i = fire.rect
		var to := Vector3(clampf(from.x, rect.position.x, rect.end.x), from.y, clampf(from.z, rect.position.y, rect.end.y)) - from
		if to.length_squared() < best:
			best = to.length_squared()
			way = to
	return way


## Para onde o boneco olha e, no lote de uma obra (alvo `work`, AD-193), o martelo na mão em vez da ferramenta do ofício.
func _aim(actor, npc: Dictionary) -> void:
	actor.face_point = target_point(npc)
	if actor.has_method("set_site_work"):
		actor.set_site_work(String(npc.get("target", {}).get("kind", "")) == "work")
	var work_key: Array = [actor.cell, actor._tool_kind, actor.face_point, actor.spec.get("posture", ""), actor.scale.x] if actor.action == WORK else []
	if work_key != actor.get_meta("work_key", []): # #673: começou a trabalhar, ou mudou a ferramenta ou o alvo: o golpe cabe aqui?
		actor.set_meta("work_key", work_key)
		if not work_key.is_empty() and int(actor.npc_id) in cell_members.get(actor.cell, []):
			_respread(actor.cell)


func _apply_held(actor, design_id: int) -> void:
	var body = design_of.call(design_id)
	if body is Dictionary:
		if not DesignMesh.carry_point(body).is_empty():
			actor.set_held_design(body)
			return
		var parts: Array = body.get("parts", [])
		var materials: Array = body.get("materials", [])
		var shape := String(parts[0].get("shape", "cylinder")) if not parts.is_empty() else "cylinder"
		var color: Color = Color(String(materials[0].get("color", "#9a7a52"))) if not materials.is_empty() else actor.held_color
		actor.set_held_look(shape, color)
	elif design_id > 0:
		request_design.call(design_id)


## Alvo do NPC para o tracejado da seleção (AD-188): a intenção com alvo (`intentTarget` "tipo:id") vence; senão o alvo da
## ação. INF sem alvo do motor ou alvo que não está na cena.
func goal_point(id: int) -> Vector3:
	var npc = store.npcs.get(id)
	if npc == null:
		return Vector3.INF
	var intent := String(npc.get("intent_target", ""))
	if ":" in intent:
		var point := target_point({"target": {"kind": intent.get_slice(":", 0), "id": intent.get_slice(":", 1)}})
		if point != Vector3.INF:
			return point
	return target_point(npc)


## Ponto para onde o NPC parado olha: a pessoa com quem conversa ou a oficina onde trabalha; INF se a ação não tem alvo.
func target_point(npc: Dictionary) -> Vector3:
	var target: Dictionary = npc.get("target", {})
	if target.is_empty():
		return Vector3.INF
	match String(target.kind):
		"npc":
			var other = nodes.get(int(target.id))
			return other.position if other != null else Vector3.INF
		"workplace":
			for state in store.building_states.values():
				if int(state.workplace_id) == int(target.id):
					return building_point.call(int(state.building_id))
		"building":
			return building_point.call(int(target.id))
		"household":
			for state in store.building_states.values():
				if int(target.id) in state.households:
					return building_point.call(int(state.building_id))
		"leaving": # AD-189: o espólio que foi buscar
			var leaving = store.leavings.get(int(target.id))
			return Grid.to_world(leaving.cell) if leaving != null else Vector3.INF
		"city": # AD-189: o largo (a cidade da mudança ou a praça da visita)
			var city: Dictionary = store.city if String(store.city.get("id", "")) == String(target.id) else store.cities.get(String(target.id), {})
			return Grid.to_world(city.location) if city.get("location") is Vector2i else Vector3.INF
		"work": # AD-193: a obra em que trabalha agora (o canteiro dela, senão a célula do lote)
			var work = store.works.get(int(target.id))
			if work == null:
				return Vector3.INF
			var at: Vector3 = building_point.call(int(work.building_id)) if int(work.building_id) >= 0 else Vector3.INF
			return at if at != Vector3.INF else Grid.to_world(work.cell)
		"water", "site", "stall": # AD-189: a fonte e a obra, por célula "x,y"; #788: a mesa da barraca em que compra
			var parts := String(target.id).split(",")
			return Grid.to_world(Vector2i(int(parts[0]), int(parts[1]))) if parts.size() == 2 else Vector3.INF
	return Vector3.INF


func on_changed(id: int, from_cell: Vector2i, to_cell: Vector2i, action: int) -> void:
	var actor = nodes.get(id)
	if actor == null:
		_be_born(id)
		return
	var turns_in: bool = action != actor.action and (action == SLEEP or actor.action == SLEEP) # #1103: deitou ou levantou
	if action != actor.action:
		actor.set_action(action, labels)
		_aim(actor, store.npcs[id])
	var was = actor.walk
	var old_cell: Vector2i = actor.cell
	var member: bool = was == null or _finishing.has(id) # conta no espalhamento da célula (quem vai pela rua, não)
	if _apply_route(actor, store.npcs[id], true):
		if member:
			_departing[id] = old_cell # deixa a célula quando começar a andar (`_let_go`)
		actor.cell = to_cell
		return
	if was == null and to_cell == old_cell:
		_renew_post(actor, store.npcs[id])
		if turns_in and room.walls.has(to_cell):
			_respread(to_cell)
		return
	if member and old_cell != to_cell:
		_leave(id, old_cell)
	_join(id, to_cell) # chegou, a viagem acabou ou trocou de célula: o lugar na célula nova, antes de ir até ele
	if actor.walk != null: # #597: ainda no caminho: termina a rota andando no passo dela, sem correr até a chegada
		actor.cell = to_cell
		_finishing[id] = to_cell
		if actor.walk.cells[-1] == to_cell: # #772: a rota do motor já acaba no posto: sai dele pelo caminho até a entrada (`set_route`)
			actor.post_way = store.npcs[id].get("post_route", [])
		return
	if old_cell != to_cell and _out_of_fire(actor, old_cell, to_cell): # #210
		actor.cell = to_cell
		_finishing[id] = to_cell
		return
	if (_dashed.has(id) or _sprints(id)) and _dash(id, actor, to_cell):
		return
	_go(id, actor, was, to_cell)


const FEED_S := 0.2 ## #1361: s de mundo entre dois avisos de quem anda solto, enquanto não se mediu
const FEED_MOST_S := 1.0 ## mais que isto sem aviso: parou, e o próximo é outra corrida
const FEED_SPARE := 1.25 ## o trecho dura um pouco mais que o intervalo: o aviso que atrasa não o deixa parado no ar
var _dashed: Dictionary = {} ## id -> o tick do último aviso de quem corre sem rota; vazio enquanto ninguém corre


## O motor diz que esta pessoa corre acima de gente (borrada ou com o rastro do poder)?
func _sprints(id: int) -> bool:
	var obs: Dictionary = store.npcs.get(id, {}).get("obs", {})
	return bool(obs.get("blur", false)) or String(obs.get("run", "")) != ""


## #1361: quem corre sem rota (outro jogador) chega à célula nova no tempo que o motor levou, e não no passo de quem caminha: ficava dezenas de metros para trás, e
## a corrida acabava sem ninguém o ver passar.
func _dash(id: int, actor, to_cell: Vector2i) -> bool:
	if actor.driven or actor.routed or actor.aloft or clock.paused:
		return false
	var since: float = (clock.tick - float(_dashed.get(id, -INF))) * 3600.0
	var goes := _sprints(id)
	if not goes and (since > FEED_MOST_S or since <= 0.0): # acabou a corrida: daqui em diante é o passo de sempre
		_dashed.erase(id)
		return false
	_dashed[id] = clock.tick
	var s := clampf(since, FEED_S * 0.5, FEED_MOST_S) if since > 0.0 and since <= FEED_MOST_S else FEED_S
	actor.dash_to(to_cell, s * FEED_SPARE / 3600.0, _corner(actor.position, Grid.to_world(to_cell)))
	return true


## A esquina por onde se vai de `from` a `to` quando a reta entra num prédio; INF se a reta serve, ou se nenhuma das duas esquinas serve.
func _corner(from: Vector3, to: Vector3) -> Vector3:
	if room.walls.is_empty() or _clear(from, to):
		return Vector3.INF
	for bend: Vector3 in [Vector3(from.x, to.y, to.z), Vector3(to.x, to.y, from.z)]:
		if _clear(from, bend) and _clear(bend, to):
			return bend
	return Vector3.INF


func _clear(from: Vector3, to: Vector3) -> bool:
	var steps := ceili(Vector2(to.x - from.x, to.z - from.z).length() / (Grid.CELL * 0.5))
	for i in range(1, steps):
		if room.walls.has(Grid.to_cell(from.lerp(to, float(i) / steps))):
			return false
	return true


## #1039: parado no posto, e as ruas ou os prédios mudaram: a volta é pelo caminho que o motor diz agora.
func _renew_post(actor, info: Dictionary) -> void:
	var post: Array = info.get("post_route", [])
	if not post.is_empty() and post[post.size() - 1] == actor.cell:
		actor.post_way = post


const STEP_CELLS := 1.5 ## #653: até aqui vai-se num passo; mais longe, por um caminho


## #653: `actor` vai para `to_cell` sem rota do motor. Mais longe que um passo, anda por um caminho como quem viaja: desvia, dá passagem e
## segue as paredes. Antes era um passo só, em linha reta: quem chegava à roça ia assim 9–47 m até o posto, por dentro de quem estivesse no
## meio. `was`: a caminhada que ele fazia. Com o mundo parado, aparece lá; no pulo do tempo o caminho todo dura menos de dois quadros, e vai num passo.
func _go(id: int, actor, was, to_cell: Vector2i) -> void:
	_follow_jump() # como em `_apply_route`: o relógio já voltou; a perna nova nasce na hora certa e não é acertada outra vez no quadro
	var post: Array = store.npcs[id].get("post_route", [])
	var goal: Vector3 = Grid.to_world(to_cell) + actor.spread
	var hurry := _world_rate() * 3600.0
	if hurry > 0.0 and hurry <= STEER_MAX_X and not actor.driven and not actor.aloft and ground_meters(actor.position, goal) > STEP_CELLS * Grid.cell_meters \
			and not CavePlaces.beds.has(to_cell) and not CavePlaces.beds.has(Grid.to_cell(actor.position)): # #308: o lugar da gruta não tem caminho a direito pela encosta
		var way := _way_to(actor, was, post, to_cell)
		var length := 0.0
		for i in range(1, way.size()):
			length += Vector2(way[i] - way[i - 1]).length()
		var hours := length * Grid.cell_meters / float(_pace.get(id, WALK_MPS)) / 3600.0 * CombatPose.hurry(store.npcs[id].get("obs", {}))
		actor.walk = was # a perna que ele ainda andava: acaba-a, ou volta por ela
		if actor.set_route(way, clock.tick, clock.tick + hours):
			actor.walk.own = true
			actor.cell = to_cell
			actor.post_way = post
			_finishing[id] = to_cell
			return
	actor.walk = null
	actor.move_to(to_cell, walk_seconds(actor, to_cell))
	actor.post_way = post


## #653: as células até `to_cell`: da entrada do trabalho ao posto (`post`, do motor), de volta à entrada por onde veio, ou a direito.
func _way_to(actor, was, post: Array, to_cell: Vector2i) -> Array:
	if post.size() >= 2 and post[post.size() - 1] == to_cell:
		return post
	if was != null and was.cells[0] == to_cell:
		var back: Array = was.passed_cells()
		if back.size() >= 2:
			return back
	elif actor.post_way.size() >= 2 and actor.post_way[0] == to_cell:
		var out: Array = actor.post_way.duplicate()
		out.reverse()
		return out
	var at := Grid.to_cell(actor.position)
	var line: Array = [at]
	while at != to_cell:
		at += Vector2i(signi(to_cell.x - at.x), signi(to_cell.y - at.y))
		line.append(at)
	return line if line.size() < 3 else line.slice(1) # sem voltar ao centro da célula de onde sai


## #210: quem o motor tirou de dentro de um prédio em chamas sem dizer a rota (desmaiado, carregado) sai desenhado pela porta e pela soleira,
## nunca em linha reta pela parede. Quem corre sozinho já traz a rota do motor. Devolve se a saída começou.
func _out_of_fire(actor, from_cell: Vector2i, to_cell: Vector2i) -> bool:
	if store.fires.is_empty() or clock.paused or clock.rate <= 0.0:
		return false
	for fire in store.fires.values():
		var building = store.buildings.get(int(fire.building_id))
		if building == null or not _covers(building, from_cell) or _covers(building, to_cell):
			continue
		for door in building.get("doors", []):
			var way := doorway(building, door)
			if way.is_empty():
				continue
			var cells: Array = [from_cell]
			for cell in [way[0], way[1], to_cell]:
				if cell != cells[cells.size() - 1]:
					cells.append(cell)
			var meters := 0.0
			for i in range(1, cells.size()):
				meters += ground_meters(Grid.to_world(cells[i - 1]), Grid.to_world(cells[i]))
			return actor.set_route(cells, clock.tick, clock.tick + maxf(meters, 0.1) / float(_pace.get(actor.npc_id, WALK_MPS)) / 3600.0)
	return false


static func _covers(building: Dictionary, cell: Vector2i) -> bool:
	for entry in building.footprint:
		if building.cell + entry.cell == cell:
			return true
	return false


## As duas células de uma abertura (aresta {a, b} em células locais): [a de dentro, a soleira]; vazio se ela não dá para fora.
static func doorway(building: Dictionary, door: Dictionary) -> Array:
	var a: Vector2i = building.cell + door.a
	var one := a
	var other := a + (Vector2i(-1, 0) if door.a.x == door.b.x else Vector2i(0, -1))
	if _covers(building, one) == _covers(building, other):
		return []
	return [one, other] if _covers(building, one) else [other, one]


## #695: o primeiro delta depois de entrar num mundo pode trazer a vila inteira (~50 ms num quadro): passada a fatia, o resto entra na fila
## de nascimento, que segue nos próximos quadros.
func _be_born(id: int) -> void:
	var frame := Engine.get_process_frames()
	if frame != _born_frame:
		_born_frame = frame
		_born_usec = 0
	if _born_usec >= SPAWN_SLICE_MS * 1000.0 and not FrameCost.unbounded_slices:
		_spawn_queue.append(id)
		return
	var started := Time.get_ticks_usec()
	spawn(store.npcs[id])
	_born_usec += Time.get_ticks_usec() - started


var _born_frame := -1
var _newborn: Dictionary = {} ## #1111: quem nasceu desde o último quadro desenhado e está parado numa célula
var _born_usec := 0


## #597 (AD-406): segundos REAIS do passo até `to_cell` no passo da pessoa (a última perna; sem ela, o de referência) e no ritmo do
## relógio: a 300× o mesmo trecho passa em menos quadros, nunca mais depressa que andar. Antes, 1 s real fixo: a 1× uma troca de 30 m
## saía a 30 m/s. Pausado (ritmo 0), o passo de antes.
func walk_seconds(actor, to_cell: Vector2i) -> float:
	return pace_seconds(actor.npc_id, actor.position, Grid.to_world(to_cell) + actor.spread) * CombatPose.hurry(store.npcs.get(actor.npc_id, {}).get("obs", {}))


## #627/#616 (AD-407): segundos REAIS para a pessoa `id` andar de `from` a `to` (no chão) no passo dela (a última perna; sem ela, o de
## referência) e no ritmo do relógio. A mesma regra da troca de célula vale para o rearranjo dentro da célula e para a ida ao lugar do
## uso dentro de casa: ninguém na tela anda mais depressa que o passo do corpo. Pausado (ritmo 0), `paused_s`.
func pace_seconds(id: int, from: Vector3, to: Vector3, paused_s: float = STEP_SECONDS) -> float:
	var hours_per_s: float = 0.0 if clock.paused else (clock.rate if clock.rate > 0.0 else clock.nominal)
	if hours_per_s <= 0.0:
		return paused_s
	return ground_meters(from, to) / float(_pace.get(id, WALK_MPS)) / 3600.0 / hours_per_s


## Metros de chão entre dois pontos desenhados (a altura do degrau, da cama ou do relevo não conta como caminho).
static func ground_meters(from: Vector3, to: Vector3) -> float:
	return Vector2(to.x - from.x, to.z - from.z).length() * Grid.cell_meters


## Rota do motor no boneco: começa (ou continua) a caminhada; sem rota, para. Devolve se está andando pela rota.
## Início = `routeDepartedTick` (AD-185); servidor antigo: `actionStartedAtTick`; sem os dois (ou inválidos), a hora em que a
## rota chegou. Células de `routeOver` vão na altura do prédio por cima do qual se passa.
## #597: `hold` (o boneco já desenhado): a perna nova anda de onde ele está a partir de agora, sem saltar o que o relógio já passou.
func _apply_route(actor, info: Dictionary, hold := false) -> bool:
	_lift(actor, info)
	var cells: Array = info.get("route", [])
	var arrival := float(info.get("arrival", -1.0)) # #597: hora do mundo com a fração (o ms da perna do motor)
	var air: Dictionary = info.get("power", {}).get("air", {}) # #692: quem viaja voando segue a rota do voo, na altura do motor em cada célula
	var flies: bool = air.get("route", []).size() >= 2
	if flies:
		cells = air.route
		arrival = air.end / 3600000.0
	if cells.size() < 2 or arrival < 0.0:
		# #597: quem o motor pôs no fim da rota e ainda anda até lá (o trecho até a rota, o relógio atrás) fica com ela até o fim
		if actor.walk == null or actor.walk.done or actor.walk.cells[actor.walk.cells.size() - 1] != info.cell:
			actor.clear_route()
		return false
	var start := float(info.get("departed", -1))
	if flies:
		start = air.start / 3600000.0
	if start < 0.0 or start >= arrival:
		start = float(info.get("started", -1))
	if start < 0.0 or start >= arrival:
		start = actor.walk.start_tick if actor.walk != null and actor.walk.end_tick == arrival else minf(clock.tick, arrival - 1.0)
	var placed: Array = [cells, {}] if flies else CavePlaces.route(cells, {})
	if actor.walk != null and actor.walk.same(placed[0], start, arrival):
		return true # AD-189: a mesma rota em curso: nem procura as alturas de novo (varria todos os prédios)
	_finishing.erase(int(info.id))
	_follow_jump() # o relógio já voltou (o aviso chegou antes do quadro): acerta quem anda antes da perna nova, que já nasce na hora certa
	if flies: # #653: quem voa vai na altura do motor; não entra pela boca da gruta nem desce ao piso dela
		placed[1] = flight_heights(air.route_heights)
	else:
		placed = CavePlaces.route(cells, over_heights(cells, info.get("route_over", [])))
	if not hold: # #615: quem aparece no meio da ida: a rota começa de onde o motor saiu (o posto, #614), não da célula do lugar
		actor.position = Grid.to_world(placed[0][0], float(placed[1].get(0, 0.0)))
	elif not flies:
		_from_inside(actor, placed[0][0])
	if not actor.set_route(placed[0], start, arrival, placed[1]):
		return false
	_lift(actor, info)
	actor.walk.lane = actor.walk.lane_goal # a rota nova sai de onde o corpo está desenhado: nada a mudar aos poucos
	if hold:
		actor.walk.hold(clock.tick)
	if not actor.aloft:
		note_leaving(actor, start, not placed[1].is_empty())
	_pace[int(info.id)] = actor.walk.pace_mps()
	return true


## #615: quem estava dentro do prédio fechado (o boneco espera na entrada, coberto) sai de onde o motor o tem lá dentro (a cama, a bancada): ir da
## entrada até lá e voltar deixava-o atrás do motor a ida toda.
func _from_inside(actor, start: Vector2i) -> void:
	var building := int(room.walls.get(start, -1))
	if building >= 0 and actor.walk == null and start != actor.cell and int(room.walls.get(actor.cell, -1)) == building and actor.post_way.is_empty():
		actor.position = Grid.to_world(start)


## #653: no ar ou no chão, como o motor diz agora, com rota nova ou não.
func _lift(actor, info: Dictionary) -> void:
	actor.aloft = bool(info.get("aloft", false))
	if actor.walk != null:
		actor.walk.lane_goal = 0.0 if actor.aloft else RouteWalk.LANE


## #653: `actor` ganhou rota neste quadro: entra na fila de quem sai da mesma porta no mesmo segundo e à mesma altura (quem voa, ou vai por
## cima dos telhados, não espera quem vai pelo chão).
func note_leaving(actor, start: float, over := true) -> void:
	var top := 0.0
	if over: # sem altura nenhuma na rota, vai toda pelo chão
		for point in actor.walk.points:
			top = maxf(top, _height(point))
	var door: Vector2i = actor.walk.cells[0]
	_leaving.get_or_add(Vector4i(door.x, door.y, roundi(start * 3600.0), roundi(top / Grid.units(LEVEL_M))), []).append(actor.npc_id)


## A altura acima do chão dali (#308: na encosta, dois na mesma rua estão a alturas diferentes e ao mesmo nível).
static func _height(at: Vector3) -> float:
	return at.y - Grid.lift_at(at.x, at.z)


## Desenhado na tela neste quadro (sem câmera, no raio da vista).
func _in_view(actor, center: Vector3, radius: float) -> bool:
	if radius < 0.0:
		return false
	if pose_lod.active:
		return pose_lod.screen_frac(actor.position, actor.scale.y) > 0.0
	return actor.position.distance_squared_to(center) <= radius * radius


## #653: a volta do relógio que ainda não foi acertada (`RouteClock.jumped`), uma vez só: no quadro, ou antes de uma perna nova.
func _follow_jump() -> void:
	if clock.jumped == 0.0:
		return
	var by: float = clock.jumped
	clock.jumped = 0.0
	_keep_place(by, func(actor) -> bool: return _in_view(actor, _view_center, _view_radius))


## #653: o relógio do mundo foi `by` horas para o motor de uma vez (`RouteClock.jumped`; negativo = voltou). Quem está à vista (`seen`) não
## salta: segue de onde está, no passo dele, chega ao fim da perna esse tanto antes do motor e espera ali. Quem está fora da vista é acertado
## na hora. Quando o relógio volta a adiantar, quem estava à frente do motor gasta primeiro a dianteira.
func _keep_place(by: float, seen: Callable) -> void:
	for id in nodes:
		var walk = nodes[id].walk
		if walk == null:
			continue
		if walk.own and (by == -INF or (by < 0.0 and not seen.call(nodes[id]))): # a perna que o cliente criou não tem hora no motor
			walk.resume(clock.tick)
		elif by == -INF:
			walk.rewind()
		elif by > 0.0:
			var spent := minf(walk.early, by)
			walk.from_tick += spent
			walk.early -= spent
			walk._last_tick += spent # #615: o salto do relógio não é tempo de pé: contava duas vezes e puxava para trás quem esperava
			if spent > 0.0: # #615: o motor já o alcançou nesse tanto: a espera encurta
				walk.halt = minf(walk.halt, maxf(walk.due - walk.from_tick, 0.0))
		elif seen.call(nodes[id]):
			walk.from_tick += by
			walk.early -= by
		else:
			walk.rewind()


## #653: quem sai da mesma porta no mesmo segundo vai em fila, o mais rápido na frente (ninguém alcança ninguém), cada um a FILE_M do
## anterior: na abertura da Vila, 26 pares da mesma família faziam a mesma rota um dentro do outro. A linha andada não muda (nem parede, nem
## porta, nem poste novos no caminho) e o último chega segundos de mundo depois do motor, como o fim da rota da #597.
func _line_up() -> void:
	for door in _files.keys():
		if _files[door].done or _files[door].end_tick + 1.0 < clock.tick: # chegou, ou a rota foi trocada no meio (nunca termina)
			_files.erase(door)
	for door in _leaving:
		var ids: Array = _leaving[door].filter(func(id): return nodes.has(id) and nodes[id].walk != null)
		ids.sort_custom(func(a, b): return nodes[a].walk.pace > nodes[b].walk.pace if not is_equal_approx(nodes[a].walk.pace, nodes[b].walk.pace) else a < b)
		for k in ids.size():
			var walk = nodes[ids[k]].walk
			if ids.size() > 1 and walk.lead == 0.0 and walk.start_offset.length() < 0.01: # a cidade abriu com eles já de saída: todos no mesmo ponto da porta
				walk.start_offset = slot_point(ids.size(), k)
			if _files.has(door) and _files[door] != walk:
				walk.leave_after(_files[door], Grid.units(FILE_M) / Grid.CELL)
			_files[door] = walk
	_leaving.clear()


## #597: quem o motor já pôs no destino e terminou de andar o fim da rota entra no lugar da célula (um passo curto, no passo dele).
func _settle_finished() -> void:
	for id in _finishing.keys():
		var actor = nodes.get(id)
		if actor == null or actor.walk == null:
			_finishing.erase(id)
		elif actor.walk.done:
			_finishing.erase(id)
			actor.clear_route()
			actor.move_to(actor.cell, walk_seconds(actor, actor.cell))


## Altura de cada índice "por cima" da rota: o telhado do prédio que cobre a célula (andares × altura do andar); sem prédio
## conhecido ali, um andar. {} quando a rota é toda no chão (o caso comum: nada a procurar).
static func flight_heights(metres: Array) -> Dictionary:
	var out := {}
	for i in metres.size():
		out[i] = Grid.units(metres[i])
	return out


func over_heights(cells: Array, over: Array) -> Dictionary:
	var out := {}
	if over.is_empty():
		return out
	var wanted := {}
	for index in over:
		wanted[cells[int(index)]] = int(index)
	for building in store.buildings.values():
		for entry in building.footprint:
			var cell: Vector2i = building.cell + entry.cell
			if wanted.has(cell):
				out[wanted[cell]] = float(maxi(int(building.get("floors", 1)), 1)) * OVER_FLOOR
	for index in over:
		if not out.has(int(index)):
			out[int(index)] = OVER_FLOOR
	return out


func on_removed(id: int) -> void:
	_dashed.erase(id)
	var actor = nodes.get(id)
	if actor != null and actor.driven:
		actor.set_meta("orphan", true) # #249: o corpo do jogador (posse) não some com o escopo: a mesma figura segue até o escopo novo trazê-lo (ou a posse acabar)
		return
	if actor != null:
		if powers != null:
			powers.forget(id)
		var died: Dictionary = store.lying.get(id, {})
		var loose = null
		if thrown != null:
			loose = thrown.hand_over(id) if not died.is_empty() else null
			thrown.forget(id)
		if streaks != null:
			streaks.forget(id)
		if not died.is_empty() and int(died.building) < 0: # #1188: morreu: o boneco dele fica, caído
			_leave_place(id, actor)
			_lying_people().take(id, died, actor, loose)
			nodes.erase(id)
			_finishing.erase(id)
			_pace.erase(id)
			return
		_leave_place(id, actor)
		if actor.is_visible_in_tree():
			_left[id] = actor.position
		_dispose(actor)
		nodes.erase(id)
	_finishing.erase(id)
	_pace.erase(id)


## Quem sai do desenho deixa a célula em que ainda conta (a da saída, se espera a vez de andar; quem já vai pelo caminho não conta em nenhuma).
func _leave_place(id: int, actor) -> void:
	if _departing.has(id):
		_leave(id, _departing[id])
		_departing.erase(id)
	elif actor.walk == null or _finishing.has(id):
		_leave(id, actor.cell)


func highlight(id: int) -> void:
	if nodes.has(selected):
		nodes[selected].set_selected(false)
	selected = id
	if nodes.has(id):
		nodes[id].set_selected(true)


## Só o NPC que perdeu e o que ganhou o cursor mudam (antes eram os 500 a cada 70 ms).
func hover(id: int) -> void:
	if id == _hovered:
		return
	if nodes.has(_hovered):
		nodes[_hovered].set_hovered(false)
	_hovered = id
	if nodes.has(id):
		nodes[id].set_hovered(true)


func apply_names() -> void:
	for id in nodes:
		if store.names.has(id):
			nodes[id].set_display_name(store.names[id])


## Linhas entre quem conversa com alvo conhecido (cônjuge, pelo motor). Só pares com os dois na cena e a até `TALK_REACH_M` (#640).
func refresh_links() -> void:
	link_pairs.clear()
	var transforms: Array = []
	for id in store.npcs:
		var npc: Dictionary = store.npcs[id]
		if int(npc.action) != SOCIALIZE or npc.get("target", {}).get("kind", "") != "npc":
			continue
		var other := int(npc.target.id)
		if other < int(id) and store.npcs.has(other) and int(store.npcs[other].action) == SOCIALIZE:
			continue # o par já entra pelo de menor id
		var a = nodes.get(id)
		var b = nodes.get(other)
		if a == null or b == null or not a.visible or not b.visible:
			continue
		var from: Vector3 = a.position + Vector3(0, 1.05 * a.scale.y, 0)
		var to: Vector3 = b.position + Vector3(0, 1.05 * b.scale.y, 0)
		var length := from.distance_to(to)
		if length < 0.05 or length > talk_reach():
			continue
		var basis := Basis.looking_at((to - from).normalized(), Vector3.UP if absf((to - from).normalized().y) < 0.99 else Vector3.RIGHT)
		transforms.append(Transform3D(basis * Basis.from_scale(Vector3(0.025, 0.025, length)), (from + to) / 2.0))
		link_pairs.append([int(id), other])
	var multi: MultiMesh = _links.multimesh
	multi.instance_count = transforms.size()
	for i in transforms.size():
		multi.set_instance_transform(i, transforms[i])
	_links.visible = not transforms.is_empty()


## #1188: corre mais depressa do que gente corre? Pela velocidade medida no tempo do mundo (em 60× quem passeia não vira corredor); `dt` serve ao
## passo que anda no tempo real. Quem tem poder e só caminha não conta.
func _outruns_people(actor, dt: float) -> bool:
	if not actor.is_moving():
		actor.ran = []
		return false
	var was: Array = actor.ran
	var mps := 0.0
	if not was.is_empty():
		mps = was[3]
		var s: float = (clock.tick - was[2]) * 3600.0 if NpcActor.world_rate > 0.0 else dt
		if was[0] == _frame - 1 and s > 0.0 and not NpcActor.world_leaps:
			mps = lerpf(mps, Vector2(actor.position.x - was[1].x, actor.position.z - was[1].z).length() * Grid.cell_meters / s, 0.3)
	actor.ran = [_frame, actor.position, clock.tick, mps]
	return mps > PoseLod.SPRINT_MPS * (0.8 if actor.sprints else 1.0)


## A pose de quem não está perto, na vez dele.
func _pose_far(actor) -> void:
	var posed := Time.get_ticks_usec()
	actor.pose_now()
	actor.posed_frame = _frame
	FrameCost.add("npc_pose", posed)


const CUT := 8.0 ## unidades: a câmera que anda mais que isto num quadro saltou (12 m; nem quem corre com poder chega a tanto)
var _eye := Vector3.INF


func advance(delta: float, view_center: Vector3, view_radius: float, far_zoom: bool, bubble_zoom: bool) -> void:
	_frame += 1
	_newborn.clear()
	spawn_step()
	_newborn.clear() # estes são desenhados já neste quadro
	_reap()
	refit_near_posts()
	# #564 (AD-394): o LOD da pose é pelo tamanho na tela (PoseLod). Na isométrica a figura de longe segue o zoom (AD-189); na vista de
	# gente (3ª/1ª pessoa, perspectiva) é por pessoa: o zoom da isométrica não vale ali (antes tirava braços e pernas de quem estava colado).
	var camera := get_viewport().get_camera_3d() if is_inside_tree() else null
	var view_size := get_viewport().get_visible_rect().size if is_inside_tree() else Vector2.ZERO
	pose_lod.begin(camera, view_size.x / view_size.y if view_size.y > 0.0 else 0.0)
	SkinLight.follow(camera)
	var cut := camera != null and camera.global_position.distance_squared_to(_eye) > CUT * CUT # #1399
	_eye = camera.global_position if camera != null else Vector3.INF
	var person_view := pose_lod.active and not pose_lod.ortho
	var crowded := nodes.size() > 150
	var far_iso := far_zoom and crowded and not person_view
	_view_center = view_center
	_view_radius = view_radius if not bubble_zoom else -1.0 # na bolha ninguém está à vista
	if not bubble_zoom and not far_iso:
		var steered := Time.get_ticks_usec()
		_keep_rhythm(delta)
		_separate()
		FrameCost.add("npc_avoid", steered)
	if not _left.is_empty() and _spawn_queue.is_empty():
		_left.clear()
	if store != null:
		clock.observe(int(store.last_tick))
	clock.advance(delta)
	_follow_jump()
	NpcActor.world_tick = clock.tick
	NpcActor.world_rate = _world_rate() # #653/#660 (AD-418): o passo sem rota no tempo do mundo
	if not _leaving.is_empty():
		_line_up()
	if not _departing.is_empty():
		_let_go()
	_skip_left = SkipVeil.tail(clock, _skip_left, delta) # #782
	NpcActor.world_skips = _skip_left > 0.0
	NpcActor.world_leaps = NpcActor.world_skips or clock.leapt
	clock.leapt = false
	if not _finishing.is_empty():
		_settle_finished()
	if thrown != null and thrown.busy():
		thrown.step(delta * NpcActor.world_share, clock.tick * 3600000.0)
	if powers_on and powers != null:
		powers.step(delta, clock.tick * 3600000.0)
	if lying != null and lying.busy():
		lying.step(delta * NpcActor.world_share)
	if lying != null and not lying.bodies.is_empty():
		lying.look()
	if streaks != null and streaks.busy():
		streaks.step(clock.tick * 3600.0)
	var share: float = NpcActor.world_share
	var any_far := false
	var detail_radius := 6.0
	var radius_sq := view_radius * view_radius
	var detail_sq := detail_radius * detail_radius
	var waiting: Array = [] ## quem não está perto e já deu o intervalo da pose: o orçamento escolhe quem posa neste quadro
	var places := PackedInt32Array() ## o lugar de cada um deles em `nodes`
	var place := -1
	var sprinters: Array = [] ## #1188: [tamanho na tela, lugar, boneco] de quem corre mais que gente
	var start := 0 ## a fila gira: começa em quem vem depois do último que posou
	full_posed = 0
	_beat = lerpf(_beat, delta, 0.05)
	var skip := PoseLod.skip_for(_beat)
	var now := Time.get_ticks_msec()
	for id in nodes:
		place += 1
		var actor = nodes[id]
		var at: Vector3 = actor.position if not powers_on or actor.power == null else actor.power.drawn_at() # #692: quem voa está na tela onde é desenhado, não no chão
		# a figura de longe da isométrica e a bolha não posam: nem medem a tela (a cidade de longe fica no custo de antes)
		var frac: float = 0.0 if far_iso or bubble_zoom else pose_lod.screen_frac(at, actor.scale.y)
		var far_now := far_iso
		var climbs: bool = powers_on and actor.power != null and actor.power.climb != null # #953: na parede ou no telhado o corpo só está no lugar com a pose
		if climbs:
			far_now = false
		elif person_view: # fora da tela fica como está (girar a câmera não refaz a multidão de uma vez)
			far_now = actor.far_lod if frac <= 0.0 else (crowded and not actor.driven and PoseLod.far_for(frac, actor.far_lod))
		# AD-189: os setters só quando o estado muda (500 chamadas a menos de cada por quadro)
		if actor.far_lod != far_now:
			actor.set_far(far_now)
			if not far_now:
				far_merge.release(id, actor) # a malha juntada some no mesmo quadro em que braços e pernas voltam
		any_far = any_far or far_now
		if actor.bubble != bubble_zoom:
			actor.set_bubble(bubble_zoom)
		var distance_sq: float = at.distance_squared_to(view_center)
		# fora da tela (ou pequeno demais para ver o gesto) não posa; sem câmera, o raio da vista de antes
		var near: bool = not bubble_zoom and (frac >= PoseLod.MIN_FRAC if pose_lod.active else distance_sq <= radius_sq)
		var detail: bool = detail_zoom and distance_sq <= detail_sq
		if actor.near_detail != detail:
			actor.set_detail(detail)
		near = near or climbs and not bubble_zoom
		if camera != null and frac > 0.0 and not actor.embodied and not actor.far_lod and actor.skin != null and actor.visible: # #1399
			actor.skin.awaits(camera, now, cut)
		if not near or actor.far_lod: # a figura de longe não posa (AD-189): só anda
			actor.tick(delta * share, false, false)
			continue
		# perto da câmera, o corpo do jogador (#222), o selecionado e quem tem esqueleto: pose e animação completas todo quadro
		if climbs or actor.driven or id == selected or actor.near_detail or frac >= PoseLod.FULL_FRAC:
			var posed := Time.get_ticks_usec()
			var plain: bool = not climbs and not actor.driven and id != selected and actor.power == null and actor.loose == null
			var due: bool = not plain or (_frame + int(id)) % skip == 0 and (not actor.embodied or not actor.skin.waits(now)) # #1188
			actor.tick(delta if actor.driven else delta * share, true, due)
			if due:
				actor.posed_frame = _frame
				full_posed += 1
				FrameCost.add("npc_pose", posed) # AD-189: diagnóstico do bench (pose refeita)
			continue
		var rests: bool = actor.tick(delta * share, true, false) # anda todo quadro; o tempo da pose se acumula até a vez dela
		if powers_on and actor.power != null and _outruns_people(actor, delta * share):
			sprinters.append([frac, place, actor])
			continue
		actor.sprints = false
		if _frame - actor.posed_frame >= PoseLod.stride_for(frac, not rests and actor.is_moving()) and (not actor.embodied or not actor.skin.waits(now)):
			if actor.embodied and actor.skin.changed(): # #1188: a peça trocada não espera a fila
				_pose_far(actor)
			else:
				if place <= _lod_cursor:
					start += 1
				waiting.append(actor)
				places.append(place)
	if sprinters.size() > PoseLod.SPRINTERS:
		sprinters.sort_custom(func(x: Array, y: Array) -> bool: return x[0] > y[0])
	for k in sprinters.size():
		var actor = sprinters[k][2]
		actor.sprints = k < PoseLod.SPRINTERS
		if actor.sprints:
			_pose_far(actor)
		elif _frame - actor.posed_frame >= PoseLod.stride_for(sprinters[k][0], true) and (not actor.embodied or not actor.skin.waits(now)): # sem vaga: a fila, no lugar dele
			var spot := places.bsearch(sprinters[k][1])
			places.insert(spot, sprinters[k][1])
			waiting.insert(spot, actor)
			start += int(sprinters[k][1] <= _lod_cursor)
	lod_posed = mini(ceili(waiting.size() / float(PoseLod.spread_for(_beat))), PoseLod.BUDGET - mini(sprinters.size(), PoseLod.SPRINTERS))
	if lod_posed > 0: # quem ficou de fora deste quadro entra primeiro no próximo
		for k in lod_posed:
			_pose_far(waiting[(start + k) % waiting.size()])
		_lod_cursor = places[(start + lod_posed - 1) % waiting.size()]
	far_merge.step(nodes, any_far and not bubble_zoom)
	_link_clock += delta
	if _link_clock >= LINK_SECONDS:
		_link_clock = 0.0
		if bubble_zoom:
			_links.visible = false
		else:
			var linked := Time.get_ticks_usec()
			refresh_links()
			FrameCost.add("npc_links", linked)
