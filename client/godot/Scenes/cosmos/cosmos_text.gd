extends RefCounted
## #689: as palavras da visão do cosmos: medidas que cabem na cabeça e a ficha de cada coisa, só com o que o servidor disse.

const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const Names := preload("res://Scenes/cosmos/cosmos_names.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")

const KINDS := {"star": "Estrela", "whiteDwarf": "Anã branca", "neutron": "Estrela de nêutrons", "blackHole": "Buraco negro", "rocky": "Planeta rochoso",
	"gasGiant": "Gigante gasoso", "iceGiant": "Gigante de gelo", "moon": "Lua", "dwarf": "Planeta anão", "asteroid": "Asteroide", "comet": "Cometa"}
const EVENTS := {"solarStorm": "Tempestade solar", "meteorShower": "Chuva de meteoros", "supernova": "Supernova", "impact": "Impacto", "comet": "Passagem de cometa",
	"solarEclipse": "Eclipse do sol", "lunarEclipse": "Eclipse da lua", "worldEnd": "Fim de um mundo", "arrival": "Chegada de viajantes"}
const EVENT_TYPES := {"total": "total", "annular": "anular", "partial": "parcial", "penumbral": "penumbral", "surface": "com cratera", "airburst": "explosão no ar", "supernova": "a estrela explode",
	"stellarExpansion": "a estrela incha", "giantImpact": "impacto gigante", "tidalBreakup": "rasgado pela maré"}
const TODAY_MS := 8.64e7
const MAX_EVENTS := 5
const LAYERS := {"troposphere": "troposfera", "stratosphere": "estratosfera", "mesosphere": "mesosfera", "thermosphere": "termosfera", "exosphere": "exosfera"}
const GASES := {"N2": "nitrogênio", "O2": "oxigênio", "Ar": "argônio", "CO2": "gás carbônico", "H2": "hidrogênio", "He": "hélio", "CH4": "metano", "NH3": "amônia", "H2O": "vapor de água", "SO2": "dióxido de enxofre", "CO": "monóxido de carbono", "O": "oxigênio atômico", "Na": "sódio"}
const MAX_GASES := 3
const NO_LANDING := "Ainda não é possível pousar em outros planetas" ## quem conduz alguém só ouve isto: o motivo é coisa a descobrir (#1377)
const UNKNOWN := "Ainda não se sabe mais sobre este lugar"
## #1376: onde não há chão, o motivo é da física, não do jogo.
const NO_GROUND := {"star": "impossível: é plasma, sem chão, e nada resiste ao calor", "whiteDwarf": "impossível: a gravidade esmaga qualquer nave", "neutron": "impossível: a gravidade desfaz qualquer matéria",
	"blackHole": "impossível: quem cruza o horizonte não volta", "gasGiant": "impossível: é gás até o fundo, sem chão, e a pressão esmaga", "iceGiant": "impossível: é gás e fluido até o fundo, sem chão, e a pressão esmaga"}
const STAGES := {"tremors": "tremores", "sharedSky": "céu compartilhado", "contact": "contato", "merge": "fusão", "resolved": "resolvida"}
const YEAR_MS := 3.15576e10


## Número com vírgula e no máximo duas casas úteis: "1,5", "384".
static func number(x: float) -> String:
	var size := absf(x)
	if size >= 1000.0:
		var digits := str(int(round(x)))
		var out := ""
		for i in digits.length():
			if i > 0 and (digits.length() - i) % 3 == 0 and digits[i - 1] != "-":
				out += "."
			out += digits[i]
		return out
	var text := "%.0f" % x if size >= 100.0 else ("%.1f" % x if size >= 10.0 else "%.2f" % x)
	if text.contains("."):
		text = text.rstrip("0").rstrip(".")
	return text.replace(".", ",")


