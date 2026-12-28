extends SceneTree
## #1188: junta as peças cruas do `mold.py` no molde que o jogo lê (res://people/people.mold): tira os vértices que não mudam a forma e faz os
## níveis de detalhe sobre os mesmos vértices. Uso: godot --headless --path client/godot -s res://tools/people/bake.gd -- <pasta crua> <saída>
const LEVELS := 3
## triângulos por peça: perto, médio e longe (médio e longe usam só parte dos vértices)
const KEEP := {"head": [4700, 1300, 330], "eyes": [168, 48, 0], "teeth": [16, 0, 0], "ears": [420, 110, 24], "hands": [1100, 260, 70], "arms": [480, 180, 60],
	"top_tunic": [2700, 820, 230], "top_dress": [3000, 860, 230], "top_tee": [1800, 560, 160], "top_shirt": [2500, 760, 210], "top_smock": [2300, 700, 200],
	"trim": [700, 0, 0], "belt": [352, 120, 0], "pants": [1300, 420, 130], "boots": [900, 260, 80], "shoes": [700, 200, 60], "boot_top": [290, 0, 0], "apron": [600, 130, 50], "hat": [600, 180, 80], "hair": [99999, 0, 0], "beard": [99999, 0, 0]}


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
		for k in range(1, LEVELS):
			if piece.get("lods", []).size() >= k: # o cabelo traz os níveis dele prontos
				levels.append(bytes.slice(at, at + int(piece.lods[k - 1]) * 12).to_int32_array()); at += int(piece.lods[k - 1]) * 12
			else:
				levels.append(_less(p, normals, levels[0], goal[k]) if goal[k] > 0 else PackedInt32Array())
		# só os vértices que o nível de perto usa
		var use := PackedInt32Array(); use.resize(n); use.fill(-1)
		var order := PackedInt32Array()
		for k in [2, 1, 0]: # os do nível de longe primeiro: a malha média usa só o começo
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
		var entry := {"name": piece.name, "at": blob.size(), "verts": m, "mid": piece.get("verts1", 0), "far": piece.get("verts2", 0), "tris": counts, "traits": traits}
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


func _v3(a: PackedVector3Array, order: PackedInt32Array) -> PackedByteArray:
	var out := PackedVector3Array()
	for i in order:
		out.append(a[i])
	return out.to_byte_array()


func _half(a: PackedVector3Array) -> PackedByteArray:
	var img := Image.create_from_data(a.size(), 1, false, Image.FORMAT_RGBF, a.to_byte_array())
	img.convert(Image.FORMAT_RGBH)
	return img.get_data()
