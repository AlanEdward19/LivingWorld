extends RefCounted
## Aparência derivada do estado (ADR-0047 etapa 3): dos sinais visíveis que o servidor projeta (`observable`) para um "spec"
## de corpo que o NpcActor aplica. Função pura e testável: nada aqui decide comportamento nem inventa estado; o que o motor
## não manda (rosto, roupa exata) é estilização determinística por id de profissão/recurso.

const Pose := preload("res://Scenes/body_pose.gd")
const Palette := preload("res://Scenes/render/palette.gd") ## #452: a roupa vem da paleta única (pigmento de época, sem cor pura)

const BABY_AGE := 3
const CHILD_AGE := 13
const ADULT_HEIGHT_CM := 170.0
const MOURNING_CLOTH := Color("2e2b30")
const SICK_SKIN := Color(0.86, 0.95, 0.80) ## multiplica a pele: palidez esverdeada de quem está doente
## Paleta de roupa por ofício quando o catálogo do cliente não tem a profissão (cor estável pelo id).
const CLOTH_PALETTE: Array[Color] = Palette.CLOTH
## Palavras do nome do ofício (catálogo do período) -> chapéu e ferramenta. Sem casar, cai no id.
const TRADE_WORDS := [
	[["lavr", "agric", "camp", "farm", "plant", "colhe", "pastor", "shepherd"], "straw", "hoe"],
	[["ferr", "smith", "forj", "metal"], "cap", "hammer"],
	[["miner", "pedr", "quarr", "mason"], "cap", "pick"],
	[["lenh", "wood", "carpin", "marce"], "cap", "axe"],
	[["pesc", "fish"], "straw", "rod"],
	[["padei", "baker", "cozin", "cook", "moleir", "miller"], "cloth", "peel"],
	[["guard", "soldad", "vigia", "milic"], "helmet", "spear"],
	[["sacerd", "priest", "monge", "monk", "curand", "heal", "médic", "medic"], "hood", "staff"],
	[["merca", "comerc", "vend", "trader", "merchant", "lojist"], "cloth", "scale"],
	[["tecel", "weav", "costur", "tailor"], "cloth", "needle"],
]
## #254: estilo do período (o cliente só estiliza a roupa; o corpo, a idade, o sexo e a cor vêm do motor). "medieval": túnica, bota;
## "modern": camiseta, calça, vestido, tênis. Quem decide o período é o mundo aberto (`era_for`); sem dado, medieval (os presets atuais).
static var era := "medieval"
const JEANS: Array[Color] = Palette.JEANS
const HOSE: Array[Color] = Palette.HOSE
const SNEAKERS: Array[Color] = Palette.SNEAKERS
const BOOT := Palette.BOOT
const EYE_COLORS: Array[Color] = [Color("3b2a1e"), Color("1c1410"), Color("6b4a2b"), Color("4f7fa8"), Color("5f8a62")]
const RESOURCE_PALETTE: Array[Color] = [Color("c8a25a"), Color("8a6a43"), Color("6f8f4a"), Color("9a9a9a"), Color("b0603a"),
	Color("d8cfb8"), Color("5a7a9a")]


## #316: a cor de cada tipo de roupa quando o motor não manda `outfit.color` (o catálogo de roupa a declara; isto é só o recuo).
const WEAR_COLORS := Palette.WEAR
const GRIME := Color("5b4a36") ## a sujeira puxa a cor para um pardo de terra (estilizado: sem textura, sem mancha por NPC)
const DIRT_FULL := 150 ## `dirt` (0 limpa, 100 suja, cresce sem teto) em que a sujeira já pesa tudo o que pode pesar
const WORN_FROM := 70 ## `condition` (100 nova) abaixo da qual a peça começa a desbotar


## #316: sujeira e conservação em degraus de 10 (metade arredonda para longe do zero, como o observável do motor).
static func outfit_step(value: Variant) -> int:
	return int(roundf(float(value) / 10.0)) * 10


