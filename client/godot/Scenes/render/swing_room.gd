extends RefCounted
## #673 (AD-424): o espaço do golpe de trabalho. Quem trabalha com ferramenta de cabo (enxada, machado, vara, lança...) junto da cerca do
## quintal ou da parede de um prédio vira o corpo para onde o golpe inteiro cabe; se nenhum rumo serve, dá um passo dentro da mesma célula;
## se nem assim, golpeia curto, e sem lugar nem para isso trabalha com as mãos. Só desenho: a célula é a do motor. Conta feita quando a pessoa chega, começa a trabalhar ou o quintal
## muda, nunca por quadro; o alcance de cada ferramenta é medido da peça desenhada (`Props.tool`), não uma constante solta.

const Grid := preload("res://Scenes/grid.gd")
const Props := preload("res://Scenes/npc_props.gd")
const Pose := preload("res://Scenes/body_pose.gd")
const Grips := preload("res://Scenes/npc_grips.gd")

const DIRS: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]
const FENCE_AT := 0.47 ## do centro da célula ao eixo da cerca (`ground_renderer._fence`)
const FENCE_HALF := 0.03 ## meia espessura da cerca (o poste)
const WALL_HALF := 0.03 ## a face de fora da parede fica na aresta da célula; o rodapé passa dela 0,02
const GAP := 0.02 ## folga entre a ferramenta (ou o corpo) e o obstáculo
const FLOOR_GAP := 0.015 ## a ferramenta para a esta altura do chão no fim do golpe
const TURNS := 16 ## rumos provados, a cada 22,5°
const STEP_COST := 20.0 ## um passo de 0,1 célula custa 2 rad: vira-se antes de sair do lugar
const STEP_MAX := 0.28 ## até onde o passo vai do centro da célula (o corpo inteiro continua nela)
const STEPS: Array[float] = [-0.28, -0.14, 0.0, 0.14, 0.28]
const ELBOW_ROOM := 0.4 ## o passo não encosta em quem divide a célula

enum {FULL, BRIEF, HANDS} ## o golpe inteiro, o curto, ou a ferramenta posta de lado

const ARM_HIGH := Grips.HIGH ## o braço no alto do golpe (rad) e embaixo; `npc_actor` balança entre os dois
const ARM_LOW := Grips.LOW
const SHORT_ARC := 0.45 ## o golpe curto: só este tanto de arco, com a ferramenta junto do corpo
const LEAN := 0.15 ## a inclinação do tronco no golpe e o quanto ela balança
const LEAN_SWAY := 0.05
const BODY := Rect2(-0.27, -0.2, 0.54, 0.42) ## o corpo com os braços, visto de cima (unidades do boneco, +y do Rect2 = à frente)

var fences: Dictionary = {} ## célula do quintal -> bits de DIRS cercados
var gates: Dictionary = {} ## #684: célula do quintal -> [Rect2] dos mourões e da folha do portão
var walls: Dictionary = {} ## célula coberta por prédio -> id
var water := Callable() ## #653: (célula) -> bool, a água desenhada: quem anda não se desvia para dentro dela (`side_room.gd`)
var posts = null ## LampPosts: os postes e a frente dos enfeites de fachada (bigorna, tonel, caixote; #669)

static var _measured: Dictionary = {}
var _edges: Dictionary = {} ## célula -> Array[Rect2] (`edges`), até o próximo `forget`


## #653: as cercas da célula e as faces de parede entre ela e as vizinhas de +x e +y (cada face uma vez só), para quem desvia na rua.
func edges(cell: Vector2i) -> Array[Rect2]:
	var known = _edges.get(cell)
	if known != null:
		return known
	var out: Array[Rect2] = []
	var mask := int(fences.get(cell, 0))
	var here := int(walls.get(cell, -1))
	for i in 4:
		if mask & (1 << i):
			out.append(_edge(cell, DIRS[i], FENCE_AT, FENCE_HALF))
		if i % 2 == 0 and int(walls.get(cell + DIRS[i], -1)) != here:
			out.append(_edge(cell, DIRS[i], 0.5, 0.0))
	_edges[cell] = out
	return out


## As cercas ou as paredes mudaram.
func forget() -> void:
	_edges.clear()


