extends RefCounted
## #254: malhas do corpo geradas por código (sem asset): torno (lathe) com normais suaves, membros afilados, mãos, sapatos, cabeça em
## ovo com pescoço, tronco com cintura e ombros, cabelos por estilo e barba. Cada forma é gerada uma vez e compartilhada entre todos os NPCs
## (cache por chave): o custo por NPC é só o nó, nunca a malha. Longe usa as mesmas malhas (poucas dezenas de vértices por peça).

const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")

static var _cache: Dictionary = {}
const SEGMENTS := 10


## Superfície de revolução em torno de Y. `profile` = pontos (raio, y) de baixo para cima; raio 0 nas pontas fecha a peça. `ellipse`
## achata a seção (x, z); `xf` leva a peça ao lugar (rotaciona o eixo, desloca); `arc` = [de, até] em radianos (0 = frente +z, PI = trás)
## para peças abertas (cortina de cabelo, barba). Normais pela inclinação do perfil: sombra lisa, sem facetas.
static func lathe(profile: Array, segments: int = SEGMENTS, ellipse: Vector2 = Vector2.ONE, xf: Transform3D = Transform3D.IDENTITY,
		arc: Vector2 = Vector2(0.0, TAU)) -> ArrayMesh:
	var rings := profile.size()
	var verts := PackedVector3Array()
	var normals := PackedVector3Array()
	var indices := PackedInt32Array()
	var full := absf(arc.y - arc.x) >= TAU - 0.001
	var columns := segments if full else segments + 1
	for i in rings:
		var p: Vector2 = profile[i]
		var before: Vector2 = profile[maxi(i - 1, 0)]
		var after: Vector2 = profile[mini(i + 1, rings - 1)]
		var tangent := (after - before).normalized() if after != before else Vector2.UP
		var n2 := Vector2(tangent.y, -tangent.x) # normal para fora no plano (raio, y)
		for j in columns:
			var a := arc.x + (arc.y - arc.x) * float(j) / float(segments)
			var dir := Vector3(sin(a), 0.0, cos(a))
			var pos := Vector3(dir.x * p.x * ellipse.x, p.y, dir.z * p.x * ellipse.y)
			var nrm := Vector3(dir.x * n2.x / ellipse.x, n2.y, dir.z * n2.x / ellipse.y).normalized()
			verts.append(xf * pos)
			normals.append((xf.basis * nrm).normalized())
	for i in rings - 1:
		for j in segments:
			var j2 := (j + 1) % columns if full else j + 1
			var a0 := i * columns + j
			var a1 := (i + 1) * columns + j
			var b0 := i * columns + j2
			var b1 := (i + 1) * columns + j2
			indices.append_array([a0, a1, b1, a0, b1, b0])
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = verts
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_INDEX] = indices
	return MeshArrays.mesh_from(arrays) # #561: as listas ficam na malha (juntar e mesclar sem ler da placa)


static func _cached(key: String, factory: Callable) -> Mesh:
	if not _cache.has(key):
		_cache[key] = factory.call()
	return _cache[key]


## Junta várias peças (mesma cor) numa malha só: [[malha, Transform3D], ...]. #561: pelas listas guardadas (o `append_from` lia da placa).
static func merged(parts: Array) -> ArrayMesh:
	return MeshArrays.merge(parts)


static func _ellipsoid(rx: float, ry: float, rz: float, segments: int = 8) -> ArrayMesh:
	var profile: Array = []
	for k in range(0, 7):
		var t := PI * float(k) / 6.0
		profile.append(Vector2(sin(t) * rx, -cos(t) * ry))
	return lathe(profile, segments, Vector2(1.0, rz / rx))