## #316: a cor da peça vestida (`outfit` do motor: {kind, color?, dirt, condition}); sem cor, a do tipo; tipo desconhecido, a base (ofício ou traje).
static func garment_color(outfit: Variant, base: Color) -> Color:
	if not outfit is Dictionary:
		return base
	var hex: Variant = outfit.get("color")
	if hex is String and hex != "" and Color.html_is_valid(hex):
		return Color(hex)
	return WEAR_COLORS.get(String(outfit.get("kind", "")), base)


## #316: a roupa como está: suja puxa para o pardo e escurece; surrada (conservação baixa) desbota (menos saturada e mais clara). Sutil: no pior caso
## a cor original ainda se reconhece. `dirt` e `condition` como o motor manda.
static func worn_cloth(color: Color, dirt: int, condition: int) -> Color:
	var grime := clampf(float(dirt) / DIRT_FULL, 0.0, 1.0)
	var shabby := clampf(float(WORN_FROM - condition) / WORN_FROM, 0.0, 1.0)
	var out := color.lerp(GRIME, 0.3 * grime).darkened(0.12 * grime)
	if shabby > 0.0:
		var grey := out.get_luminance()
		out = out.lerp(Color(grey, grey, grey), 0.45 * shabby).lightened(0.08 * shabby)
	return out


## #316: o tecido sujo ou gasto brilha menos (mais áspero na luz).
static func worn_roughness(dirt: int, condition: int) -> float:
	var grime := clampf(float(dirt) / DIRT_FULL, 0.0, 1.0)
	var shabby := clampf(float(WORN_FROM - condition) / WORN_FROM, 0.0, 1.0)
	return minf(1.0, 0.85 + 0.1 * grime + 0.05 * shabby)


## Estágio de vida para o corpo: bebê, criança, adulto, idoso (o motor dá `lifeStage`; bebê é a idade < 3).
static func body_stage(obs: Dictionary) -> String:
	var age := int(obs.get("age", 30))
	if age < BABY_AGE:
		return "baby"
	var stage := String(obs.get("stage", ""))
	if stage == "Child" or (stage == "" and age < CHILD_AGE):
		return "child"
	if stage == "Elder":
		return "elder"
	return "adult"


const GREY_HAIR := Color("d9d8d3") ## o fio branco (quase neutro, um pouco quente): para onde o cabelo vai com a idade
const GREY_ONSET := 33 ## idade em que os primeiros fios brancos podem aparecer; a pessoa (semente) atrasa até 12 anos
const GREY_SPAN := 42.0 ## anos do primeiro fio ao cabelo todo branco


## #454: quanto do cabelo já embranqueceu (0..1, degraus de 0,1 para o material continuar compartilhado). O começo varia pela pessoa
## (33 a 45 anos), nunca pelo quadro; criança não tem fio branco.
static func grey_of(age: float, id: int) -> float:
	var onset := float(GREY_ONSET + pick(id, 11) % 13)
	return snappedf(clampf((age - onset) / GREY_SPAN, 0.0, 1.0), 0.1)


## #454: a cor do cabelo do motor com os fios brancos da idade: clareia e perde saturação na mistura (sal e pimenta, depois branco).
static func aged_hair(base: Color, grey: float) -> Color:
	return base.lerp(GREY_HAIR, clampf(grey, 0.0, 1.0) * 0.92)


