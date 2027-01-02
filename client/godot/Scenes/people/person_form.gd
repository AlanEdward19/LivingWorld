extends RefCounted
## #1188: a entrada única da aparência. `of(data)` transforma o que o motor diz da pessoa em traços do molde, medidas dos ossos, peças e
## cores. Função pura: nada é sorteado, nenhum nome de raça, poder ou personagem; o que falta vale o corpo comum da idade e do sexo.
##
## `data` (tudo opcional; níveis de 0 a 1, 0,5 = comum):
##   sex "Male"/"Female" · age (anos) · height_cm · pregnancy 0..1
##   body {frame, muscle_arms, muscle_trunk, muscle_legs, fat, fat_belly, fat_hips, stoop}
##   face {jaw, chin, chin_wide, chin_long, cheek, long, wide, middle, nose_long, nose_wide, nose_out, nose_hump, nose_up, nose_tip, nose_low, eye_big, eye_apart, eye_tilt,
##         eye_open, eye_deep, lid, lips, mouth, brow, brow_high, brow_tilt, forehead, ear, skull, crooked; o ar de repouso: rest_smile, rest_brow, rest_lid, rest_frown}
##   skin, hair, eye (Color) · freckles, blush 0..1 · cut (corte) · hair_len, curl 0..1 · beard 0..1 · bald 0..1
##   species {head, leg, torso, arm, girth, shoulders, hand, foot, neck, ear_point, ear, skull, brow, jaw, nose_wide} (1 = gente comum; ear_point e os do rosto somam)
##   wear {top, hem, sleeve, boots, apron, belt, hat, colors {top, pants, shoe, leather, apron, linen, hat}, dirt, worn}
##   wounds [{part: "arm"/"fore"/"leg"/"shin"/"head"/"face"/"eye", side: "L"/"R", state: "bandage"/"scar", size 0..1}]
##   missing [{limb: "arm"/"leg", side, level, aid: ""/"crutch"/"peg"/"hook"}]  level: braço 0 ombro, 1 cotovelo, 2 punho; perna 0 quadril, 1 joelho, 2 tornozelo

const HEADS := [[0.0, 3.55], [1.0, 3.85], [3.0, 4.6], [6.0, 5.4], [9.0, 6.0], [12.0, 6.5], [15.0, 6.9], [18.0, 7.12]]
const LEG := [[0.0, 0.33], [1.0, 0.36], [3.0, 0.43], [6.0, 0.482], [9.0, 0.505], [12.0, 0.525], [15.0, 0.534], [18.0, 0.532]]
const TALL_M := [[0.0, 0.50], [1.0, 0.76], [3.0, 0.96], [6.0, 1.16], [9.0, 1.34], [12.0, 1.51], [15.0, 1.69], [18.0, 1.755]]
const TALL_F := [[0.0, 0.49], [1.0, 0.75], [3.0, 0.95], [6.0, 1.15], [9.0, 1.33], [12.0, 1.52], [15.0, 1.61], [18.0, 1.625]]


static func at(table: Array, x: float) -> float:
	for i in range(1, table.size()):
		if x <= table[i][0]:
			return lerpf(table[i - 1][1], table[i][1], clampf(inverse_lerp(table[i - 1][0], table[i][0], x), 0.0, 1.0))
	return table[-1][1]


static func soft(a: float, b: float, x: float) -> float:
	return smoothstep(0.0, 1.0, clampf((x - a) / (b - a), 0.0, 1.0))


## Um nível de 0 a 1 em torno do comum: −1..1.
static func off(d: Dictionary, key: String, common := 0.5) -> float:
	var v := float(d.get(key, common))
	return (v - common) / (1.0 - common) if v >= common else (v - common) / common


