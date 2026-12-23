extends RefCounted
## #305: a fé e o dom de uma pessoa em texto, com o que o motor manda (`faith` da ficha e das metas): "Fé: Devota · Dom: Benzer (pronto)".


static func line(faith: Dictionary) -> String:
	var parts: Array[String] = ["Fé: %s" % String(faith.get("label", ""))]
	for gift in faith.get("gifts", []) if faith.get("gifts") is Array else []:
		parts.append("Dom: %s (%s)" % [String(gift.get("name", "")), rest(int(gift.get("readyInMs", 0)))])
	return " · ".join(parts)


## "pronto", "descansa 40 min" ou "descansa 5 h": a recarga do dom em tempo do mundo, arredondada para cima.
static func rest(ms: int) -> String:
	if ms <= 0:
		return "pronto"
	var minutes := ceili(ms / 60000.0)
	return "descansa %d min" % minutes if minutes < 60 else "descansa %d h" % ceili(minutes / 60.0)
