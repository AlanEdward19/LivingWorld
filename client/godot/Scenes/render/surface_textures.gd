extends RefCounted
## #306: texturas procedurais pequenas (cinza claro, multiplicam a cor do catálogo): veio da madeira, trama do tecido, tábuas e azulejo do piso,
## reboco da parede. Geradas uma vez por código (sem assets externos), periódicas (emendam sem costura) e com mipmaps; o material as usa em
## projeção triplanar, então nenhuma malha precisa de UV. A semente é fixa: a mesma casa tem sempre o mesmo veio. Só apresentação.

const SIZE := {"wood": 128, "fabric": 64, "planks": 128, "tiles": 128, "plaster": 64} ## pequenas: a geração roda uma vez, no quadro em que a 1ª peça aparece (~10 ms no total)
const SEED := 306

const Levels := preload("res://Scenes/render/visual_levels.gd")
const BUMP := {"wood": 2.2, "fabric": 3.0, "planks": 1.9, "tiles": 3.0, "plaster": 2.5} ## #1320: o quanto o desenho vira relevo

static var _cache: Dictionary = {}
static var _bumps: Dictionary = {} ## #1320: tipo -> normal feita do próprio desenho
static var _dressed: Array = [] ## [WeakRef do material, tipo]: quem liga e desliga o relevo nas Opções
static var _watching := false
static var built := 0 ## quantas texturas foram geradas (o teste confere o cache)


## A textura do tipo pedido (`wood`, `fabric`, `planks`, `tiles`, `plaster`); null para tipo desconhecido.
static func texture(kind: String) -> Texture2D:
	if _cache.has(kind):
		return _cache[kind]
	if not SIZE.has(kind):
		return null
	var image := image_of(kind)
	image.generate_mipmaps()
	var tex := ImageTexture.create_from_image(image)
	_cache[kind] = tex
	built += 1
	return tex


## A imagem (L8) do tipo: valores perto de 1 (a cor do catálogo quase não escurece; a média fica ~0,9).
static func image_of(kind: String) -> Image:
	var n: int = SIZE[kind]
	var noise := FastNoiseLite.new()
	noise.seed = SEED + kind.hash() % 1000
	noise.frequency = 0.05
	var image: Image = noise.get_seamless_image(n, n, false, false, 0.1, true)
	image.convert(Image.FORMAT_L8)
	var base := image.get_data() # bytes direto (get_pixel por pixel custava ~10× mais)
	var rng := RandomNumberGenerator.new()
	rng.seed = SEED + kind.length()
	var data := PackedByteArray()
	data.resize(n * n)
	match kind:
		"wood": _wood(data, base, n)
		"fabric": _fabric(data, base, n)
		"planks": _planks(data, base, n, rng)
		"tiles": _tiles(data, base, n, rng)
		_: _plaster(data, base, n)
	return Image.create_from_data(n, n, false, Image.FORMAT_L8, data)


## Os geradores escrevem byte a byte, sem chamada por pixel (GDScript): as cinco juntas ficam em poucos ms.
static func _byte(value: float) -> int:
	return int(clampf(value, 0.0, 1.0) * 255.0)


## Veio: anéis ao longo de y deslocados pelo ruído (número inteiro de anéis: emenda), com fibras finas.
static func _wood(data: PackedByteArray, base: PackedByteArray, n: int) -> void:
	var inv := 1.0 / 255.0
	for y in n:
		var row := y * n
		var along := float(y) / n * 9.0
		for x in n:
			var ring := fposmod(along + base[row + x] * inv * 2.2, 1.0)
			var t := absf(ring - 0.5) * 2.0
			var v := 0.96 - t * t * t * 0.16 - base[row + (x * 7) % n] * inv * 0.04
			data[row + x] = int(clampf(v, 0.0, 1.0) * 255.0)


## Trama: fios alternados de um pixel, leve variação do ruído.
static func _fabric(data: PackedByteArray, base: PackedByteArray, n: int) -> void:
	for y in n:
		var row := y * n
		for x in n:
			var v := 0.93 + (0.04 if (x + y) % 2 == 0 else 0.0) + (base[row + x] / 255.0 - 0.5) * 0.06
			data[row + x] = int(clampf(v, 0.0, 1.0) * 255.0)


