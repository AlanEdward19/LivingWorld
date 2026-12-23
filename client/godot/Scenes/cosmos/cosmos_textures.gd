extends RefCounted
## #689: as texturas do cosmos, com teto declarado. Ruído 3D (um só, de todos os shaders), céu assado uma vez e, por planeta, duas
## imagens tiradas da grade do servidor. Tudo é montado fora do quadro (WorkerThreadPool) e solto quando a visão fecha.

const NOISE_SIDE := 64
const MAX_SURFACE := Vector2i(1024, 512) ## grade maior é reduzida na leitura
const MAX_PLANETS := 2 ## superfícies vivas ao mesmo tempo: a da casa e a do corpo visitado
const SKY_SIZE := Vector2i(2048, 1024)
const DISK_SIZE := Vector2i(1024, 1024) ## a galáxia vista de cima
const SOFT_SIZE := Vector2i(192, 192) ## a mesma, borrada
const CLOUD_SIDE := 1824 ## as nebulosas, 16 numa textura
const MAP_SIDE := 512
## Teto de memória de vídeo de todas as texturas (bytes): planetas (RGBA8 + RGBA meia precisão, com mipmaps), tempo, céu, galáxia, nebulosas, ruído e mapa.
const CEILING := 48 * 1024 * 1024


## Bytes no pior caso: o teste confere que cabe em CEILING.
static func worst_case_bytes() -> int:
	var texels := MAX_SURFACE.x * MAX_SURFACE.y
	var planet := int((texels * 4 + texels * 8) * 4.0 / 3.0)
	return MAX_PLANETS * (planet + 128 * 64 * 8) + SKY_SIZE.x * SKY_SIZE.y * 4 + DISK_SIZE.x * DISK_SIZE.y * 4 + SOFT_SIZE.x * SOFT_SIZE.y * 4 + CLOUD_SIDE * CLOUD_SIDE * 4 + NOISE_SIDE * NOISE_SIDE * NOISE_SIDE * 8 \
		+ int(MAP_SIDE * MAP_SIDE * 4 * 4.0 / 3.0)


## Bytes de verdade de uma imagem com os mipmaps.
static func bytes_of(texture: Texture2D) -> int:
	return texture.get_image().get_data().size() if texture != null and texture.get_image() != null else 0


## Fatias do ruído: R = valor, GBA = gradiente (diferença central, periódico). Sempre o mesmo. Em meia precisão: o gradiente entorta a nuvem, e
## com 8 bits ela andava em degraus de 9 km, que de perto eram retângulos.
static func noise_slices() -> Array[Image]:
	var noise := FastNoiseLite.new()
	noise.seed = 689
	noise.noise_type = FastNoiseLite.TYPE_SIMPLEX_SMOOTH
	noise.fractal_type = FastNoiseLite.FRACTAL_NONE
	noise.frequency = 1.0 / 8.0
	var n := NOISE_SIDE
	var raw := PackedByteArray()
	for image in noise.get_seamless_image_3d(n, n, n, false, 0.5):
		raw.append_array(image.get_data())
	var out: Array[Image] = []
	var plane := n * n
	for z in n:
		var bytes := PackedByteArray()
		bytes.resize(plane * 4)
		var zp := ((z + 1) % n) * plane
		var zm := ((z + n - 1) % n) * plane
		var at := 0
		for y in n:
			var row := z * plane + y * n
			var yp := z * plane + ((y + 1) % n) * n
			var ym := z * plane + ((y + n - 1) % n) * n
			for x in n:
				bytes[at] = raw[row + x]
				bytes[at + 1] = clampi(128 + int((raw[row + (x + 1) % n] - raw[row + (x + n - 1) % n]) * 1.33), 0, 255)
				bytes[at + 2] = clampi(128 + int((raw[yp + x] - raw[ym + x]) * 1.33), 0, 255)
				bytes[at + 3] = clampi(128 + int((raw[zp + y * n + x] - raw[zm + y * n + x]) * 1.33), 0, 255)
				at += 4
		var im := Image.create_from_data(n, n, false, Image.FORMAT_RGBA8, bytes)
		im.convert(Image.FORMAT_RGBAH)
		out.append(im)
	return out


static func noise_texture(slices: Array[Image]) -> ImageTexture3D:
	var texture := ImageTexture3D.new()
	texture.create(Image.FORMAT_RGBAH, NOISE_SIDE, NOISE_SIDE, NOISE_SIDE, false, slices)
	return texture