## #454: forma do corpo por fase, sexo e idade (do motor), um caminho só para NPC, jogador e prévia. Sutil e sem caricatura: ombro mais
## largo que o quadril no homem, quadril mais largo e ombro mais estreito na mulher, membros e mãos mais finos nela; o jovem (até ~20)
## ainda não alargou; o idoso perde ombro, curva as costas e a cabeça vai à frente aos poucos (50 a 85 anos). Devolve {torso (malha),
## shoulder_x, shoulder_y, hip (largura da pelve), leg_x, arm_girth, leg_girth, hand, head, hip_y, thigh e shin (#592: a perna do adulto), stoop (rad), head_forward (rad), age}.
static func body_shape(stage: String, female: bool, age: float) -> Dictionary:
	var young := stage == "baby" or stage == "child"
	var teen := 0.0 if young else clampf((20.0 - age) / 6.0, 0.0, 1.0) # 14 anos = 1, 20 = 0
	var old := clampf((age - 50.0) / 35.0, 0.0, 1.0)
	var shoulder := 0.19 if young else lerpf(0.198 if female else 0.228, 0.196, teen)
	var hip := 1.0 if young else lerpf(1.12 if female else 0.96, 1.0, teen)
	var arm := 1.06 if young else (0.86 if female else 1.0)
	var leg := 1.06 if young else (0.94 if female else 1.0)
	var torso := "child" if young else (("elder_female" if female else "elder_male") if stage == "elder" else ("female" if female else "male"))
	var stoop := 0.03 + 0.13 * old if old > 0.0 else 0.0
	return {"torso": torso, "shoulder_x": shoulder - 0.008 * old, "shoulder_y": 0.82 - 0.022 * old, "hip": hip,
		"leg_x": 0.08 * (1.0 + 0.5 * (hip - 1.0)), "arm_girth": arm * (1.0 - 0.06 * old), "leg_girth": leg * (1.0 - 0.05 * old),
		"hand": 0.82 if young else (0.88 if female else 1.0), "head": 1.0 + 0.06 * teen,
		"hip_y": Pose.CHILD_HIP_Y if young else Pose.HIP_Y, "thigh": Pose.CHILD_THIGH if young else Pose.THIGH, "shin": Pose.CHILD_SHIN if young else Pose.SHIN,
		"stoop": stoop, "head_forward": stoop * 0.75,
		"age": age}


## #454: razão ombro/quadril da forma (o que o olho lê de longe como homem ou mulher): metade da largura dos ombros sobre a da pelve.
static func shoulder_hip_ratio(shape: Dictionary) -> float:
	return float(shape.shoulder_x) / (0.14 * float(shape.hip))


## Escala do corpo pela altura real (cm) do motor; sem altura, pelo estágio.
static func body_scale(obs: Dictionary) -> float:
	var height := float(obs.get("height_cm", 0))
	if height > 0.0:
		return clampf(height / ADULT_HEIGHT_CM, 0.32, 1.15)
	return {"baby": 0.36, "child": 0.68, "adult": 1.0, "elder": 0.95}.get(body_stage(obs), 1.0)


static func trade_of(obs: Dictionary) -> Array:
	var name := String(obs.get("profession_name", "")).to_lower()
	for entry in TRADE_WORDS:
		for word in entry[0]:
			if word in name:
				return [entry[1], entry[2]]
	return []


## Spec completo: {stage, age, scale, female, cloth, hat, tool, mourning, ill, sick_pose, belly, expression, posture, sack, held}.
static func spec_of(obs: Dictionary, catalog = null) -> Dictionary:
	if obs.is_empty():
		return {}
	var stage := body_stage(obs)
	var profession := int(obs.get("profession_id", -1))
	var by_catalog: Dictionary = {}
	if catalog != null and profession >= 0 and catalog.data.get("models", {}).get("professions", {}).has(str(profession)):
		by_catalog = catalog.profession_model(profession)
	var trade := trade_of(obs)
	var cloth: Color = Color(String(by_catalog.shirt)) if by_catalog.has("shirt") else (
		CLOTH_PALETTE[posmod(profession, CLOTH_PALETTE.size())] if profession >= 0 else Color("7a8b99"))
	var hat := String(by_catalog.get("hat", trade[0] if not trade.is_empty() else "none"))
	var tool: String = String(trade[1]) if not trade.is_empty() else ["hammer", "hoe", "axe", "pick"][posmod(profession, 4)]
	if stage == "baby" or stage == "child":
		cloth = cloth.lightened(0.35)
		hat = "none"
		tool = ""
	var mourning := bool(obs.get("mourning", false))
	if mourning and stage != "baby":
		cloth = MOURNING_CLOTH
	var bedridden := bool(obs.get("bedridden", false))
	var expression := String(obs.get("dominant", ""))
	if mourning and expression == "":
		expression = "grief"
	return {
		"stage": stage, "age": int(obs.get("age", 30)), "scale": body_scale(obs), "female": String(obs.get("sex", "")) == "Female",
		"cloth": cloth, "hat": hat, "tool": tool, "mourning": mourning, "ill": bool(obs.get("ill", false)),
		"sick_pose": "bed" if bedridden else ("slump" if bool(obs.get("symptomatic", false)) else ""),
		"belly": clampf(float(obs.get("pregnancy", 0.0)), 0.0, 1.0), "expression": expression,
		"posture": posture_of(expression, bool(obs.get("symptomatic", false))), "era": era,
		"sack": sack_of(loads(obs, false)), "load": sack_of(loads(obs, true)), "held": obs.get("held", {}),
	}