static func of(data: Dictionary) -> Dictionary:
	var age := float(data.get("age", 30.0))
	var female := String(data.get("sex", "Male")) == "Female"
	var b: Dictionary = data.get("body", {})
	var f: Dictionary = data.get("face", {})
	var sp: Dictionary = data.get("species", {})
	var wear: Dictionary = data.get("wear", {})
	var baby := soft(5.0, 0.7, age)
	var child := soft(18.5, 7.5, age) * (1.0 - baby)
	var young := child + baby
	var grown := soft(10.5, 19.5, age) if female else soft(11.5, 20.0, age)
	var old := soft(46.0, 84.0, age)
	var aged := 0.55 * soft(21.0, 52.0, age) + 0.45 * soft(48.0, 80.0, age) # o rosto e as costas contam a idade antes do corpo
	var lines := 0.6 * soft(45.0, 62.0, age) + 0.4 * soft(58.0, 80.0, age) if female else aged # as rugas do rosto dela só vêm depois dos 45
	var teen := grown * soft(27.0, 18.0, age)
	var tall := float(data.get("height_cm", 0.0)) / 100.0
	if tall <= 0.0:
		tall = at(TALL_F if female else TALL_M, age) - 0.05 * old
	var fat := off(b, "fat")
	var belly := maxf(off(b, "fat_belly", 0.5), 0.0) * 0.9 + maxf(fat, 0.0) * 0.75 + 0.22 * aged * (1.0 - old) # a cintura engrossa na meia-idade
	var hips := maxf(off(b, "fat_hips", 0.5), 0.0) * 0.8 + maxf(fat, 0.0) * (0.75 if female else 0.45)
	var thin := maxf(-fat, 0.0)
	var arms := off(b, "muscle_arms", 0.35) * (1.0 - 0.45 * old)
	var trunk := off(b, "muscle_trunk", 0.35) * (1.0 - 0.45 * old)
	var legs := off(b, "muscle_legs", 0.35) * (1.0 - 0.45 * old)
	var t := {}
	var put := func(key: String, v: float) -> void:
		if absf(v) > 0.015:
			t[key] = float(t.get(key, 0.0)) + v
	put.call("fem" if female else "masc", grown)
	put.call("child", child + 0.34 * teen); put.call("baby", baby); put.call("old", old); put.call("aged", lines)
	put.call("frame", off(b, "frame") * (1.0 - 0.5 * young) + (float(sp.get("shoulders", 1.0)) - 1.0) * 2.2)
	put.call("muscle", (maxf(trunk, arms) if maxf(trunk, arms) > 0.0 else 0.0) * (1.0 - 0.8 * young) * (0.62 if female else 1.0))
	put.call("legs", maxf(legs, 0.0) * (1.0 - 0.7 * young))
	put.call("thin", (thin * 1.5 + maxf(-minf(trunk, arms), 0.0) * 0.35) * (1.0 - 0.5 * young))
	put.call("belly", belly * (1.0 - 0.45 * young)); put.call("hips", hips * (1.0 - 0.5 * young))
	put.call("fatup", maxf(fat, 0.0) * (1.0 - 0.4 * young))
	put.call("preg", float(data.get("pregnancy", 0.0)))
	put.call("cheekfat", maxf(fat, 0.0) * 1.1 - thin * 0.4 + 1.15 * teen - 0.12 * aged + grown * (0.22 + (0.18 + 0.20 * soft(42.0, 22.0, age) if female else 0.06))) # a bochecha não cava nem em quem é magro
	put.call("neck", maxf(fat, 0.0) * 0.8 + maxf(trunk, 0.0) * 0.6 - thin * 0.35 + (float(sp.get("neck", 1.0)) - 1.0) * 2.0)
	var g := 1.0 - 0.75 * young # os traços do adulto aparecem aos poucos: nariz, queixo e testa marcados são de gente crescida
	var soft_face := 1.0 - 0.35 * child - 0.70 * baby # o rosto do bebê é quase o mesmo em todos
	for pair in [["jaw", "jaw"], ["chin", "chin"], ["chin_w", "chin_wide"], ["chin_l", "chin_long"], ["face_w", "wide"], ["mid", "middle"], ["nose_up", "nose_up"], ["nose_tip", "nose_tip"], ["nose_br", "nose_low"],
			["eye_open", "eye_open"], ["eye_deep", "eye_deep"], ["hood", "lid"], ["brow_h", "brow_high"], ["brow_a", "brow_tilt"], ["asym", "crooked"], ["cheek", "cheek"], ["long", "long"], ["nose_l", "nose_long"], ["nose_w", "nose_wide"], ["nose_out", "nose_out"], ["nose_hump", "nose_hump"],
			["eye_big", "eye_big"], ["eye_sep", "eye_apart"], ["eye_tilt", "eye_tilt"], ["lip", "lips"], ["mouth_w", "mouth"], ["brow", "brow"], ["forehead", "forehead"], ["ear", "ear"], ["skull_w", "skull"]]:
		put.call(pair[0], off(f, pair[1]) * soft_face * (g if pair[0] in ["cheek", "nose_w", "jaw", "chin", "chin_w", "chin_l", "long", "nose_l", "nose_out", "nose_hump", "nose_tip", "brow", "eye_deep", "hood"] else 1.0) + float(sp.get(pair[1], 0.0)))
	# maçã larga com queixo e mandíbula estreitos ao mesmo tempo afinam o rosto até virar cunha: os dois juntos têm um limite
	var pinch := maxf(-float(t.get("jaw", 0.0)), 0.0) + maxf(-float(t.get("chin_w", 0.0)), 0.0)
	var most := 1.15 - 0.85 * maxf(float(t.get("cheek", 0.0)), 0.0)
	if pinch > most:
		for key in ["jaw", "chin_w"]:
			if float(t.get(key, 0.0)) < 0.0:
				t[key] = float(t[key]) * most / pinch
	if float(t.get("cheek", 0.0)) > 0.4 and float(t.get("cheekfat", 0.0)) < -0.15: # e o vão sob a maçã não cava até o osso
		t["cheekfat"] = -0.15
	if float(t.get("neck", 0.0)) < -0.04 and age > 12.0:
		t["neck"] = lerpf(-0.04, float(t["neck"]), 0.35)
	put.call("ear_point", float(sp.get("ear_point", 0.0)))
	# medidas: a cabeça e a perna de cada idade; a raça multiplica
	var heads := at(HEADS, age) * pow(tall / at(TALL_F if female else TALL_M, age), 0.45) / float(sp.get("head", 1.0))
	var head := tall / heads
	var leg := clampf(at(LEG, age) * float(sp.get("leg", 1.0)), 0.2, 0.68) * tall
	var torso := maxf(tall - head - leg, tall * 0.18)
	var wide := tall / 1.72 * (1.0 + 0.05 * child + 0.22 * baby) * float(sp.get("girth", 1.0))
	wide *= pow(1.72 / maxf(tall, 0.3), 0.25) if age >= 15.0 else 1.0 # quem é alto não é mais largo na mesma conta
	wide *= 1.0 + (0.085 * off(b, "frame") + 0.045 * maxf(fat, 0.0) - 0.075 * thin - (0.0 if female else 0.03)) * (1.0 - young) # o porte alcança o corpo todo, ombro e quadril
	var arm := tall / 1.72 * (1.0 - 0.03 * child - 0.10 * baby) * float(sp.get("arm", 1.0))
	var size := {"tall": tall, "head": head / 0.232, "leg": leg / 0.915, "torso": torso / 0.573, "wide": wide, "arm": arm,
		"neck": 1.0 - 0.45 * baby - 0.10 * child, "limb": wide * lerpf(1.0, 0.97, child), "hand": tall / 1.72 * float(sp.get("hand", 1.0)) * (1.0 + 0.02 * young), "foot": tall / 1.72 * float(sp.get("foot", 1.0)) * (1.0 + 0.06 * child)}
	var kid := age < 14.0
	var boots := bool(wear.get("boots", true))
	var top := String(wear.get("top", "dress" if female else "tunic")) if age >= 1.0 else "shirt" # quem ainda engatinha usa camisa curta e calça
	var colors: Dictionary = wear.get("colors", {})
	var hue := func(key: String, base: String) -> Color: return colors.get(key, Color(base))
	var skin: Color = data.get("skin", Color("d9a680"))
	var hair: Color = data.get("hair", Color("3a261a"))
	var grey := float(data.get("grey", soft(38.0, 72.0, age)))
	var warm := hair.h if hair.h < 0.9 else 0.0 # azul, verde e rosa de quem os tem ficam como são
	var red := smoothstep(0.085, 0.045, warm) * smoothstep(0.50, 0.72, hair.s) * smoothstep(0.35, 0.60, hair.v) # ruivo é cobre, não vermelho vivo
	hair = Color.from_hsv(lerpf(warm, 0.056, red), lerpf(hair.s, minf(hair.s, 0.64), red), hair.v * (1.0 - 0.36 * red))
	if grey > 0.0 and hair.s > 0.2: # o ruivo e o castanho clareiam para areia antes do branco, nunca para rosa
		hair.h = lerpf(hair.h, maxf(hair.h, 0.095), smoothstep(0.0, 0.45, grey))
		hair.s *= 1.0 - 0.35 * grey
	return {"age": age, "female": female, "traits": t, "size": size, "rest": {"smile": 0.10 + 0.34 * off(f, "rest_smile") * soft_face + 0.12 * child, "brow": 0.45 * off(f, "rest_brow") * soft_face + 0.25 * baby, "lid": 0.24 * off(f, "rest_lid") - 0.10 * young, "frown": 0.20 * maxf(off(f, "rest_frown"), 0.0), "sad": 0.30 * maxf(-off(f, "rest_frown"), 0.0)},
		"stoop": 0.05 + 0.14 * aged + 0.38 * old * (0.4 + 1.2 * float(b.get("stoop", 0.5))) + (0.10 if float(b.get("stoop", 0.5)) > 0.75 else 0.0),
		"top": top, "hem": float(wear.get("hem", 0.0)), "bare": float(wear.get("bare", 0.0)), "visor": bool(wear.get("visor", false)), "drawn": wear.has("front"), "sleeve": float(wear.get("sleeve", 2.0)), "boots": boots, "apron": bool(wear.get("apron", false)),
		"belt": bool(wear.get("belt", true)), "hat": String(wear.get("hat", "")), "extra": wear.get("extra", []), "cut": String(data.get("cut", "short")), "beard": "" if kid else ("long" if float(data.get("beard", 0.0)) > 0.85 else ("full" if float(data.get("beard", 0.0)) > 0.6 else "")), "baby": baby, "infant": age < 1.0, "child": child, "old": old,
		"wounds": data.get("wounds", []), "missing": data.get("missing", []),
		"paint": {"skin_tone": _rgba(fair(skin), clampf(aged * 0.9 + 0.1, 0.0, 1.0)), "hair_tone": _rgba(hair.lerp(Color("d8cfc0"), grey * 0.92), grey),
			"top_tone": _rgba(hue.call("top", "8c8262"), float(wear.get("dirt", 0.15))), "pants_tone": _rgba(hue.call("pants", "5a5346"), float(wear.get("worn", 0.2))),
			"shoe_tone": _rgba(hue.call("shoe", "4a3626"), float(wear.get("print", 0.0))), "leather_tone": _rgba(hue.call("leather", "4e3a2a"), float(wear.get("bare", 0.0))), "apron_tone": _rgba(hue.call("apron", "cfc4ac"), 0.0),
			"hat_tone": _rgba(hue.call("hat", {"straw": "c9ab6a", "felt": "5b4a3a", "hood": "6a5a44"}.get(String(wear.get("hat", "")), "ddd5c2")), float(wear.get("skirt_at", 0.0))), "linen_tone": _rgba(hue.call("linen", "ddd5c2"), 0.0), "eye_tone": _rgba(data.get("eye", Color("4a3524")), float(wear.get("front", 0.0))),
			"marks": Vector4(lines, float(data.get("freckles", 0.0)), float(data.get("blush", 0.45 + 0.3 * young + 0.25 * teen - 0.2 * aged)), 0.0 if kid else float(data.get("beard", 0.0))),
			"marks2": Vector4(lerpf(0.35, 0.95, clampf(0.5 + 0.5 * off(f, "brow") + (0.14 if female else 0.18) - 0.35 * young, 0.0, 1.0)), 0.75 if female else 0.45, float(data.get("bald", 0.0)), float(data.get("ill", 0.0))),
			"scar": _scar(data.get("wounds", []))}}