## Tronco (centro em y 0,62; quadril em -0,26, ombro em +0,25): `kind` = male, female, child, elder_male, elder_female ("elder" = elder_male).
## Cintura e ombros diferentes por sexo e idade; seção achatada na frente-trás. O pescoço entra pela cabeça. #454: a mulher tem busto
## discreto (duas formas rasas na frente, na mesma malha) e o quadril mais largo que o ombro; o idoso perde a cintura e o ombro (cai).
static func torso(kind: String) -> Mesh:
	if kind == "elder":
		kind = "elder_male"
	return _cached("torso-" + kind, func():
		var p: Array
		match kind:
			"female":
				p = [Vector2(0, -0.27), Vector2(0.10, -0.265), Vector2(0.162, -0.2), Vector2(0.166, -0.13), Vector2(0.126, -0.02),
					Vector2(0.12, 0.05), Vector2(0.142, 0.15), Vector2(0.15, 0.215), Vector2(0.115, 0.255), Vector2(0.06, 0.275), Vector2(0, 0.28)]
			"child":
				p = [Vector2(0, -0.27), Vector2(0.10, -0.265), Vector2(0.145, -0.2), Vector2(0.15, -0.08), Vector2(0.142, 0.05),
					Vector2(0.15, 0.17), Vector2(0.15, 0.22), Vector2(0.11, 0.255), Vector2(0.06, 0.275), Vector2(0, 0.28)]
			"elder_female":
				p = [Vector2(0, -0.27), Vector2(0.105, -0.265), Vector2(0.166, -0.2), Vector2(0.17, -0.12), Vector2(0.15, -0.02),
					Vector2(0.146, 0.06), Vector2(0.146, 0.15), Vector2(0.142, 0.205), Vector2(0.108, 0.25), Vector2(0.06, 0.272), Vector2(0, 0.278)]
			"elder_male":
				p = [Vector2(0, -0.27), Vector2(0.11, -0.265), Vector2(0.155, -0.2), Vector2(0.162, -0.1), Vector2(0.164, 0.0),
					Vector2(0.162, 0.1), Vector2(0.172, 0.18), Vector2(0.172, 0.22), Vector2(0.12, 0.252), Vector2(0.06, 0.272), Vector2(0, 0.278)]
			_:
				p = [Vector2(0, -0.27), Vector2(0.11, -0.265), Vector2(0.15, -0.2), Vector2(0.15, -0.12), Vector2(0.14, -0.03),
					Vector2(0.158, 0.08), Vector2(0.185, 0.18), Vector2(0.19, 0.225), Vector2(0.13, 0.258), Vector2(0.06, 0.275), Vector2(0, 0.28)]
		var body := lathe(p, 12, Vector2(1.0, 0.76))
		if kind != "female" and kind != "elder_female":
			return body
		# busto discreto: a frente do peito avança um pouco, suave (sem emenda); com a idade desce e achata
		return swell_front(body, 0.125 if kind == "female" else 0.09, 0.05, 0.022 if kind == "female" else 0.016))


## #454: empurra para a frente (+z) a faixa em torno de `center_y` (meia altura `half`), mais no meio da frente e nada dos lados para trás;
## normais refeitas (sombra lisa). Uma vez por forma (cache de quem chama).
static func swell_front(mesh: ArrayMesh, center_y: float, half: float, amount: float) -> ArrayMesh:
	var arrays := MeshArrays.indexed(mesh) # #561: as listas guardadas, sem ler da placa
	var verts: PackedVector3Array = (arrays[0] as PackedVector3Array).duplicate()
	for i in verts.size():
		var v := verts[i]
		var across := v.z / maxf(Vector2(v.x, v.z).length(), 0.0001) # 1 no meio da frente, 0 do lado
		if across <= 0.0:
			continue
		var band := exp(-pow((v.y - center_y) / half, 2.0))
		verts[i] = v + Vector3(0, 0, amount * band * across * across)
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var indices: PackedInt32Array = arrays[2]
	for index in indices:
		tool.add_vertex(verts[index])
	tool.index()
	tool.generate_normals()
	return MeshArrays.mesh_from(tool.commit_to_arrays())


## #361: o agasalho por cima da camisa: casca do tronco um pouco maior que o maior tronco (cabe em todos os `kind`), aberta na gola e na barra,
## descendo até o meio da coxa (mais comprido que a camisa). Mesmo referencial do tronco (filho dele: segue escala, respiração e deitar).
static func coat() -> Mesh:
	return _cached("coat", func():
		var p: Array = [Vector2(0.19, -0.40), Vector2(0.18, -0.30), Vector2(0.172, -0.2), Vector2(0.176, -0.12), Vector2(0.174, -0.03),
			Vector2(0.182, 0.08), Vector2(0.204, 0.18), Vector2(0.208, 0.228), Vector2(0.146, 0.264), Vector2(0.082, 0.284), Vector2(0.068, 0.302)]
		return lathe(p, 12, Vector2(1.0, 0.8)))