## Postura pela emoção dominante: cabeça baixa (luto, vergonha, solidão), encolhido (medo), duro (raiva), leve (alegria).
static func posture_of(expression: String, symptomatic: bool) -> String:
	if symptomatic:
		return "slump"
	return {"grief": "down", "shame": "down", "loneliness": "down", "fear": "hunch", "anger": "stiff", "joy": "light"}.get(expression, "")


## #1273: do que a pessoa leva, o que vai nas mãos (`in_hands`) ou o que vai no recipiente.
static func loads(obs: Dictionary, in_hands: bool) -> Array:
	var all: Variant = obs.get("carried", [])
	return all.filter(func(load): return bool(load.get("in_hands", false)) == in_hands) if all is Array else []


## Carga pessoal visível: tamanho pela quantidade, cor pelo recurso (água = jarro azul).
static func sack_of(carried: Variant) -> Dictionary:
	if not carried is Array or carried.is_empty():
		return {}
	var total := 0
	var main: Dictionary = carried[0]
	for load in carried:
		total += int(load.get("quantity", 0))
		if int(load.get("quantity", 0)) > int(main.get("quantity", 0)):
			main = load
	if total <= 0:
		return {}
	var name := String(main.get("name", "")).to_lower()
	var water := "água" in name or "agua" in name or "water" in name
	return {"size": clampf(0.6 + 0.12 * log(1.0 + total), 0.6, 1.4), "water": water,
		"color": Color("4a86b8") if water else RESOURCE_PALETTE[posmod(int(main.get("resource_id", 0)), RESOURCE_PALETTE.size())],
		"total": total, "name": String(main.get("name", ""))}


## Texto curto do corpo para a dica: "criança · grávida · doente · de luto · carrega 3 trigo".
static func hint_of(obs: Dictionary) -> String:
	if obs.is_empty():
		return ""
	var parts: Array[String] = []
	var stage := body_stage(obs)
	var female := String(obs.get("sex", "")) == "Female" # #534: "idosa", "sozinha", "envergonhada" no gênero da pessoa
	parts.append({"baby": "bebê", "child": "criança", "adult": "", "elder": "idosa" if female else "idoso"}.get(stage, ""))
	if String(obs.get("profession_name", "")) != "" and stage != "baby" and stage != "child":
		parts.append(String(obs.profession_name))
	if float(obs.get("pregnancy", 0.0)) > 0.0:
		parts.append("grávida")
	if bool(obs.get("bedridden", false)):
		parts.append("de cama")
	elif bool(obs.get("ill", false)):
		parts.append("doente")
	if bool(obs.get("mourning", false)):
		parts.append("de luto")
	var feeling: String = {"joy": "alegre", "fear": "com medo", "anger": "com raiva", "shame": "envergonhada" if female else "envergonhado",
		"loneliness": "sozinha" if female else "sozinho", "grief": "triste"}.get(String(obs.get("dominant", "")), "")
	if feeling != "" and not (feeling == "triste" and bool(obs.get("mourning", false))):
		parts.append(feeling)
	var sack := sack_of(obs.get("carried", []))
	if not sack.is_empty():
		parts.append("carrega %d %s" % [int(sack.total), String(sack.name) if String(sack.name) != "" else "unidades"])
	var takes: String = {"hold": "leva uma peça na mão", "wear": "leva uma peça nas costas", "pull": "puxa uma peça"}.get(
		String((obs.get("held", {}) as Dictionary).get("pose", "")), "") # #47: como o motor diz que a pessoa a leva
	if takes != "":
		parts.append(takes)
	return " · ".join(parts.filter(func(p): return p != ""))


