extends RefCounted
## #1188: monta a malha de uma pessoa a partir do molde: soma os traços, corta manga, barra e membro perdido, põe curativo e junta tudo em
## duas superfícies (corpo e roupa; cabelo). Só contas em listas: roda numa linha de trabalho, fora do quadro.

const Mold := preload("res://Scenes/people/person_mold.gd")
const UPPER := 0.283
const FORE := 0.252
const ARM := 0.733038 ## 42 graus: o braço aberto do molde
const HIP_Y := 0.915
const KNEE_Y := 0.495
const ANKLE_Y := 0.084
const SKIN := 0.0
const LINEN := 12.0 / 16.0
const ERR := [0.004, 0.018] ## metros que o nível médio e o de longe podem errar: o motor troca quando isso cabe em ~1 pixel


static func pieces_of(form: Dictionary) -> Array:
	var top := String(form.top)
	var out := ["head", "eyes", "teeth", "ears", "hands", "top_" + top, "trim_" + top]
	if float(form.sleeve) < 1.85 or top in ["tee", "smock"] or _has_arm_wound(form):
		out.append("arms")
	if form.belt and Mold.pieces.has("belt_" + top):
		out.append("belt_" + top)
	if form.apron:
		out.append("apron_dress" if top == "dress" else "apron_tunic_bib")
	out.append_array(["pants_boots", "boots", "boot_top"] if form.boots else ["pants_shoes", "shoes"])
	if String(form.hat) != "":
		out.append("hat_" + String(form.hat))
	return out


static func _has_arm_wound(form: Dictionary) -> bool:
	return form.missing.any(func(m): return m.limb == "arm")


## Os lugares dos ossos no molde para os traços desta pessoa.
static func joints(form: Dictionary) -> PackedVector3Array:
	var out := Mold.rest.duplicate()
	for t in form.traits:
		var d = Mold.move.get(t)
		if d != null:
			for i in out.size():
				out[i] += d[i] * float(form.traits[t])
	return out


static func build(form: Dictionary, level := 0) -> Dictionary:
	Mold.load_once()
	var j := joints(form)
	var body := _join(form, j, pieces_of(form), level)
	var hair := _join(form, j, ["hair_" + String(form.cut), "beard_" + String(form.beard)], level)
	return {"body": body, "hair": hair, "joints": j}


static func _join(form: Dictionary, j: PackedVector3Array, names: Array, level: int) -> Dictionary:
	var p := PackedVector3Array(); var n := PackedVector3Array(); var uv := PackedVector2Array(); var c := PackedColorArray()
	var bone := PackedInt32Array(); var weight := PackedFloat32Array()
	var tris := [PackedInt32Array(), PackedInt32Array(), PackedInt32Array()]
	for name in names:
		var m = Mold.pieces.get(name)
		if m == null:
			continue
		var count: int = m.n if level == 0 else (m.mid if level == 1 else m.far)
		if count == 0:
			continue
		var a: PackedVector3Array = m.p.slice(0, count)
		var an: PackedVector3Array = m.nrm.slice(0, count)
		for t in m.traits:
			var k := float(form.traits.get(t, 0.0))
			if k == 0.0:
				continue
			var d: Array = m.traits[t]
			var at: PackedInt32Array = d[0]; var dp: PackedVector3Array = d[1]; var dn: PackedVector3Array = d[2]
			for i in at.size():
				var v := at[i]
				if v >= count:
					break # os índices vêm em ordem
				a[v] += dp[i] * k
				an[v] += dn[i] * k
		var col: PackedColorArray = m.col.slice(0, count)
		var ix := [m.tris[0], m.tris[1], m.tris[2]]
		if level > 0:
			ix = [m.tris[level], PackedInt32Array(), PackedInt32Array()]
		_tailor(form, j, String(name), a, an, col, ix)
		var base := p.size()
		p.append_array(a); n.append_array(an); uv.append_array(m.uv.slice(0, count)); c.append_array(col)
		bone.append_array(m.bone.slice(0, count * 4)); weight.append_array(m.weight.slice(0, count * 4))
		for k in 3:
			var from: PackedInt32Array = ix[k] if ix[k].size() > 0 else PackedInt32Array()
			if base == 0:
				tris[k].append_array(from)
			else:
				var to := from.duplicate()
				for i in to.size():
					to[i] += base
				tris[k].append_array(to)
	for i in n.size():
		n[i] = n[i].normalized()
	return {"p": p, "n": n, "uv": uv, "c": c, "bone": bone, "weight": weight, "tris": tris}