## Cabeça em ovo (testa larga, queixo mais estreito) já com o pescoço descendo; centro em 0, olhos em y +0,02.
static func head() -> Mesh:
	return _cached("head", func():
		var p: Array = [Vector2(0, -0.205), Vector2(0.044, -0.205), Vector2(0.046, -0.15), Vector2(0.05, -0.115), Vector2(0.075, -0.1),
			Vector2(0.105, -0.07), Vector2(0.123, -0.02), Vector2(0.13, 0.03), Vector2(0.124, 0.08), Vector2(0.1, 0.12), Vector2(0.06, 0.142),
			Vector2(0, 0.15)]
		return lathe(p, 14, Vector2(1.0, 0.96)))


## Membro afilado de `length` (centro em 0, topo em +length/2): ombro/coxa grossos, punho/tornozelo finos, pontas arredondadas.
static func limb(length: float, r_top: float, r_bottom: float) -> Mesh:
	return _cached("limb-%s-%s-%s" % [length, r_top, r_bottom], func():
		var h := length * 0.5
		var cap := minf(r_top, r_bottom) * 0.8
		var p: Array = [Vector2(0, -h), Vector2(r_bottom * 0.7, -h + cap * 0.2), Vector2(r_bottom, -h + cap),
			Vector2(lerpf(r_bottom, r_top, 0.5) * 1.04, 0.0), Vector2(r_top, h - cap), Vector2(r_top * 0.75, h - cap * 0.2), Vector2(0, h)]
		return lathe(p, 8))


## Mão em luva (mitene) com o polegar, pendurada a partir do punho (origem no punho, desce em -Y).
static func hand(skin_scale: float = 1.0) -> Mesh:
	return _cached("hand-%s" % skin_scale, func():
		var palm := _ellipsoid(0.034 * skin_scale, 0.05 * skin_scale, 0.02 * skin_scale)
		var thumb := _ellipsoid(0.011 * skin_scale, 0.024 * skin_scale, 0.011 * skin_scale, 6)
		return merged([[palm, Transform3D(Basis(), Vector3(0, -0.04, 0))],
			[thumb, Transform3D(Basis(Vector3.BACK, 0.5), Vector3(0.03 * skin_scale, -0.03, 0.006))]]))


## Sapato visto de lado: calcanhar redondo, bico afilado; origem no tornozelo, bico em +Z. Tênis (modern) e bota (medieval) diferem na altura.
static func shoe(boot: bool) -> Mesh:
	return _cached("shoe-%s" % boot, func():
		var p: Array = [Vector2(0, -0.062), Vector2(0.03, -0.056), Vector2(0.042, -0.03), Vector2(0.042, 0.03), Vector2(0.038, 0.06),
			Vector2(0.024, 0.086), Vector2(0, 0.096)]
		var sole := lathe(p, 8, Vector2(1.0, 0.55), Transform3D(Basis(Vector3.RIGHT, PI * 0.5), Vector3(0, 0, 0.03)))
		if not boot:
			return sole
		var shaft := lathe([Vector2(0.036, 0.0), Vector2(0.04, 0.03), Vector2(0.04, 0.07), Vector2(0.044, 0.09)], 8, Vector2.ONE,
			Transform3D(Basis(), Vector3(0, 0.0, -0.006)))
		return merged([[sole, Transform3D()], [shaft, Transform3D()]]))