## A pele clara ao sol virava giz: nenhuma pele devolve tanta luz quanto as cores mais claras do catálogo. Só nelas, menos claro e mais vermelho e
## amarelo; do tom médio para baixo nada muda, nem as cores que não são de pele de gente (forma de poder).
static func fair(skin: Color) -> Color:
	if skin.r < skin.g or skin.g < skin.b:
		return skin
	var much := smoothstep(0.62, 0.88, skin.get_luminance())
	return Color(skin.r * lerpf(1.0, 0.915, much), skin.g * lerpf(1.0, 0.815, much), skin.b * lerpf(1.0, 0.735, much), skin.a)


static func _rgba(c: Color, a: float) -> Color:
	return Color(c.r, c.g, c.b, a)


## A cicatriz do rosto no desenho dele: (coluna, linha, tamanho; o sinal do tamanho diz o lado).
static func _scar(wounds: Array) -> Vector4:
	for w in wounds:
		if String(w.get("state", "")) == "scar" and String(w.get("part", "")) == "face":
			var size := lerpf(0.07, 0.14, float(w.get("size", 0.5)))
			return Vector4(float(w.get("at", 0.24)), float(w.get("up", 0.50)), size if String(w.get("side", "L")) == "L" else -size, float(w.get("turn", 0.4)))
	return Vector4.ZERO
