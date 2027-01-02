extends RefCounted
## #1192: o trajeto que o motor deu ao corpo movido por um impacto (`thrown` do observável, #1191): onde ele está em cada instante do relógio do
## mundo. Funções puras, a mesma conta do motor (`Impacts.At`); o desenho nunca sai dela.

const Grid := preload("res://Scenes/grid.gd")


static func parse(raw: Variant) -> Dictionary:
	if not raw is Dictionary or not raw.get("legs") is Array:
		return {}
	var legs: Array = []
	for leg in raw.legs:
		legs.append({"kind": String(leg.get("kind", "slide")), "end": float(leg.get("endMs", 0)), "x": float(leg.get("x", 0)), "y": float(leg.get("y", 0)),
			"h": float(leg.get("h", 0)), "apex": float(leg.get("apex", 0)), "wall": bool(leg.get("wall", false))})
	return {"how": String(raw.get("how", "fall")), "cause": String(raw.get("cause", "")), "said": String(raw.get("said", "")), "color": String(raw.get("color", "")), "start": float(raw.get("startMs", 0)), "land": float(raw.get("landMs", 0)),
		"up": float(raw.get("upMs", 0)), "way": Vector2(float(raw.get("wayX", 0)), float(raw.get("wayY", 0))), "speed": float(raw.get("speed", 0)),
		"x": float(raw.get("x", 0)), "y": float(raw.get("y", 0)), "h": float(raw.get("h", 0)), "legs": legs, "out": bool(raw.get("out", false))}


## {at: células, h: metros acima do chão, kind: trecho em curso ("" parado), leg: índice dele}
static func at(path: Dictionary, now_ms: float) -> Dictionary:
	var from := Vector2(path.x, path.y)
	var h: float = path.h
	var start: float = path.start
	for i in path.legs.size():
		var leg: Dictionary = path.legs[i]
		var to := Vector2(leg.x, leg.y)
		if now_ms >= leg.end:
			from = to
			h = leg.h
			start = leg.end
			continue
		var k := clampf((now_ms - start) / maxf(leg.end - start, 1.0), 0.0, 1.0)
		var s := k * (2.0 - k) if leg.kind == "slide" and not leg.wall else k
		return {"at": from.lerp(to, s), "h": lerpf(h, leg.h, k) + 4.0 * leg.apex * k * (1.0 - k), "kind": leg.kind, "leg": i}
	return {"at": from, "h": h, "kind": "", "leg": path.legs.size()}


static func ending(path: Dictionary) -> Vector2:
	return Vector2(path.x, path.y) if path.legs.is_empty() else Vector2(path.legs[-1].x, path.legs[-1].y)


## Caiu ou foi lançado (vai ao chão)? Quem só balança ou dá passos segue de pé.
static func falls(path: Dictionary) -> bool:
	return path.how in ["fall", "throw"]
