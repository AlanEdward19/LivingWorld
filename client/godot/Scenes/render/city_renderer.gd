extends Node3D
## Regiões das cidades no mapa-múndi: chão translúcido com contorno, marco (casinha) e placa com nome e população, e o corpo
## clicável (meta `city_id`). A dica do mouse diz o que a gente faz (densidade do AD-170).
## #537: o marco é forte na escala do mundo: contorno claro em volta dos limites, a casinha e a placa com tamanho fixo na tela
## (crescem com o zoom da isométrica). Os "pontos da multidão" (cápsulas brancas em lugares inventados, sem posição do motor)
## saíram: eram ruído sem leitura e a contagem já está na dica.

const Grid := preload("res://Scenes/grid.gd")
const Palette := preload("res://Scenes/render/palette.gd")

const LABEL_PRIORITY := 40 ## a placa da cidade é desenhada depois de tudo o que é transparente
const LABEL_HEIGHT := 4.0 ## acima dos marcadores de evento (≈3 de altura)
const MARK_COLOR := Color(0.98, 0.84, 0.48) ## #537: contorno e marco da cidade (claro e quente: lê sobre chão, neve e de noite)
const LABEL_SCREEN := 0.0009 ## #537: tamanho do pixel da placa por unidade de zoom (≈32 px por linha em 900 px de altura)
const EDGE_SCREEN := 0.009 ## #537: espessura do contorno por unidade de zoom (≈8 px)
const MARK_SCREEN := 0.05 ## #537: lado da casinha do marco por unidade de zoom (≈40 px)
## #1600: com os prédios da cidade desenhados, ela mesma é o marco: a casinha encolhe, a placa também, as duas sobem para trás do casario e a chapa amarela sai.
const DRAWN_LABEL := 0.62 ## partes do tamanho de antes
const DRAWN_MARK := 0.55
## Para onde a placa se afasta quando cobriria outra, em partes do tamanho dela, do mais perto ao mais longe.
const ASIDE: Array[Vector2] = [Vector2.ZERO, Vector2(0.35, 0), Vector2(-0.35, 0), Vector2(0, 0.5), Vector2(0.5, 0.5), Vector2(-0.5, 0.5), Vector2(0, 1.05), Vector2(0.65, 1.05), Vector2(-0.65, 1.05),
	Vector2(0, 1.6), Vector2(0.65, -0.6), Vector2(-0.65, -0.6), Vector2(0, 2.2)]
const GAP := 0.012 ## folga entre a cidade, a casinha e a placa, por unidade de zoom

var nodes: Dictionary = {} ## id -> Node3D
var labels ## ActionLabels (rótulo da ação na placa); nulo = número
var labels_visible := true ## #246: no modo jogador a placa gigante some (o nome do bairro vira um aviso discreto do HUD)
var zoom := 22.0 ## #537: o zoom da isométrica (altura da vista em células) a que placa, contorno e marco se ajustam
var crown_of: Callable = func(_id: String, _view: Basis, _half: float) -> float: return 0.0 ## #1600: até onde os prédios atrás da placa sobem na tela a partir do meio da cidade (`far_cities.gd`); 0 = sem prédios
var _seen: Array = [] ## a câmera para a qual as placas foram arrumadas
var _drawn := 0 ## as cidades desenhadas (hash): o mesmo mundo não refaz nada
var _mark_material: StandardMaterial3D


## #225: a placa da cidade é o que o jogador lê de longe: nome e população, em duas linhas. O detalhe (quem está na rua, o que
## fazem, a temperatura) vai na dica do mouse (`detail_text`); antes a placa dizia "73 na cidade · 0 na rua · 0 no pool · dormindo 49…".
func label_text(info: Dictionary) -> String:
	var population := int(info.population)
	return "%s\n%d %s" % [info.name if info.name != "" else "Cidade", population, "habitante" if population == 1 else "habitantes"]


