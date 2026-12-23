extends RefCounted
## Paleta do terreno e da vegetação pela estação e pelo tempo do escopo (AD-170 `climate`, AD-180 `climate.weather`): primavera
## mais verde, verão como o terreno é (seca: amarelado), outono alaranjado, inverno pálido; neve no chão só quando o motor diz
## (`weather.ground == "snow"` / `snowCm`), chão molhado, lama e congelado pelo `weather.ground`. Só apresentação: estação,
## temperatura e tempo vêm do servidor; o cliente só escolhe a cor. Sem `weather` (tempo desligado), nada de neve nem lama.

const Look := preload("res://Scenes/render/weather_look.gd")
const Palette := preload("res://Scenes/render/palette.gd") ## #452: toda cor de chão e copa sai daqui no teto de saturação

const SNOW := Look.SNOW
const DRY := Color("b8a05a")
const AUTUMN_LEAVES: Array[Color] = [Color("c8702a"), Color("b84a2a"), Color("d8a03a"), Color("8a5a2a")]


static func weather_of(climate: Dictionary) -> Dictionary:
	return climate.get("weather", {}) if climate.get("weather") is Dictionary else {}


## Neve caindo agora (o motor diz `precipitation: snow`).
static func snowing(climate: Dictionary) -> bool:
	return String(weather_of(climate).get("precipitation", "")) == "snow"


## Quanto o chão está coberto de neve (0..1), pelo `snowCm` e pelo `ground` do motor.
static func snow_cover(climate: Dictionary) -> float:
	return Look.snow_cover(weather_of(climate))


static func season_key(climate: Dictionary) -> String:
	return String(climate.get("season_key", "")) if not climate.is_empty() else ""


static func drought(climate: Dictionary) -> bool:
	return bool(climate.get("drought", false)) or bool(weather_of(climate).get("drought", false))


## Cor do chão: `paved` = rua/caminho (a estação não muda, o tempo sim); `water` = leito de rio (não muda).
static func ground(base: Color, climate: Dictionary, paved: bool = false, water: bool = false) -> Color:
	var earth := Palette.earthy(base)
	if climate.is_empty() or water:
		return earth
	var color := earth if paved else _season(earth, climate)
	var weather := weather_of(climate)
	return Palette.muted(Look.ground_tint(color, String(weather.get("ground", "dry")), float(weather.get("snow_cm", 0.0)),
		bool(weather.get("frost", false)), not paved))


## #450: só a parte afim de `ground` (estação e chão do tempo, sem `earthy`/`muted`): por canal, `cor * a + b`. O terreno contínuo a
## leva ao shader como dois uniformes e aplica o teto de saturação da `Palette` lá, sobre a base já `earthy` do vértice.
static func ground_affine(color: Color, climate: Dictionary) -> Color:
	if climate.is_empty():
		return color
	var weather := weather_of(climate)
	return Look.ground_tint(_season(color, climate), String(weather.get("ground", "dry")), float(weather.get("snow_cm", 0.0)),
		bool(weather.get("frost", false)), true)


static func _season(base: Color, climate: Dictionary) -> Color:
	var dry := drought(climate)
	match season_key(climate):
		"spring":
			return base.lerp(Color("74c050"), 0.18)
		"summer":
			return base.lerp(DRY, 0.45) if dry else base
		"autumn":
			return base.lerp(Color("a8803a"), 0.32 if not dry else 0.5)
		"winter":
			return base.lerp(Color("8a8a78"), 0.4)
	return base.lerp(DRY, 0.4) if dry else base


## AD-189: folhagem que o motor diz ({fraction, phase, turning}); {} = o motor não mandou (tempo desligado, servidor antigo).
static func foliage_of(climate: Dictionary) -> Dictionary:
	var f = weather_of(climate).get("foliage")
	return f if f is Dictionary and not f.is_empty() else {}


## Copa das árvores pela folhagem do motor (AD-189): a cor do outono (por árvore, `roll` estável 0..1) entra com o quanto a copa
## já virou (`turning`), a copa nua fica cinza de galho, neve só com neve no chão, seca amarela. Sem folhagem do motor, a cor de
## verão: nada de estação inventada. #871: a conífera (`evergreen`) não vira nem rareia: só a seca e a neve mexem na cor dela.
static func crown(base: Color, climate: Dictionary, roll: float, evergreen := false) -> Color:
	return Palette.muted(_crown(base, climate, roll, evergreen))


static func _crown(base: Color, climate: Dictionary, roll: float, evergreen: bool) -> Color:
	if climate.is_empty():
		return base
	var cover := snow_cover(climate)
	if cover > 0.0:
		return base.lerp(SNOW, 0.6 * cover)
	var leaves := foliage_of(climate)
	if leaves.is_empty() or evergreen:
		return base.lerp(DRY, 0.35) if drought(climate) else base
	var color := base.lerp(DRY, 0.35) if drought(climate) else base
	var turning := clampf(float(leaves.get("turning", 0.0)), 0.0, 1.0)
	color = color.lerp(AUTUMN_LEAVES[int(roll * AUTUMN_LEAVES.size()) % AUTUMN_LEAVES.size()], 0.75 * turning)
	if String(leaves.get("phase", "")) == "budding":
		color = color.lerp(Color("8fd060"), 0.3)
	return color.lerp(Color("5a5a4a"), 1.0 - clampf(float(leaves.get("fraction", 1.0)), 0.0, 1.0)) # rala: aparece o galho


## AD-189: tamanho da copa de folhas pela folhagem do motor: cheia 1, rala menor; sem dado do motor, 1. #871: abaixo de `LEAFLESS` não há copa
## (o cone cinza lia como uma pedra): fica só o esqueleto de galhos, que já aparece entre as folhas ralas abaixo de `THIN`.
const BARK := Color("6a5a48")
const LEAFLESS := 0.12
const THIN := 0.6
const BARE_CROWN := 0.65
static func crown_scale(climate: Dictionary) -> float:
	var leaves := foliage_of(climate)
	if leaves.is_empty():
		return 1.0
	return lerpf(BARE_CROWN, 1.0, clampf(float(leaves.get("fraction", 1.0)), 0.0, 1.0))


## #871: quanto de folha a folhosa tem agora (1 cheia, 0 nua); sem folhagem do motor, cheia.
static func leaf_fraction(climate: Dictionary) -> float:
	return clampf(float(foliage_of(climate).get("fraction", 1.0)), 0.0, 1.0)


## #871: a cor dos galhos da folhosa: casca cinza-parda, com a neve do motor por cima.
static func branch(climate: Dictionary) -> Color:
	return Palette.muted(BARK.lerp(SNOW, 0.45 * snow_cover(climate)))


## Texto do relógio do topo: "Verão · 24 °C · seca" (temperatura da hora quando o motor manda o tempo do dia).
static func hud_text(climate: Dictionary) -> String:
	if climate.is_empty():
		return ""
	var names := {"winter": "Inverno", "spring": "Primavera", "summer": "Verão", "autumn": "Outono"}
	var weather := weather_of(climate)
	var temperature := float(weather.get("now_c", climate.temperature)) if not weather.is_empty() else float(climate.temperature)
	var text := "%s · %d °C" % [String(names.get(season_key(climate), season_key(climate).capitalize())), roundi(temperature)]
	if drought(climate):
		text += " · seca"
	return text