## Cabelo por estilo, no espaço da cabeça (cabeça em 0, raio 0,13): "short", "buzz", "curly", "fringe" (calvície com franja), "long",
## "bob", "ponytail", "bun", "tuft" (bebê) e "none". Calota inclinada para trás (a testa fica livre).
static func hair(style: String) -> Mesh:
	return _cached("hair-" + style, func():
		var tilt := Transform3D(Basis(Vector3.RIGHT, -0.42), Vector3(0, 0.012, -0.008))
		match style:
			"buzz":
				return _dome(0.136, 0.154, tilt)
			"curly":
				return merged([[_dome(0.152, 0.172, tilt), Transform3D()],
					[_ellipsoid(0.055, 0.05, 0.055, 6), Transform3D(Basis(), Vector3(-0.1, 0.1, -0.02))],
					[_ellipsoid(0.055, 0.05, 0.055, 6), Transform3D(Basis(), Vector3(0.1, 0.1, -0.02))],
					[_ellipsoid(0.06, 0.05, 0.05, 6), Transform3D(Basis(), Vector3(0, 0.15, -0.04))]])
			"fringe":
				return lathe([Vector2(0.131, -0.06), Vector2(0.138, -0.02), Vector2(0.141, 0.04), Vector2(0.136, 0.075)], 10, Vector2(1.0, 0.98),
					Transform3D(Basis(Vector3.RIGHT, -0.2), Vector3(0, 0.0, -0.01)), Vector2(0.55 * PI, 1.45 * PI))
			"long":
				return merged([[_dome(0.146, 0.158, tilt), Transform3D()], [_curtain(-0.27), Transform3D()]])
			"bob":
				return merged([[_dome(0.146, 0.158, tilt), Transform3D()], [_curtain(-0.1), Transform3D()]])
			"ponytail":
				return merged([[_dome(0.145, 0.158, tilt), Transform3D()],
					[limb(0.17, 0.035, 0.012), Transform3D(Basis(Vector3.RIGHT, 0.55), Vector3(0, 0.0, -0.17))]])
			"bun":
				return merged([[_dome(0.145, 0.158, tilt), Transform3D()], [_ellipsoid(0.058, 0.052, 0.058, 8), Transform3D(Basis(), Vector3(0, 0.12, -0.09))]])
			"tuft":
				return _dome(0.1, 0.08, Transform3D(Basis(Vector3.RIGHT, -0.3), Vector3(0, 0.07, 0.0)))
		return _dome(0.145, 0.158, tilt))


const HOOD_OPENING := 0.3 * PI ## #646: meia abertura do capuz na frente (±54°): o rosto inteiro à mostra, de frente e girando


## #646 (AD-414): o capuz (traje de clérigo/religiosa) cobre o alto, a nuca e os lados da cabeça e deixa o rosto aberto, por fora do
## cabelo mais cheio. Antes era uma esfera fechada em volta da cabeça: a frente dela passava diante dos olhos (faixa roxa na prévia).
static func hood() -> Mesh:
	return _cached("hood", func():
		var p: Array = [Vector2(0.125, -0.2), Vector2(0.155, -0.12), Vector2(0.17, -0.03), Vector2(0.172, 0.05), Vector2(0.16, 0.12),
			Vector2(0.125, 0.175), Vector2(0.065, 0.205), Vector2(0, 0.215)]
		return lathe(p, 12, Vector2.ONE, Transform3D(Basis(), Vector3(0, 0, -0.01)), Vector2(HOOD_OPENING, TAU - HOOD_OPENING)))


## #650: touca de pano (chapéu "cloth"): cobre o alto da cabeça e acaba acima das sobrancelhas; fechada em cima.
static func coif() -> Mesh:
	return _cached("coif", func():
		var p: Array = [Vector2(0.142, 0.078), Vector2(0.15, 0.1), Vector2(0.146, 0.135), Vector2(0.122, 0.17), Vector2(0.076, 0.193),
			Vector2(0, 0.2)]
		return lathe(p, 12))


const SHELL_STEPS := 32 ## alturas do corte do chapéu, da linha de baixo ao topo (~3 mm cada)
const SHELL_BINS := 48 ## direções em volta do eixo (7,5° cada): o contorno do chapéu é medido em cada uma (o boné é um prisma e tem pala)
const HAT_MARGIN := 0.006 ## o cabelo achatado fica esta folga para dentro do chapéu (nada piscando na mesma superfície)
const HAIR_FULL := Vector3(1.3, 1.35, 1.3) ## a escala do nó do cabelo com os cachos no máximo (gene 100; o liso é 1)
const HAT_TUCK := 0.05 ## a faixa logo abaixo da linha do chapéu em que o cabelo fica preso sob a borda dele (um anel do cabelo cheio)