static func set_era(value: String) -> void:
	era = "modern" if value == "modern" else "medieval"


## Período do mundo -> estilo de roupa: o que o período declara em `Presentation.Wardrobe` (catálogo do período, #254);
## sem declaração, medieval (os presets de aldeia). Nada adivinhado pelo nome do mundo.
static func era_for(wardrobe: String) -> String:
	return "modern" if wardrobe == "modern" else "medieval"


## Variação estável por id e sal (mesma pessoa, mesmo traço; nada aleatório): inteiro não negativo.
## A cor dos olhos quando o motor não a diz (só diz a de quem foi montado no criador): sai dos tons de pele e de cabelo que ele manda. Olho claro é comum
## em quem tem a pele e o cabelo claros e raro nos demais, sem ser proibido a ninguém.
static func eyes_for(id: int, skin: Color, hair: Color) -> Color:
	var light := lerpf(0.01, 0.55, smoothstep(0.40, 0.86, skin.get_luminance())) * lerpf(0.45, 1.25, smoothstep(0.15, 0.65, hair.get_luminance()))
	var roll := (pick(id, 7) % 10000) / 10000.0
	if roll < light:
		return EYE_COLORS[3 if pick(id, 9) % 3 > 0 else 4]
	return EYE_COLORS[pick(id, 9) % 3]


static func pick(id: int, salt: int) -> int:
	return posmod((id * 73856093) ^ (salt * 19349663 + 83492791), 1000003)


## Estilo gerado pela semente (id): cabelo, barba, roupa e cores que o motor não diz. Nunca contradiz o corpo: sexo, idade e cor de pele
## e cabelo vêm do motor; aqui só o corte, a barba e o corte da roupa. Devolve {hair, beard (0 nenhuma, 1 curta, 2 cheia), outfit, skirt,
## belt, long_sleeves, pants, shoe, boot}.
static func style_of(id: int, stage: String, female: bool, the_era: String = "") -> Dictionary:
	var e := the_era if the_era != "" else era
	var hair := "short"
	var beard := 0
	match stage:
		"baby":
			hair = "tuft"
		"child":
			hair = ["bob", "ponytail", "long"][pick(id, 1) % 3] if female else ["short", "buzz", "short"][pick(id, 1) % 3]
		"elder":
			hair = ["bun", "bob", "bun"][pick(id, 1) % 3] if female else ["fringe", "buzz", "fringe", "short"][pick(id, 1) % 4]
			beard = (1 + pick(id, 2) % 2) if (not female and pick(id, 3) % 10 < 6) else 0
		_:
			hair = ["long", "ponytail", "bun", "bob", "long"][pick(id, 1) % 5] if female else ["short", "short", "buzz", "curly", "short"][pick(id, 1) % 5]
			beard = (1 + pick(id, 2) % 2) if (not female and pick(id, 3) % 10 < 3) else 0
	var modern := e == "modern"
	var outfit := "tunic"
	var skirt := false
	var belt := true
	var long_sleeves := true
	if modern:
		outfit = "dress" if (female and stage != "baby" and pick(id, 4) % 3 == 0) else ("shirt" if (not female and pick(id, 4) % 2 == 0 and stage == "adult") else "tee")
		skirt = outfit == "dress"
		belt = outfit == "shirt"
		long_sleeves = outfit == "shirt"
	else:
		skirt = stage != "baby" # túnica até o joelho
	var pants: Color = JEANS[pick(id, 5) % JEANS.size()] if modern else HOSE[pick(id, 5) % HOSE.size()]
	if stage == "child" or stage == "baby":
		pants = pants.lightened(0.25)
	return {"hair": hair, "beard": beard, "outfit": outfit, "skirt": skirt, "belt": belt, "long_sleeves": long_sleeves, "pants": pants,
		"shoe": SNEAKERS[pick(id, 6) % SNEAKERS.size()] if modern else BOOT, "boot": not modern}
