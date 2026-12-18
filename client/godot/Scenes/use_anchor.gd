extends RefCounted
## #589: a âncora do corpo na peça em uso, MEDIDA da peça desenhada (o modelo do catálogo: `kind`, `sizeM`, `align`, pelo gerador de
## `furniture_models.gd`). Nada de altura de assento ou de colchão em constante solta: o corpo senta no topo do assento que está sob o
## quadril, deita no topo da cama que está sob ele, fica em pé à frente da face da peça e põe a mão na superfície dela. A mesma medida
## serve ao NPC (interior_view) e ao corpo do jogador (app), no mesmo referencial: o lugar do uso, com +z à frente de quem usa (metros).

const Grid := preload("res://Scenes/grid.gd")

const SINK_M := 0.03 ## o tecido (assento, colchão, travesseiro, coberta) afunda sob o peso do corpo
const CLEAR_M := 0.025 ## folga entre a pele e a face dura da peça (o contato não é penetração)


## As caixas das partes da peça no referencial do lugar do uso (`at`, giro `yaw`), em metros: [{box: AABB, soft: bool}]. A água (banheira,
## vaso) não conta: o corpo entra nela.
static func measure(piece: Node3D, at: Vector3, yaw: float) -> Array:
	var out: Array = []
	if piece == null or not is_instance_valid(piece) or not piece.is_inside_tree():
		return out
	var inv := Transform3D(Basis(Vector3.UP, yaw), at).affine_inverse()
	var m := Grid.cell_meters
	var parts: Array = piece.find_children("*", "MeshInstance3D", true, false)
	for found in parts:
		var part := found as MeshInstance3D
		if part.mesh == null or bool(part.get_meta("liquid", false)):
			continue
		var box: AABB = (inv * part.global_transform) * part.mesh.get_aabb()
		var material: Material = part.material_override
		out.append({"box": AABB(box.position * m, box.size * m), "soft": material != null and String(material.get_meta("kind", "")) == "fabric"})
	return out


static func _overlaps(box: AABB, x0: float, x1: float, z0: float, z1: float) -> bool:
	return box.position.x < x1 and box.end.x > x0 and box.position.z < z1 and box.end.z > z0


## O topo (m) mais alto das partes sob o retângulo [x0,x1]×[z0,z1] que não passam de `ceiling` (o encosto acima do assento não conta),
## com o afundar do tecido. {top: -1 sem nada, front: a face da frente (z máx) e back (z mín) da parte que dá o topo}.
static func top_under(boxes: Array, x0: float, x1: float, z0: float, z1: float, ceiling: float) -> Dictionary:
	var out := {"top": -1.0, "front": 0.0, "back": 0.0}
	for entry in boxes:
		var box: AABB = entry.box
		if box.end.y > ceiling or not _overlaps(box, x0, x1, z0, z1):
			continue
		var top: float = box.end.y - (SINK_M if bool(entry.soft) else 0.0)
		if top > float(out.top):
			out = {"top": top, "front": box.end.z, "back": box.position.z}
	return out


## A face mais perto à frente (m, z) entre as alturas y0..y1 na faixa |x| < half: a peça que o corpo encara. INF sem peça.
static func face_ahead(boxes: Array, half: float, y0: float, y1: float, from_z: float = -0.2) -> float:
	var out := INF
	for entry in boxes:
		var box: AABB = entry.box
		if box.position.y >= y1 or box.end.y <= y0 or box.position.x >= half or box.end.x <= -half or box.end.z <= from_z:
			continue
		out = minf(out, box.position.z - (SINK_M if bool(entry.soft) else 0.0))
	return out


## A face mais perto atrás (m, z) entre as alturas y0..y1 na faixa |x| < half, só das partes que começam antes de `before_z`: o encosto.
static func face_behind(boxes: Array, half: float, y0: float, y1: float, before_z: float) -> float:
	var out := -INF
	for entry in boxes:
		var box: AABB = entry.box
		if box.position.y >= y1 or box.end.y <= y0 or box.position.x >= half or box.end.x <= -half or box.position.z >= before_z:
			continue
		out = maxf(out, box.end.z + (SINK_M if bool(entry.soft) else 0.0))
	return out


## A mão no alvo sem entrar na peça: o alvo dentro de uma parte dura sai pela face mais rasa (fica encostado nela). Metros, referencial do uso.
static func onto_surface(boxes: Array, target: Vector3, skin: float) -> Vector3:
	var at := target
	for entry in boxes:
		var box: AABB = (entry.box as AABB).grow(skin)
		if not box.has_point(at):
			continue
		var exits := [[at.y - box.position.y, Vector3(at.x, box.position.y, at.z)], [box.end.y - at.y, Vector3(at.x, box.end.y, at.z)],
			[at.x - box.position.x, Vector3(box.position.x, at.y, at.z)], [box.end.x - at.x, Vector3(box.end.x, at.y, at.z)],
			[at.z - box.position.z, Vector3(at.x, at.y, box.position.z)], [box.end.z - at.z, Vector3(at.x, at.y, box.end.z)]]
		exits.sort_custom(func(a, b): return float(a[0]) < float(b[0]))
		at = exits[0][1]
	return at
