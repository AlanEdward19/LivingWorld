extends RefCounted
## #589: a âncora do corpo na peça em uso, MEDIDA das peças desenhadas (o modelo do catálogo: `kind`, `sizeM`, `align`, pelo gerador de
## `furniture_models.gd`). Nada de altura de assento ou de colchão em constante solta: o corpo senta no topo do assento que está sob o
## quadril, deita no topo da cama que está sob ele, fica em pé atrás da face da peça e põe a mão na superfície dela. A mesma medida serve
## ao NPC (interior_view) e ao corpo do jogador (app), no mesmo referencial: o lugar do uso, +z à frente de quem usa, em metros.
## Ver docs/domain/body-clipping.md.

const SINK_M := 0.03 ## o macio (assento, colchão, travesseiro, coberta, folhagem) afunda sob o peso do corpo
const CLEAR_M := 0.025 ## folga entre a pele e a face dura da peça (o contato não é penetração)
const SOFT_KINDS := ["fabric", "leaf"] ## materiais que cedem ao corpo (tecido e folhagem)


## As caixas das partes das peças `pieces` (Node3D) no referencial `frame` (global: o lugar do uso e o giro de quem usa), em metros:
## [{box: AABB, soft: bool}]. A água (banheira, vaso) não conta: o corpo entra nela.
static func measure(pieces: Array, frame: Transform3D, cell_m: float) -> Array:
	var out: Array = []
	var inv := frame.affine_inverse()
	for piece in pieces:
		if piece == null or not is_instance_valid(piece) or not (piece as Node3D).is_inside_tree():
			continue
		for found in (piece as Node3D).find_children("*", "MeshInstance3D", true, false):
			var part := found as MeshInstance3D
			if part.mesh == null or bool(part.get_meta("liquid", false)) or not part.is_visible_in_tree():
				continue
			var box: AABB = (inv * part.global_transform) * part.mesh.get_aabb()
			out.append({"box": AABB(box.position * cell_m, box.size * cell_m), "soft": soft_part(part)})
	return out


## O material da parte (ou a própria parte: o colchão da cama do NPC) cede ao corpo?
static func soft_part(part: MeshInstance3D) -> bool:
	var material: Material = part.material_override
	var kind := String(part.get_meta("kind", "")) if part.has_meta("kind") else (String(material.get_meta("kind", "")) if material != null else "")
	return kind in SOFT_KINDS


## #589: as partes de `root` (filho do ator) no referencial do uso do próprio ator (metros; +z à frente dele): a cama própria do NPC.
static func measure_own(root: Node3D, k: float) -> Array:
	var out: Array = []
	for found in root.find_children("*", "MeshInstance3D", true, false):
		var part := found as MeshInstance3D
		if part.mesh == null or not part.visible or bool(part.get_meta("cover", false)):
			continue # a coberta por cima do corpo não é onde ele deita
		var box: AABB = (root.transform * part.transform) * part.mesh.get_aabb()
		out.append({"box": AABB(box.position * k, box.size * k), "soft": soft_part(part)})
	return out


static func _overlaps(box: AABB, x0: float, x1: float, z0: float, z1: float) -> bool:
	return box.position.x < x1 and box.end.x > x0 and box.position.z < z1 and box.end.z > z0


## O topo (m) mais alto das partes sob o retângulo [x0,x1]×[z0,z1] que não passam de `ceiling` (o encosto acima do assento não conta),
## já com o afundar do macio. {top: -1 sem nada; front: a face da frente (z máx) da parte que dá o topo, soft: ela é macia}. `cover` (0..1): a parte só apoia se
## cobre ao menos essa fração do retângulo (#600: a almofada solta que toca o canto do quadril não é o assento).
static func top_under(boxes: Array, x0: float, x1: float, z0: float, z1: float, ceiling: float, cover: float = 0.0) -> Dictionary:
	var out := {"top": -1.0, "front": 0.0, "soft": false}
	for entry in boxes:
		var box: AABB = entry.box
		if box.end.y > ceiling or not _overlaps(box, x0, x1, z0, z1):
			continue
		if cover > 0.0 and (minf(box.end.x, x1) - maxf(box.position.x, x0)) * (minf(box.end.z, z1) - maxf(box.position.z, z0)) < cover * (x1 - x0) * (z1 - z0):
			continue
		var top: float = box.end.y - (SINK_M if bool(entry.soft) else 0.0)
		if top > float(out.top):
			out = {"top": top, "front": box.end.z, "soft": bool(entry.soft)}
	return out


## A face mais perto à frente (m, z) do ponto do corpo em (`y`, `z`), na faixa |x| < `half`, das partes que vão além de `behind` (z) e
## ficam mais à frente que ele: onde o ponto tem de parar. INF sem peça. `cx`: o meio da faixa (o passo de lado do corpo).
static func face_at(boxes: Array, y: float, z: float, half: float, behind: float, support: float = -INF, cx: float = 0.0) -> float:
	var out := INF
	for entry in boxes:
		var box: AABB = entry.box
		if y <= box.position.y or y >= box.end.y or box.position.x >= cx + half or box.end.x <= cx - half or box.end.z <= behind:
			continue
		if box.end.y <= support or box.end.z <= z:
			continue # o que apoia o corpo (o assento sob ele) e o que fica mais atrás dele (o encosto) não é peça à frente
		out = minf(out, box.position.z + (SINK_M if bool(entry.soft) else 0.0))
	return out