## #650 (AD-417): o contorno de fora de um chapéu no espaço da cabeça, lido da malha dele: em cada altura (de `band` a `top`,
## SHELL_STEPS+1) e em cada direção em volta do eixo (SHELL_BINS), até onde vai o chapéu (o raio em que o raio da direção sai dele; -1
## onde ele não está, como a frente aberta do capuz). `band` é a linha onde o chapéu assenta: a mais baixa em que ele fica por fora da
## cabeça (o elmo desce por dentro dela até y 0, onde não se vê). Uma vez por tipo de chapéu.
static func shell_of(mesh: Mesh) -> Dictionary:
	var lists := MeshArrays.indexed(mesh)
	var bottom := INF
	var top := -INF
	for p in lists[0] as PackedVector3Array:
		bottom = minf(bottom, p.y)
		top = maxf(top, p.y)
	var skull := MeshArrays.indexed(head())
	var band := top
	for k in 49:
		var y := lerpf(bottom, top, float(k) / 48.0)
		if slice_radius(lists, y) >= slice_radius(skull, y):
			band = y
			break
	var reach := PackedFloat32Array()
	for k in SHELL_STEPS + 1:
		var segments := slice_segments(lists, minf(lerpf(band, top, float(k) / SHELL_STEPS), top - 0.0005)) # o topo exato é um ponto só
		for b in SHELL_BINS:
			var angle := TAU * float(b) / SHELL_BINS
			reach.append(ray_reach(segments, Vector2(cos(angle), sin(angle))))
	return {"band": band, "top": top, "reach": reach}


## O maior raio (distância ao eixo Y) em que a malha (`[vértices, normais, índices]`) corta o plano y; 0 se não corta.
static func slice_radius(lists: Array, y: float) -> float:
	var best := 0.0
	for p in slice_segments(lists, y):
		best = maxf(best, p.length())
	return best


## O corte da malha (`[vértices, normais, índices]`) no plano y, em (x, z): um par de pontos por triângulo que o cruza.
static func slice_segments(lists: Array, y: float) -> PackedVector2Array:
	var vertices: PackedVector3Array = lists[0]
	var indices: PackedInt32Array = lists[2]
	var count := indices.size() if not indices.is_empty() else vertices.size()
	var out := PackedVector2Array()
	for t in range(0, count - 2, 3):
		var hits := PackedVector2Array()
		for e in 3:
			var a: Vector3 = vertices[indices[t + e] if not indices.is_empty() else t + e]
			var b: Vector3 = vertices[indices[t + (e + 1) % 3] if not indices.is_empty() else t + (e + 1) % 3]
			if (a.y - y) * (b.y - y) > 0.0 or is_equal_approx(a.y, b.y):
				continue # a aresta não cruza o plano (ou deita nele: as vizinhas dão as pontas)
			var at := a.lerp(b, (y - a.y) / (b.y - a.y))
			var point := Vector2(at.x, at.z)
			if hits.is_empty() or not hits[0].is_equal_approx(point):
				hits.append(point)
		if hits.size() >= 2:
			out.append(hits[0])
			out.append(hits[1])
	return out


## Até onde o raio que sai do eixo na direção `dir` encontra o corte (`slice_segments`); -1 se não encontra.
static func ray_reach(segments: PackedVector2Array, dir: Vector2) -> float:
	var best := -1.0
	for i in range(0, segments.size() - 1, 2):
		var a := segments[i]
		var edge := segments[i + 1] - a
		var den := dir.cross(edge)
		if absf(den) < 1e-9:
			continue
		var t := a.cross(edge) / den
		var s := a.cross(dir) / den
		if t >= 0.0 and s >= -1e-6 and s <= 1.0 + 1e-6:
			best = maxf(best, t)
	return best


## Até onde vai o chapéu na altura y e na direção `angle` (rad em x, z): o menor dos cortes e direções vizinhos (nunca por fora da
## malha); -1 se ali não há chapéu.
static func shell_radius(shell: Dictionary, y: float, angle: float) -> float:
	var reach: PackedFloat32Array = shell.reach
	var span: float = float(shell.top) - float(shell.band)
	var at := clampf((y - float(shell.band)) / span, 0.0, 1.0) * SHELL_STEPS if span > 0.0 else 0.0
	var turn := fposmod(angle, TAU) / TAU * SHELL_BINS
	var best := INF
	for b in [floori(turn), ceili(turn)]:
		var under := reach[floori(at) * SHELL_BINS + posmod(b, SHELL_BINS)]
		var over := reach[ceili(at) * SHELL_BINS + posmod(b, SHELL_BINS)]
		if under >= 0.0 and over < 0.0: # o chapéu fecha entre os dois cortes (o bico do capuz fica fora do eixo)
			best = minf(best, under * (1.0 - (at - floorf(at))))
		elif over >= 0.0:
			best = minf(best, over if under < 0.0 else minf(under, over))
	return best if best < INF else -1.0


