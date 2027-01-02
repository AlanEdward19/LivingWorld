extends RefCounted
## #1188: do que o jogo já sabe de cada pessoa (`spec` do observável, genes `look`, roupa) para o `data` do PersonForm. O que o motor ainda não
## manda (#1321: rosto, músculo e gordura por região, feridas, membros, proporção de raça) entra por `look.person`, que vence; sem ele, o rosto
## e o porte saem do id da pessoa, sempre os mesmos, como o corte de cabelo e a roupa já saíam (`Look.style_of`).

const Look := preload("res://Scenes/npc_look.gd")
const Garb := preload("res://Scenes/people/mage_garb.gd")
const CUTS_F := {"long": ["long", "wavy", "curls"], "ponytail": ["tail", "tail", "braid"], "bun": ["bun", "bun", "bun"], "bob": ["bob", "bob", "curls"]}
const CUTS_M := {"short": ["short", "messy", "curly"], "buzz": ["crop", "crop", "tuft"], "curly": ["messy", "curly", "afro"], "fringe": ["ring", "ring", "ring"]}
const FACE := ["jaw", "chin", "chin_wide", "chin_long", "cheek", "long", "wide", "middle", "nose_long", "nose_wide", "nose_out", "nose_hump", "nose_up", "nose_tip", "nose_low", "eye_big", "eye_apart", "eye_tilt",
	"eye_open", "eye_deep", "lid", "lips", "mouth", "brow", "brow_high", "brow_tilt", "forehead", "ear", "skull", "crooked"]
## A média do rosto, em níveis de 0 a 1 somados ao traço de cada um: a de todos (nariz de aresta macia, pálpebra leve) e a da mulher adulta
## (queixo e mandíbula estreitos, arco da sobrancelha e nariz pequenos, olhos e lábios cheios). `softness` diz quanto da segunda cada um tem.
const MEAN := {"nose_low": 0.04, "nose_hump": -0.04, "lid": -0.10, "eye_big": 0.08, "eye_open": 0.06, "chin_long": -0.08}
const SOFT := {"jaw": -0.12, "chin": -0.26, "chin_wide": -0.06, "chin_long": -0.20, "cheek": -0.16, "brow": -0.24, "nose_long": 0.14, "nose_out": -0.04, "nose_wide": -0.12, "nose_hump": 0.05, "middle": -0.06,
	"lips": 0.18, "eye_big": 0.22, "eye_deep": -0.10, "eye_tilt": 0.05, "long": -0.10}
const REST := ["rest_smile", "rest_brow", "rest_lid", "rest_frown"]
const HATS := {"straw": "straw", "cap": "felt", "cloth": "coif", "hood": "hood"}


## Um nível de 0 a 1 em torno do comum, do id (a soma de dois puxa para o meio: os extremos são raros).
static func level(id: int, salt: int, spread := 1.0) -> float:
	var a := float(Look.pick(id, salt) % 1000) / 999.0
	var b := float(Look.pick(id, salt + 40) % 1000) / 999.0
	return clampf(0.5 + (0.6 * a + 0.4 * b - 0.5) * 1.35 * spread, 0.0, 1.0)


## O porte: as pessoas se espalham do magro ao gordo e do estreito ao largo, em vez de se juntarem no meio (o nível comum é um entre muitos).
static func spread_of(id: int, salt: int) -> float:
	var v := float(Look.pick(id, salt) % 1000) / 499.5 - 1.0
	return 0.5 + 0.5 * signf(v) * pow(absf(v), 0.8)


## Um traço do rosto: quase sempre perto do comum, e uns bem marcados, que são os que fazem a pessoa ser reconhecida.
static func trait_of(id: int, salt: int, marked: bool) -> float:
	var v := float(Look.pick(id, salt) % 1000) / 999.0
	if not marked:
		return 0.24 + 0.52 * v
	return 0.10 * v * 2.0 if v < 0.5 else 1.0 - 0.10 * (1.0 - v) * 2.0


## O traço que se vê: meio caminho até a média, para ninguém virar caricatura; uns poucos ficam bem marcados. O torto quase não aparece.
static func shown(id: int, key: String, raw: float) -> float:
	var much := 0.12 if key == "crooked" else 0.85 if Look.pick(id, 159) % 100 < 5 else 0.3 if key in ["nose_long", "nose_up", "middle", "nose_low"] else 0.5
	return 0.5 + (raw - 0.5) * much


