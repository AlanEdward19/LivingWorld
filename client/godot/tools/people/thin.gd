extends RefCounted
## #1188: tira triângulos de uma peça que dobra: o erro é medido em várias poses do corpo, não só na do molde. Medido só de braço aberto, a
## manga se juntava à barra da túnica, e de braço baixo virava uma asa. Cada vértice que sai cai em cima de um vizinho, que já existe.

const Rig := preload("res://Scenes/people/person_rig.gd")
const ARM := 0.733038 ## o braço aberto do molde
const FLIP := 0.25 ## quanto uma face pode virar
const EDGE := 6.0 ## peso da beira do pano (gola, punho, barra)

var poses: Array[PackedVector3Array] = [] ## os vértices em cada pose
var _group := PackedInt32Array() ## vértice -> ponto (os das emendas de cor dividem o ponto)
var _tris: Array = [] ## [a, b, c] em vértices; null: saiu
var _of := {} ## ponto -> {triângulo: true}
var _quad := {} ## ponto -> uma conta por pose
var _best := {} ## ponto -> [custo, destino]


func _init(p: PackedVector3Array, bones: PackedByteArray, weights: PackedFloat32Array, rest: PackedVector3Array) -> void:
	for turns in [{}, _down(0.0), _down(1.45), _down(-0.75), _down(0.75, 1.7)]:
		poses.append(_posed(p, bones, weights, rest, turns))
	var seen := {}
	for i in p.size():
		var key := (p[i] / 0.00005).round()
		if not seen.has(key):
			seen[key] = i
		_group.append(seen[key])


## Braços baixos, à frente (`fore`), erguidos (`fore` negativo) ou de cotovelo dobrado; as pernas dão o passo junto e a cabeça vira.
static func _down(fore: float, elbow := 0.25) -> Dictionary:
	var out := {}
	for s: float in [1.0, -1.0]:
		var left := s > 0.0
		var hang := Basis(Vector3.BACK, -ARM * s)
		var up := Basis(Vector3.BACK, 1.9 * s) if fore < 0.0 else Basis(Vector3.RIGHT, -fore)
		out[Rig.ARM_L if left else Rig.ARM_R] = up * hang
		out[Rig.FORE_L if left else Rig.FORE_R] = hang.inverse() * Basis(Vector3.RIGHT, -elbow) * hang
		out[Rig.THIGH_L if left else Rig.THIGH_R] = Basis(Vector3.RIGHT, -0.5 * s * signf(fore + 0.01))
		out[Rig.SHIN_L if left else Rig.SHIN_R] = Basis(Vector3.RIGHT, 0.7 if fore > 0.0 else 0.2)
	out[Rig.HEAD] = Basis(Vector3.UP, 0.5) if fore > 0.0 else Basis(Vector3.RIGHT, 0.35)
	return out


static func _posed(p: PackedVector3Array, bones: PackedByteArray, weights: PackedFloat32Array, rest: PackedVector3Array, turns: Dictionary) -> PackedVector3Array:
	var at: Array[Transform3D] = []
	for i in rest.size():
		var up: Transform3D = at[Rig.PARENT[i]] if Rig.PARENT[i] >= 0 else Transform3D.IDENTITY
		var turn: Basis = turns.get(i, Basis.IDENTITY)
		at.append(up * Transform3D(turn, rest[i] - turn * rest[i]))
	var out := PackedVector3Array()
	for i in p.size():
		var v := Vector3.ZERO; var all := 0.0
		for q in 4:
			var w := weights[i * 4 + q]
			v += at[bones[i * 4 + q]] * p[i] * w
			all += w
		out.append(v / all if all > 0.0 else p[i])
	return out


func run(tris: PackedInt32Array, goal: int) -> PackedInt32Array:
	_tris = []; _of = {}; _quad = {}; _best = {}
	for t in range(0, tris.size(), 3):
		var one := [tris[t], tris[t + 1], tris[t + 2]]
		if _group[one[0]] == _group[one[1]] or _group[one[1]] == _group[one[2]] or _group[one[0]] == _group[one[2]]:
			continue
		for v in one:
			var g := _group[v]
			if not _of.has(g):
				_of[g] = {}
			_of[g][_tris.size()] = true
		_tris.append(one)
	for g in _of:
		var all := []
		for pose in poses.size():
			var q := PackedFloat64Array(); q.resize(10)
			for t in _of[g]:
				var c := _corners(t, pose)
				var n: Vector3 = (c[1] - c[0]).cross(c[2] - c[0])
				var area := n.length()
				if area > 0.0:
					_plane(q, n / area, c[0], area)
					for k in 3:
						var u := _group[_tris[t][k]]; var v := _group[_tris[t][(k + 1) % 3]]
						if (u == g or v == g) and _shared(u, v) == 1:
							var along: Vector3 = c[(k + 1) % 3] - c[k]
							_plane(q, along.cross(n).normalized(), c[k], along.length_squared() * EDGE)
			all.append(q)
		_quad[g] = all
	for g in _of:
		_choose(g)
	var left := _tris.size()
	while left > goal:
		var pick := -1; var least := INF
		for g in _best:
			if _best[g][0] < least:
				least = _best[g][0]; pick = g
		if pick < 0:
			break
		left -= _join(pick, _best[pick][1])
	var out := PackedInt32Array()
	for one in _tris:
		if one != null:
			out.append_array(one)
	return out


