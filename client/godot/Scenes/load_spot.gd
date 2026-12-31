extends RefCounted
## #1188: onde a carga de quem precisa das mãos pousa (`npc_holding.gd`): dos lados, atrás ou à frente; de quem está na cama ou na banheira, em volta
## dela, e sem lugar ali, encostada na parede mais perto. Fora do corpo, do golpe, das paredes, dos móveis, das outras pessoas e do que elas pousaram.
## O lugar é do mundo e vale até a pessoa sair dele ou o golpe passar por cima. A procura só roda quando algo muda; parado, só compara.

const Grid := preload("res://Scenes/grid.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const SwingRoom := preload("res://Scenes/render/swing_room.gd")

const ASIDE := 0.32 ## do meio do corpo à beira da carga
const BACK := 0.30
const LEFT_U := 0.3 ## andou mais que isto: saiu do lugar
const BESIDE := 0.05 ## da cama à carga
const WALL_REACH := 3.0 ## até onde se procura uma parede
const STANDING := Rect2(-0.24, -0.18, 0.48, 0.36)
const SITTING := Rect2(-0.27, -0.22, 0.54, 0.80) ## as pernas à frente
const LYING := Rect2(-0.27, -0.62, 0.54, 1.27) ## deitado, a cabeça em −z

var free := false ## coube
var down := Transform3D() ## a carga, no mundo
var moved := false ## pousada noutro lugar neste quadro
var _at := Vector3.INF ## de onde a pessoa a pousou, e como estava
var _yaw := 0.0
var _mesh: Mesh = null
var _kind := ""
var _arc := -1
var _pose := ""
var _boxes: Array = []


## O que o corpo cobre no chão naquela pose (unidades do boneco, z à frente).
static func body_part(pose: String) -> Rect2:
	if UseMotion.lying(pose):
		return LYING
	return SITTING if UseMotion.seated(pose) or UseMotion.base_of(pose) == UseMotion.KNEEL else STANDING


## O retângulo do chão (x/z do mundo) que cobre `part` da pessoa em `at` virada para `yaw`.
static func ground(part: Rect2, at: Vector2, yaw: float, scale: float) -> Rect2:
	var side := Vector2(cos(yaw), -sin(yaw)) * scale
	var ahead := Vector2(sin(yaw), cos(yaw)) * scale
	var out := Rect2(at + side * part.position.x + ahead * part.position.y, Vector2.ZERO)
	for p: Vector2 in [Vector2(part.end.x, part.position.y), Vector2(part.position.x, part.end.y), part.end]:
		out = out.expand(at + side * p.x + ahead * p.y)
	return out


## O chão que a pessoa `a` ocupa (e onde vai parar, se anda), e o da carga que ela pousou.
static func taken_by(a) -> Array[Rect2]:
	var pose: String = a.use_pose if a.use_pose != "" else a.base_pose()
	var part := body_part(pose)
	var out: Array[Rect2] = [ground(part, Vector2(a.position.x, a.position.z), a.rotation.y, a.scale.x)]
	if a.is_moving():
		out.append(ground(part, Vector2(a._to.x, a._to.z), a.rest_yaw if not is_nan(a.rest_yaw) else a.rotation.y, a.scale.x))
	var held = a._rig.holding if a._rig != null else null
	if held != null and held.on_ground() and a.in_hands != null and a.in_hands.visible and not a.load_shape.is_empty():
		var box: AABB = a.transform * (held.drawn() * a.in_hands.mesh.get_aabb())
		out.append(Rect2(box.position.x, box.position.z, box.size.x, box.size.z))
	return out


func forget() -> void:
	_mesh = null
	free = false


## Há lugar? `down` diz onde. `must`: não há mão que a segure (deitado, ou uma mão só, com a ferramenta nela): vai ao chão de qualquer jeito.
func find(a, tool: bool, must: bool) -> bool:
	moved = false
	var pose: String = a._last_effective
	var kind: String = a._tool_kind if tool else ""
	var arc: int = a.work_arc if tool else -1
	var posed: bool = a.in_hands.mesh == _mesh and pose == _pose and is_same(a.use_boxes, _boxes)
	if posed and a.position == _at and a.rotation.y == _yaw and kind == _kind and arc == _arc:
		return free
	if a.in_hands.mesh == _mesh:
		var off := Vector2(a.position.x - _at.x, a.position.z - _at.z).length()
		if absf(a.position.y - _at.y) < 0.1:
			if free and off < LEFT_U and _keeps(a, kind, arc, posed and off < 0.02, pose):
				_pose = pose; _kind = kind; _arc = arc; _yaw = a.rotation.y; _boxes = a.use_boxes
				if off < 0.02:
					_at = a.position
				return true
			if not free and posed and kind == _kind and off < 0.05 and absf(angle_difference(_yaw, a.rotation.y)) < 0.2:
				return false
	var had: bool = _mesh == a.in_hands.mesh and free
	_at = a.position; _yaw = a.rotation.y; _mesh = a.in_hands.mesh; _kind = kind; _arc = arc; _pose = pose; _boxes = a.use_boxes
	_search(a, kind, must)
	moved = had
	return free


## A carga continua bem onde está? Virar no lugar só a tira dali se o golpe passar por cima; outra pose ou um passo, se o corpo ou um móvel a cobrir.
func _keeps(a, kind: String, arc: int, still: bool, pose: String) -> bool:
	var box: AABB = a.load_shape.box
	var half := Vector2(box.size.x, box.size.z) * 0.5
	if kind != "" and arc != SwingRoom.HANDS and _over(a, a.swing().brief if arc == SwingRoom.BRIEF else a.swing().full, half):
		return false
	return still or not (_over(a, body_part(pose), half) or _in_boxes(a, _spot, half, box.size.y))


var _spot := Vector2() ## o meio da carga pousada (x/z do mundo) e para onde ela está virada
var _down_yaw := 0.0


## O pedaço `part` do corpo (ou do golpe) toca a carga pousada?
func _over(a, part: Rect2, half: Vector2) -> bool:
	return touches(part, Vector2(a.position.x, a.position.z), a.rotation.y, _spot, half, _down_yaw, a.scale.x)


## O mesmo, com a carga em `at` virada para `yaw`: a conta é no referencial dela.
static func touches(part: Rect2, spot: Vector2, spot_yaw: float, at: Vector2, half: Vector2, yaw: float, scale: float) -> bool:
	var d := spot - at
	var seen := Vector2(d.x * cos(yaw) - d.y * sin(yaw), d.x * sin(yaw) + d.y * cos(yaw))
	return SwingRoom.hits(part, seen, spot_yaw - yaw, scale, [Rect2(-half * scale, half * 2.0 * scale)] as Array[Rect2])


## As peças medidas em volta do lugar do uso (ou a cama própria), vistas do corpo.
func _in_boxes(a, at: Vector2, half: Vector2, high: float) -> bool:
	var d := at - Vector2(a.position.x, a.position.z)
	var yaw: float = a.rotation.y
	var seen := Vector2(d.x * cos(yaw) - d.y * sin(yaw), d.x * sin(yaw) + d.y * cos(yaw))
	return SwingRoom.hits(Rect2(-half, half * 2.0), seen, _down_yaw - yaw, a.scale.x, _solid_boxes(a, high * a.scale.y))


func _solid_boxes(a, high: float) -> Array[Rect2]:
	var out: Array[Rect2] = []
	for entry in (a.use_boxes if a.has_use_boxes else a._own_bed_boxes()):
		var box: AABB = entry.box
		if box.end.y > 0.03 and box.position.y < high * Grid.cell_meters:
			out.append(Rect2(box.position.x / Grid.cell_meters, box.position.z / Grid.cell_meters, box.size.x / Grid.cell_meters, box.size.z / Grid.cell_meters))
	return out


func _search(a, kind: String, must: bool) -> void:
	var box: AABB = a.load_shape.box
	var half := Vector2(box.size.x, box.size.z) * 0.5
	var here := Vector2(a.position.x, a.position.z)
	var yaw: float = a.rotation.y
	var size: float = a.scale.x
	var body := body_part(_pose)
	var room: Dictionary = a.around()
	var walls: Array[Rect2] = room.walls
	var things: Array[Rect2] = room.things
	var boxes := _solid_boxes(a, box.size.y * a.scale.y)
	_down_yaw = yaw
	var lies := UseMotion.lying(_pose)
	var side := Vector2(cos(yaw), -sin(yaw)) * size
	var ahead := Vector2(sin(yaw), cos(yaw)) * size
	var part := Rect2(-half, half * 2.0)
	var fits := func(p: Vector2, solid := true) -> bool:
		var at := here + side * p.x + ahead * p.y
		if SwingRoom.hits(part, at, yaw, size, walls) or _behind(walls, here, at):
			return false
		if not solid:
			return true
		return not (touches(body, here, yaw, at, half, yaw, size) or kind != "" and touches(a.swing().full, here, yaw, at, half, yaw, size)
			or SwingRoom.hits(part, at, yaw, size, things) or _in_boxes(a, at, half, box.size.y))
	var places := _ring(body, boxes, half, size) if lies else _sides(a, half)
	free = false
	var place := places[0]
	for p: Vector2 in places:
		if fits.call(p):
			place = p
			free = true
			break
	if must and not free: # não some: encostada na parede mais perto; nem ali, onde ao menos não a atravessa
		for solid: bool in [true, false]:
			for p: Vector2 in (_by_walls(walls, here, yaw, size, half) if solid else places):
				if not free and fits.call(p, solid):
					place = p
					free = true
		free = true
	_spot = here + side * place.x + ahead * place.y
	down = a.transform * Transform3D(a.load_shape.turn, Vector3(place.x - box.get_center().x, a.floor_under(Vector3(place.x, 0.0, place.y)) - box.position.y, place.y - box.get_center().z))


## Em pé, sentado ou ajoelhado: ao alcance da mão.
static func _sides(a, half: Vector2) -> Array[Vector2]:
	var s := 1.0 if a.main_hand() == 0 else -1.0
	var out := ASIDE + half.x
	var back := BACK + half.y
	return [Vector2(s * out, 0.0), Vector2(-s * out, 0.0), Vector2(s * out, -back), Vector2(-s * out, -back), Vector2(0.0, -back), Vector2(s * out, back), Vector2(-s * out, back)]


## Em volta da cama ou da banheira (o que está sob o corpo), do mais perto do peito ao mais longe.
static func _ring(body: Rect2, boxes: Array[Rect2], half: Vector2, size: float) -> Array[Vector2]:
	var core := body
	for rect in boxes:
		var mine := Rect2(rect.position / size, rect.size / size)
		if mine.intersects(body.grow(-0.1)):
			core = core.merge(mine)
	var out: Array[Vector2] = []
	for gap: float in [BESIDE, BESIDE + 0.3]:
		var reach := core.grow_individual(half.x + gap, half.y + gap, half.x + gap, half.y + gap)
		for k in 9:
			var x := lerpf(reach.position.x, reach.end.x, k / 8.0)
			var z := lerpf(reach.position.y, reach.end.y, k / 8.0)
			out.append_array([Vector2(reach.position.x, z), Vector2(reach.end.x, z), Vector2(x, reach.position.y), Vector2(x, reach.end.y)])
	out.sort_custom(func(p: Vector2, q: Vector2) -> bool: return p.distance_squared_to(CHEST) < q.distance_squared_to(CHEST))
	return out


const CHEST := Vector2(0.0, -0.2)


## Rente a cada parede em volta, da mais perto à mais longe.
static func _by_walls(walls: Array[Rect2], here: Vector2, yaw: float, size: float, half: Vector2) -> Array[Vector2]:
	var side := Vector2(cos(yaw), -sin(yaw))
	var ahead := Vector2(sin(yaw), cos(yaw))
	var wide := (Vector2(absf(side.x), absf(side.y)) * half.x + Vector2(absf(ahead.x), absf(ahead.y)) * half.y) * size + Vector2.ONE * (SwingRoom.GAP * 2.0)
	var out: Array[Vector2] = []
	for rect in walls:
		var along := 0 if rect.size.x > rect.size.y else 1
		var across := 1 - along
		var steps := maxi(1, ceili(rect.size[along] / 0.2))
		for k in steps + 1:
			var at := Vector2()
			at[along] = lerpf(rect.position[along], rect.end[along], float(k) / steps)
			at[across] = rect.end[across] + wide[across] if here[across] > rect.get_center()[across] else rect.position[across] - wide[across]
			var d := at - here
			if d.length() < WALL_REACH:
				out.append(Vector2(d.dot(side), d.dot(ahead)) / size)
	out.sort_custom(func(p: Vector2, q: Vector2) -> bool: return p.length_squared() < q.length_squared())
	return out


## Uma parede (ou cerca) entre a pessoa e o lugar: é outro cômodo, ou a rua.
static func _behind(walls: Array[Rect2], from: Vector2, to: Vector2) -> bool:
	var steps := maxi(1, ceili(from.distance_to(to) / 0.03))
	for rect in walls:
		for k in steps + 1:
			if rect.has_point(from.lerp(to, float(k) / steps)):
				return true
	return false