## O que o motor diz da cidade agora, em frase de jogador: quantos estão na cidade e na rua, o que a maioria faz e a temperatura.
func detail_text(info: Dictionary) -> String:
	var density: Dictionary = info.get("density", {})
	if density.is_empty():
		return ""
	var outdoors := int(density.get("outdoors", -1))
	var where := "%d na cidade agora" % int(density.inside) if outdoors < 0 else "%d na cidade agora · %d na rua" % [int(density.inside), outdoors]
	var lines: Array[String] = ["%s · %d °C" % [where, roundi(float(density.temperature))]]
	var doing: Array[String] = []
	for entry in density.actions:
		var action := int(entry.action)
		var name: String = labels.label_for(action) if labels != null and action >= 0 else ("parado" if action < 0 else "ação %d" % action)
		doing.append("%s %d" % [name.to_lower(), int(entry.count)])
	if not doing.is_empty():
		lines.append(" · ".join(doing))
	return "\n".join(lines)


## #246: liga/desliga a placa 3D de todas as cidades já desenhadas (e das que vierem no próximo `rebuild`).
func set_labels_visible(on: bool) -> void:
	labels_visible = on
	for node in nodes.values():
		var label = node.get_node_or_null("CityLabel")
		if label != null:
			label.visible = on


## #536: fora do mapa-múndi as regiões ficam guardadas (escondidas e fora da física, sem clique); voltar ao mundo com as mesmas cidades
## só as mostra de novo (refazer placas, chão e corpo clicável custava 35–70 ms no quadro da troca de vista).
func rebuild(store) -> void:
	var world: bool = store.kind == "World"
	visible = world
	process_mode = Node.PROCESS_MODE_INHERIT if world else Node.PROCESS_MODE_DISABLED
	set_process(world)
	if not world:
		return
	var signature := hash([store.cities, labels != null])
	if signature == _drawn and not nodes.is_empty():
		return
	_drawn = signature
	for node in nodes.values():
		if node.is_inside_tree():
			node.queue_free()
		else:
			node.free()
	nodes.clear()
	for id in store.cities:
		var info: Dictionary = store.cities[id]
		var root := Node3D.new()
		root.name = "City_%s" % str(id).left(8)
		root.set_meta("city_id", id)
		var bounds: Rect2i = info.bounds
		var plane := MeshInstance3D.new()
		var box := BoxMesh.new()
		box.size = Vector3(bounds.size.x, 0.06, bounds.size.y)
		plane.mesh = box
		var material := StandardMaterial3D.new()
		material.albedo_color = Color(1.0, 0.8, 0.3, 0.35)
		material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		plane.material_override = material
		plane.position = Vector3(bounds.position.x + bounds.size.x / 2.0, 0.03 + Grid.lift_of(info.location), bounds.position.y + bounds.size.y / 2.0)
		plane.name = "CityPlane"
		plane.visible = not Grid.hilly() # #308: a chapa plana cortaria a encosta; lá o contorno, que segue o chão, basta
		root.add_child(plane)
		root.add_child(_outline(bounds))
		root.add_child(_mark(Vector3(info.location.x + 0.5, Grid.lift_of(info.location), info.location.y + 0.5)))
		var label := Label3D.new()
		label.name = "CityLabel"
		label.text = label_text(info)
		label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
		label.pixel_size = 0.012
		label.font_size = 40
		label.outline_size = 18
		Palette.legible(label) # #452: miolo claro e contorno escuro opaco, legível sobre chão claro (neve, meio-dia) e escuro
		label.no_depth_test = true
		label.render_priority = LABEL_PRIORITY # #225: por cima dos marcadores, pontos e bichos (antes ficava coberto)
		label.outline_render_priority = LABEL_PRIORITY - 1
		label.position = Vector3(info.location.x + 0.5, LABEL_HEIGHT + Grid.lift_of(info.location), info.location.y + 0.5)
		label.set_meta("ground", Grid.lift_of(info.location))
		label.visible = labels_visible
		label.vertical_alignment = VERTICAL_ALIGNMENT_BOTTOM # #537: a placa nasce acima do marco, não em cima dele
		root.add_child(label)
		var body := StaticBody3D.new()
		body.set_meta("city_id", id)
		var shape := CollisionShape3D.new()
		var collider := BoxShape3D.new()
		collider.size = Vector3(bounds.size.x, 1.0, bounds.size.y)
		shape.shape = collider
		shape.position = plane.position + Vector3(0, 0.5, 0)
		body.add_child(shape)
		root.add_child(body)
		add_child(root)
		nodes[id] = root
	_fit(true)