## Onde passa a ferramenta `kind` no golpe: {full, brief: Rect2 visto de cima (x do boneco, z à frente), low (o braço embaixo, onde ela não
## entra no chão)}. `lean` e `drop`: a inclinação e a descida a mais da postura; `hip_y`: onde o tronco
## gira (#592: a criança tem o quadril mais baixo).
static func measure(kind: String, lean := 0.0, drop := 0.0, hip_y := Pose.HIP_Y) -> Dictionary:
	lean = ceilf(lean / 0.05 - 0.001) * 0.05
	var key := [kind, roundi(lean * 20.0), roundi(drop * 100.0), roundi(hip_y * 100.0)]
	if _measured.has(key):
		return _measured[key]
	var points := PackedVector3Array()
	var holder := Node3D.new()
	var root := Props.tool(holder, kind)
	for part: MeshInstance3D in root.get_children():
		var box := part.mesh.get_aabb()
		for c in 8:
			points.append(part.transform * box.get_endpoint(c))
	holder.free()
	var low := ARM_LOW
	while low > ARM_HIGH + SHORT_ARC and _lowest(kind, points, low, LEAN + LEAN_SWAY + lean, drop, hip_y) < FLOOR_GAP:
		low -= 0.05
	_measured[key] = {"full": _swept(kind, points, ARM_HIGH, low, lean, hip_y), "brief": _swept(kind, points, low - SHORT_ARC, low, lean, hip_y, true), "low": low}
	return _measured[key]


## Um ponto da ferramenta no corpo (unidades do boneco) com o braço em `arm` e o tronco em `lean`: a mesma conta do desenho (`npc_grips.gd`).
static func _at(kind: String, p: Vector3, arm: float, lean: float, hip_y: float, s: float, tight: bool) -> Vector3:
	var at := Grips.place(kind, arm, s, Pose.SHOULDER_Y, tight) * p
	if Grips.stands(kind):
		return at
	var hip := Vector3(0, hip_y, 0)
	return Basis(Vector3.UP, Grips.twist(kind, s, tight)) * (Basis(Vector3.RIGHT, lean + Grips.bend(kind, arm)) * (at - hip)) + hip


static func _lowest(kind: String, points: PackedVector3Array, arm: float, lean: float, drop: float, hip_y: float) -> float:
	var low := INF
	for p in points:
		low = minf(low, minf(_at(kind, p, arm, lean, hip_y, -1.0, false).y, _at(kind, p, arm, lean, hip_y, -1.0, true).y) - (0.0 if Grips.stands(kind) else drop))
	return low


static func _swept(kind: String, points: PackedVector3Array, from: float, to: float, lean: float, hip_y: float, tight := false) -> Rect2:
	var lo := Vector2(INF, 0.0) # desde o corpo: a cerca fina entre ele e a ponta também conta
	var hi := Vector2(-INF, 0.0)
	for k in 17:
		var s := k / 8.0 - 1.0
		for p in points:
			var at := _at(kind, p, lerpf(from, to, (s + 1.0) * 0.5), LEAN + s * LEAN_SWAY + lean, hip_y, -1.0, tight)
			lo = lo.min(Vector2(minf(at.x, -at.x), at.z)) # dos dois lados: destro ou canhoto
			hi = hi.max(Vector2(maxf(at.x, -at.x), at.z))
	return Rect2(lo, hi - lo)


## Cercas, paredes, postes de lampião e enfeites de fachada ao alcance de quem trabalha na célula (x/z do mundo). Vazio em campo aberto (o caso comum).
func obstacles(cell: Vector2i) -> Array[Rect2]:
	var out: Array[Rect2] = []
	if fences.is_empty() and walls.is_empty():
		return out
	for dy: int in [-1, 0, 1]:
		for dx: int in [-1, 0, 1]:
			var at := cell + Vector2i(dx, dy)
			var here := int(walls.get(at, -1))
			add_fences(out, at, fences, gates)
			for i in 4:
				var once: bool = i % 2 == 0 or (i == 1 and dx == -1) or (i == 3 and dy == -1) # a aresta é de duas células: uma vez só
				if once and int(walls.get(at + DIRS[i], -1)) != here:
					out.append(_edge(at, DIRS[i], 0.5, WALL_HALF))
	if posts != null:
		var half := Vector2.ONE * Grid.units(0.05)
		for post: Vector2 in posts.around(Vector2(cell) + Vector2(0.5, 0.5), 1.5):
			out.append(Rect2(post - half, half * 2.0))
	return out


## A cerca e o portão da célula `at`, na planta.
static func add_fences(out: Array[Rect2], at: Vector2i, fence_bits: Dictionary, gate_rects: Dictionary, steps = null) -> void:
	var mask := int(fence_bits.get(at, 0))
	if mask != 0:
		for i in 4:
			if mask & (1 << i) and not (steps != null and steps.is_valid() and steps.covers(at) and steps.covers(at + DIRS[i]) and steps.can_step(at, at + DIRS[i])):
				out.append(_edge(at, DIRS[i], FENCE_AT, FENCE_HALF))
	if gate_rects.has(at):
		out.append_array(gate_rects[at])


