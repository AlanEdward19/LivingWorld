extends RefCounted
## #598: o verificador de "câmera dentro de parede" da gravação (`reel_steps.gd`, passo `rec`/`cut`) e do teste. Um quadro está dentro de
## parede quando um ponto do plano perto da câmera (o centro, os 4 cantos e os 4 meios das bordas: o que vira pixel) cai num sólido
## desenhado agora: um painel ou uma verga da casa em foco (do tamanho de agora, inteira ou baixa, opaca ou translúcida: translúcida
## ainda é parede) ou a caixa de um prédio visível do mundo. Não é usado em produção (só a gravação e os testes o chamam).

const Grid := preload("res://Scenes/grid.gd")


## Os pontos do plano perto (mundo) de uma câmera em perspectiva: `fov_deg` vertical (o Camera3D mantém a altura), `aspect` largura/altura.
static func near_points(xf: Transform3D, near: float, fov_deg: float, aspect: float) -> Array:
	var half_h := near * tan(deg_to_rad(fov_deg) * 0.5)
	var half_w := half_h * aspect
	var out: Array = []
	for sx in [-1.0, 0.0, 1.0]:
		for sy in [-1.0, 0.0, 1.0]:
			out.append(xf * Vector3(sx * half_w, sy * half_h, -near))
	return out


## O rótulo do primeiro sólido (`[[rótulo, AABB]]`) que contém algum dos pontos; "" se nenhum.
static func hit(points: Array, solids: Array) -> String:
	for solid in solids:
		var box: AABB = solid[1]
		for p: Vector3 in points:
			if box.has_point(p):
				return String(solid[0])
	return ""


## Os sólidos desenhados agora perto de `focus` (até `reach` unidades): painéis e vergas visíveis da casa em foco (pela malha, que encolhe
## com a parede baixa) e as caixas dos prédios visíveis do mundo (o prédio coberto pela casa some do desenho e daqui).
static func solids(app: Node, focus: Vector3, reach: float = 8.0) -> Array:
	var out: Array = []
	var stage = app.get("stage")
	if stage != null and stage.active and stage.interior_view != null:
		for wall in stage.interior_view._walls:
			var node: MeshInstance3D = wall.node
			if not is_instance_valid(node) or not node.is_visible_in_tree():
				continue
			var size: Vector3 = (wall.mesh as BoxMesh).size
			var box: AABB = node.global_transform * AABB(-size * 0.5, size)
			if _near(box, focus, reach):
				out.append(["verga" if bool(wall.get("lintel", false)) else "parede", box])
	var world_view = app.get("world_view")
	if world_view != null and world_view.get("buildings") != null:
		for id in world_view.buildings.nodes:
			var node: Node3D = world_view.buildings.nodes[id]
			if node == null or not is_instance_valid(node) or not node.is_visible_in_tree():
				continue
			var box: AABB = node.get_meta("box", AABB())
			if box.size != Vector3.ZERO and _near(box, focus, reach):
				out.append(["prédio %s" % id, box])
	return out


static func _near(box: AABB, focus: Vector3, reach: float) -> bool:
	return box.grow(reach).has_point(focus)


## O que a câmera do jogo (`cam`) toca agora: "" ou "<sólido> modo=<1ª/3ª>" (com o ponto da câmera em metros do corpo, para o relatório).
static func camera_hit(app: Node, cam: Camera3D) -> String:
	if cam == null or cam.projection != Camera3D.PROJECTION_PERSPECTIVE:
		return ""
	var size: Vector2 = app.get_viewport().get_visible_rect().size
	var points := near_points(cam.global_transform, cam.near, cam.fov, size.x / maxf(size.y, 1.0))
	var what := hit(points, solids(app, cam.global_position))
	if what == "":
		return ""
	var body: Vector3 = app.rig.target if app.get("rig") != null else Vector3.ZERO
	var off := (cam.global_position - body) * Grid.cell_meters
	return "%s modo=%s câmera-corpo=(%.2f,%.2f,%.2f)m" % [what, String(app.rig.mode) if app.get("rig") != null else "?", off.x, off.y, off.z]


## A foto do quadro com a câmera na parede (o último desenhado), em $LW_REEL_DIR (sem a pasta, nada): a prova de como ele aparece na tela.
static func shoot(app: Node, file: String) -> void:
	var dir := OS.get_environment("LW_REEL_DIR")
	if dir == "" or DisplayServer.get_name() == "headless":
		return
	app.get_viewport().get_texture().get_image().save_png(dir.path_join(file + ".png"))