## #308: as alturas do chão mudaram: as cidades desenhadas são refeitas no próximo desenho (já, se o mapa-múndi está à vista).
func relift(store) -> void:
	_drawn = 0
	if visible:
		rebuild(store)


## #537: placa, contorno e marco no tamanho de tela de sempre a qualquer zoom (a isométrica é ortogonal: o mundo encolhe com o zoom).
func set_zoom(size: float) -> void:
	if absf(size - zoom) < zoom * 0.02:
		return
	zoom = size
	_seen = []
	_fit(false)


## #1600: uma cidade ganhou, mudou ou perdeu os prédios de longe.
func redrawn() -> void:
	_seen = []


## #1600: a placa acompanha a câmera: acima do casario como ele aparece na tela, e sem cobrir a placa da outra. Só quando a vista muda.
func _process(_delta: float) -> void:
	var camera := get_viewport().get_camera_3d()
	if camera == null or camera.projection != Camera3D.PROJECTION_ORTHOGONAL:
		return
	var view := [camera.global_basis, camera.size, zoom, nodes.size(), labels_visible, _drawn]
	if view == _seen:
		return
	_seen = view
	_arrange(camera.global_basis.orthonormalized(), camera.size)


func _arrange(view: Basis, size: float) -> void:
	_fit(true)
	var placed: Array[Rect2] = []
	var waiting: Array = [] # [placa, casinha, lugar da casinha na tela, tamanho da placa]
	for id: String in nodes:
		var root: Node3D = nodes[id]
		var label: Label3D = root.get_node("CityLabel")
		var mark: Node3D = root.get_node("CityMark")
		var pixel := LABEL_SCREEN * DRAWN_LABEL * size
		var font := label.font if label.font != null else ThemeDB.fallback_font
		var wide := font.get_multiline_string_size(label.text, HORIZONTAL_ALIGNMENT_CENTER, -1, label.font_size) * pixel
		var crown: float = crown_of.call(id, view, wide.x / 2.0)
		root.get_node("CityPlane").visible = crown <= 0.0 and not Grid.hilly()
		var foot: Vector3 = mark.get_meta("foot")
		mark.position = foot
		if crown <= 0.0:
			continue
		mark.scale = Vector3.ONE * MARK_SCREEN * DRAWN_MARK * size
		label.pixel_size = pixel
		mark.position = foot + view.y * (crown + GAP * size)
		var house := Rect2(mark.position.dot(view.x) - mark.scale.x / 2.0, mark.position.dot(view.y), mark.scale.x, mark.scale.y)
		placed.append(house)
		waiting.append([label, mark, house, wide])
	waiting.sort_custom(func(a: Array, b: Array) -> bool: return a[2].position.y < b[2].position.y) # de baixo para cima, com todas as casinhas já no lugar
	for one: Array in waiting:
		var mark: Node3D = one[1]
		var house: Rect2 = one[2]
		var wide: Vector2 = one[3]
		var spot := Rect2(house.get_center().x - wide.x / 2.0, house.end.y + mark.scale.y * 0.1, wide.x, wide.y)
		var best := Vector2.ZERO
		for aside: Vector2 in ASIDE: # o lugar livre mais perto da casinha
			var there := Rect2(spot.position + aside * spot.size, spot.size)
			if not placed.any(func(other: Rect2) -> bool: return other.intersects(there)):
				best = aside * spot.size
				break
		placed.append(Rect2(spot.position + best, spot.size))
		one[0].position = mark.position + view.y * (mark.scale.y * 1.1 + best.y) + view.x * best.x


