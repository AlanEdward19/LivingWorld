extends RefCounted
## #692 (épico #687, ADR-0075): o bloco `Presentation` do cenário como o cliente o lê: `effects[]` e `forms[]`. Só dado: nenhum id daqui
## existe no código. Lê com tolerância (o motor já valida na borda, #106): campo com tipo errado vira o padrão e entra em `errors` com o
## caminho do campo; efeito sem `id` ou de `kind` desconhecido é recusado; nada disso derruba o jogo. Chave ausente = bloco desligado.

const FormMesh := preload("res://Scenes/power/form_mesh.gd")
const KINDS: Array[String] = ["aura", "beam", "projectile", "burst", "trail", "tether", "transform", "shield", "eyes", "ground", "sky", "portal"]
const WAVES: Array[String] = ["sine", "triangle", "saw", "square", "noise"]
const DEFAULT_COLORS: Array[Color] = [Color("8fd0ff"), Color("3a6bff"), Color("ffffff")]
## Campo numérico -> [padrão, mínimo, máximo aceitos pelo motor (#106), e o teto do desenho quando é menor: acima dele a tela estoura].
## `width` em metros; `scale` multiplica o tamanho; `intensity` o brilho; `noise` 0..1 a turbulência (raios na aura, chicote no feixe);
## `light` a energia da luz lançada na rua (0 = nenhuma); `durationMs` 0 = enquanto o motor disser.
const NUMBERS := {"width": [1.0, 0.01, 200.0, 12.0], "scale": [1.0, 0.01, 200.0, 12.0], "intensity": [1.0, 0.0, 20.0],
	"noise": [0.0, 0.0, 1.0], "light": [0.0, 0.0, 50.0], "durationMs": [0.0, 0.0, 600000.0]}
const SOFT := {"intensity": [1.2, 1.6], "light": [2.0, 4.0]} ## [joelho, teto]: além do joelho o brilho cresce cada vez menos; dado forte não lava a tela de branco
const SOUND := {"baseHz": [220.0, 20.0, 20000.0, 4000.0], "sweep": [0.0, -8.0, 8.0, 4.0], "noise": [0.0, 0.0, 1.0], "gain": [0.5, 0.0, 1.0]}
const CAMERA := {"shake": [0.0, 0.0, 1.0], "fov": [0.0, -40.0, 40.0, 30.0], "hitStopMs": [0.0, 0.0, 500.0, 200.0]}
const FORM_SCALE := [1.0, 0.1, 20.0]
const OUTFITS := 6 ## `Appearance.OutfitCount` do motor
const SHAPES: Array[String] = ["box", "cylinder", "sphere", "capsule", "cone", "blade", "ring", "cape", "horn"]
const DIMS := {"sphere": 1, "cylinder": 2, "capsule": 2} ## medidas do contrato: raio, e raio + altura; as outras formas levam [x, y, z]
const ANCHORS: Array[String] = ["body", "head", "torso", "back", "hips", "leftHand", "rightHand", "leftFoot", "rightFoot"]
const PARTS_MAX := 12 ## peças por forma (cada uma é um desenho)

var effects: Dictionary = {} ## id -> efeito pronto para desenhar
var forms: Dictionary = {} ## id -> forma pronta
var errors: Array[String] = [] ## "effects[3].colors[1]: cor inválida"


func is_empty() -> bool:
	return effects.is_empty() and forms.is_empty()


static func parse(raw: Variant):
	var out = new()
	if raw is Dictionary and raw.get("presentation") is Dictionary:
		raw = raw.presentation
	if not raw is Dictionary:
		return out
	var list: Variant = raw.get("effects", [])
	for i in (list.size() if list is Array else 0):
		out._effect(list[i], "effects[%d]" % i)
	list = raw.get("forms", [])
	for i in (list.size() if list is Array else 0):
		out._form(list[i], "forms[%d]" % i)
	for id in out.forms:
		var aura: String = out.forms[id].aura
		if aura != "" and out.effects.get(aura, {}).get("kind") != "aura":
			out.errors.append("forms.%s.auraId: '%s' não é um efeito de tipo aura" % [id, aura])
			out.forms[id].aura = ""
	return out


