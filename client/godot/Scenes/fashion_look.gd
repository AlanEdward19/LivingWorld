extends RefCounted
## #1534: a roupa de hoje no corpo. O motor manda as peças vestidas (`outfit.parts`: [{slot, shape, name, color, print?}]) e aqui cada corte do
## dado (`shape`) vira o molde, a manga, a barra, o desenho do peito e as cores, para a pessoa de perto (`person_from_npc.gd`) e para o boneco
## simples (`npc_rig.gd`). Só tabelas e contas de troca de roupa: nada por quadro.

const PRINTS := {"stripes": 1.0, "checks": 2.0, "dots": 3.0, "floral": 4.0}
const BUTTONS := 1.0; const ZIP := 2.0; const SUIT := 3.0; const BADGE := 4.0; const BANDS := 5.0; const POCKET := 6.0; const LOGO := 7.0
const APRON := 8.0; const COLLAR := 9.0
const KNEE := 0.50 ## a barra da saia e a pele da perna, na altura do molde (1,72 m)
const SHORTS := 0.56
const WAIST := 1.02
const PALE := Color("e9e5db") ## a camisa clara sob o avental
const BRIGHT := Color("e8e3b0") ## a faixa refletiva

## Corte de cima -> {top: molde, sleeve (1 cotovelo, 2 punho), front: desenho do peito}.
const TOPS := {
	"tee": {"top": "tee", "sleeve": 0.66}, "tank": {"top": "tee", "sleeve": 0.24}, "polo": {"top": "tee", "sleeve": 0.72, "front": COLLAR},
	"crop": {"top": "tee", "sleeve": 0.45}, "blouse": {"top": "shirt", "sleeve": 1.5}, "shirt": {"top": "shirt", "sleeve": 2.0, "front": BUTTONS},
	"hoodie": {"top": "shirt", "sleeve": 2.0, "front": POCKET}, "sweater": {"top": "shirt", "sleeve": 2.0}, "scrubs": {"top": "tee", "sleeve": 0.72, "front": COLLAR},
	"uniform-shirt": {"top": "shirt", "sleeve": 2.0, "front": BADGE}, "chef": {"top": "shirt", "sleeve": 2.0, "front": BUTTONS},
	"apron": {"top": "tee", "sleeve": 0.66, "front": APRON}, "vest": {"top": "tee", "sleeve": 0.66, "front": BANDS},
	"jacket": {"top": "shirt", "sleeve": 2.0, "front": ZIP}, "coat": {"top": "shirt", "sleeve": 2.0, "front": SUIT}, "cardigan": {"top": "shirt", "sleeve": 2.0, "front": BUTTONS}}
## Peça inteira -> o mesmo, com a barra (`hem`) do vestido, `bare` da perna de fora e `same` (a calça da mesma cor).
const FULLS := {
	"dress": {"top": "dress", "sleeve": 0.66, "hem": KNEE}, "gown": {"top": "dress", "sleeve": 0.3, "hem": 0.16}, "nightgown": {"top": "dress", "sleeve": 0.66, "hem": 0.38},
	"suit": {"top": "shirt", "sleeve": 2.0, "front": SUIT, "same": true}, "tracksuit": {"top": "shirt", "sleeve": 2.0, "front": ZIP, "same": true},
	"pajamas": {"top": "shirt", "sleeve": 2.0, "front": BUTTONS, "same": true}, "turnout": {"top": "shirt", "sleeve": 2.0, "front": BANDS, "same": true},
	"swim": {"top": "tee", "sleeve": 0.3, "bare": SHORTS, "same": true, "barefoot": true}}
const HATS := {"cap": ["cap", "felt"], "beanie": ["cloth", "coif"], "sunhat": ["straw", "straw"], "chefhat": ["cloth", "coif"], "hardhat": ["helmet", "felt"]}


## As peças por lugar do corpo: {slot: peça}.
static func by_slot(parts: Array) -> Dictionary:
	var out := {}
	for p in parts:
		if p is Dictionary:
			out[String(p.get("slot", ""))] = p
	return out


static func ink(part: Dictionary, base := Color("8c8262")) -> Color:
	var hex := String(part.get("color", ""))
	return Color(hex) if hex != "" and Color.html_is_valid(hex) else base


