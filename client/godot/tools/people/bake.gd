extends SceneTree
## #1188: junta as peças cruas do `mold.py` no molde que o jogo lê (res://people/people.mold): tira os vértices que não mudam a forma e faz os
## níveis de detalhe sobre os mesmos vértices. Uso: godot --headless --path client/godot -s res://tools/people/bake.gd -- <pasta crua> <saída>
const Thin := preload("res://tools/people/thin.gd")
const LEVELS := 4
## o que dobra com o corpo, em triângulos de longe e de muito longe: medido em várias poses (`thin.gd`)
const BENDS := {"head": [330, 130], "arms": [96, 40], "top_tunic": [300, 120], "top_dress": [300, 120], "top": [280, 110], "pants": [150, 70], "boots": [84, 36], "shoes": [70, 30], "apron": [60, 24]}
## triângulos por peça: perto, médio e longe (médio e longe usam só parte dos vértices)
const KEEP := {"head": [4700, 1300, 250], "eyes": [168, 48, 0], "teeth": [16, 0, 0], "ears": [420, 110, 24], "hands": [1100, 560, 70], "arms": [480, 180, 60],
	"top_tunic": [2700, 820, 184], "top_dress": [3000, 860, 184], "top_tee": [1800, 560, 128], "top_shirt": [2500, 760, 168], "top_smock": [2300, 700, 160],
	"trim": [700, 0, 0], "belt": [352, 120, 0], "pants": [1300, 420, 104], "boots": [900, 260, 64], "shoes": [700, 200, 60], "boot_top": [290, 0, 0], "apron": [600, 130, 50], "hat": [600, 180, 80], "hair": [99999, 0, 0], "beard": [99999, 0, 0]}
## vértices por peça onde tirar triângulos não basta (peças de muitos pedaços pequenos): médio, longe e muito longe (0: como em KEEP)
const POINTS := {"head": [0, 0, 74], "arms": [0, 0, 18], "ears": [0, 24, 8], "hands": [0, 48, 16], "top": [0, 0, 48], "pants": [0, 0, 32], "boots": [0, 0, 18], "shoes": [0, 0, 16], "apron": [0, 0, 16], "hat": [0, 0, 24], "hair": [0, 0, 30], "beard": [0, 0, 12]}


func _init() -> void:
	var a := OS.get_cmdline_user_args()
	var info: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(a[0] + "/index.json"))
	var blob := PackedByteArray()
	var head := {"bones": info.bones, "rest": info.rest, "move": info.move, "pieces": []}
	for piece in info.pieces:
		var bytes := FileAccess.get_file_as_bytes("%s/%s.raw" % [a[0], piece.name])
		var n := int(piece.verts)
		var at := 0
		var cut := func(size: int) -> PackedByteArray:
			var part := bytes.slice(at, at + size)
			return part
		var p: PackedVector3Array = bytes.slice(0, n * 12).to_vector3_array(); at = n * 12
		var normals: PackedVector3Array = bytes.slice(at, at + n * 12).to_vector3_array(); at += n * 12
		var uv: PackedVector2Array = bytes.slice(at, at + n * 8).to_vector2_array(); at += n * 8
		var color: PackedColorArray = bytes.slice(at, at + n * 16).to_color_array(); at += n * 16
		var bones := bytes.slice(at, at + n * 4); at += n * 4
		var weights: PackedFloat32Array = bytes.slice(at, at + n * 16).to_float32_array(); at += n * 16
		var tris: PackedInt32Array = bytes.slice(at, at + int(piece.tris) * 12).to_int32_array(); at += int(piece.tris) * 12
		var moves := {}
		for t in piece.traits:
			moves[t] = [bytes.slice(at, at + n * 12).to_vector3_array(), bytes.slice(at + n * 12, at + n * 24).to_vector3_array()]
			at += n * 24
		var goal: Array = [99999, 0, 0]
		for key in KEEP:
			if String(piece.name).begins_with(key):
				goal = KEEP[key]
				break
		var levels: Array[PackedInt32Array] = [tris]
		if tris.size() / 3 > goal[0]:
			levels[0] = _less(p, normals, tris, goal[0])
		for k in range(1, 3):
			if piece.get("lods", []).size() >= k: # o cabelo traz os níveis dele prontos
				levels.append(bytes.slice(at, at + int(piece.lods[k - 1]) * 12).to_int32_array()); at += int(piece.lods[k - 1]) * 12
			else:
				levels.append(_less(p, normals, levels[0], goal[k]) if goal[k] > 0 else PackedInt32Array())
		var ready: bool = piece.get("lods", []).size() >= LEVELS - 1 # #1420: a peça de poucas faces traz todos os níveis dela
		if ready:
			levels.append(bytes.slice(at, at + int(piece.lods[2]) * 12).to_int32_array()); at += int(piece.lods[2]) * 12
		var points: Array = [0, 0, 0]
		for key in POINTS:
			if String(piece.name).begins_with(key):
				points = POINTS[key]
				break
		levels.resize(LEVELS)
		if ready:
			points = [0, 0, 0]
		var pairs := ["pants", "boots", "shoes", "hands", "ears", "arms"].any(func(w): return String(piece.name).begins_with(w)) # um lado não se junta ao outro
		for k in range(1, LEVELS):
			if points[k - 1] > 0:
				var from: PackedInt32Array = levels[k - 1] if k == LEVELS - 1 or String(piece.name) in ["ears", "hands"] else levels[k]
				levels[k] = _fewer(p, from, points[k - 1], pairs)
		for key in BENDS:
			if not ready and String(piece.name).begins_with(key) and String(piece.name) != "boot_top":
				var rest := PackedVector3Array()
				for at_bone in info.rest:
					rest.append(Vector3(at_bone[0], at_bone[1], at_bone[2]))
				var thin := Thin.new(p, bones, weights, rest)
				levels[2] = thin.run(levels[1], BENDS[key][0])
				levels[3] = thin.run(levels[2], BENDS[key][1])
				break
		# só os vértices que o nível de perto usa
		var use := PackedInt32Array(); use.resize(n); use.fill(-1)
		var order := PackedInt32Array()
		for k in [3, 2, 1, 0]: # os do nível de longe primeiro: a malha média usa só o começo
			for i in levels[k]:
				if use[i] < 0:
					use[i] = order.size()
					order.append(i)
			if k > 0:
				piece["verts%d" % k] = order.size()
		var m := order.size()
		var out := PackedByteArray()
		out.append_array(_v3(p, order)); out.append_array(_v3(normals, order))
		var uv2 := PackedVector2Array(); var c2 := PackedColorArray(); var b2 := PackedInt32Array(); var w2 := PackedFloat32Array()
		for i in order:
			uv2.append(uv[i]); c2.append(color[i])
			for q in 4:
				b2.append(bones[i * 4 + q]); w2.append(weights[i * 4 + q])
		out.append_array(uv2.to_byte_array()); out.append_array(c2.to_byte_array()); out.append_array(b2.to_byte_array()); out.append_array(w2.to_byte_array())
		var counts := []
		for level in levels:
			var ix := PackedInt32Array()
			for i in level:
				ix.append(use[i])
			counts.append(ix.size())
			out.append_array(ix.to_byte_array())
		var traits := []
		for t in moves: # só os vértices que o traço move, em passos de 1/20 mm
			var at_v := PackedInt32Array(); var d := PackedVector3Array(); var dn := PackedVector3Array()
			for k in m:
				var v: Vector3 = moves[t][0][order[k]]
				var w: Vector3 = moves[t][1][order[k]]
				if v.length_squared() > 1e-8 or w.length_squared() > 4e-4:
					at_v.append(k); d.append(v); dn.append(w)
			if at_v.is_empty():
				continue
			traits.append([t, at_v.size()])
			out.append_array(at_v.to_byte_array()); out.append_array(_half(d)); out.append_array(_half(dn))
		var entry := {"name": piece.name, "at": blob.size(), "verts": m, "mid": piece.get("verts1", 0), "far": piece.get("verts2", 0), "last": piece.get("verts3", 0), "tris": counts, "traits": traits}
		head.pieces.append(entry)
		blob.append_array(out)
		print(piece.name, " ", n, "->", m, " ", counts.map(func(c): return c / 3))
	var text := JSON.stringify(head).to_utf8_buffer()
	var file := FileAccess.open_compressed(a[1], FileAccess.WRITE, FileAccess.COMPRESSION_ZSTD)
	file.store_32(text.size())
	file.store_buffer(text)
	file.store_buffer(blob)
	file.close()
	print("molde: ", FileAccess.open(a[1], FileAccess.READ).get_length() / 1024, " KB")
	quit()


