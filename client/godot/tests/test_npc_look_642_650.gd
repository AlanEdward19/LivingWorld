extends "res://tests/test_base.gd"
## #642 e #650 (AD-417, auditoria AAA): o rosto preto só com dois olhos brancos da praça eram os pontos brancos do "conversando"
## (três pontos de contorno escuro na altura da cabeça) vistos de cima sobre o chapéu escuro; agora é um balão claro com pontos
## escuros, acima de qualquer chapéu. A etiqueta do nome e o cartão (dica do mouse) não aparecem juntos para a mesma pessoa. O
## cabelo volumoso não atravessa o chapéu: acima da linha da testa nenhum vértice do cabelo fica fora do chapéu, em todo estilo e
## chapéu, no mundo e na prévia do criador.

const App := preload("res://Scenes/app.gd")
const Fx := preload("res://tests/fixtures.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const Props := preload("res://Scenes/npc_props.gd")
const Look := preload("res://Scenes/npc_look.gd")
const Preview := preload("res://Scenes/character_preview.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")

const FOREHEAD_Y := 0.075 ## a linha da testa no espaço da cabeça: logo acima das sobrancelhas (y 0,067 no rosto)
const SAMPLES := 160 ## alturas do corte do chapéu no teste (independente do corte do jogo)
const EPS := 0.0015
const TRADES := {"straw": "lavrador", "cap": "ferreiro", "cloth": "padeiro", "helmet": "guarda", "hood": "sacerdote"}
## Os cortes de quem usa chapéu (adultos e idosos; criança e bebê vão sem chapéu): [estágio, mulher].
const STAGES := [["Adult", true], ["Adult", false], ["Elder", true], ["Elder", false]]
const CURLS := [0, 25, 50, 75, 100]


## Um id de pessoa por corte de cabelo: {estilo: [id, estágio, mulher]}.
func _ids_by_style() -> Dictionary:
	var out := {}
	for stage in STAGES:
		for id in range(1, 400):
			var hair := String(Look.style_of(id, String(stage[0]).to_lower(), bool(stage[1])).hair)
			if not out.has(hair):
				out[hair] = [id, stage[0], stage[1]]
	return out


func _actor(id: int, stage: String, female: bool, trade: String, curl: int) -> Node3D:
	var actor := NpcActor.new()
	actor.setup(id, Vector2i(1, 1), -1, ActionLabels.new(), {"skin_tone": 50, "hair_tone": 40, "hair_curl": curl, "build": 50})
	actor.apply_observable({"stage": stage, "age": 70 if stage == "Elder" else 30, "sex": "Female" if female else "Male",
		"profession_name": trade})
	return actor


## O corte de `mesh` no plano y, em (x, z): um par de pontos por triângulo que o cruza.
func _cut(mesh: Mesh, y: float) -> PackedVector2Array:
	var lists := MeshArrays.indexed(mesh)
	var vertices: PackedVector3Array = lists[0]
	var indices: PackedInt32Array = lists[2]
	var count := indices.size() if not indices.is_empty() else vertices.size()
	var out := PackedVector2Array()
	for t in range(0, count - 2, 3):
		var hits := []
		for e in 3:
			var a: Vector3 = vertices[indices[t + e] if not indices.is_empty() else t + e]
			var b: Vector3 = vertices[indices[t + (e + 1) % 3] if not indices.is_empty() else t + (e + 1) % 3]
			if (a.y - y) * (b.y - y) > 0.0 or absf(a.y - b.y) < 1e-7:
				continue
			var at := a.lerp(b, (y - a.y) / (b.y - a.y))
			hits.append(Vector2(at.x, at.z))
		if hits.size() >= 2:
			out.append(hits[0])
			out.append(hits[hits.size() - 1])
	return out


## O maior raio do corte (o chapéu por fora, em qualquer direção).
func _widest(cut: PackedVector2Array) -> float:
	var best := 0.0
	for p in cut:
		best = maxf(best, p.length())
	return best


## Até onde o corte vai na direção `dir` (o raio que sai do eixo); -1 se ali não há chapéu.
func _reach(cut: PackedVector2Array, dir: Vector2) -> float:
	var best := -1.0
	for i in range(0, cut.size() - 1, 2):
		var edge := cut[i + 1] - cut[i]
		var den := dir.cross(edge)
		if absf(den) < 1e-9:
			continue
		var t := cut[i].cross(edge) / den
		var s := cut[i].cross(dir) / den
		if t >= 0.0 and s >= -1e-4 and s <= 1.0 + 1e-4:
			best = maxf(best, t)
	return best


var _envelopes := {}


## O chapéu como o jogo o desenha, cortado em SAMPLES alturas: {low (a 1ª altura em que ele fica por fora da cabeça), top, cuts}.
func _envelope(hat: MeshInstance3D, skull: Mesh) -> Dictionary:
	if _envelopes.has(hat.mesh):
		return _envelopes[hat.mesh]
	var bottom := INF
	var top := -INF
	for p in MeshArrays.indexed(hat.mesh)[0] as PackedVector3Array:
		bottom = minf(bottom, p.y)
		top = maxf(top, p.y)
	var low := top
	for k in SAMPLES + 1:
		var y := lerpf(bottom, top, float(k) / SAMPLES)
		if _widest(_cut(hat.mesh, y)) >= _widest(_cut(skull, y)):
			low = y
			break
	var cuts: Array = []
	for k in SAMPLES + 1:
		cuts.append(_cut(hat.mesh, lerpf(low, top, float(k) / SAMPLES)))
	_envelopes[hat.mesh] = {"low": low, "top": top, "cuts": cuts}
	return _envelopes[hat.mesh]


## Pontos da superfície de `mesh`: os vértices, três pontos em cada aresta e o meio de cada face (só os vértices não veem a face que
## atravessa o chapéu entre um vértice de dentro e um de fora).
func _surface(mesh: Mesh) -> PackedVector3Array:
	var lists := MeshArrays.indexed(mesh)
	var vertices: PackedVector3Array = lists[0]
	var indices: PackedInt32Array = lists[2]
	var out := vertices.duplicate()
	for t in range(0, (indices.size() if not indices.is_empty() else vertices.size()) - 2, 3):
		var c: Array[Vector3] = []
		for e in 3:
			c.append(vertices[indices[t + e] if not indices.is_empty() else t + e])
		for e in 3:
			for w in [0.25, 0.5, 0.75]:
				out.append(c[e].lerp(c[(e + 1) % 3], w))
		out.append((c[0] + c[1] + c[2]) / 3.0)
	return out


## Os pontos do cabelo (espaço do chapéu) acima da linha da testa e da linha do chapéu que ficam fora dele na direção deles (o boné é
## um prisma de 10 lados com pala: o raio maior do corte deixava o cabelo passar entre os cantos); e quantos foram vistos.
func _outside(actor: Node3D) -> Array:
	var hat := actor._hat as MeshInstance3D
	var hair: MeshInstance3D = actor._hair_mesh
	var env := _envelope(hat, actor._skin_mesh.mesh)
	var to_hat: Transform3D = hat.transform.affine_inverse() * hair.transform
	var out := []
	var seen := 0
	for v in _surface(hair.mesh):
		var p: Vector3 = to_hat * v
		if p.y <= maxf(FOREHEAD_Y, float(env.low)):
			continue
		var flat := Vector2(p.x, p.z)
		var at := clampf((p.y - float(env.low)) / (float(env.top) - float(env.low)), 0.0, 1.0) * SAMPLES
		var dir := flat.normalized() if flat.length() > 1e-6 else Vector2.RIGHT
		var reach := maxf(_reach(env.cuts[floori(at)], dir), _reach(env.cuts[ceili(at)], dir))
		if reach < 0.0 and p.y <= float(env.top):
			continue # ali não há chapéu (a frente aberta do capuz)
		seen += 1
		if p.y > float(env.top) + EPS or flat.length() > reach + EPS:
			out.append(p)
	return [out, seen]


func test_no_hair_above_the_forehead_line_is_outside_the_hat_for_every_style_hat_and_volume() -> void:
	var ids := _ids_by_style()
	eq(ids.keys().size(), 8, "os oito cortes de quem usa chapéu: %s" % [ids.keys()])
	var bad := []
	var checked := 0
	for style in ids:
		for kind in TRADES:
			for curl in CURLS:
				var actor := _actor(int(ids[style][0]), String(ids[style][1]), bool(ids[style][2]), String(TRADES[kind]), curl)
				if actor._hat == null:
					bad.append("%s/%s: sem chapéu" % [style, kind])
				else:
					var result := _outside(actor)
					checked += int(result[1])
					if not (result[0] as Array).is_empty():
						bad.append("%s + %s, volume %d: %d pontos fora (ex.: %s)" % [style, kind, curl, result[0].size(), result[0][0]])
				actor.free()
	eq(bad, [], "o cabelo fica sob o chapéu")
	check(checked > 1000, "o teste viu o cabelo sob o chapéu (%d pontos)" % checked)


## Logo abaixo da linha do chapéu o cabelo solto cobre a cabeça como antes: nada de faixa de pele entre ele e o chapéu.
func test_no_bare_scalp_shows_between_the_hat_and_the_loose_hair() -> void:
	var ids := _ids_by_style()
	for style in ["long", "bob", "bun", "curly"]:
		for kind in ["straw", "cap", "cloth"]:
			for curl in CURLS:
				var actor := _actor(int(ids[style][0]), String(ids[style][1]), bool(ids[style][2]), String(TRADES[kind]), curl)
				var hair: MeshInstance3D = actor._hair_mesh
				var env := _envelope(actor._hat, actor._skin_mesh.mesh)
				var bare := []
				for y in [float(env.low) - 0.004, float(env.low) - 0.012]:
					var skull := _cut(actor._skin_mesh.mesh, y)
					var loose := _cut(hair.mesh, y / hair.scale.y)
					var whole := _cut(NpcMesh.hair(style), y / hair.scale.y)
					for k in 24:
						var dir := Vector2.from_angle(TAU * k / 24.0)
						var bone := _reach(skull, dir)
						var covered := true # a ponta da linha do cabelo na testa (±5°) não conta: ali o cabelo inteiro também acaba
						for turn in [-0.09, 0.0, 0.09]:
							covered = covered and _reach(whole, dir.rotated(turn)) * hair.scale.x > bone
						if covered and _reach(loose, dir) * hair.scale.x < bone:
							bare.append([snappedf(y, 0.001), k * 15])
				eq(bare, [], "%s + %s, volume %d: cabelo até o chapéu, sem pele à mostra (altura, direção)" % [style, kind, curl])
				actor.free()


func test_the_creator_preview_keeps_voluminous_hair_under_the_whole_hat() -> void:
	var preview := Preview.new()
	tree.root.add_child(preview)
	for outfit in 6:
		for female in [true, false]:
			preview.show_character({"sex": "Female" if female else "Male", "ageYears": 27, "lifeStage": "Adult", "look": {"skinTone": 30,
				"hairTone": 60, "hairCurl": 100, "build": 50, "eyeTone": 40, "faceShape": 50, "outfit": outfit, "heightM": 1.6, "weightKg": 55.0}})
			var hat = preview.actor._hat
			if hat is MeshInstance3D:
				eq(_outside(preview.actor)[0], [], "traje %d (%s): o cabelo volumoso não atravessa o chapéu" % [outfit, "mulher" if female else "homem"])
	preview.queue_free()
	await tree.process_frame


func test_pajamas_take_the_hat_off_and_the_hair_comes_back_whole() -> void:
	var ids := _ids_by_style()
	var actor := _actor(int(ids.curly[0]), String(ids.curly[1]), bool(ids.curly[2]), "ferreiro", 100)
	var whole := NpcMesh.hair("curly")
	check(actor._hair_mesh.mesh != whole, "de boné, os cachos ficam achatados sob ele")
	actor.apply_outfit({"kind": "sleep", "dirt": 0, "condition": 100})
	eq([actor._hat.visible, actor._hair_mesh.mesh == whole], [false, true], "de pijama, sem boné: o cabelo inteiro")
	actor.apply_outfit({"kind": "work", "dirt": 0, "condition": 100})
	eq([actor._hat.visible, actor._hair_mesh.mesh == whole], [true, false], "vestido de novo: o boné volta por cima")
	actor.free()


func test_the_talk_balloon_is_a_light_balloon_with_dark_dots_above_every_hat() -> void:
	for kind in TRADES:
		var actor := _actor(5, "Adult", false, String(TRADES[kind]), 100)
		var balloon = actor._get_bubble()
		check(balloon is MeshInstance3D, "o balão de conversa é um balão desenhado (não pontos soltos)")
		if balloon is MeshInstance3D:
			var top: float = actor._head.position.y + float(_props().hat_shell(kind).top) * actor._head.scale.y
			check(balloon.position.y > top + 0.05, "%s: a base do balão (%.2f) fica acima do alto do chapéu (%.2f)" % [kind, balloon.position.y, top])
			var lists := MeshArrays.indexed(balloon.mesh)
			var lowest := INF
			for v in lists[0] as PackedVector3Array:
				lowest = minf(lowest, v.y)
			check(lowest >= 0.0, "%s: nada do balão desce abaixo da base (%.3f)" % [kind, lowest])
		actor.free()
	var colors: PackedColorArray = (_props().talk_balloon(2) as Mesh).surface_get_arrays(0)[Mesh.ARRAY_COLOR]
	var light := 0
	var dark := 0
	for c in colors:
		light += int(c.get_luminance() > 0.8)
		dark += int(c.get_luminance() < 0.25)
	check(light > 0 and dark > 0 and light + dark == colors.size(), "papel claro, contorno e pontos escuros (o contrário de olhos brancos)")
	eq((_props().balloon_material() as BaseMaterial3D).billboard_mode, BaseMaterial3D.BILLBOARD_ENABLED, "sempre de frente para a câmera")


func test_the_name_tag_and_the_card_never_show_together_for_the_same_person() -> void:
	var app := App.new()
	tree.root.add_child(app)
	var fake := FakeTransport.new()
	fake.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	await app.start(fake, false)
	var actor := NpcActor.new()
	app.world_view.add_child(actor)
	actor.setup(7, Vector2i(2, 2), 5, app.labels)
	actor.set_display_name("Elor Alsilane")
	app.world_view.npc_nodes[7] = actor
	app.rig.camera.current = true
	actor.set_selected(true) # a pessoa seguida
	check(actor.label_visible(), "seguida e sem cartão: a etiqueta sobre a cabeça")
	var point: Vector2 = app.rig.camera.unproject_position(actor.global_position + Vector3(0, 0.6, 0))

	app.selection.hover_at(point)
	eq([app.tooltip.visible, actor.label_visible()], [true, false], "o cartão à vista: a etiqueta da mesma pessoa some")
	app.hold_hover() # uma janela abriu: o cartão sai
	eq([app.tooltip.visible, actor.label_visible()], [false, true], "o cartão fechou: a etiqueta volta")
	app.selection.hover_at(point + Vector2(300, 300))
	app.selection.hover_at(point)
	eq([app.tooltip.visible, actor.label_visible()], [true, false], "o mouse voltou à pessoa: só o cartão")
	app.selection.hover_at(point + Vector2(300, 300))
	eq(actor.label_visible(), true, "o mouse saiu: a etiqueta da seguida volta")
	app.free()


## `Props` sem tipo: as funções do balão e do contorno do chapéu são chamadas na hora (na `main`, sem elas, o teste falha em vez de
## o arquivo não carregar).
func _props() -> Variant:
	return Props