static func _edge(cell: Vector2i, dir: Vector2i, at: float, half: float) -> Rect2:
	var middle := Vector2(cell) + Vector2(0.5, 0.5) + Vector2(dir) * at
	var size := Vector2(half, 0.5) if dir.x != 0 else Vector2(0.5, half)
	return Rect2(middle - size, size * 2.0)


## O retângulo `part` do corpo (unidades do boneco) em `spot` virado para `yaw` toca algum obstáculo? (eixos separadores)
static func hits(part: Rect2, spot: Vector2, yaw: float, scale: float, rects: Array[Rect2]) -> bool:
	var ahead := Vector2(sin(yaw), cos(yaw))
	var side := Vector2(ahead.y, -ahead.x)
	var middle := part.get_center() * scale
	var half := part.size * 0.5 * scale + Vector2(GAP, GAP)
	var at := spot + side * middle.x + ahead * middle.y
	var reach := Vector2(absf(side.x) * half.x + absf(ahead.x) * half.y, absf(side.y) * half.x + absf(ahead.y) * half.y)
	for rect in rects:
		var d := rect.get_center() - at
		var r := rect.size * 0.5
		if absf(d.x) >= r.x + reach.x or absf(d.y) >= r.y + reach.y:
			continue
		if absf(d.dot(side)) >= half.x + absf(side.x) * r.x + absf(side.y) * r.y:
			continue
		if absf(d.dot(ahead)) >= half.y + absf(ahead.x) * r.x + absf(ahead.y) * r.y:
			continue
		return true
	return false


static func fits(tool: Rect2, spot: Vector2, yaw: float, scale: float, rects: Array[Rect2]) -> bool:
	return not hits(tool, spot, yaw, scale, rects) and not hits(BODY, spot, yaw, scale, rects)


## #678: o golpe que cabe com o corpo parado em `spot` e virado para `yaw` (na peça do ofício e no corpo do jogador o rumo já está dado).
static func arc_at(swing: Dictionary, spot: Vector2, yaw: float, scale: float, rects: Array[Rect2]) -> int:
	if rects.is_empty() or not hits(swing.full, spot, yaw, scale, rects):
		return FULL
	return HANDS if hits(swing.brief, spot, yaw, scale, rects) else BRIEF


## Onde e para onde trabalhar: {spot, yaw, arc}. Prefere o lugar `home` e o rumo `prefer`; depois vira, depois dá um passo (`steps`: os
## lugares da célula a que pode ir; vazio = não sai do lugar, o corpo do jogador), por fim o golpe curto. `others`: quem divide a célula.
static func stance(swing: Dictionary, home: Vector2, prefer: float, scale: float, rects: Array[Rect2], steps: Array = [], others: Array = []) -> Dictionary:
	if rects.is_empty() or fits(swing.full, home, prefer, scale, rects):
		return {"spot": home, "yaw": prefer, "arc": FULL}
	for arc: int in [FULL, BRIEF]:
		var tool: Rect2 = swing.full if arc == FULL else swing.brief
		var turned := _best_turn(tool, home, prefer, scale, rects)
		if not is_nan(turned):
			return {"spot": home, "yaw": turned, "arc": arc}
		var best := {}
		var best_cost := INF
		for spot: Vector2 in steps:
			if others.any(func(o: Vector2) -> bool: return o.distance_to(spot) < ELBOW_ROOM):
				continue
			var cost := spot.distance_to(home) * STEP_COST
			if cost >= best_cost:
				continue
			var yaw := _best_turn(tool, spot, prefer, scale, rects)
			if not is_nan(yaw) and cost + absf(angle_difference(prefer, yaw)) < best_cost:
				best_cost = cost + absf(angle_difference(prefer, yaw))
				best = {"spot": spot, "yaw": yaw, "arc": arc}
		if not best.is_empty():
			return best
	return {"spot": home, "yaw": prefer, "arc": HANDS}


## O rumo mais perto de `prefer` em que a ferramenta e o corpo cabem; NAN se nenhum.
static func _best_turn(tool: Rect2, spot: Vector2, prefer: float, scale: float, rects: Array[Rect2]) -> float:
	for k in TURNS:
		var yaw := prefer + (1.0 if k % 2 == 1 else -1.0) * float((k + 1) / 2) * TAU / TURNS
		if fits(tool, spot, yaw, scale, rects):
			return wrapf(yaw, -PI, PI)
	return NAN


## Os lugares da célula a que quem trabalha pode dar o passo (o corpo inteiro continua nela).
static func steps_of(cell: Vector2i) -> Array:
	var out: Array = []
	var middle := Vector2(cell) + Vector2(0.5, 0.5)
	for dz in STEPS:
		for dx in STEPS:
			out.append(middle + Vector2(dx, dz))
	return out
