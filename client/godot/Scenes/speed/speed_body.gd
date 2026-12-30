extends RefCounted
## #1361: a pessoa inteira num instante, numa malha só, com as cores dela por vértice: o que o borrão estica e o que fica para trás. Lê o que está desenhado
## (roupa, forma de poder, o que leva no colo ou na mão), por isso serve a qualquer corpo feito de peças.

static var _read: Dictionary = {} ## as malhas já lidas da placa, comuns a todos os corredores: [id da malha, superfície] -> arrays
const KEPT := 400

const MOST := 24000 ## pontos: além disto (roupa muito detalhada) as peças que faltam ficam de fora


## Lê da placa as malhas que faltam, por no máximo `most_usec` neste quadro: ler as vinte de uma vez parava a arrancada. Verdadeiro quando não falta nenhuma.
static func read_ahead(actor, most_usec := 1000) -> bool:
	if skinned(actor):
		return true
	var until := Time.get_ticks_usec() + most_usec
	var next: Array = [actor._body] + actor._legs
	if actor._rig != null and actor._rig._pelvis != null:
		next.append(actor._rig._pelvis)
	while not next.is_empty():
		var node = next.pop_back()
		if not is_instance_valid(node): # uma perna que o corpo não tem
			continue
		if node is MeshInstance3D and node.mesh != null:
			for s in node.mesh.get_surface_count():
				if not _read.has([node.mesh.get_instance_id(), s]):
					_arrays(node.mesh, s)
					if Time.get_ticks_usec() >= until:
						return false
		next.append_array(node.get_children())
	return true


static func _arrays(mesh: Mesh, surface: int) -> Array:
	var key := [mesh.get_instance_id(), surface]
	if not _read.has(key):
		if _read.size() >= KEPT:
			_read.clear()
		_read[key] = mesh.surface_get_arrays(surface)
	return _read[key]


## `parts`: o que já se leu das malhas (dicionário de quem chama), para os instantes seguintes.
static func of(actor, parts := {}) -> ArrayMesh:
	if skinned(actor):
		return null
	var roots: Array = [actor._body] + actor._legs
	if actor._rig != null and actor._rig._pelvis != null:
		roots.append(actor._rig._pelvis)
	return _bake(roots, actor.global_transform.affine_inverse(), true, parts)


## O corpo é o de pele e osso (#1188)?
static func skinned(actor) -> bool:
	return actor.get("skin") != null and actor.skin.has_method("echo") and actor.skin.get("fig") != null


## A pessoa de pele e osso neste instante: {body: a malha com os ossos de agora, at: onde ela fica no corpo, rest: o que ela leva, numa malha só (ou nulo)}.
static func instant(actor) -> Dictionary:
	var all: Node3D = actor.skin.echo()
	if all.get_child_count() == 0:
		all.free()
		return {}
	var home: Transform3D = actor.global_transform.affine_inverse()
	var body: MeshInstance3D = all.get_child(0)
	all.remove_child(body)
	var rest := _bake(all.get_children(), home, false)
	all.free()
	return {"body": body, "at": home * body.transform, "rest": rest}


## O que ele tem no corpo agora, num número: muda quando pega algo ou alguém, ou troca de roupa.
static func sign_of(actor) -> int:
	var seen := []
	var next: Array = [actor._body] + actor._legs
	if actor._rig != null and actor._rig._pelvis != null:
		next.append(actor._rig._pelvis)
	if skinned(actor):
		next.append_array(actor.skin.get_children() if actor.skin is Node else [])
	var roots := next.size()
	while not next.is_empty():
		var node: Node = next.pop_front()
		roots -= 1
		if not node is Node3D or (not node.visible and roots < 0):
			continue
		if node is MeshInstance3D and node.mesh != null:
			seen.append(node.mesh.get_instance_id())
			var paint: Material = node.material_override
			seen.append(paint.get_instance_id() if paint != null else 0)
		next.append_array(node.get_children())
	return hash(seen)


static func _bake(roots: Array, home: Transform3D, placed := true, parts := {}) -> ArrayMesh:
	var points := PackedVector3Array()
	var normals := PackedVector3Array()
	var colors := PackedColorArray()
	var indices := PackedInt32Array()
	for root in roots:
		_gather(root, home, points, normals, colors, indices, true, placed, parts)
	if points.is_empty():
		return null
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = points
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_COLOR] = colors
	arrays[Mesh.ARRAY_INDEX] = indices
	var out := ArrayMesh.new()
	out.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return out


static func _gather(node: Node, home: Transform3D, points: PackedVector3Array, normals: PackedVector3Array, colors: PackedColorArray, indices: PackedInt32Array, root := false, placed := true, parts := {}) -> void:
	if not node is Node3D or (not node.visible and not root): # a raiz some quando o corpo já é borrão: vale o que ela tem dentro
		return
	if node is MeshInstance3D and node.mesh != null and node.transparency < 0.5 and points.size() < MOST:
		var into: Transform3D = home * (node.global_transform if placed else node.transform)
		var turn := Transform3D(into.basis.inverse().transposed(), Vector3.ZERO)
		for s in node.mesh.get_surface_count():
			var material: Material = node.get_active_material(s)
			var tint: Variant = _tint(material)
			if tint == null:
				continue
			var from: Array = _arrays(node.mesh, s)
			var base := points.size()
			var own: PackedVector3Array = from[Mesh.ARRAY_VERTEX]
			points.append_array(into * own)
			var facing: Variant = from[Mesh.ARRAY_NORMAL]
			if facing is PackedVector3Array and facing.size() == own.size():
				normals.append_array(turn * facing)
			else:
				normals.resize(points.size())
			var paint: Variant = from[Mesh.ARRAY_COLOR]
			if paint is PackedColorArray and paint.size() == own.size() and material is BaseMaterial3D and material.vertex_color_use_as_albedo:
				for c: Color in paint:
					colors.append((c * tint).srgb_to_linear())
			else:
				var flat := PackedColorArray()
				flat.resize(own.size())
				flat.fill((tint as Color).srgb_to_linear())
				colors.append_array(flat)
			var order: Variant = from[Mesh.ARRAY_INDEX]
			var place := [node.mesh, s, base]
			if not parts.has(place):
				var moved := PackedInt32Array()
				if order is PackedInt32Array and not order.is_empty():
					for i: int in order:
						moved.append(base + i)
				else:
					for i in own.size():
						moved.append(base + i)
				parts[place] = moved
			indices.append_array(parts[place])
	for child in node.get_children():
		_gather(child, home, points, normals, colors, indices, false, true, parts)


## A cor de uma peça; nulo no que é vidro, brilho ou texto (não faz parte da silhueta).
static func _tint(material: Material) -> Variant:
	if material is BaseMaterial3D:
		return material.albedo_color if material.albedo_color.a > 0.5 and material.blend_mode == BaseMaterial3D.BLEND_MODE_MIX else null
	if material is ShaderMaterial:
		for key in ["albedo", "tint", "color", "base_color"]:
			var value: Variant = material.get_shader_parameter(key)
			if value is Color:
				return value
	return Color(0.6, 0.6, 0.6) if material == null else null
