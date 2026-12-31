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

var _due := 0.0 ## quantos a passada ainda deve olhar
var _next := 0
var _clock := 0.0
var _looking := {} ## id da instância -> boneco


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


## A volta inteira leva `EVERY_S`, uns poucos por passada: todos contra todos num quadro só, numa praça cheia, era um tranco.
func step(delta: float, people: Array, own: Node3D) -> void:
	_clock += delta
	if people.is_empty() or not Levels.on("gaze"):
		for actor in _looking.values():
			_free(actor)
		_looking.clear()
		return
	_due = minf(_due + people.size() * delta / EVERY_S, people.size())
	while _due >= 1.0:
		_due -= 1.0
		if _next >= people.size():
			_next = 0
			_forget(people)
		var actor: Node3D = people[_next]
		_next += 1
		if actor.glancing(): # #1361: viu passar quem corre
			_looking[actor.get_instance_id()] = actor
			continue
		if actor == own or fposmod(_clock / TURN_S + float(actor.npc_id % 13) / 13.0, 1.0) > SHARE:
			if _looking.erase(actor.get_instance_id()):
				_free(actor)
			continue
		actor.gaze_at = pick(actor, people, own)
		_looking[actor.get_instance_id()] = actor


## Quem saiu de perto para de olhar.
func _forget(people: Array) -> void:
	for id: int in _looking.keys():
		if not is_instance_valid(_looking[id]) or not people.has(_looking[id]):
			_free(_looking[id])
			_looking.erase(id)


static func _free(actor) -> void:
	if is_instance_valid(actor):
		actor.gaze_at = Vector3.INF