static func length(m: float) -> String:
	if m < 1000.0:
		return number(m) + " m"
	if m < 1.0e9:
		return number(m / 1000.0) + " km"
	if m < 0.1 * M.AU:
		return number(m / 1.0e9) + " milhões de km"
	if m < 0.2 * M.LIGHT_YEAR:
		return number(m / M.AU) + " UA"
	var years := m / M.LIGHT_YEAR
	if years < 1.0e4:
		return number(years) + " anos-luz"
	if years < 1.0e6:
		return number(years / 1000.0) + " mil anos-luz"
	return number(years / 1.0e6) + " milhões de anos-luz"


static func span(ms: float) -> String:
	var t := absf(ms)
	if t < 1000.0:
		return number(t) + " ms"
	if t < 3.6e6:
		return number(t / 60000.0) + " min"
	if t < 1.728e8:
		return number(t / 3.6e6) + " h"
	if t < 2.0 * YEAR_MS:
		return number(t / 8.64e7) + " dias"
	return number(t / YEAR_MS) + " anos"


## #1376: por que a câmera não desce até o chão deste corpo. `ours` = o planeta que tem mapa.
static func landing(b: Dictionary, name: String, ours: String) -> String:
	if NO_GROUND.has(b.kind):
		return "Pousar em %s é %s." % [name, NO_GROUND[b.kind]]
	return "Ainda não é possível pousar em %s: por enquanto o jogo só tem o chão de %s." % [name, ours]


## Pouso possível, impossível por natureza, ou ainda não feito.
static func landing_line(b: Dictionary, is_map: bool) -> String:
	if is_map:
		return "sim: aproxime até o mapa"
	return NO_GROUND.get(b.kind, "ainda não é possível pousar aqui (limite do jogo hoje)")


static func gases(air: Dictionary) -> String:
	var list: Array = air.get("gases", []).filter(func(g) -> bool: return g is Dictionary and g.get("gas") is String and (g.get("share") is float or g.get("share") is int))
	list.sort_custom(func(a, b) -> bool: return a.share > b.share)
	return ", ".join(list.slice(0, MAX_GASES).map(func(g) -> String: return "%s %s%%" % [GASES.get(g.gas, g.gas), number(float(g.share) * 100.0)]))


## `watching` = quem só observa, sem personagem: vê também o ar, a zona habitável, quem mora lá e por que não se pousa.
static func body(b: Dictionary, model, events: Array, now_ms: float, watching := true) -> Array:
	var lines: Array = []
	lines.append(["Raio", length(b.radius)])
	if b.temp_k > 0.0:
		lines.append(["Temperatura", number(b.temp_k) + " K" if b.kind in Read.STARS else "%d °C" % roundi(b.temp_k - 273.15)])
	if b.gravity > 0.0 and b.radius > 2.0e5:
		lines.append(["Gravidade", number(b.gravity / 9.80665) + " g"])
	if b.a > 0.0:
		lines.append(["Órbita", length(b.a)])
		lines.append(["Ano", span(b.period_ms)])
	if b.rotation_ms != 0.0:
		lines.append(["Dia", span(b.rotation_ms) + (" (ao contrário)" if b.rotation_ms < 0.0 else "")])
	if not b.air.is_empty():
		var names: Array = []
		for layer in b.air.layers:
			if layer is Dictionary and layer.has("id"):
				names.append(LAYERS.get(layer.id, str(layer.id)))
		lines.append(["Pressão do ar", number(b.air.pressure) + " atm"])
		if watching and gases(b.air) != "":
			lines.append(["Ar", gases(b.air)])
		if not names.is_empty():
			lines.append(["Camadas", ", ".join(names)])
	if watching and b.habitable:
		lines.append(["Zona habitável", "sim"])
	if watching and not b.life.is_empty():
		lines.append(["Quem mora lá", "%s habitantes" % number(b.life.people)])
	if model.data.surfaces.get(b.id, {}).get("drawn", false):
		lines.append(["Superfície", "ilustrativa"]) # o servidor não a descreve: o relevo é sorteio do cliente
	var moons := 0
	for id in model.system.order:
		if model.body(id).parent == b.id:
			moons += 1
	if moons > 0:
		lines.append(["Planetas e outros" if b.is_star else "Luas", str(moons)])
	if not b.rings.is_empty():
		lines.append(["Anéis até", length(b.rings.outer)])
	var is_map: bool = model.at_home() and model.system_id == model.data.universe.system and b.id == model.data.universe.body
	if watching or is_map:
		lines.append(["Pouso", landing_line(b, is_map)])
	else:
		lines.append(["Pouso", NO_LANDING])
		lines.append(["Mais", UNKNOWN])
	lines.append_array(happening(events.filter(func(e: Dictionary) -> bool: return e.body == b.id or (e.source == model.system_id and b.id == model.system.star)), now_ms))
	return lines