## Tábuas do piso: 8 fileiras por célula, emendas desencontradas por fileira, tom de cada tábua e o veio dentro dela.
static func _planks(data: PackedByteArray, base: PackedByteArray, n: int, rng: RandomNumberGenerator) -> void:
	var rows := 8
	var row_h := n / rows
	var offsets := PackedInt32Array()
	var tones := PackedFloat32Array()
	for r in rows:
		offsets.append(rng.randi_range(0, n - 1))
		tones.append(rng.randf_range(-0.07, 0.05))
		tones.append(rng.randf_range(-0.07, 0.05))
	var half_n := n / 2
	for y in n:
		var r := y / row_h
		var top := y % row_h == 0
		var row := y * n
		var shift := offsets[r]
		var phase := float(r) * 0.37
		for x in n:
			var along := (x + shift) % n
			var ring := fposmod(float(along) / n * 3.0 + base[row + x] / 255.0 * 1.4 + phase, 1.0)
			var t := absf(ring - 0.5) * 2.0
			t *= t
			var v := 0.93 + tones[r * 2 + (0 if along < half_n else 1)] - t * t * 0.10
			if top or along == 0 or along == half_n:
				v -= 0.28
			data[row + x] = int(clampf(v, 0.0, 1.0) * 255.0)


## Azulejo: 4×4 peças por célula, rejunte de 2 pixels mais escuro, tom levemente diferente por peça.
static func _tiles(data: PackedByteArray, base: PackedByteArray, n: int, rng: RandomNumberGenerator) -> void:
	var count := 4
	var size := n / count
	var tones := PackedFloat32Array()
	for i in count * count:
		tones.append(rng.randf_range(-0.035, 0.03))
	var grout := _byte(0.70)
	for y in n:
		var row := y * n
		var gy := y % size
		var tile_row := (y / size) * count
		for x in n:
			if gy < 2 or x % size < 2:
				data[row + x] = grout
			else:
				data[row + x] = int(clampf(0.97 + tones[tile_row + x / size] + (base[row + x] / 255.0 - 0.5) * 0.03, 0.0, 1.0) * 255.0)


## Reboco: ruído baixo e suave.
static func _plaster(data: PackedByteArray, base: PackedByteArray, n: int) -> void:
	for i in n * n:
		data[i] = int(clampf(0.91 + (base[i] / 255.0 - 0.5) * 0.10, 0.0, 1.0) * 255.0)


## O material com a textura em projeção triplanar: `scale` = repetições por unidade do espaço (metros nos móveis, células no piso); `world` usa a
## posição no mundo (o piso emenda de uma célula para a outra).
static func apply(material: StandardMaterial3D, kind: String, scale: float, world: bool = false) -> void:
	var tex := texture(kind)
	if tex == null:
		return
	material.albedo_texture = tex
	material.uv1_triplanar = true
	material.uv1_world_triplanar = world
	material.uv1_scale = Vector3(scale, scale, scale)
	material.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS_ANISOTROPIC
	_dressed = _dressed.filter(func(pair: Array) -> bool: return pair[0].get_ref() != null) if _dressed.size() % 64 == 63 else _dressed
	_dressed.append([weakref(material), kind])
	if not _watching:
		_watching = true
		Levels.watch(_refresh)
	_relief(material, kind)


## #1320: a normal do tipo, do mesmo desenho claro e escuro da textura (feita pelo motor gráfico, ~1 ms, uma vez).
static func bump(kind: String) -> Texture2D:
	if not _bumps.has(kind):
		var image := image_of(kind)
		image.convert(Image.FORMAT_RGBA8)
		image.bump_map_to_normal_map(BUMP[kind])
		image.generate_mipmaps(true)
		_bumps[kind] = ImageTexture.create_from_image(image)
	return _bumps[kind]


static func _relief(material: StandardMaterial3D, kind: String) -> void:
	material.normal_enabled = Levels.on("surface")
	material.normal_texture = bump(kind) if material.normal_enabled else null
	material.normal_scale = 0.8


static func _refresh(key: String) -> void:
	if key == "surface":
		for pair in _dressed:
			if pair[0].get_ref() != null:
				_relief(pair[0].get_ref(), pair[1])