## Cor (linear) do chão pela temperatura média (°C) e a chuva (0..1): diagrama de Whittaker em poucos nós, misturados sem borda.
static func climate_color(temp: float, rain: float) -> Color:
	var hot := smoothstep(14.0, 25.0, temp)
	var mild := smoothstep(-2.0, 9.0, temp)
	var dry := Color(0.41, 0.285, 0.155).lerp(Color(0.30, 0.26, 0.17), 1.0 - hot)
	var grass := Color(0.185, 0.185, 0.065).lerp(Color(0.095, 0.145, 0.040), 1.0 - hot)
	var forest := Color(0.022, 0.066, 0.014).lerp(Color(0.030, 0.072, 0.022), 1.0 - hot)
	var warm := dry.lerp(grass, smoothstep(0.10, 0.34, rain)).lerp(forest, smoothstep(0.34, 0.66, rain))
	var cold := Color(0.150, 0.140, 0.100).lerp(Color(0.040, 0.062, 0.034), smoothstep(0.12, 0.42, rain))
	return cold.lerp(warm, mild)


## Imagens do planeta a partir da grade {w, h, height (km), temp (°C), rain (0..1), water (0..1), colors?}: {land, relief}.
## `relief`: altura sobre o mar com o sinal da água do motor, temperatura e a inclinação já pronta (o shader não lê vizinho).
static func surface_images(grid: Dictionary) -> Dictionary:
	var w: int = grid.w
	var h: int = grid.h
	var step := maxi(1, maxi(ceili(float(w) / MAX_SURFACE.x), ceili(float(h) / MAX_SURFACE.y)))
	var ow := w / step
	var oh := h / step
	var height: PackedFloat32Array = grid.height
	var temp: PackedFloat32Array = grid.temp
	var rain: PackedFloat32Array = grid.rain
	var water: PackedFloat32Array = grid.water
	var colors: PackedColorArray = grid.get("colors", PackedColorArray())
	var land := PackedByteArray()
	land.resize(ow * oh * 4)
	var relief := PackedFloat32Array()
	relief.resize(ow * oh * 4)
	var level := PackedFloat32Array()
	level.resize(ow * oh)
	for y in oh:
		for x in ow:
			var i := y * step * w + x * step
			var up := height[i]
			level[y * ow + x] = minf(up, -0.15) if water[i] > 0.5 else maxf(up, 0.12)
	for y in oh:
		var lat := (0.5 - (y + 0.5) / oh) * PI
		var stretch := 1.0 / maxf(cos(lat), 0.12)
		var ym := maxi(y - 1, 0) * ow
		var yp := mini(y + 1, oh - 1) * ow
		for x in ow:
			var i := y * step * w + x * step
			var o := (y * ow + x) * 4
			var c := climate_color(temp[i], rain[i]) if colors.is_empty() else colors[i]
			land[o] = int(sqrt(clampf(c.r, 0.0, 1.0)) * 255.0)
			land[o + 1] = int(sqrt(clampf(c.g, 0.0, 1.0)) * 255.0)
			land[o + 2] = int(sqrt(clampf(c.b, 0.0, 1.0)) * 255.0)
			land[o + 3] = int(clampf(rain[i], 0.0, 1.0) * 255.0)
			var row := y * ow
			var de := (level[row + (x + 1) % ow] - level[row + (x + ow - 1) % ow]) * stretch
			var dn := level[ym + x] - level[yp + x]
			relief[o] = level[row + x]
			relief[o + 1] = temp[i]
			relief[o + 2] = clampf(de * 0.10 * ow / 256.0, -1.2, 1.2)
			relief[o + 3] = clampf(dn * 0.10 * ow / 256.0, -1.2, 1.2)
	var land_image := Image.create_from_data(ow, oh, false, Image.FORMAT_RGBA8, land)
	land_image.generate_mipmaps()
	var relief_image := Image.create_from_data(ow, oh, false, Image.FORMAT_RGBAF, relief.to_byte_array())
	relief_image.convert(Image.FORMAT_RGBAH)
	relief_image.generate_mipmaps()
	return {"land": land_image, "relief": relief_image, "size": Vector2i(ow, oh)}


## Nuvem e vento do servidor: {w, h, cloud (0..1), east, north (m/s)} numa imagem pequena. Meia precisão: o vento empurra o ruído fino das
## nuvens, e em 8 bits cada degrau dele aparecia como um bloco no céu.
static func weather_image(grid: Dictionary) -> Image:
	var count: int = int(grid.w) * int(grid.h)
	var values := PackedFloat32Array()
	values.resize(count * 4)
	for i in count:
		values[i * 4] = clampf(grid.cloud[i], 0.0, 1.0)
		values[i * 4 + 1] = clampf(0.5 + grid.east[i] / 80.0, 0.0, 1.0)
		values[i * 4 + 2] = clampf(0.5 + grid.north[i] / 80.0, 0.0, 1.0)
		values[i * 4 + 3] = 1.0
	var image := Image.create_from_data(grid.w, grid.h, false, Image.FORMAT_RGBAF, values.to_byte_array())
	image.convert(Image.FORMAT_RGBAH)
	return image