func _less(p: PackedVector3Array, n: PackedVector3Array, tris: PackedInt32Array, goal: int) -> PackedInt32Array:
	if tris.size() / 3 <= goal:
		return tris
	var st := SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	for i in p.size():
		st.set_normal(n[i])
		st.add_vertex(p[i])
	for i in tris:
		st.add_index(i)
	return st.generate_lod(1.0, goal * 3)


## Junta os vértices vizinhos no mais central de cada quadradinho, até caber em `goal`.
func _fewer(p: PackedVector3Array, tris: PackedInt32Array, goal: int, pairs: bool) -> PackedInt32Array:
	var size := 0.004
	var side := func(i: int) -> Vector3: return Vector3(1e4 * signf(p[i].x), 0, 0) if pairs else Vector3.ZERO
	while true:
		var sums := {}
		for i in tris:
			var key: Vector3 = (p[i] / size).round() + side.call(i)
			if not sums.has(key):
				sums[key] = [Vector3.ZERO, 0, -1, INF]
			sums[key][0] += p[i]; sums[key][1] += 1
		if sums.size() <= goal:
			for i in tris:
				var s: Array = sums[(p[i] / size).round() + side.call(i)]
				var far: float = p[i].distance_squared_to(s[0] / s[1])
				if far < s[3]:
					s[2] = i; s[3] = far
			var out := PackedInt32Array()
			var seen := {}
			for i in range(0, tris.size(), 3):
				var a: int = sums[(p[tris[i]] / size).round() + side.call(tris[i])][2]; var b: int = sums[(p[tris[i + 1]] / size).round() + side.call(tris[i + 1])][2]; var c: int = sums[(p[tris[i + 2]] / size).round() + side.call(tris[i + 2])][2]
				var one := [a, b, c]; one.sort()
				if a != b and b != c and a != c and not seen.has(one):
					seen[one] = true
					out.append_array([a, b, c])
			return out
		size *= 1.08
	return tris


func _v3(a: PackedVector3Array, order: PackedInt32Array) -> PackedByteArray:
	var out := PackedVector3Array()
	for i in order:
		out.append(a[i])
	return out.to_byte_array()


func _half(a: PackedVector3Array) -> PackedByteArray:
	var img := Image.create_from_data(a.size(), 1, false, Image.FORMAT_RGBF, a.to_byte_array())
	img.convert(Image.FORMAT_RGBH)
	return img.get_data()
