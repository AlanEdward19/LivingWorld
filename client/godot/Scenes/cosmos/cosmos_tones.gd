extends RefCounted
## #689: as cores de um corpo. O motor diz as do ar; as do chão saem do que ele diz do corpo (densidade, frio, ar) por regra geral.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const ICE_DENSITY := 2450.0 ## kg/m³: abaixo disto e frio, a crosta é gelo
const ICE_TEMP_K := 170.0
const THICK_ATM := 1.2


static func density(b: Dictionary) -> float:
	return b.mass / (4.18879 * pow(b.radius, 3.0)) if b.radius > 0.0 else 0.0


static func icy(b: Dictionary) -> bool:
	if b.kind in ["comet", "gasGiant", "iceGiant"] or b.is_star:
		return false
	return b.mass > 0.0 and density(b) < ICE_DENSITY and b.temp_k > 0.0 and b.temp_k < ICE_TEMP_K


## [cor principal, cor escura, terceira]: gigantes mostram o ar (é só o que se vê); rocha com ar fino pega a poeira dele; sem ar, a
## rocha vai do cinza ao castanho e o gelo do branco ao azulado, um tom por corpo.
static func of(b: Dictionary) -> Array[Color]:
	var air: Array = b.air.get("colors", [])
	var out: Array[Color] = []
	if b.kind in ["gasGiant", "iceGiant"]:
		if air.size() >= 3:
			out.assign([air[1], air[2], air[0]])
		return out
	if b.is_star:
		return out
	if b.kind == "comet":
		out.assign([Color(0.62, 0.79, 1.0), Color(1.0, 0.78, 0.52)])
		return out
	var tone := M.seed01(b.id, 11)
	var light := lerpf(0.75, 1.25, M.seed01(b.id, 12))
	if icy(b):
		out.assign([Color(0.60, 0.62, 0.62).lerp(Color(0.44, 0.52, 0.60), tone) * light, Color(0.30, 0.22, 0.16).lerp(Color(0.16, 0.20, 0.27), tone)])
	elif air.size() > 0 and b.air.pressure < THICK_ATM:
		var dust: Color = air[0]
		var deep := clampf(1.0 - b.air.pressure * 4.0, 0.0, 1.0) # ar fino: a cor dele É a poeira do chão
		out.assign([Color(0.30, 0.26, 0.22).lerp(dust * Color(1.15, 0.72, 0.52), deep), Color(0.12, 0.10, 0.09).lerp(dust * Color(0.42, 0.24, 0.18), deep)])
	elif air.size() > 0:
		out.assign([air[0], air[0] * 0.5])
	else:
		var hot := smoothstep(500.0, 1100.0, b.temp_k)
		var grey := Color(0.29, 0.275, 0.26).lerp(Color(0.36, 0.25, 0.16), tone * tone)
		out.assign([grey.lerp(Color(0.20, 0.12, 0.09), hot) * light, Color(0.10, 0.092, 0.085)])
	return out
