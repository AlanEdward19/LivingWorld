extends RefCounted
## #561: vértices, normais e índices de uma malha SEM ler de volta da placa. `surface_get_arrays` (e o `append_from` do SurfaceTool, que o
## chama) copia o buffer da placa e para o desenho até ela terminar tudo o que tem na fila: 1,6 ms por malha com a placa folgada e um quadro
## inteiro com o vsync ligado. A 1ª pessoa de perto (nariz, cabelo, mãos fundidos), o 1º prédio (cada caixa de tamanho novo) e a 1ª figura
## de longe juntada pagavam isso no quadro em que apareciam. Agora: a malha montada por código guarda as suas listas (`register`); caixa e
## prisma saem do molde de tamanho 1 escalado (lido uma vez); só cilindro, esfera e cápsula leem da placa, uma vez por forma.

const META := "cpu_arrays"

static var _templates: Dictionary = {} ## "box" / "prism|<ltr>" -> [vértices, normais, índices] da forma de tamanho 1
static var _by_key: Dictionary = {} ## forma primitiva pelos parâmetros -> [vértices, normais, índices]
static var readbacks := 0 ## leituras de volta da placa feitas na sessão (diagnóstico e testes)


## Cria a malha com `arrays` (no formato de `add_surface_from_arrays`) e guarda as listas nela.
static func mesh_from(arrays: Array) -> ArrayMesh:
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	register(mesh, arrays)
	return mesh


## Guarda na própria malha as listas que a montaram (a malha some, a lista some junto).
static func register(mesh: Mesh, arrays: Array) -> Mesh:
	var indices = arrays[Mesh.ARRAY_INDEX]
	mesh.set_meta(META, [arrays[Mesh.ARRAY_VERTEX], arrays[Mesh.ARRAY_NORMAL], indices if indices is PackedInt32Array else PackedInt32Array()])
	return mesh


## [vértices, normais, índices] da 1ª superfície (índices vazios = triângulos soltos). Não mexer nas listas devolvidas (são compartilhadas).
static func indexed(mesh: Mesh) -> Array:
	if mesh.has_meta(META):
		return mesh.get_meta(META)
	if mesh is BoxMesh:
		var box := mesh as BoxMesh
		if box.subdivide_width == 0 and box.subdivide_height == 0 and box.subdivide_depth == 0 and _solid(box.size):
			return _scaled(_template("box"), box.size)
	elif mesh is PrismMesh:
		var prism := mesh as PrismMesh
		if prism.subdivide_width == 0 and prism.subdivide_height == 0 and prism.subdivide_depth == 0 and _solid(prism.size):
			return _scaled(_template("prism|%s" % prism.left_to_right, prism.left_to_right), prism.size)
	var key := shape_key(mesh)
	if key != "" and _by_key.has(key):
		return _by_key[key]
	var out := _read(mesh)
	if key != "":
		_by_key[key] = out
	return out


## [vértices, normais] em triângulos soltos (sem índice), como o lote do prédio e a figura de longe juntam.
static func loose(mesh: Mesh) -> Array:
	var source := indexed(mesh)
	var indices: PackedInt32Array = source[2]
	if indices.is_empty():
		return [source[0], source[1]]
	var vertices := PackedVector3Array()
	var normals := PackedVector3Array()
	vertices.resize(indices.size())
	normals.resize(indices.size())
	var from_v: PackedVector3Array = source[0]
	var from_n: PackedVector3Array = source[1]
	for k in indices.size():
		vertices[k] = from_v[indices[k]]
		normals[k] = from_n[indices[k]]
	return [vertices, normals]


## Várias malhas numa só (mesma cor): [[malha, Transform3D], ...], com índices quando as peças têm. As listas ficam guardadas na nova.
static func merge(parts: Array) -> ArrayMesh:
	return mesh_from(merged_arrays(parts))


## As listas de `merge` (no formato de `add_surface_from_arrays`), para quem ainda passa pelo SurfaceTool (`create_from_arrays`).
static func merged_arrays(parts: Array) -> Array:
	var vertices := PackedVector3Array()
	var normals := PackedVector3Array()
	var indices := PackedInt32Array()
	for entry in parts:
		var source := indexed(entry[0])
		var xf: Transform3D = entry[1]
		var base := vertices.size()
		vertices.append_array(xf * (source[0] as PackedVector3Array))
		var turned := Basis(xf.basis.inverse().transposed())
		for normal in source[1] as PackedVector3Array:
			normals.append((turned * normal).normalized())
		var own: PackedInt32Array = source[2]
		if own.is_empty():
			for k in (source[0] as PackedVector3Array).size():
				indices.append(base + k)
		else:
			for k in own:
				indices.append(base + k)
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = vertices
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_INDEX] = indices
	return arrays