## #650: um ponto do cabelo (espaço da cabeça) levado para dentro do chapéu: acima da linha em que ele assenta fica sob o topo e dentro
## do contorno na direção dele (onde o chapéu é aberto, só sob o topo); logo abaixo dela (`HAT_TUCK`) fica dentro da borda de baixo
## do chapéu (preso sob ela: sem isso o triângulo entre um anel achatado e um solto cruzava o chapéu em dentes); mais abaixo não muda (o
## volume sai por baixo da aba, como de verdade).
static func fit_under(p: Vector3, shell: Dictionary) -> Vector3:
	if shell.is_empty() or p.y < float(shell.band) - HAT_TUCK:
		return p
	var y := minf(p.y, float(shell.top) - HAT_MARGIN) if p.y > float(shell.band) else p.y
	var flat := Vector2(p.x, p.z)
	var reach := shell_radius(shell, maxf(y, float(shell.band)), atan2(p.z, p.x))
	if reach < 0.0:
		return Vector3(p.x, y, p.z) # ali o chapéu é aberto (a frente do capuz): o cabelo não sobe acima dele
	reach = maxf(reach - HAT_MARGIN, 0.0)
	if flat.length() > reach:
		flat = flat.normalized() * reach
	return Vector3(flat.x, y, flat.y)


## #650 (AD-417): o cabelo `style` sob o chapéu de contorno `shell`: o chapéu achata o que está acima da linha dele (o domo dos cachos
## não atravessa mais o boné). A conta é no espaço da cabeça com o volume cheio (`HAIR_FULL`, a escala do nó com os cachos no máximo):
## com menos volume o nó encolhe tudo para o centro da cabeça e o cabelo segue dentro do chapéu. Uma malha por estilo e chapéu, em
## cache e a mesma para todo volume: quem tem o mesmo corte e o mesmo chapéu divide a malha (o Godot desenha juntos), nada por quadro.
static func hair_under(style: String, hat: String, shell: Dictionary) -> Mesh:
	if shell.is_empty():
		return hair(style)
	return _cached("hair-%s|%s" % [style, hat], func():
		var lists := MeshArrays.indexed(hair(style))
		var vertices := (lists[0] as PackedVector3Array).duplicate()
		for i in vertices.size():
			var p: Vector3 = vertices[i] * HAIR_FULL
			var fitted := fit_under(p, shell)
			if fitted != p:
				vertices[i] = fitted / HAIR_FULL
		var arrays := []
		arrays.resize(Mesh.ARRAY_MAX)
		arrays[Mesh.ARRAY_VERTEX] = vertices
		arrays[Mesh.ARRAY_NORMAL] = lists[1]
		if not (lists[2] as PackedInt32Array).is_empty():
			arrays[Mesh.ARRAY_INDEX] = lists[2]
		return MeshArrays.mesh_from(arrays))


static func _dome(radius: float, top: float, xf: Transform3D) -> ArrayMesh:
	var lower := 0.03 # a linha do cabelo na frente fica acima dos olhos e das sobrancelhas depois da inclinação
	var p: Array = [Vector2(radius * 0.97, lower - 0.035)]
	for k in range(0, 7):
		var t := (PI * 0.5) * float(k) / 6.0 # equador -> topo
		p.append(Vector2(cos(t) * radius, lower + sin(t) * (top - lower)))
	p.append(Vector2(0, top))
	return lathe(p, 12, Vector2(1.0, 1.02), xf)


## Cortina de cabelo atrás da cabeça, descendo até `bottom` (y da cabeça): só o semicírculo de trás.
static func _curtain(bottom: float) -> ArrayMesh:
	var p: Array = [Vector2(0.128, 0.05), Vector2(0.15, -0.02), Vector2(0.152, bottom * 0.5), Vector2(0.146, bottom * 0.85), Vector2(0.125, bottom)]
	return lathe(p, 10, Vector2(1.0, 1.0), Transform3D(Basis(), Vector3(0, 0, -0.012)), Vector2(0.52 * PI, 1.48 * PI))


## Barba cheia (queixo e queixadas), no espaço da cabeça; só o arco da frente, sob a boca.
static func beard(full: bool) -> Mesh:
	return _cached("beard-%s" % full, func():
		var bottom := -0.19 if full else -0.15
		var p: Array = [Vector2(0.118, -0.06), Vector2(0.126, -0.1), Vector2(0.12, bottom * 0.8), Vector2(0.09, bottom), Vector2(0.04, bottom - 0.01)]
		return lathe(p, 10, Vector2(1.0, 1.0), Transform3D(Basis(), Vector3(0, 0, 0.004)), Vector2(-0.62 * PI, 0.62 * PI)))