## O alvo da mão visto do ombro: se o caminho cruza uma peça dura (com a pele `skin`), a mão para onde o braço a encontra. Metros.
static func reach(boxes: Array, shoulder: Vector3, target: Vector3, skin: float) -> Vector3:
	var steps := 10
	for n in range(1, steps + 1):
		var at := shoulder.lerp(target, float(n) / steps)
		for entry in boxes:
			if (entry.box as AABB).grow(skin - (SINK_M if bool(entry.soft) else 0.0)).has_point(at):
				return shoulder.lerp(target, float(n - 1) / steps)
	return target


## A mão sobre um tampo duro (a panela no fogão, o prato na mesa) paira `lift` acima dele: o antebraço que desce até a mão não raspa a borda.
static func above_tops(boxes: Array, target: Vector3, lift: float) -> Vector3:
	var at := target
	for entry in boxes:
		var box: AABB = entry.box
		if bool(entry.soft) or at.x < box.position.x or at.x > box.end.x or at.z < box.position.z or at.z > box.end.z:
			continue
		# a faixa logo acima do tampo (de 2 cm abaixo dele até 2x a folga) é comprimida para cima da folga, sem achatar: a mão que digita,
		# que mexe a louça, sobe e desce ali (metade da amplitude) em vez de parar numa altura só; acima da faixa nada muda
		var band_lo := box.end.y - 0.02
		var band_hi := box.end.y + 2.0 * lift
		if at.y > band_lo and at.y < band_hi:
			at.y = box.end.y + lift + (at.y - band_lo) * lift / (band_hi - band_lo)
	return at


## A mão no alvo sem entrar na peça: o alvo dentro dela (com a pele `skin`; no macio a mão afunda SINK_M) sai pela face mais rasa e fica
## encostado; repete enquanto sair de uma parte a põe em outra (a porta e o puxador da geladeira). Metros.
static func onto_surface(boxes: Array, target: Vector3, skin: float) -> Vector3:
	var at := target
	for _pass in 3:
		var moved := false
		for entry in boxes:
			var box: AABB = (entry.box as AABB).grow(skin)
			if box.size.x <= 0.0 or box.size.y <= 0.0 or box.size.z <= 0.0 or not box.has_point(at):
				continue
			var exits := [[at.y - box.position.y, Vector3(at.x, box.position.y, at.z)], [box.end.y - at.y, Vector3(at.x, box.end.y, at.z)],
				[at.x - box.position.x, Vector3(box.position.x, at.y, at.z)], [box.end.x - at.x, Vector3(box.end.x, at.y, at.z)],
				[at.z - box.position.z, Vector3(at.x, at.y, box.position.z)], [box.end.z - at.z, Vector3(at.x, at.y, box.end.z)]]
			exits.sort_custom(func(a, b): return float(a[0]) < float(b[0]))
			at = exits[0][1]
			moved = true
		if not moved:
			break
	return at


## A face mais perto atrás (m, z) na altura `y` e na faixa |x| < `half`, das partes que começam antes de `ahead` (z): o encosto, o braço da
## poltrona atrás do ponto. -INF sem peça. `support`: o que não passa desta altura apoia o corpo (o assento), não o empurra.
static func face_behind(boxes: Array, y: float, x0: float, x1: float, ahead: float, support: float = -INF) -> float:
	var out := -INF
	for entry in boxes:
		var box: AABB = entry.box
		if box.end.y <= support:
			continue
		if y <= box.position.y or y >= box.end.y or box.position.x >= x1 or box.end.x <= x0 or box.position.z >= ahead or box.get_center().z >= ahead - 0.05:
			continue
		out = maxf(out, box.end.z - (SINK_M if bool(entry.soft) else 0.0))
	return out


## O ponto `p` (m) dentro de alguma parte dura (com a pele `skin`)?
## Dentro de qualquer parte (a dura com a pele `skin`; a macia, o abajur, a almofada, além do que a pele afunda nela). Metros.
static func inside_any(boxes: Array, p: Vector3, skin: float) -> bool:
	for entry in boxes:
		var box: AABB = (entry.box as AABB).grow(skin if not bool(entry.soft) else skin - SINK_M)
		if box.size.x > 0.0 and box.size.y > 0.0 and box.size.z > 0.0 and box.has_point(p):
			return true
	return false


static func inside_hard(boxes: Array, p: Vector3, skin: float) -> bool:
	for entry in boxes:
		if not bool(entry.soft) and (entry.box as AABB).grow(skin).has_point(p):
			return true
	return false