func _effect(raw: Variant, path: String) -> void:
	var id := _id(raw, path, effects)
	if id == "":
		return
	var kind := String(raw.get("kind", "")) if raw.get("kind") is String else ""
	if not kind in KINDS:
		errors.append("%s.kind: desconhecido '%s'" % [path, kind])
		return
	var effect := {"id": id, "kind": kind, "colors": _colors(raw.get("colors"), path + ".colors")}
	_numbers(effect, raw, NUMBERS, path)
	for key in SOFT:
		effect[key] = _soft(effect[key], SOFT[key][0], SOFT[key][1])
	var sound: Variant = raw.get("sound")
	effect.sound = {}
	if sound is Dictionary:
		var wave: Variant = sound.get("wave", "sine")
		if not wave is String or not wave in WAVES:
			errors.append("%s.sound.wave: desconhecida '%s'" % [path, wave])
			wave = "sine"
		effect.sound = {"id": String(sound.id) if sound.get("id") is String else id, "wave": wave}
		_numbers(effect.sound, sound, SOUND, path + ".sound")
	elif sound != null:
		errors.append("%s.sound: esperado objeto" % path)
	effect.camera = {}
	var camera: Variant = raw.get("camera")
	if camera != null and not camera is Dictionary:
		errors.append("%s.camera: esperado objeto" % path)
	_numbers(effect.camera, camera if camera is Dictionary else {}, CAMERA, path + ".camera")
	effects[id] = effect


func _form(raw: Variant, path: String) -> void:
	var id := _id(raw, path, forms)
	if id == "":
		return
	var form := {"id": id, "name": String(raw.name) if raw.get("name") is String else id, "tint": _color(raw.get("tint"), path + ".tint"),
		"eyes": _color(raw.get("eyes"), path + ".eyes"), "aura": String(raw.auraId) if raw.get("auraId") is String else ""}
	_numbers(form, raw, {"scale": FORM_SCALE}, path)
	form.hair = _piece(raw.get("hair"), path + ".hair") # cor, ou {color, style, lift, glow}
	if form.hair.style != "" and not form.hair.style in FormMesh.SPIKED + FormMesh.PLAIN:
		errors.append("%s.hair.style: desconhecido '%s'" % [path, form.hair.style])
		form.hair.style = ""
	form.outfit = _outfit(raw.get("outfit"), path + ".outfit")
	var glow: Variant = raw.get("glow") # número (acende a cor da forma), cor, ou {color, strength}
	form.glow = {"color": null, "strength": 0.0}
	if glow is float or glow is int:
		form.glow = {"color": null, "strength": clampf(float(glow), 0.0, 4.0)}
	elif glow is Dictionary:
		form.glow = {"color": _color(glow.get("color"), path + ".glow.color"), "strength": _number(glow, "strength", [1.0, 0.0, 4.0], path + ".glow")}
	elif glow != null:
		form.glow = {"color": _color(glow, path + ".glow"), "strength": 1.0}
	if raw.get("hair") is String and form.glow.strength > 0.0 and form.hair.color != null: # só a cor, numa forma que brilha: o cabelo se ergue e acende
		form.hair.lift = 0.5
		form.hair.glow = 0.7
	form.parts = []
	var list: Variant = raw.get("parts", [])
	if list != null and not list is Array:
		errors.append("%s.parts: esperado lista" % path)
	for i in (mini(list.size(), PARTS_MAX) if list is Array else 0):
		var part := _part(list[i], "%s.parts[%d]" % [path, i])
		if not part.is_empty():
			form.parts.append(part)
	if list is Array and list.size() > PARTS_MAX:
		errors.append("%s.parts: no máximo %d" % [path, PARTS_MAX])
	forms[id] = form


func _id(raw: Variant, path: String, into: Dictionary) -> String:
	if not raw is Dictionary:
		errors.append("%s: esperado objeto" % path)
		return ""
	var id: Variant = raw.get("id")
	if not id is String or id == "":
		errors.append("%s.id: ausente" % path)
		return ""
	if into.has(id):
		errors.append("%s.id: repetido '%s'" % [path, id])
		return ""
	return id


func _piece(raw: Variant, path: String) -> Dictionary:
	var out := {"color": null, "style": "", "lift": 0.0, "glow": 0.0}
	if raw is Dictionary:
		out.color = _color(raw.get("color"), path + ".color")
		out.style = String(raw.style) if raw.get("style") is String else ""
		out.lift = _number(raw, "lift", [0.0, 0.0, 1.0], path)
		out.glow = _number(raw, "glow", [0.0, 0.0, 4.0], path)
	elif raw != null:
		out.color = _color(raw, path)
	return out


func _outfit(raw: Variant, path: String) -> Dictionary:
	var out := {"style": -1, "primary": null, "secondary": null}
	if raw is Dictionary:
		if raw.get("style") != null:
			out.style = int(_number(raw, "style", [-1.0, 0.0, OUTFITS - 1.0], path))
		out.primary = _color(raw.get("primary"), path + ".primary")
		out.secondary = _color(raw.get("secondary"), path + ".secondary")
	elif raw != null:
		errors.append("%s: esperado objeto" % path)
	return out