## Chave da forma primitiva pelos parâmetros (cada peça pode criar a sua; o tamanho é o que importa). "" = não guarda.
static func shape_key(mesh: Mesh) -> String:
	if mesh is BoxMesh:
		var box := mesh as BoxMesh
		return "box%s" % box.size
	if mesh is PrismMesh:
		var prism := mesh as PrismMesh
		return "prism%s|%s" % [prism.size, prism.left_to_right]
	if mesh is CylinderMesh:
		var cylinder := mesh as CylinderMesh
		return "cyl%s|%s|%s|%d|%d|%s|%s" % [cylinder.top_radius, cylinder.bottom_radius, cylinder.height, cylinder.radial_segments,
			cylinder.rings, cylinder.cap_top, cylinder.cap_bottom]
	if mesh is SphereMesh:
		var sphere := mesh as SphereMesh
		return "sph%s|%s|%d|%d|%s" % [sphere.radius, sphere.height, sphere.radial_segments, sphere.rings, sphere.is_hemisphere]
	if mesh is CapsuleMesh:
		var capsule := mesh as CapsuleMesh
		return "cap%s|%s|%d|%d" % [capsule.radius, capsule.height, capsule.radial_segments, capsule.rings]
	return ""


static func _solid(size: Vector3) -> bool:
	return size.x != 0.0 and size.y != 0.0 and size.z != 0.0


## O molde de tamanho 1 (lido da placa uma vez por sessão; o pré-aquecimento o lê atrás da tela de entrada).
static func _template(key: String, left_to_right: float = 0.5) -> Array:
	if not _templates.has(key):
		var unit: PrimitiveMesh
		if key == "box":
			unit = BoxMesh.new()
			(unit as BoxMesh).size = Vector3.ONE
		else:
			unit = PrismMesh.new()
			(unit as PrismMesh).size = Vector3.ONE
			(unit as PrismMesh).left_to_right = left_to_right
		_templates[key] = _read(unit)
	return _templates[key]


## O molde escalado: a posição de caixa e prisma é linear no tamanho; a normal vai pela inversa transposta (a face inclinada do prisma
## muda de inclinação com a proporção). Índices iguais aos do molde.
static func _scaled(template: Array, size: Vector3) -> Array:
	var vertices: PackedVector3Array = Transform3D(Basis.from_scale(size), Vector3.ZERO) * (template[0] as PackedVector3Array)
	var inverse := Basis.from_scale(Vector3(1.0 / size.x, 1.0 / size.y, 1.0 / size.z))
	var normals := PackedVector3Array()
	normals.resize((template[1] as PackedVector3Array).size())
	var k := 0
	for normal in template[1] as PackedVector3Array:
		normals[k] = (inverse * normal).normalized()
		k += 1
	return [vertices, normals, template[2]]


## Lê da placa (o caminho lento; só a forma que não tem molde nem lista guardada). Todas as superfícies, numa lista só.
static func _read(mesh: Mesh) -> Array:
	readbacks += 0 if mesh is PrimitiveMesh else 1
	var vertices := PackedVector3Array()
	var normals := PackedVector3Array()
	var indices := PackedInt32Array()
	var loose_surface := false
	for surface in mesh.get_surface_count():
		# #575: a forma primitiva entrega as listas que a montaram (`get_mesh_arrays`), sem parar a placa; só malha pronta é lida de volta
		var arrays: Array = (mesh as PrimitiveMesh).get_mesh_arrays() if mesh is PrimitiveMesh else mesh.surface_get_arrays(surface)
		var base := vertices.size()
		var source: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
		vertices.append_array(source)
		normals.append_array(arrays[Mesh.ARRAY_NORMAL] as PackedVector3Array)
		var own = arrays[Mesh.ARRAY_INDEX]
		if own == null or (own as PackedInt32Array).is_empty():
			loose_surface = true
			for k in source.size():
				indices.append(base + k)
		else:
			for k in own as PackedInt32Array:
				indices.append(base + k)
	if loose_surface and mesh.get_surface_count() == 1:
		indices = PackedInt32Array()
	return [vertices, normals, indices]