## Manga e barra no comprimento da pessoa, membro que falta fechado em volta do coto, curativo por cima.
static func _tailor(form: Dictionary, j: PackedVector3Array, name: String, a: PackedVector3Array, an: PackedVector3Array, col: PackedColorArray, ix: Array) -> void:
	if name.begins_with("hair_") and String(form.hat) != "": # sob o chapéu o cabelo assenta
		var c: Vector3 = j[4] + Vector3(0, 0.105, -0.004)
		var line := {"straw": 0.055, "felt": 0.045}.get(form.hat, -1.0) as float
		for i in a.size():
			var d := a[i] - c
			if line < 0.0:
				if a[i].y > j[4].y - 0.02: a[i] = c + d.normalized() * minf(d.length(), 0.055)
			elif d.y > line - 0.02:
				a[i] = c + d * lerpf(1.0, 0.72, smoothstep(line - 0.02, line + 0.01, d.y))
	var is_top := name.begins_with("top_") or name.begins_with("trim_")
	var dead := PackedByteArray(); dead.resize(a.size())
	var any := false
	var arms := is_top or name == "arms" or name == "hands"
	if arms:
		for side in [1.0, -1.0]:
			var sh: Vector3 = j[Mold.bones.find("armL")]; sh.x *= side
			var dir := Vector3(sin(ARM) * side, -cos(ARM), 0)
			var lost := _lost(form, "arm", side)
			var stop := INF if lost == INF else (UPPER * lost if lost <= 1.0 else UPPER + FORE * (lost - 1.0))
			var sleeve := float(form.sleeve)
			var roll := INF if not is_top or sleeve >= 1.9 else (UPPER * sleeve if sleeve <= 1.0 else UPPER + FORE * (sleeve - 1.0))
			var wraps := []
			if name == "arms":
				for w in form.wounds:
					if String(w.state) == "bandage" and String(w.part) in ["arm", "fore"] and (String(w.side) == "L") == (side > 0.0):
						var mid := UPPER * 0.62 if w.part == "arm" else UPPER + FORE * 0.55
						wraps.append(Vector2(mid - 0.055, mid + 0.055))
				if stop < INF:
					wraps.append(Vector2(stop - 0.10, INF))
			if stop == INF and roll == INF and wraps.is_empty():
				continue
			for i in a.size():
				if a[i].x * side < 0.10:
					continue
				var rel := a[i] - sh
				var l := rel.dot(dir)
				if l < 0.02 or (rel - dir * l).length() > 0.13:
					continue
				var axis := sh + dir * l
				if l > roll:
					if l > roll + 0.022:
						dead[i] = 1; any = true
					a[i] = sh + dir * roll + (a[i] - axis) * 1.04
				elif l > roll - 0.034:
					a[i] = axis + (a[i] - axis) * (1.0 + 0.10 * smoothstep(roll - 0.034, roll - 0.026, l))
					an[i] = (an[i] + Vector3.ZERO).normalized()
				for w: Vector2 in wraps:
					if l > w.x and l < w.y:
						col[i] = Color(LINEN, col[i].g, 0.0, 0.0)
						a[i] = axis + (a[i] - axis) * 1.07
				if l > stop - 0.05:
					var u := clampf((l - (stop - 0.05)) / 0.05, 0.0, 1.0)
					if l > stop:
						dead[i] = 1; any = true
						a[i] = sh + dir * stop
						an[i] = dir
					else:
						a[i] = axis + (a[i] - axis) * sqrt(maxf(1.0 - u * u, 0.0)) * (1.0 if u < 0.9 else 1.0)
						an[i] = an[i].lerp(dir, u * u)
	if name.begins_with("pants"): # sob a roupa de cima a calça não existe: nada fura
		var hem: float = {"tunic": 0.585, "dress": 0.15, "smock": 0.64}.get(form.top, 0.84)
		for i in a.size():
			if a[i].y > hem + (0.05 if hem < 0.8 else 0.02):
				dead[i] = 1; any = true
	if name.begins_with("pants") or name in ["boots", "shoes", "boot_top"]:
		for side in [1.0, -1.0]:
			var lost := _lost(form, "leg", side)
			var wraps := []
			for w in form.wounds:
				if String(w.state) == "bandage" and String(w.part) in ["leg", "shin"] and (String(w.side) == "L") == (side > 0.0) and name.begins_with("pants"):
					var mid := 0.68 if w.part == "leg" else 0.40
					wraps.append(Vector2(mid - 0.055, mid + 0.055))
			if lost == INF and wraps.is_empty():
				continue
			var stop := -INF if lost == INF else (lerpf(HIP_Y, KNEE_Y, lost) if lost <= 1.0 else lerpf(KNEE_Y, ANKLE_Y, lost - 1.0))
			var hip: Vector3 = j[Mold.bones.find("thighL")]; var knee: Vector3 = j[Mold.bones.find("shinL")]; var foot: Vector3 = j[Mold.bones.find("footL")]
			for i in a.size():
				if a[i].x * side <= 0.004:
					continue
				var y := a[i].y
				var axis := hip.lerp(knee, clampf((hip.y - y) / (hip.y - knee.y), 0.0, 1.0)) if y > knee.y else knee.lerp(foot, clampf((knee.y - y) / (knee.y - foot.y), 0.0, 1.0))
				axis = Vector3(axis.x * side, y, axis.z)
				for w: Vector2 in wraps:
					if y > w.x and y < w.y:
						col[i] = Color(LINEN, col[i].g, 0.0, 0.0)
						a[i] = axis + (a[i] - axis) * 1.05
				if y < stop + 0.07:
					var u := clampf((stop + 0.07 - y) / 0.07, 0.0, 1.0)
					if y < stop:
						dead[i] = 1; any = true
						a[i] = Vector3(axis.x, stop, axis.z)
						an[i] = Vector3.DOWN
					else:
						a[i] = axis + (a[i] - axis) * sqrt(maxf(1.0 - u * u, 0.0))
						an[i] = an[i].lerp(Vector3.DOWN, u * u)
	if any:
		for k in 3:
			var out := PackedInt32Array()
			var from: PackedInt32Array = ix[k]
			for i in range(0, from.size(), 3):
				if dead[from[i]] + dead[from[i + 1]] + dead[from[i + 2]] < 3:
					out.append(from[i]); out.append(from[i + 1]); out.append(from[i + 2])
			ix[k] = out