## Tubo fino que segue uma curva no plano XY (sobrancelha, boca): afina nas pontas.
static func curve_tube(points: Array, radius: float, sides: int = 5) -> ArrayMesh:
	var verts := PackedVector3Array()
	var normals := PackedVector3Array()
	var indices := PackedInt32Array()
	var n := points.size()
	for i in n:
		var p: Vector2 = points[i]
		var t: Vector2 = (points[mini(i + 1, n - 1)] - points[maxi(i - 1, 0)]).normalized()
		var nrm := Vector2(-t.y, t.x)
		var r := radius * (0.55 + 0.45 * sin(PI * float(i) / float(n - 1)))
		for k in sides:
			var a := TAU * float(k) / float(sides)
			verts.append(Vector3(p.x + nrm.x * cos(a) * r, p.y + nrm.y * cos(a) * r, sin(a) * r))
			normals.append(Vector3(nrm.x * cos(a), nrm.y * cos(a), sin(a)).normalized())
	for i in n - 1:
		for k in sides:
			var k2 := (k + 1) % sides
			var a0 := i * sides + k
			var a1 := (i + 1) * sides + k
			var b0 := i * sides + k2
			var b1 := (i + 1) * sides + k2
			indices.append_array([a0, a1, b1, a0, b1, b0])
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = verts
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_INDEX] = indices
	return MeshArrays.mesh_from(arrays)


## Arco de `width` (metade) com `bend` (>0 as pontas sobem: sorriso/sobrancelha caída; <0 desce): a boca e a sobrancelha.
static func arc(width: float, bend: float, radius: float) -> Mesh:
	return _cached("arc-%s-%s-%s" % [width, bend, radius], func():
		var pts: Array = []
		for k in 7:
			var x := lerpf(-width, width, float(k) / 6.0)
			pts.append(Vector2(x, bend * (x / width) * (x / width)))
		return curve_tube(pts, radius))


static func eye_white() -> Mesh:
	return _cached("eye-white", func(): return _ellipsoid(0.024, 0.02, 0.012, 8))


static func iris() -> Mesh:
	return _cached("eye-iris", func(): return _ellipsoid(0.0125, 0.0125, 0.005, 8))


static func pupil() -> Mesh:
	return _cached("eye-pupil", func(): return _ellipsoid(0.0065, 0.0065, 0.003, 6))


static func nose() -> Mesh:
	return _cached("nose", func(): return merged([[_ellipsoid(0.011, 0.02, 0.017, 6), Transform3D(Basis(), Vector3(0, 0.0, 0))],
		[_ellipsoid(0.017, 0.011, 0.012, 6), Transform3D(Basis(), Vector3(0, -0.014, 0.004))]]))


static func ear() -> Mesh:
	return _cached("ear", func(): return _ellipsoid(0.011, 0.026, 0.02, 6))


static func open_mouth(wide: float) -> Mesh:
	return _cached("open-mouth-%s" % wide, func(): return _ellipsoid(wide, wide * 1.3, 0.008, 8))


static func pelvis() -> Mesh:
	return _cached("pelvis", func(): return lathe([Vector2(0, -0.075), Vector2(0.1, -0.065), Vector2(0.14, -0.01), Vector2(0.138, 0.05),
		Vector2(0.1, 0.075), Vector2(0, 0.08)], 10, Vector2(1.0, 0.72)))


## Saia/túnica: tronco de cone aberto embaixo, achatado como o tronco; origem no cós, desce `length` (em -Y).
## #454: `top` = raio no cós (o quadril largo da mulher pede cós mais largo, senão o tronco sobra por cima da saia).
static func skirt(length: float, flare: float, top: float = 0.15) -> Mesh:
	return _cached("skirt-%s-%s-%s" % [length, flare, top], func():
		return lathe([Vector2(top + flare, -length), Vector2(top + flare * 0.5, -length * 0.55), Vector2(top - 0.003, 0.0), Vector2(top - 0.05, 0.01)], 12,
			Vector2(1.0, 0.8)))


static func shoulder() -> Mesh:
	return _cached("shoulder", func(): return _ellipsoid(0.05, 0.048, 0.048, 8))
