extends RefCounted
## #1371: as peças de quem é do mundo mágico, costuradas das que o molde já tem (`people.mold`): mesmos ossos, traços e níveis, sem malha nova
## no disco e sem chamada de desenho a mais. Cada peça é feita uma vez, na primeira pessoa que a veste, na linha de trabalho.

const Mold := preload("res://Scenes/people/person_mold.gd")
const ARM := 0.733038 ## o braço aberto do molde (`person_mesh`)
const CLOAK := 13.0 / 16.0 ## a cor do chapéu
const EDGE := 6.0 / 16.0 ## a do cinto
const LINEN := 12.0 / 16.0
const NAMES := ["hat_pointed", "hat_wide", "cape", "bell", "scarf", "scarf_end"]

static var _made: Dictionary = {}
static var _gate := Mutex.new()


## A peça costurada, ou nulo se o nome não é daqui. O molde já está lido (`Mold.load_once`).
static func piece(name: String) -> Variant:
	if not name in NAMES:
		return null
	_gate.lock()
	if not _made.has(name):
		_made[name] = _sew(name)
	var out: Dictionary = _made[name]
	_gate.unlock()
	return out


static func _sew(name: String) -> Dictionary:
	match name:
		"hat_pointed": return _cut("hat_straw", _any, func(v: Vector3, _n: Vector3) -> Vector3: return _cone(v, 0.30, 0.92))
		"hat_wide": return _cut("hat_straw", _any, func(v: Vector3, _n: Vector3) -> Vector3: return _cone(v, 0.15, 1.30))
		"cape": return _cut("top_dress", _is_cape, _as_cape, CLOAK)
		"bell": return _cut("top_dress", _is_cuff, _as_bell, EDGE)
		"scarf": return _cut("belt_dress", _any, _as_scarf, LINEN, "chest")
	return _cut("apron_tunic_bib", func(v: Vector3) -> bool: return v.y > 0.98, _as_end, LINEN)


static func _any(_v: Vector3) -> bool:
	return true


const BRIM := 1.668 ## a altura em que a copa do chapéu de palha sai da aba
const CROWN := 0.088 ## o raio da copa ali

## A copa vira um cone que cai para trás na ponta; a aba abre ou fecha.
static func _cone(v: Vector3, high: float, brim: float) -> Vector3:
	var c := Vector2(v.x, v.z + 0.002)
	var r := c.length()
	var up := clampf((v.y - BRIM) / (1.740 - BRIM), 0.0, 1.0)
	if r > CROWN * 1.12 or up <= 0.0:
		return Vector3(c.x * lerpf(1.0, brim, smoothstep(CROWN, 0.15, r)), v.y - 0.010 * smoothstep(CROWN, 0.16, r) * (brim - 0.6), c.y * lerpf(1.0, brim, smoothstep(CROWN, 0.15, r)) - 0.002)
	var s := clampf(up * 0.34 + (1.0 - minf(r / CROWN, 1.0)) * 0.66 * smoothstep(0.0, 0.5, up), 0.0, 1.0)
	var ring := c.normalized() * CROWN * (1.0 - s) * (1.0 - 0.10 * sin(s * 9.0) * s) if r > 0.0001 else Vector2.ZERO
	return Vector3(ring.x + 0.018 * s * s, BRIM + high * (s - 0.22 * s * s * s), ring.y - 0.002 - high * 0.42 * s * s * s)


static func _along_arm(v: Vector3) -> Array:
	var side := signf(v.x)
	var rel := Vector3(v.x - 0.151 * side, v.y - 1.372, v.z + 0.014)
	var dir := Vector3(sin(ARM) * side, -cos(ARM), 0)
	var l := rel.dot(dir)
	return [l, rel - dir * l, dir]


## A capa: as costas e os ombros da roupa comprida, sem os braços, aberta na frente.
static func _is_cape(v: Vector3) -> bool:
	return not _on_arm(v) and v.z < _front(v.y)


static func _on_arm(v: Vector3) -> bool:
	return v.y > 0.93 and absf(v.x) > 0.16 and _along_arm(v)[0] > 0.10


## Até onde a capa vem para a frente: cobre os ombros e abre para baixo.
static func _front(y: float) -> float:
	return lerpf(-0.03, 0.03, smoothstep(1.20, 1.38, y))


## O ponto que ficou do lado de fora do corte vem até a linha dele: a beira sai reta, não em dentes.
static func _as_cape(v: Vector3, n: Vector3) -> Vector3:
	if _on_arm(v):
		var at := _along_arm(v)
		v -= (at[2] as Vector3) * (float(at[0]) - 0.10)
	v.z = minf(v.z, _front(v.y))
	v.y = maxf(v.y, 0.19)
	var down := smoothstep(1.42, 0.25, v.y)
	var out := Vector3(n.x, 0.25 * n.y, n.z) * lerpf(0.016, 0.030, down)
	return v + out + Vector3(v.x * 0.16 * down, 0.0, -0.045 * down)


