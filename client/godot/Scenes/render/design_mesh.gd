extends RefCounted
## #47 (ADR-0081): a peça inventada no tamanho medido, numa malha só por design (uma superfície por material), e onde o corpo a leva,
## tirado do ponto de uso que o motor manda (`usePoints` de `/designs/{id}`). O id do design é o hash da estrutura: a malha nunca muda.

const ObjectFactory := preload("res://Scenes/object_factory.gd")
const HOLD := "hold"
const WEAR := "wear"
const PULL := "pull"
const BACK := 0.13 ## do eixo do corpo às costas (unidades da figura)
const SHOULDER := 0.80 ## a altura em que a peça das costas se prende (unidades da figura)

static var _meshes: Dictionary = {} ## id do design -> ArrayMesh


static func mesh_of(design: Dictionary) -> ArrayMesh:
	var id := int(design.get("id", 0))
	if _meshes.has(id):
		return _meshes[id]
	var root := ObjectFactory.build_design(design)
	var tools := {} ## id do material -> [SurfaceTool, Material]
	var parts: Array = design.get("parts", [])
	for i in root.get_child_count():
		var node: MeshInstance3D = root.get_child(i)
		var key := int(parts[i].material)
		if not tools.has(key):
			tools[key] = [SurfaceTool.new(), node.material_override]
		tools[key][0].append_from(node.mesh, 0, node.transform)
	root.free()
	var mesh := ArrayMesh.new()
	for key in tools:
		tools[key][0].commit(mesh)
		mesh.surface_set_material(mesh.get_surface_count() - 1, tools[key][1])
	_meshes[id] = mesh
	return mesh


## O ponto de uso com que se leva a peça ({name, offset, facing}); vazio se o motor não o manda ou se a peça não se leva (a que atravessa a água).
static func carry_point(design: Dictionary) -> Dictionary:
	for point in design.get("usePoints", []) if design.get("usePoints") is Array else []:
		if String(point.get("name", "")) in [HOLD, WEAR, PULL]:
			return point
	return {}


## Onde a peça fica: na mão (`hold`), a origem é a mão, que segura a borda de cima do lado do corpo; nas costas (`wear`), a origem é a
## base do tronco; puxada (`pull`), é o chão sob a pessoa. `unit`: 1 m nas unidades da figura (a peça não encolhe com a criança).
static func placement(design: Dictionary, unit: float) -> Transform3D:
	var point := carry_point(design)
	var offset: Array = point.offset
	var turn := Basis(Vector3.UP, -deg_to_rad(float(point.facing))) # da peça para o corpo, que olha para +Z
	var at := turn * -Vector3(float(offset[0]), float(offset[1]), float(offset[2]))
	var box := Transform3D(turn, at) * mesh_of(design).get_aabb()
	var place := at * unit
	match String(point.name):
		HOLD:
			place -= Vector3(0.0, box.end.y, box.position.z) * unit
		WEAR:
			place += Vector3(0.0, SHOULDER - box.end.y * unit, -BACK)
		PULL:
			place.y -= box.position.y * unit # o zero da peça é a tábua: a roda debaixo dela é que toca o chão
	return Transform3D(turn * Basis.from_scale(Vector3.ONE * unit), place)