## Quanto do rosto suave cada um tem: quase toda mulher, umas bem pouco (rosto anguloso), e uns homens também.
static func softness(id: int, female: bool) -> float:
	var v := float(Look.pick(id, 158) % 1000) / 999.0
	if female:
		return 0.25 if v < 0.10 else 0.8 + 0.4 * (v - 0.10) / 0.90
	return 0.4 if v < 0.15 else 0.0


static func of(a) -> Dictionary:
	var spec: Dictionary = a.spec
	var style: Dictionary = a._style
	var id: int = a.npc_id
	var age := float(spec.get("age", 30))
	var female := bool(spec.get("female", false))
	var build := float(a.look.get("build", 50)) / 100.0
	var curl := float(a.look.get("hair_curl", Look.pick(id, 61) % 100)) / 100.0
	var face := {}
	for i in FACE.size():
		face[FACE[i]] = shown(id, FACE[i], trait_of(id, 100 + i, Look.pick(id, 160 + i) % 10 < 4))
	var soft := softness(id, female) * smoothstep(9.0, 19.0, age)
	for key in MEAN:
		face[key] = float(face[key]) + float(MEAN[key]) * smoothstep(9.0, 19.0, age)
	for key in SOFT:
		face[key] = clampf(float(face[key]) + float(SOFT[key]) * soft, 0.02, 0.98)
	if a.look.has("face_shape"): # o formato que o jogador escolheu ao criar: de comprido e estreito a largo e curto
		var wide := float(a.look.face_shape) / 100.0
		face.wide = lerpf(0.04, 0.96, wide); face.long = lerpf(0.92, 0.10, wide); face.jaw = lerpf(0.18, 0.88, wide); face.cheek = lerpf(0.35, 0.72, wide)
	for i in REST.size():
		face[REST[i]] = level(id, 200 + i, 0.7)
	var fat := clampf(spread_of(id, 130) + (build - 0.5) * 0.7, 0.02, 0.98)
	var tool := String(spec.get("tool", ""))
	var work := 0.15 if tool in ["hammer", "axe", "pick", "spear"] else 0.0
	var body := {"frame": clampf(spread_of(id, 131) + (build - 0.5) * 0.7, 0.02, 0.98), "fat": fat, "fat_belly": level(id, 132), "fat_hips": level(id, 133), "stoop": level(id, 134),
		"muscle_arms": clampf(spread_of(id, 135) * 0.85 + work, 0.0, 1.0), "muscle_trunk": clampf(spread_of(id, 135) * 0.80 + work, 0.0, 1.0), "muscle_legs": level(id, 136) * 0.8}
	var cuts: Array = (CUTS_F if female else CUTS_M).get(String(style.get("hair", "short")), ["tuft", "tuft", "tuft"])
	var cut: String = cuts[0 if curl < 0.4 else (1 if curl < 0.7 else 2)]
	var beard: float = [0.0, 0.45, 0.78][int(style.get("beard", 0))] + (0.15 if int(style.get("beard", 0)) == 2 and Look.pick(id, 62) % 3 == 0 else 0.0)
	var hat: String = HATS.get(String(a._hat.get_meta("kind", spec.get("hat", ""))) if a._hat != null and a._hat.visible else "", "")
	var child := age < 13.0
	var medieval := bool(style.get("boot", true))
	var top := ("dress" if female and age >= 5.0 else ("smock" if Look.pick(id, 63) % 4 == 0 and not child else "tunic")) if medieval else String({"tee": "tee", "shirt": "shirt", "dress": "dress"}.get(String(style.get("outfit", "tee")), "tee"))
	var cloth: Color = a.sleeve_material().albedo_color if a.sleeve_material() != null else Color("8c8262")
	if a.worn_outer.is_empty() and a.worn.is_empty(): # a cor é a do ofício, mas cada um tingiu e lavou a sua: um pouco mais clara, escura ou quente
		cloth = Color.from_hsv(fposmod(cloth.h + (level(id, 141) - 0.5) * 0.07, 1.0), clampf(cloth.s * (0.62 + 0.55 * level(id, 142)), 0.0, 1.0), clampf(cloth.v * (0.78 + 0.62 * level(id, 143)), 0.0, 0.9))
	var worn: Dictionary = a.worn_outer if not a.worn_outer.is_empty() else a.worn
	var out := {"sex": "Female" if female else "Male", "age": age, "height_cm": float(spec.get("scale", 1.0)) * 170.0, "pregnancy": float(spec.get("belly", 0.0)),
		"body": body, "face": face, "skin": a._skin_color, "hair": a._hair_base, "eye": a._eye_color if a._eye_color != null else a.Look.eyes_for(a.npc_id, a._skin_color, a._hair_base),
		"grey": Look.grey_of(age, id), "cut": cut, "beard": beard, "bald": 0.95 if cut == "ring" else 0.0, "freckles": maxf(level(id, 137) - 0.62, 0.0) * 2.4, "ill": 1.0 if bool(spec.get("ill", false)) else 0.0,
		"wear": {"top": top, "sleeve": 2.0 if bool(style.get("long_sleeves", true)) else 0.66, "boots": medieval and not child, "hat": hat, "belt": bool(style.get("belt", true)),
			"apron": medieval and not child and tool in ["peel", "hammer", "needle"], "dirt": clampf(float(worn.get("dirt", 20)) / 120.0, 0.0, 1.0), "worn": 1.0 - clampf(float(worn.get("condition", 80)) / 100.0, 0.0, 1.0),
			"colors": {"top": cloth, "pants": a._pants_color, "shoe": style.get("shoe", Color("4a3626"))}}}
	var robe: Dictionary = {} if String(a.worn.get("kind", "")) == "sleep" else a.get_meta("garb", {})
	if not a.fashion.is_empty() and robe.is_empty(): # #1534: as peças de hoje, uma a uma (a veste mágica cobre todas)
		a.Fashion.person(a.fashion, out.wear, a._skin_color, a._hat != null and a._hat.visible)
	Garb.dress(out.wear, robe, false, a._wears_hat()) # #1371
	if a.power != null and not a.power.form.is_empty():
		_in_form(out, a.power.form, a._skin_color, a.power, curl)
	var given: Dictionary = a.look.get("person", {}) if a.power == null or a.power.form.is_empty() or a.power.form.hair.style == "" else _but_hair(a.look.get("person", {}))
	for key in given:
		if given[key] is Dictionary and out.get(key) is Dictionary:
			(out[key] as Dictionary).merge(given[key], true)
		else:
			out[key] = given[key]
	if given.has("hair_len") and not given.has("cut"): # o cabelo que cresce e é cortado: o comprimento manda, o corte do id é só o padrão
		out["cut"] = cut_of(float(given.hair_len), float(given.get("curl", curl)))
	return out