static func _lost(form: Dictionary, limb: String, side: float) -> float:
	for m in form.missing:
		if String(m.limb) == limb and (String(m.side) == "L") == (side > 0.0):
			return float(m.level)
	return INF


static func to_mesh(built: Dictionary, body_mat: Material, hair_mat: Material) -> ArrayMesh:
	var mesh := ArrayMesh.new()
	for pair in [[built.body, body_mat], [built.hair, hair_mat]]:
		var s: Dictionary = pair[0]
		if s.is_empty() or s.p.is_empty():
			continue
		var arr := []
		arr.resize(Mesh.ARRAY_MAX)
		arr[Mesh.ARRAY_VERTEX] = s.p; arr[Mesh.ARRAY_NORMAL] = s.n; arr[Mesh.ARRAY_TEX_UV] = s.uv; arr[Mesh.ARRAY_COLOR] = s.c
		arr[Mesh.ARRAY_BONES] = s.bone; arr[Mesh.ARRAY_WEIGHTS] = s.weight; arr[Mesh.ARRAY_INDEX] = s.tris[0]
		var lods := {}
		if s.tris[1].size() > 0: lods[ERR[0]] = s.tris[1]
		if s.tris[2].size() > 0: lods[ERR[1]] = s.tris[2]
		mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arr, [], lods)
		mesh.surface_set_material(mesh.get_surface_count() - 1, pair[1])
	return mesh