func _part(raw: Variant, path: String) -> Dictionary:
	if not raw is Dictionary:
		errors.append("%s: esperado objeto" % path)
		return {}
	var shape: Variant = raw.get("shape", "box")
	if not shape in SHAPES:
		errors.append("%s.shape: desconhecida '%s'" % [path, shape])
		return {}
	var anchor: Variant = raw.get("anchor", "body")
	if not anchor in ANCHORS:
		errors.append("%s.anchor: desconhecida '%s'" % [path, anchor])
		return {}
	var color: Variant = _color(raw.get("color"), path + ".color")
	var symmetry: Variant = raw.get("symmetry", "none")
	if not symmetry in ["none", "x", "z", "xz"]:
		errors.append("%s.symmetry: desconhecida '%s'" % [path, symmetry])
		symmetry = "none"
	return {"shape": shape, "anchor": anchor, "color": color, "size": _size(raw.get("size"), shape, path + ".size"),
		"at": _vector(raw.get("offset"), Vector3.ZERO, path + ".offset", -2.0, 2.0), "rot": _vector(raw.get("rot"), Vector3.ZERO, path + ".rot", -360.0, 360.0),
		"glow": _number(raw, "glow", [0.0, 0.0, 4.0], path), "symmetry": symmetry}


## `size` como nas peças de `Objects[].shape`: esfera [raio], cilindro e cápsula [raio, altura], as outras [x, y, z]; três medidas valem em todas.
func _size(raw: Variant, shape: String, path: String) -> Vector3:
	var dims: int = DIMS.get(shape, 3)
	if raw is Array and raw.size() == dims and dims < 3 and raw.all(func(v): return v is float or v is int):
		var wide: float = float(raw[0]) * 2.0
		return Vector3(wide, wide if dims == 1 else float(raw[1]), wide).clamp(Vector3.ONE * 0.005, Vector3.ONE * 2.0)
	return _vector(raw, Vector3.ONE * 0.1, path, 0.005, 2.0)


func _numbers(into: Dictionary, raw: Dictionary, table: Dictionary, path: String) -> void:
	for key in table:
		into[key] = _number(raw, key, table[key], path)


static func _soft(value: float, knee: float, top: float) -> float:
	return value if value <= knee else knee + (top - knee) * (1.0 - exp((knee - value) / (top - knee)))


func _number(raw: Dictionary, key: String, bounds: Array, path: String) -> float:
	var value: Variant = raw.get(key)
	if value == null:
		return bounds[0]
	if not (value is float or value is int):
		errors.append("%s.%s: esperado número" % [path, key])
		return bounds[0]
	if float(value) < bounds[1] or float(value) > bounds[2]:
		errors.append("%s.%s: fora de %s a %s" % [path, key, bounds[1], bounds[2]])
	var top: float = bounds[3] if bounds.size() > 3 else bounds[2]
	return clampf(float(value), maxf(bounds[1], -top), top)


func _vector(raw: Variant, fallback: Vector3, path: String, low: float, high: float) -> Vector3:
	if raw == null:
		return fallback
	if raw is Array and raw.size() == 3 and raw.all(func(v): return v is float or v is int):
		return Vector3(raw[0], raw[1], raw[2]).clamp(Vector3.ONE * low, Vector3.ONE * high)
	errors.append("%s: esperado [x, y, z]" % path)
	return fallback


func _color(raw: Variant, path: String) -> Variant:
	if raw == null:
		return null
	if raw is String and Color.html_is_valid(raw):
		return Color.html(raw)
	errors.append("%s: cor inválida '%s'" % [path, raw])
	return null


## Sempre três cores: principal, borda e detalhe (raios, fagulhas, núcleo). Faltando, saem da principal.
func _colors(raw: Variant, path: String) -> Array[Color]:
	var out: Array[Color] = []
	if raw != null and not raw is Array:
		errors.append("%s: esperado lista" % path)
	for i in (mini(raw.size(), 3) if raw is Array else 0):
		var color: Variant = _color(raw[i], "%s[%d]" % [path, i])
		if color != null:
			out.append(color)
	if out.is_empty():
		return DEFAULT_COLORS.duplicate()
	if out.size() == 1:
		out.append(Color.from_hsv(fposmod(out[0].h + 0.03, 1.0), minf(1.0, out[0].s * 1.25), out[0].v * 0.75))
	if out.size() == 2:
		out.append(out[0].lerp(Color.WHITE, 0.6))
	return out