func _fit(_fresh: bool) -> void:
	for root: Node3D in nodes.values():
		var label: Label3D = root.get_node_or_null("CityLabel")
		if label != null:
			label.pixel_size = LABEL_SCREEN * zoom
		var mark: Node3D = root.get_node_or_null("CityMark")
		if mark != null:
			mark.scale = Vector3.ONE * MARK_SCREEN * zoom
			if label != null:
				label.position.y = float(label.get_meta("ground", 0.0)) + maxf(LABEL_HEIGHT, MARK_SCREEN * zoom * 1.15) # a placa logo acima da casinha
		var edge: Node3D = root.get_node_or_null("CityOutline")
		if edge != null:
			var width := EDGE_SCREEN * zoom
			for bar: MeshInstance3D in edge.get_children():
				var long: bool = bar.get_meta("along_x")
				bar.scale = Vector3(1.0, 1.0, width) if long else Vector3(width, 1.0, 1.0)


func _material() -> StandardMaterial3D:
	if _mark_material == null:
		_mark_material = StandardMaterial3D.new()
		_mark_material.albedo_color = MARK_COLOR
		_mark_material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED # lê igual de dia e de noite
		_mark_material.cull_mode = BaseMaterial3D.CULL_DISABLED # #308: a fita do contorno na encosta não tem lado de baixo
	return _mark_material


## #308: um lado do contorno na encosta: uma fita de largura 1 (que `_fit` escala, como a barra) com a altura do chão a cada célula.
func _ribbon(center: Vector3, length: float, along_x: bool) -> ArrayMesh:
	var strip := SurfaceTool.new()
	strip.begin(Mesh.PRIMITIVE_TRIANGLE_STRIP)
	var pieces := maxi(1, ceili(length))
	for i in pieces + 1:
		var along := length * (float(i) / pieces - 0.5)
		var x := center.x + (along if along_x else 0.0)
		var z := center.z + (0.0 if along_x else along)
		for edge in [0.5, -0.5]:
			strip.set_normal(Vector3.UP)
			strip.add_vertex(Vector3(along, Grid.lift_at(x, z), edge) if along_x else Vector3(edge, Grid.lift_at(x, z), along))
	return strip.commit()


## #537: o contorno dos limites da cidade: quatro barras finas (a espessura acompanha o zoom em `_fit`).
func _outline(bounds: Rect2i) -> Node3D:
	var edge := Node3D.new()
	edge.name = "CityOutline"
	var x0 := float(bounds.position.x)
	var z0 := float(bounds.position.y)
	var x1 := float(bounds.end.x)
	var z1 := float(bounds.end.y)
	for side in [[Vector3((x0 + x1) / 2.0, 0.08, z0), x1 - x0, true], [Vector3((x0 + x1) / 2.0, 0.08, z1), x1 - x0, true],
			[Vector3(x0, 0.08, (z0 + z1) / 2.0), z1 - z0, false], [Vector3(x1, 0.08, (z0 + z1) / 2.0), z1 - z0, false]]:
		var bar := MeshInstance3D.new()
		if Grid.hilly():
			bar.mesh = _ribbon(side[0], float(side[1]), side[2])
		else:
			var box := BoxMesh.new()
			box.size = Vector3(float(side[1]), 0.06, 1.0) if side[2] else Vector3(1.0, 0.06, float(side[1]))
			bar.mesh = box
		bar.material_override = _material()
		bar.position = side[0]
		bar.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		bar.set_meta("along_x", side[2])
		edge.add_child(bar)
	return edge


## #537: o marco da cidade: uma casinha (parede e telhado) em pé no lugar dela, lida de longe como "aqui tem gente morando".
func _mark(at: Vector3) -> Node3D:
	var mark := Node3D.new()
	mark.name = "CityMark"
	mark.position = at
	mark.set_meta("foot", at)
	var wall := MeshInstance3D.new()
	var body := BoxMesh.new()
	body.size = Vector3(0.7, 0.55, 0.7)
	wall.mesh = body
	wall.position.y = 0.275
	var roof := MeshInstance3D.new()
	var prism := PrismMesh.new()
	prism.size = Vector3(0.9, 0.4, 0.8)
	roof.mesh = prism
	roof.position.y = 0.75
	for part: MeshInstance3D in [wall, roof]:
		part.material_override = _material()
		part.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		mark.add_child(part)
	return mark
