extends RefCounted
## #1361: a aparência de quem corre muito, só dado: cores, forma do rastro, descargas, o que dura, a luz e os degraus (m/s). Lida com tolerância, como o resto do bloco
## `Presentation`: campo errado vira o padrão e entra em `errors`. Nada aqui conhece um poder, e nenhum nome daqui existe no código.

const FORMS: Array[String] = ["arc", "veil", "shard"] ## quebrado como descarga; véu que ondula; cacos que caem
## campo -> [padrão, mínimo, máximo]
const NUMBERS := {"width": [0.05, 0.01, 0.4], "jag": [0.5, 0.0, 1.0], "discharge": [0.5, 0.0, 1.0], "lastsS": [0.7, 0.1, 2.0], "light": [1.5, 0.0, 6.0],
	"intensity": [1.0, 0.0, 2.0], "bands": [5.0, 1.0, 8.0]}
const COLORS: Array[Color] = [Color("cfe0f2"), Color("8fa6c4"), Color("ffffff")] ## sem dado: só o ar deslocado, sem cor de poder
const STEPS: Array[float] = [9.0, 15.0, 22.0, 343.0] ## vento, imagens, descarga, estouro do som

const Levels := preload("res://Scenes/render/visual_levels.gd")

## O único lugar que decide entre a corrida completa (o borrão da borda da tela e a segunda luz do rastro) e a leve, a de fábrica: a opção "Borrão de velocidade".
static var full: bool:
	get:
		return Levels.of("blur") > 1


var form := "veil"
var colors: Array[Color] = COLORS.duplicate()
var steps: Array[float] = STEPS.duplicate()
var width := 0.05
var jag := 0.5
var discharge := 0.0
var lasts := 0.7
var light := 0.0
var intensity := 0.6
var bands := 4
var errors: Array[String] = []


static func parse(raw: Variant) -> RefCounted:
	var out = load("res://Scenes/speed/speed_look.gd").new()
	if not raw is Dictionary or raw.is_empty():
		return out
	if raw.get("form") in FORMS:
		out.form = raw.form
	elif raw.get("form") != null:
		out.errors.append("form: use %s" % "|".join(FORMS))
	var values := {}
	for key in NUMBERS:
		var limits: Array = NUMBERS[key]
		var value: Variant = raw.get(key, limits[0])
		if not (value is float or value is int):
			out.errors.append("%s: esperado número" % key)
			value = limits[0]
		elif value < limits[1] or value > limits[2]:
			out.errors.append("%s: fora de %s a %s" % [key, limits[1], limits[2]])
		values[key] = clampf(float(value), limits[1], limits[2])
	out.width = values.width
	out.jag = values.jag
	out.discharge = values.discharge
	out.lasts = values.lastsS
	out.light = values.light
	out.intensity = values.intensity
	out.bands = int(values.bands)
	var list: Variant = raw.get("colors", [])
	for i in (mini(list.size(), 3) if list is Array else 0):
		if list[i] is String and Color.html_is_valid(list[i]):
			out.colors[i] = Color.html(list[i])
		else:
			out.errors.append("colors[%d]: cor inválida" % i)
	list = raw.get("steps")
	if list != null:
		if list is Array and list.size() == 4 and list.all(func(v): return v is float or v is int) and range(1, 4).all(func(i): return list[i] > list[i - 1]) and list[0] > 0:
			for i in 4:
				out.steps[i] = float(list[i])
		else:
			out.errors.append("steps: quatro velocidades crescentes")
	return out


## 0..4, contínuo: 1 o vento, 2 as imagens, 3 a descarga cheia, 4 o estouro do som.
func step_at(mps: float) -> float:
	if mps < steps[0]:
		return clampf((mps / steps[0] - 0.7) / 0.3, 0.0, 1.0)
	for i in 3:
		if mps < steps[i + 1]:
			return i + 1.0 + (mps - steps[i]) / (steps[i + 1] - steps[i])
	return 4.0