func _corners(t: int, pose: int) -> Array:
	return [poses[pose][_group[_tris[t][0]]], poses[pose][_group[_tris[t][1]]], poses[pose][_group[_tris[t][2]]]]


static func _plane(q: PackedFloat64Array, n: Vector3, on: Vector3, w: float) -> void:
	var d := -n.dot(on)
	var r := [n.x * n.x, n.x * n.y, n.x * n.z, n.x * d, n.y * n.y, n.y * n.z, n.y * d, n.z * n.z, n.z * d, d * d]
	for i in 10:
		q[i] += r[i] * w


static func _error(q: PackedFloat64Array, v: Vector3) -> float:
	return q[0] * v.x * v.x + 2.0 * (q[1] * v.x * v.y + q[2] * v.x * v.z + q[3] * v.x) + q[4] * v.y * v.y + 2.0 * (q[5] * v.y * v.z + q[6] * v.y) + q[7] * v.z * v.z + 2.0 * q[8] * v.z + q[9]


func _shared(u: int, v: int) -> int:
	var n := 0
	for t in _of[u]:
		n += int(_of[v].has(t))
	return n


func _near(g: int) -> Dictionary:
	var out := {}
	for t in _of[g]:
		for v in _tris[t]:
			if _group[v] != g:
				out[_group[v]] = true
	return out


## O vizinho em que este ponto cai com menos estrago.
func _choose(g: int) -> void:
	_best.erase(g)
	var near := _near(g)
	var edge := near.keys().any(func(u): return _shared(g, u) == 1)
	var least := INF; var pick := -1
	for u in near:
		var shared := _shared(g, u)
		if edge and shared != 1 or shared > 2:
			continue
		var cost := 0.0
		for pose in poses.size():
			var v := poses[pose][u]
			cost += absf(_error(_quad[g][pose], v)) + absf(_error(_quad[u][pose], v)) * 0.5
		cost += 1e-9 + 1e-7 * poses[0][g].distance_squared_to(poses[0][u])
		if cost < least and _fits(g, u, near, shared):
			least = cost; pick = u
	if pick >= 0:
		_best[g] = [least, pick]


func _fits(g: int, u: int, near: Dictionary, shared: int) -> bool:
	var both := 0
	for w in _near(u):
		both += int(near.has(w))
	if both > shared: # fecharia um tubo ou dobraria o pano sobre ele mesmo
		return false
	if _pairs(g, u).is_empty():
		return false
	for t in _of[g]:
		if _of[u].has(t):
			continue
		for pose in poses.size():
			var c := _corners(t, pose)
			var was: Vector3 = (c[1] - c[0]).cross(c[2] - c[0])
			for k in 3:
				if _group[_tris[t][k]] == g:
					c[k] = poses[pose][u]
			var now: Vector3 = (c[1] - c[0]).cross(c[2] - c[0])
			if now.dot(was) < FLIP * now.length() * was.length() or now.length() < 1e-9:
				return false
	return true


## Cada vértice do ponto que sai -> o do destino no mesmo lado da emenda. Vazio: há um lado sem par, e a cor escorreria.
func _pairs(g: int, u: int) -> Dictionary:
	var to := {}
	for t in _of[g]:
		if not _of[u].has(t):
			continue
		var a := -1; var b := -1
		for v in _tris[t]:
			if _group[v] == g: a = v
			elif _group[v] == u: b = v
		to[a] = b
	for t in _of[g]:
		for v in _tris[t]:
			if _group[v] == g and not to.has(v):
				return {}
	return to


func _join(g: int, u: int) -> int:
	var to := _pairs(g, u)
	var touched := _near(g)
	var gone := 0
	for t in _of[g].keys():
		if _of[u].has(t):
			for v in _tris[t]:
				if _group[v] != g:
					_of[_group[v]].erase(t)
			_tris[t] = null
			gone += 1
		else:
			for k in 3:
				if _group[_tris[t][k]] == g:
					_tris[t][k] = to[_tris[t][k]]
			_of[u][t] = true
	for pose in poses.size():
		for i in 10:
			_quad[u][pose][i] += _quad[g][pose][i]
	_of.erase(g); _quad.erase(g); _best.erase(g)
	for w in touched.keys():
		if _of.has(w) and _of[w].is_empty():
			_of.erase(w); _quad.erase(w); _best.erase(w); touched.erase(w)
	for w in _near(u):
		touched[w] = true
	touched[u] = true
	for w in touched:
		_choose(w)
	return gone