## O que se veste, pronto para o corpo; vazio sem peças (roupa de outra época ou mundo sem o catálogo: tudo como antes). {top, sleeve, hem, front,
## print, bare, skirt_at, belt, barefoot, hat: [boneco, pessoa], colors: {top, pants, shoe, trim, hat}}.
static func of(parts: Array, outer: Array = []) -> Dictionary:
	var on := by_slot(parts)
	if on.is_empty():
		return {}
	var over: Dictionary = by_slot(outer).get("over", {})
	var out := {"top": "tee", "sleeve": 0.66, "hem": 0.0, "front": 0.0, "print": 0.0, "bare": 0.0, "skirt_at": 0.0, "belt": false, "barefoot": false, "hat": ["none", ""], "colors": {}}
	var colors: Dictionary = out.colors
	var chest: Dictionary = on.get("full", on.get("top", {}))
	var cut: Dictionary = FULLS.get(String(chest.get("shape", "")), TOPS.get(String(chest.get("shape", "")), {}))
	for key in ["top", "sleeve", "hem", "front", "bare", "barefoot"]:
		if cut.has(key):
			out[key] = cut[key]
	colors["top"] = ink(chest)
	colors["trim"] = BRIGHT if out.front == BANDS else Color("7a2f33")
	if out.front == APRON:
		colors["trim"] = colors.top
		colors["top"] = PALE
	var drawn := String(chest.get("print", "")) if chest.get("print") is String else ""
	out["print"] = float(PRINTS.get(drawn, 0.0))
	if drawn == "logo" and out.front == 0.0:
		out["front"] = LOGO
	if on.has("full"):
		colors["pants"] = colors.top if cut.get("same", false) else Color("3a3a40")
		if out.top == "dress":
			out["bare"] = 1.2 # sob o vestido a perna é pele
	var low: Dictionary = on.get("bottom", {})
	if not low.is_empty() and not on.has("full"):
		_bottom(out, low)
	if not over.is_empty(): # o agasalho por cima: a manga, o peito e a cor são dele; a saia de baixo continua à vista
		var coat: Dictionary = TOPS.get(String(over.get("shape", "")), TOPS.jacket)
		var skirted: bool = out.top == "dress"
		out["print"] = -absf(out.print) if low.is_empty() else -float(PRINTS.get(String(low.print), 0.0)) if low.get("print") is String else 0.0 # só a estampa do que continua à vista
		if not skirted:
			out["print"] = 0.0
		if skirted:
			if low.is_empty():
				colors["pants"] = colors.top
			out["skirt_at"] = 0.88
		if not skirted:
			out["top"] = coat.top
		out["sleeve"] = 2.0
		out["front"] = coat.front
		colors["top"] = ink(over)
		colors["trim"] = Color("7a2f33")
	var feet: Dictionary = on.get("feet", {})
	if not feet.is_empty():
		colors["shoe"] = ink(feet)
	out["boot"] = String(feet.get("shape", "")) == "boots"
	var head: Dictionary = on.get("head", {})
	if not head.is_empty():
		out["hat"] = HATS.get(String(head.get("shape", "")), HATS.cap)
		colors["hat"] = ink(head)
	return out


static func _bottom(out: Dictionary, low: Dictionary) -> void:
	var colors: Dictionary = out.colors
	colors["pants"] = ink(low)
	match String(low.get("shape", "")):
		"skirt": # a saia é o molde do vestido com a parte de baixo na cor dela
			out["top"] = "dress"
			out["hem"] = KNEE
			out["bare"] = 1.2
			out["skirt_at"] = WAIST
			if out.print == 0.0 and low.get("print") is String:
				out["print"] = -float(PRINTS.get(String(low.print), 0.0))
		"shorts":
			out["bare"] = SHORTS
		"trousers":
			out["belt"] = true


## O estilo do boneco simples (`NpcLook.style_of`) com a roupa de hoje por cima: o corte do cabelo e a barba são os dele.
static func style(base: Dictionary, wear: Dictionary) -> Dictionary:
	if wear.is_empty():
		return base
	var out := base.duplicate()
	var dress: bool = wear.top == "dress"
	out["outfit"] = "dress" if dress else String(wear.top)
	out["skirt"] = dress
	out["belt"] = wear.belt
	out["long_sleeves"] = float(wear.sleeve) > 1.4
	out["pants"] = wear.colors.get("pants", base.get("pants"))
	out["shoe"] = wear.colors.get("shoe", base.get("shoe"))
	out["boot"] = wear.boot
	out["bare"] = float(wear.bare) > 0.0
	if dress and float(wear.skirt_at) > 0.0:
		out["skirt_color"] = wear.colors.pants
	return out


## As mesmas escolhas no formato de `PersonForm` (`wear`), com a cor de cima já suja e gasta pela figura (`cloth`).
static func person(wear: Dictionary, into: Dictionary, skin: Color, hatted: bool) -> void:
	for key in ["top", "sleeve", "hem", "front", "print", "bare", "skirt_at", "belt"]:
		into[key] = wear[key]
	into["boots"] = wear.boot
	into["hat"] = wear.hat[1] if hatted else ""
	into["visor"] = wear.hat[1] == "felt"
	for key in ["pants", "trim", "hat", "shoe"]:
		if wear.colors.has(key):
			into.colors[key] = wear.colors[key]
	into.colors["apron"] = wear.colors.trim
	if wear.front == APRON: # a cor da peça é a do avental; a camisa de baixo é clara
		into.colors["top"] = wear.colors.top
	if wear.barefoot:
		into.colors["shoe"] = skin
