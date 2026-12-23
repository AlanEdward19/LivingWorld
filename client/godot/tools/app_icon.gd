extends RefCounted
## #510: o ícone do jogo, do SVG versionado aos arquivos que os presets de exportação usam. Sem ferramenta externa: o
## Godot rasteriza o SVG (Image.load_svg_from_string) e este script monta o .ico (Windows) e o .icns (macOS), que são só
## um índice com PNGs dentro. `bash scripts/make-icon.sh` gera; tests/test_app_icon.gd confere que o gerado bate com o SVG.

const DIR := "res://icon"
const SVG := DIR + "/icon.svg" ## desenho cheio (48 px para cima); também o config/icon do project.godot (janela)
const SVG_SMALL := DIR + "/icon_small.svg" ## o mesmo desenho sem os detalhes finos, para 16 a 32 px
const ICO := DIR + "/icon.ico"
const ICNS := DIR + "/icon.icns"
const SPLASH := "res://icon/splash.png" ## #546: o ícone no meio da janela enquanto o motor parte (application/boot_splash)
const SPLASH_SIDE := 256
const SMALL_MAX := 32 ## até este lado vale o SVG simplificado
## Os tamanhos do ícone padrão do Godot (o export do Windows troca só esses no .exe) e o 24 da janela e da barra de
## tarefas com 150% de escala, que o jogo lê do .ico (config/windows_native_icon).
const ICO_SIZES: Array[int] = [16, 24, 32, 48, 64, 128, 256]
## Tipos do .icns com PNG dentro (macOS 10.7+): lado em pixels de cada um.
const ICNS_TYPES := {
	"icp4": 16, "icp5": 32, "icp6": 64, "ic07": 128, "ic08": 256, "ic09": 512, "ic10": 1024,
	"ic11": 32, "ic12": 64, "ic13": 256, "ic14": 512,
}


## O ícone em `size` x `size` (RGBA8), do SVG certo para o tamanho.
static func render(size: int) -> Image:
	var path := SVG_SMALL if size <= SMALL_MAX else SVG
	var svg := FileAccess.get_file_as_string(path)
	var image := Image.new()
	var err := image.load_svg_from_string(svg, size / 1024.0)
	assert(err == OK, "SVG do ícone ilegível: %s" % path)
	if image.get_width() != size:
		image.resize(size, size, Image.INTERPOLATE_LANCZOS)
	image.convert(Image.FORMAT_RGBA8)
	return image


## .ico com uma entrada PNG por tamanho (Windows Vista+; é o que o próprio Godot gera de um PNG).
static func build_ico(sizes: Array[int] = ICO_SIZES) -> PackedByteArray:
	var pngs: Array[PackedByteArray] = []
	for size in sizes:
		pngs.append(render(size).save_png_to_buffer())
	var out := PackedByteArray()
	_u16le(out, 0)
	_u16le(out, 1) # 1 = ícone
	_u16le(out, sizes.size())
	var offset := 6 + 16 * sizes.size()
	for i in sizes.size():
		out.append(sizes[i] % 256) # 0 = 256
		out.append(sizes[i] % 256)
		out.append(0) # sem paleta
		out.append(0)
		_u16le(out, 1) # planos
		_u16le(out, 32) # bits por pixel
		_u32le(out, pngs[i].size())
		_u32le(out, offset)
		offset += pngs[i].size()
	for png in pngs:
		out.append_array(png)
	return out


## .icns: "icns" + tamanho total, e para cada tipo: código de 4 letras + tamanho (com o cabeçalho de 8 bytes) + PNG.
static func build_icns() -> PackedByteArray:
	var body := PackedByteArray()
	var cache := {}
	for type in ICNS_TYPES:
		var size: int = ICNS_TYPES[type]
		if not cache.has(size):
			cache[size] = render(size).save_png_to_buffer()
		var png: PackedByteArray = cache[size]
		body.append_array(type.to_ascii_buffer())
		_u32be(body, png.size() + 8)
		body.append_array(png)
	var out := "icns".to_ascii_buffer()
	_u32be(out, body.size() + 8)
	out.append_array(body)
	return out


## Lê um .ico: {lado: Image} (lado 256 quando o byte é 0). Vazio se o arquivo não é um .ico de PNGs válido.
static func read_ico(bytes: PackedByteArray) -> Dictionary:
	var images := {}
	if bytes.size() < 6 or bytes.decode_u16(0) != 0 or bytes.decode_u16(2) != 1:
		return images
	for i in bytes.decode_u16(4):
		var at := 6 + 16 * i
		var side := 256 if bytes[at] == 0 else bytes[at]
		var length := bytes.decode_u32(at + 8)
		var offset := bytes.decode_u32(at + 12)
		var image := Image.new()
		if image.load_png_from_buffer(bytes.slice(offset, offset + length)) != OK:
			return {}
		images[side] = image
	return images


## Lê um .icns: {tipo: Image}. Vazio se o cabeçalho ou algum PNG estiver errado.
static func read_icns(bytes: PackedByteArray) -> Dictionary:
	var images := {}
	if bytes.size() < 8 or bytes.slice(0, 4).get_string_from_ascii() != "icns" or _be32(bytes, 4) != bytes.size():
		return images
	var at := 8
	while at + 8 <= bytes.size():
		var type := bytes.slice(at, at + 4).get_string_from_ascii()
		var length := _be32(bytes, at + 4)
		var image := Image.new()
		if length < 8 or image.load_png_from_buffer(bytes.slice(at + 8, at + length)) != OK:
			return {}
		images[type] = image
		at += length
	return images


## Maior diferença de canal (0-255) entre duas imagens do mesmo tamanho; 255 se o tamanho difere.
static func max_channel_diff(a: Image, b: Image) -> int:
	if a.get_size() != b.get_size():
		return 255
	var pa := a.get_data()
	var pb := b.get_data()
	var worst := 0
	for i in pa.size():
		worst = maxi(worst, absi(pa[i] - pb[i]))
	return worst


static func _u16le(out: PackedByteArray, v: int) -> void:
	out.append(v & 0xFF)
	out.append((v >> 8) & 0xFF)


static func _u32le(out: PackedByteArray, v: int) -> void:
	for shift in [0, 8, 16, 24]:
		out.append((v >> shift) & 0xFF)


static func _u32be(out: PackedByteArray, v: int) -> void:
	for shift in [24, 16, 8, 0]:
		out.append((v >> shift) & 0xFF)


static func _be32(bytes: PackedByteArray, at: int) -> int:
	return (bytes[at] << 24) | (bytes[at + 1] << 16) | (bytes[at + 2] << 8) | bytes[at + 3]