## A manga larga: do meio do antebraço para baixo o pano abre em sino.
static func _is_cuff(v: Vector3) -> bool:
	return absf(v.x) > 0.30 and v.y > 0.90 and _along_arm(v)[0] > 0.33


static func _as_bell(v: Vector3, _n: Vector3) -> Vector3:
	var at := _along_arm(v)
	var open := lerpf(1.08, 1.75, smoothstep(0.35, 0.53, at[0]))
	return v + (at[2] as Vector3) * maxf(0.33 - float(at[0]), 0.0) + (at[1] as Vector3) * (open - 1.0) + Vector3(0, -0.022 * smoothstep(0.42, 0.53, at[0]), 0)


## O cachecol: a tira do cinto em volta do pescoço, grossa, e a ponta que cai no peito.
static func _as_scarf(v: Vector3, _n: Vector3) -> Vector3:
	var turn := Vector2(v.x / 0.158, (v.z + 0.008) / 0.108)
	return Vector3(turn.x * 0.084, 1.448 + (v.y - 1.105) * 1.35 - turn.y * 0.012, turn.y * 0.080 - 0.014)


static func _as_end(v: Vector3, n: Vector3) -> Vector3:
	return Vector3(v.x * 0.24 + 0.045, lerpf(1.10, 1.425, (maxf(v.y, 0.98) - 0.98) / 0.322), v.z + 0.014) + Vector3(0, 0, n.z * 0.004)


## Copia de `from` os triângulos com ao menos um ponto em `keep` e leva cada ponto por `move`. A ordem dos pontos não muda: os níveis de longe são os
## primeiros da lista, e continuam sendo. `part` = de que cor é; `bone` = um osso só (a peça mudou de lugar no corpo e perde os traços).
static func _cut(from: String, keep: Callable, move: Callable, part := -1.0, bone := "") -> Dictionary:
	var src: Dictionary = Mold.pieces[from]
	var n: int = src.n
	var kept := PackedByteArray(); kept.resize(n)
	for i in n:
		kept[i] = 1 if keep.call(src.p[i]) else 0
	var tris := []
	var used := PackedByteArray(); used.resize(n)
	for list: PackedInt32Array in src.tris:
		var out := PackedInt32Array()
		for t in range(0, list.size(), 3):
			if kept[list[t]] + kept[list[t + 1]] + kept[list[t + 2]] >= 1:
				for k in 3:
					out.append(list[t + k]); used[list[t + k]] = 1
		tris.append(out)
	var to := PackedInt32Array(); to.resize(n); to.fill(-1)
	var made := {"n": 0, "mid": 0, "far": 0, "last": 0}
	var p := PackedVector3Array(); var uv := PackedVector2Array(); var col := PackedColorArray()
	var bones := PackedInt32Array(); var weight := PackedFloat32Array()
	for i in n:
		for level: String in ["mid", "far", "last"]:
			if i == int(src[level]):
				made[level] = p.size()
		if used[i] == 0:
			continue
		to[i] = p.size()
		p.append(move.call(src.p[i], src.nrm[i])); uv.append(src.uv[i])
		var c: Color = src.col[i]
		col.append(c if part < 0.0 else Color(part, c.g, c.b, c.a))
		for k in 4:
			bones.append(src.bone[i * 4 + k] if bone == "" else Mold.bones.find(bone))
			weight.append(src.weight[i * 4 + k] if bone == "" else (1.0 if k == 0 else 0.0))
	made.n = p.size()
	for t in tris.size():
		var list: PackedInt32Array = tris[t]
		for i in list.size():
			list[i] = to[list[i]]
		tris[t] = list
	made.p = p; made.uv = uv; made.col = col; made.bone = bones; made.weight = weight; made.tris = tris
	made.nrm = _normals(p, tris)
	made.traits = {}
	if bone == "":
		for t in src.traits:
			var ix := PackedInt32Array(); var dp := PackedVector3Array(); var dn := PackedVector3Array()
			var d: Array = src.traits[t]
			for i in d[0].size():
				if to[d[0][i]] >= 0:
					ix.append(to[d[0][i]]); dp.append(d[1][i]); dn.append(d[2][i])
			made.traits[t] = [ix, dp, dn]
	return made


static func _normals(p: PackedVector3Array, tris: Array) -> PackedVector3Array:
	var out := PackedVector3Array(); out.resize(p.size())
	for list: PackedInt32Array in tris:
		for t in range(0, list.size(), 3):
			var a := p[list[t]]; var b := p[list[t + 1]]; var c := p[list[t + 2]]
			var n := (c - a).cross(b - a)
			for k in 3:
				out[list[t + k]] += n
	for i in out.size():
		out[i] = out[i].normalized() if out[i].length_squared() > 0.0 else Vector3.UP
	return out