## O nome do acontecimento, com o que o distingue: "Eclipse do sol (parcial)", "Passagem de cometa: Halley".
static func event_name(e: Dictionary) -> String:
	var out: String = EVENTS.get(e.kind, "Acontecimento no céu")
	if EVENT_TYPES.has(e.type):
		out += " (%s)" % EVENT_TYPES[e.type]
	return out + (": " + e.name if e.name != "" else "")


## As linhas da ficha: o que está em curso, o que foi hoje e o que já se sabe que vem.
static func happening(events: Array, now_ms: float) -> Array:
	var lines: Array = []
	for e in events:
		if now_ms >= e.start_ms and now_ms <= e.end_ms:
			lines.append(["Agora", event_name(e)])
		elif now_ms > e.end_ms and now_ms - e.start_ms < TODAY_MS:
			lines.append(["Hoje", event_name(e)])
		elif now_ms < e.start_ms and now_ms >= e.warning_ms and e.kind != "arrival": # #1181: quem vem ninguém daqui espera; o painel de administrador é que diz
			lines.append(["Em " + span(e.start_ms - now_ms), event_name(e)])
	return lines.slice(0, MAX_EVENTS)


static func star(s: Dictionary, events: Array = [], now_ms := 0.0) -> Array:
	var lines := [["Tipo", KINDS.get(s.kind, s.kind) + (" " + s["class"] if s["class"] != "" and s.kind == "star" else "")]]
	if s.temp_k > 0.0:
		lines.append(["Temperatura", number(s.temp_k) + " K"])
	lines.append(["Raio", length(s.radius)])
	lines.append(["Brilho", number(s.luminosity) + " do nosso sol"])
	lines.append(["Distância", length(M.length(s.pos))])
	lines.append_array(happening(events.filter(func(e: Dictionary) -> bool: return e.source == s.id), now_ms))
	return lines


static func universe(u: Dictionary, all: Array, incursions: Array, home_id := "", ours := "") -> Array:
	var lines := []
	var parent := ""
	for other in all:
		if other.id == u.parent:
			parent = Names.universe(other, home_id, ours)
	if u.kind == "branch":
		lines.append(["Linha do tempo", "ramo de " + parent if parent != "" else "ramo"])
		lines.append(["Separou-se no ano", number(floorf(u.diverge_ms / YEAR_MS) + 1.0)])
	else:
		lines.append(["Linha do tempo", "origem própria"])
	lines.append(["Agora no ano", number(floorf(u.now_ms / YEAR_MS) + 1.0)])
	lines.append(["Estabilidade", number(u.stability * 100.0) + "%"])
	lines.append(["Âncoras", number(u.anchors)])
	if not u.packs.is_empty():
		lines.append(["Conteúdo", ", ".join(u.packs.map(func(p): return str(p)))])
	for i in incursions:
		if i.a == u.id or i.b == u.id:
			lines.append(["Incursão", "%s (%s%%)" % [STAGES.get(i.stage, i.stage), number(i.progress * 100.0)]])
	return lines
