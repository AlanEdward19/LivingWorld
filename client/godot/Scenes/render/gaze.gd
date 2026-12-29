extends RefCounted
## #1320: o olhar que acompanha: quem está perto da vista, à toa ou andando, vira a cabeça para quem passa (primeiro o corpo de quem
## joga). Escolhe o alvo algumas vezes por segundo; a volta da cabeça, com limite de pescoço, é do boneco (`npc_actor._look_to`).

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Grid := preload("res://Scenes/grid.gd")

const EVERY_S := 0.35
const REACH_M := 4.5
const CONE := 1.9 ## rad: além disso está às costas
const SHARE := 0.55 ## da volta de atenção de cada um, quanto ele olha: ninguém encara sem parar
const TURN_S := 9.0

var _wait := 0.0
var _clock := 0.0
var _looking: Array = []


## Para onde `me` olharia: o mais perto à frente dele; quem joga conta como se estivesse à metade da distância. INF sem ninguém.
static func pick(me: Node3D, others: Array, own: Node3D) -> Vector3:
	var best := Grid.units(REACH_M)
	var out := Vector3.INF
	for other: Node3D in others:
		if other == me:
			continue
		var to := other.position - me.position
		var far := Vector2(to.x, to.z).length()
		if far < 0.15 or absf(angle_difference(me.rotation.y, atan2(to.x, to.z))) > CONE:
			continue
		if other == own:
			far *= 0.5
		if far < best:
			best = far
			out = other.position + Vector3(0, 0.95 * other.scale.y, 0)
	return out


func step(delta: float, people: Array, own: Node3D) -> void:
	_clock += delta
	_wait -= delta
	if _wait > 0.0:
		return
	_wait = EVERY_S
	for actor in _looking:
		if is_instance_valid(actor):
			actor.gaze_at = Vector3.INF
	_looking.clear()
	if not Levels.on("gaze"):
		return
	for actor in people:
		if actor == own or fposmod(_clock / TURN_S + float(actor.npc_id % 13) / 13.0, 1.0) > SHARE:
			continue
		actor.gaze_at = pick(actor, people, own)
		_looking.append(actor)
