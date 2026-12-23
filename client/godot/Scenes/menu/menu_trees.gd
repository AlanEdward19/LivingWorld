extends RefCounted
## #575: as copas do fundo do título. De cima, no jogo, a copa é um cone barato; aqui a câmera fica rente ao chão, com a mata contra o céu do
## entardecer, e o contorno é o que se vê: a conífera tem andares de galho e a folhosa é um maço de folhagem. Mesmo tamanho, lugar e cor da
## árvore do jogo (`scenery.gd`: a malha cabe na do cone); duas malhas, guardadas uma vez.

const Scenery := preload("res://Scenes/scenery.gd")
const R := Scenery.CROWN_RADIUS
const H := Scenery.CROWN_HEIGHT
const TIERS := 5
const SIDES := 9
const PUFFS := [[Vector3(0, -0.08, 0), 0.74], [Vector3(0.42, -0.2, 0.16), 0.5], [Vector3(-0.38, -0.12, 0.26), 0.52], [Vector3(0.1, 0.34, 0.04), 0.52], [Vector3(0.02, -0.2, -0.44), 0.5]]

static var _made: Dictionary = {}


static func conifer() -> ArrayMesh:
	if not _made.has("conifer"):
		var tool := SurfaceTool.new()
		tool.begin(Mesh.PRIMITIVE_TRIANGLES)
		for tier in TIERS:
			var k := float(tier) / TIERS
			var low := -H * 0.5 + H * 0.82 * k
			var top := low + H * 0.36
			var wide := R * (1.0 - k * 0.8)
			for i in SIDES:
				var rim: Array[Vector3] = []
				for j in 2:
					var n := (i + j) % SIDES
					var a := TAU * (n + 0.5 * (tier % 2)) / SIDES
					var out := wide * (1.0 if n % 2 == 0 else 0.76) # galho sim, galho não: a borda serrilhada
					rim.append(Vector3(cos(a) * out, low - (0.03 if n % 2 == 0 else 0.0) * H, sin(a) * out))
				_face(tool, Vector3(0, minf(top, H * 0.5), 0), rim[1], rim[0], 0.62 + 0.38 * k, 1.0)
				_face(tool, Vector3(0, low + H * 0.06, 0), rim[0], rim[1], 0.42, 0.42) # por baixo do galho, escuro
		_made.conifer = tool.commit()
	return _made.conifer


## `far`: a de longe, com menos faces no mesmo contorno (a névoa come o detalhe): quase toda a mata do quadro.
static func broadleaf(far := false) -> ArrayMesh:
	var key_name := "broadleaf_far" if far else "broadleaf"
	if not _made.has(key_name):
		var tool := SurfaceTool.new()
		tool.begin(Mesh.PRIMITIVE_TRIANGLES)
		var ball := SphereMesh.new()
		ball.radial_segments = 6 if far else 8
		ball.rings = 3 if far else 4
		var arrays := ball.get_mesh_arrays()
		var points: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
		var index: PackedInt32Array = arrays[Mesh.ARRAY_INDEX]
		for p in PUFFS.size() - (1 if far else 0):
			var at: Vector3 = PUFFS[p][0]
			var size: float = PUFFS[p][1]
			var made: Array[Vector3] = []
			for v in points:
				var key := Vector2i(roundi(v.x * 90), roundi(v.z * 90) + roundi(v.y * 90) * 7)
				var rough := 1.7 + Scenery.cell_hash(key, p) * 0.55 # a esfera do motor tem raio 0,5: irregular, senão vira balão
				if far and absf(v.y) > 0.45: # com poucas faces o polo vira ponta: abaixa o topo
					rough *= 0.88
				var q := at + v * rough * size
				made.append(Vector3(q.x * R, q.y * H * 0.55, q.z * R))
			for t in range(0, index.size(), 3):
				var a := made[index[t]]
				var b := made[index[t + 1]]
				var c := made[index[t + 2]]
				if (b - a).cross(c - a).length() > 0.000001:
					var shade := clampf(0.72 + (a.y + b.y + c.y) / 3.0 / H * 0.75, 0.4, 1.0)
					_face(tool, a, b, c, shade, shade)
		_made[key_name] = tool.commit()
	return _made[key_name]


## Um triângulo de face chata; a cor do vértice é sombra própria (a da árvore vem da instância).
static func _face(tool: SurfaceTool, a: Vector3, b: Vector3, c: Vector3, base_shade: float, tip_shade: float) -> void:
	var normal := (c - a).cross(b - a).normalized()
	for v: Array in [[a, tip_shade], [b, base_shade], [c, base_shade]]:
		tool.set_normal(normal)
		tool.set_color(Color(v[1], v[1], v[1]))
		tool.add_vertex(v[0])


## A espécie da célula tem agulha? (a mesma conta da altura da árvore)
static func is_conifer(cell: Vector2i) -> bool:
	return bool(Scenery.tree_species(Scenery.cell_hash(cell, 7)).get("conifer", false))