## A forma de poder por cima da pessoa: pele, cabelo e roupa do dado dela (os olhos já vêm do ator; o brilho e as peças, `person_skin._dress_up`).
static func _in_form(out: Dictionary, form: Dictionary, skin: Color, power, curl: float) -> void:
	if form.tint != null:
		out["skin"] = skin.lerp(form.tint, power.SKIN_MIX)
		out["ill"] = 0.0
	if form.hair.color != null:
		out["hair"] = form.hair.color
		out["grey"] = 0.0
	if form.outfit.color != null:
		out.wear.colors["top"] = form.outfit.color
		out.wear["dirt"] = 0.0
	var style: String = form.hair.style
	if style != "":
		out["bald"] = 0.0
		if power.raises_hair() or style == "none":
			out["cut"] = ""
		else:
			var cuts: Array = CUTS_F.get(style, CUTS_M.get(style, [out.cut, out.cut, out.cut]))
			out["cut"] = cuts[0 if curl < 0.4 else (1 if curl < 0.7 else 2)]


static func _but_hair(given: Dictionary) -> Dictionary:
	var out := given.duplicate()
	for key in ["cut", "hair_len", "curl", "bald"]:
		out.erase(key)
	return out


## O corte pelo comprimento (0 raspado, 1 longo) e pelo cacho (0 liso, 1 crespo). "" não tem malha: só a sombra do cabelo na pele.
static func cut_of(length: float, curl: float) -> String:
	if length < 0.06:
		return ""
	if length < 0.2:
		return "crop"
	var kind := 0 if curl < 0.4 else (1 if curl < 0.7 else 2)
	return ([["short", "messy", "curly"], ["bob", "curls", "afro"], ["long", "wavy", "curls"]][0 if length < 0.45 else (1 if length < 0.75 else 2)] as Array)[kind]
