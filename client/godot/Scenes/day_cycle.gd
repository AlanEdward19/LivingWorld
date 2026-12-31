extends Node
## Ciclo dia/noite dirigido pelo relógio do servidor: o cliente só interpola entre as leituras de
## `/simulation/status` (tick = hora do mundo; o tamanho do dia vem de `GET /world/calendar`). Pausado, o céu para onde o servidor parou.
## AD-180: nascer e pôr do sol vêm do tempo do dia do motor (`weather.sunriseHour/sunsetHour`, pela latitude e o dia do ano);
## sem tempo, 5 h e 19 h de sempre. Chuva e tempestade encobrem a luz; onda de calor/frio muda a cor dela.

const CLOCK_HOURS := 24.0 ## a luz e o relógio de parede sempre usam 24 h; o calendário do mundo só fixa quantos ticks formam um dia

var sun: DirectionalLight3D
var environment: Environment
var window_material: StandardMaterial3D
var lamp_material: StandardMaterial3D
var lamp_glow ## #540: a luz dos lampiões na rua (`render/lamp_glow.gd`); nulo nos testes que só olham a luz
var backdrop ## #540: o céu e o horizonte desenhados (`render/sky_backdrop.gd`); nulo nos testes que só olham a luz

var sky_light ## #1320: o céu que ilumina e a gradação (`render/sky_light.gd`); nasce em `bind`
var shade ## #1091: a sombra das nuvens (`render/cloud_shade.gd`); nulo nos testes que só olham a luz

const Detail := preload("res://Scenes/render/material_detail.gd")
const SkyLight := preload("res://Scenes/render/sky_light.gd")
const Look := preload("res://Scenes/render/weather_look.gd")
const CalendarText := preload("res://Scenes/calendar_text.gd") ## #557: o ano da tela conta a partir de 1
const DEFAULT_SUNRISE := 5.0
const DEFAULT_SUNSET := 19.0
const GOLDEN_LIGHT := 0.6 ## #644: abaixo desta luz (`daylight()`) o sol está baixo e a cena é dourada (`grade`); é o amanhecer/entardecer
const TWILIGHT_MAX_HOURS := 1.0 ## #644: o crepúsculo civil não passa de ~1 h, mesmo no verão de dias longos

var air := {"golden": 0.0, "cover": CLEAR_COVER, "sun": Vector3.UP, "light": 0.0} ## #1320: o que os feixes de luz leem (`render/air_light.gd`)
var hour := 9.0 ## hora do dia, 0–24
var sunrise := DEFAULT_SUNRISE ## hora do nascer do sol (do motor)
var sunset := DEFAULT_SUNSET
var sky := {"dim": 0.0, "tint": Color(1, 1, 1)} ## céu encoberto e cor da luz pelo tempo
var hours_per_day := 24.0 ## vem de GET /world/calendar
var days_per_month := 30
var months_per_year := 12
var _tick := 0.0
var _ticks_per_second := 1.0
var _paused := true
var _synced_at := 0.0
var _error := 0.0 ## #241: com o tempo acelerado, o erro entre o céu e o motor se dilui em vez de saltar (sol sem trancos)
var _synced_once := false
## #1466: o tempo corrido. Acima de meio dia por segundo o dia e a noite se alternariam na tela inteira (clarão a mais de 3 por segundo é risco
## para quem tem epilepsia fotossensível): a luz para numa hora clara e suave, e quem conta o tempo é a data. Volta abaixo de `LAPSE_BACK`, para
## a velocidade medida que oscila em volta do limite não ligar e desligar.
var steady := false
var _returning := false ## saindo do tempo corrido: a luz anda até a hora do relógio em vez de saltar
const LAPSE_DAYS := 0.5 ## dias de mundo por segundo
const LAPSE_BACK := 0.35 ## o pulo comum (8 h/s, um terço de dia) fica abaixo: segue com o dia e a noite
const LAPSE_HOUR := 10.0
const LAPSE_EASE := 6.0 ## horas de luz por segundo até a hora fixa
var _stopped_at := 0.0 ## o tique em que o tempo começou a correr
const SMOOTH_RATE := 2.0 ## horas de mundo por segundo a partir das quais a leitura do motor corrige aos poucos
const SMOOTH_MAX_ERROR := 3.0 ## erro maior que isto (horas) é salto de verdade (carga, outro mundo): corrige de uma vez


func bind(p_sun: DirectionalLight3D, p_environment: Environment, p_window_material: StandardMaterial3D, p_lamp_material: StandardMaterial3D = null) -> void:
	sun = p_sun
	environment = p_environment
	window_material = p_window_material
	lamp_material = p_lamp_material
	environment.adjustment_enabled = true # #452: gradação leve (saturação e contraste pela hora), ligada uma vez
	sky_light = SkyLight.new(environment)
	SkyLight.Levels.watch(_on_level)
	_apply()


## #1320: a paleta e o céu de luz acompanham as Opções também com o relógio parado.
func _on_level(key: String) -> void:
	if key in ["grade", "sky_light"]:
		_apply()


## Calendário do cenário (`GET /world/calendar`): quantos ticks formam dia, mês e ano.
func set_calendar(calendar: Dictionary) -> void:
	hours_per_day = float(calendar.get("hoursPerDay", hours_per_day))
	days_per_month = int(calendar.get("daysPerMonth", days_per_month))
	months_per_year = int(calendar.get("monthsPerYear", months_per_year))


## Tempo do dia do motor (AD-180): sol e céu. {} = volta ao padrão.
func set_weather(weather: Dictionary) -> void:
	var rise := float(weather.get("sunrise", -1.0))
	var set_hour := float(weather.get("sunset", -1.0))
	var valid := rise >= 0.0 and set_hour > rise
	valid = valid and not steady
	sunrise = rise if valid else DEFAULT_SUNRISE
	sunset = set_hour if valid else DEFAULT_SUNSET
	sky = Look.sky(weather)
	_haze = Look.haze_reach(weather)
	_snow = Look.snow_cover(weather)
	if sky_light != null:
		sky_light.soak(Detail.wetness(weather))
	_apply()


## `long`: o ritmo pedido é dos longos (`TimeRuler.is_long`), seja qual for a velocidade conseguida.
func sync(tick: float, ticks_per_second: float, paused: bool, calendar: Dictionary = {}, long := false) -> void:
	if not calendar.is_empty():
		set_calendar(calendar)
	var smooth := _synced_once and not paused and not _paused and ticks_per_second >= SMOOTH_RATE and _ticks_per_second >= SMOOTH_RATE \
		and absf(tick - _tick) <= SMOOTH_MAX_ERROR
	var was := steady
	steady = not paused and (long or ticks_per_second / hours_per_day > (LAPSE_BACK if steady else LAPSE_DAYS))
	if steady and not was:
		_stopped_at = _tick
	if steady:
		_flash = 0.0
	_returning = (was or _returning) and not steady
	_synced_once = true
	_ticks_per_second = ticks_per_second
	_paused = paused
	_synced_at = Time.get_ticks_msec() / 1000.0
	if held_hour >= 0.0:
		_tick = tick
		return
	if steady:
		_error = 0.0
		_tick = tick
		_apply()
		return
	if smooth and not was:
		_error = tick - _tick
		return
	_error = 0.0
	_tick = tick
	if not _returning:
		hour = _hour_of(tick)
	_apply()


func advance(seconds: float) -> void:
	if held_hour >= 0.0 or _paused and not _returning:
		return
	if _paused:
		_return(seconds)
		_apply()
		return
	_tick += seconds * _ticks_per_second
	if steady:
		if hour != LAPSE_HOUR:
			hour = move_toward(hour, LAPSE_HOUR, LAPSE_EASE * seconds)
			_apply()
		return
	if _error != 0.0:
		var fix := _error * minf(1.0, seconds * 4.0) # a diferença com o motor some em ~meio segundo
		_tick += fix
		_error -= fix
	if _returning:
		_return(seconds)
	else:
		hour = _hour_of(_tick)
	_apply()


## O relógio do que gira no céu (`cosmos_host.gd`): parado no tempo corrido.
func sky_tick() -> float:
	return _stopped_at if steady else _tick


func _return(seconds: float) -> void:
	var left := wrapf(_hour_of(_tick) - hour, -CLOCK_HOURS / 2.0, CLOCK_HOURS / 2.0)
	var pace := LAPSE_EASE + (0.0 if _paused else _ticks_per_second / hours_per_day * CLOCK_HOURS) # o relógio também anda
	var step := minf(absf(left), pace * seconds)
	hour = fposmod(hour + signf(left) * step, CLOCK_HOURS)
	_returning = absf(left) > step


## A hora do relógio, que no tempo corrido (e na volta dele) não é a da luz.
func _clock_hour() -> float:
	return _hour_of(_tick) if steady or _returning else hour


func _process(delta: float) -> void:
	advance(delta)
	if sky_light != null and not sky_light.settled():
		sky_light.step(delta)


## #1320: onde a câmera está ("" ao ar livre, "indoors", "cave"): a paleta da gradação muda aos poucos.
func set_place(where: String) -> void:
	if sky_light != null and sky_light.place != where:
		sky_light.place = where
		_apply()


## 0 = noite plena, 1 = meio-dia.
func _hour_of(tick: float) -> float:
	return fmod(tick, hours_per_day) / hours_per_day * CLOCK_HOURS


## Ano, mês e dia do tick como a tela os mostra (todos a partir de 1; o ano pela regra única de `calendar_text.gd`, #557), pelo
## calendário que o servidor informou.
func date_parts(tick: float) -> Dictionary:
	var day_index := int(tick / hours_per_day)
	var days_per_year := days_per_month * months_per_year
	return {
		"year": CalendarText.year(day_index / days_per_year),
		"month": (day_index % days_per_year) / days_per_month + 1,
		"day": day_index % days_per_month + 1,
	}


## #535: a data do relógio que a tela mostra, do mesmo `_tick` da hora (`clock_text`). Com a data do último status e a hora suavizada,
## o pulo (8 h/s) mostrava "Dia 1 · 03:06" já no dia 2. Antes do 1º `sync`, a do status.
func shown_date(status_tick: float) -> Dictionary:
	return date_parts(_tick if _synced_once else status_tick)


## 0 = noite plena, 1 = meio-dia; o arco vai do nascer ao pôr do sol do motor.
func daylight() -> float:
	return clampf(sin(_arc()) * 1.5 + 0.1, 0.0, 1.0) if not _night() else 0.0


func _arc() -> float:
	return (hour - sunrise) / (sunset - sunrise) * PI


func _night() -> bool:
	return hour < sunrise or hour >= sunset


## #644: horas de "Amanhecer"/"Entardecer": o tempo em que a luz da cena (`daylight()`) fica abaixo de GOLDEN_LIGHT depois do nascer
## e antes do pôr do motor (inverno ~51 min, 7,9 h de sol), no máximo TWILIGHT_MAX_HOURS. Rótulo e luz saem dos mesmos números.
func twilight_hours() -> float:
	var golden_arc := asin((GOLDEN_LIGHT - 0.1) / 1.5) # sin(arco) * 1,5 + 0,1 = GOLDEN_LIGHT
	return minf(TWILIGHT_MAX_HOURS, golden_arc / PI * (sunset - sunrise))


func phase_name() -> String:
	var twilight := twilight_hours()
	var at := _clock_hour()
	if at >= sunrise and at < sunrise + twilight:
		return "Amanhecer"
	if at >= sunrise + twilight and at < sunset - twilight:
		return "Dia"
	if at >= sunset - twilight and at < sunset:
		return "Entardecer"
	return "Noite"


func clock_text() -> String:
	var at := _clock_hour()
	return "%02d:%02d" % [int(at), int(fmod(at, 1.0) * 60.0)]


const NIGHT_EXPOSURE := 0.9 ## a exposição de sempre (app_ui), à noite: a claridade mínima da noite (#225) fica como era
const NOON_EXPOSURE := 0.64 ## com o sol a pino (#452: 0,72 ainda estourava o chão claro e a placa; o chão também desceu de valor)
## #452: gradação leve do Environment pela hora: de dia a cor fica contida (paleta de pigmento), na hora dourada esquenta e
## sobe um pouco, à noite o olho perde cor (visão escotópica: menos saturação, não mais escuro).
const DAY_SATURATION := 0.9
const GOLDEN_SATURATION := 1.0
## #540: o luar espalhado pelo céu. Era azul fundo (0,35 0,42 0,7 a 0,55): a parede de madeira virada para a câmera, sem a lua, saía preta.
const NIGHT_AMBIENT := Color(0.46, 0.5, 0.74)
const DAY_AMBIENT_ENERGY := 0.7 ## #1320: era 0,5; na sombra aberta do dia um rosto escuro sumia
const NOON_SUN := 0.72 ## #1320: era 0,8; cede ao céu o que ele ganhou, e o chão ao sol fica como era
const NIGHT_AMBIENT_ENERGY := 0.72
const NIGHT_SATURATION := 0.72
const CONTRAST := SkyLight.CONTRAST
## #452: a estação muda a luz do sol: no inverno o sol sobe menos e a luz é mais fria e pálida; no verão, alta e quente; no
## outono, mais baixa e dourada. O nascer e o pôr continuam sendo os do motor (latitude e dia do ano, AD-180).
const SEASON_LIGHT := {
	"winter": {"height": 0.6, "tint": Color(0.93, 0.97, 1.05), "saturation": 0.86},
	"spring": {"height": 0.85, "tint": Color(1.0, 1.0, 0.98), "saturation": 1.0},
	"summer": {"height": 1.0, "tint": Color(1.03, 1.0, 0.94), "saturation": 1.0},
	"autumn": {"height": 0.78, "tint": Color(1.05, 0.97, 0.88), "saturation": 1.02},
}
const NO_SEASON := {"height": 0.9, "tint": Color(1, 1, 1), "saturation": 1.0}

var season := "" ## chave da estação do motor (`climate.season_key`); "" = sem estação
var held_hour := -1.0 ## só captura (passo `light`): o céu preso nesta hora, o relógio do motor não o move


## #452: estação do motor (`climate.season_key`) para a luz do sol.
func set_season(key: String) -> void:
	if key == season:
		return
	season = key
	_apply()


## Só captura (passo `light`): prende o céu na hora `at` (negativa solta).
func hold(at: float) -> void:
	held_hour = at
	if at >= 0.0:
		hour = at
	_apply()


## #452: a gradação pela luz do dia (0 noite, 1 meio-dia) e pela estação: {exposure, saturation, contrast, golden}. Pura.
static func grade(light: float, night: bool, season_key: String = "") -> Dictionary:
	var look: Dictionary = SEASON_LIGHT.get(season_key, NO_SEASON)
	var golden := 0.0 if night or light <= 0.0 else clampf(1.0 - light / GOLDEN_LIGHT, 0.0, 1.0) # sol baixo: amanhecer e entardecer
	var saturation := NIGHT_SATURATION if night else lerpf(DAY_SATURATION, GOLDEN_SATURATION, golden) * float(look.saturation)
	return {"exposure": lerpf(NIGHT_EXPOSURE, NOON_EXPOSURE, light), "saturation": saturation, "contrast": CONTRAST, "golden": golden}


## #540: o céu desenhado para a luz de agora (uniformes de `sky_backdrop.gd`): o horizonte é a cor de fundo de sempre, o zênite é mais
## fundo, a hora dourada acende o lado do sol, a noite tem lua e estrelas e o tempo do motor cobre de nuvens (`sky.cover`). Pura.
static func sky_look(light: float, night: bool, background: Color, sky_now: Dictionary, sun_basis: Basis, sun_light: Color, sun_energy: float,
		ambient: Color, ambient_energy: float) -> Dictionary:
	var golden := 0.0 if night else clampf(1.0 - light / GOLDEN_LIGHT, 0.0, 1.0)
	var cover := float(sky_now.get("cover", CLEAR_COVER))
	var gray := clampf(float(sky_now.get("dim", 0.0)) / 0.45, 0.0, 1.0)
	var zenith := Color("070c1c").lerp(Color("4f86ba"), light).lerp(Color("5b5a83"), golden * 0.5)
	var toward := sun_basis.z.normalized() # a luz aponta para -z: o astro está do lado de +z
	var sun_linear := sun_light.srgb_to_linear() * sun_energy * maxf(toward.y, 0.0)
	var ambient_linear := ambient.srgb_to_linear() * ambient_energy
	return {
		"horizon": background,
		"zenith": zenith.lerp(background.darkened(0.12), gray),
		"glow": Color(1.0, 0.95, 0.85).lerp(Color(1.0, 0.55, 0.25), golden) if not night else Color(0.35, 0.45, 0.7),
		"cloud_color": Color("20283a").lerp(Color("f4f6f8"), light).lerp(Color("f0b48a"), golden * 0.55).lerp(Color("20283a").lerp(Color("7d858d"), light), gray),
		"star_dir": toward,
		"moon": 1.0 if night else 0.0,
		"stars": 1.0 if night else clampf(1.0 - light * 6.0, 0.0, 1.0),
		"cover": cover,
		"ground_light": Vector3(sun_linear.r + ambient_linear.r, sun_linear.g + ambient_linear.g, sun_linear.b + ambient_linear.b),
	}


const CLEAR_COVER := 0.38 ## nuvens soltas com o tempo limpo
var _haze := Look.CLEAR_REACH
var _snow := 0.0
var _ground := Vector3(0.22, 0.24, 0.14) ## a cor média do chão (linear), que devolve luz por baixo
var _flash := 0.0


## #540: o clarão do raio (0..1) ilumina o chão, as casas e as nuvens juntos.
func set_flash(level: float) -> void:
	_flash = 0.0 if steady else level # #1466: nem o raio nem a queda do céu clareiam a tela no tempo corrido
	_apply()


## #912: a incursão no céu (`incursion_sky.gd`): quanto ela pesa (0..1), a cor dela e o clarão de agora. 0 = o céu de sempre.
var _omen := 0.0
var _omen_tint := Color.WHITE
var _omen_flash := 0.0


func set_omen(level: float, tint: Color, flash := 0.0) -> void:
	if level == _omen and (0.0 if steady else flash) == _omen_flash and tint == _omen_tint:
		return
	_omen = level
	_omen_tint = tint
	_omen_flash = 0.0 if steady else flash
	_apply()


## O sol perde força e a cor da rachadura toma a sombra, o fundo e a névoa.
func _darken_by_omen() -> void:
	sun.light_energy *= 1.0 - 0.45 * _omen
	sun.light_color = sun.light_color.lerp(_omen_tint, 0.3 * _omen)
	environment.background_color = environment.background_color.lerp(_omen_tint.darkened(0.55), 0.55 * _omen)
	environment.ambient_light_color = environment.ambient_light_color.lerp(_omen_tint, 0.35 * _omen)
	environment.ambient_light_energy += _omen_flash


## A cor média da borda do chão (`terrain_renderer.land_drawn`).
func set_land(land: Dictionary, _rect: Rect2) -> void:
	var middle := (land.middle as Color).srgb_to_linear()
	_ground = Vector3(middle.r, middle.g, middle.b)
	_apply()


func _apply() -> void:
	if sun == null:
		return
	var light := daylight()
	var elevation := sin(_arc()) # 0 no nascer, PI no pôr do sol (horas do motor)
	var night := _night()
	var look: Dictionary = SEASON_LIGHT.get(season, NO_SEASON)
	if night:
		var moon_arc := (fmod(hour + 6.0, 24.0)) / 12.0 * PI
		sun.rotation = Vector3(-deg_to_rad(20.0 + maxf(0.0, sin(moon_arc)) * 40.0), deg_to_rad(210.0), 0)
		sun.light_color = Color(0.6, 0.7, 1.0)
		sun.light_energy = 0.36 # #540: a lua mais fraca que o céu: a parede de costas para ela também se lê
	else:
		var height := float(look.height)
		sun.rotation = Vector3(-deg_to_rad(8.0 + elevation * 52.0 * height), deg_to_rad(-35.0 + (hour - 12.0) * 9.0), 0)
		var warm := clampf(1.0 - elevation * height * 2.2, 0.0, 1.0)
		sun.light_color = Color(1.0, 0.97, 0.9).lerp(Color(1.0, 0.62, 0.35), warm)
		# #452: o sol a pino e o céu de dia (`NOON_SUN`, `DAY_AMBIENT_ENERGY`): a luz de verdade tem sombra mais funda que o céu, e o chão claro não estoura
		sun.light_energy = (0.3 + (NOON_SUN - 0.3) * clampf(elevation * lerpf(1.0, height, 0.5), 0.0, 1.0)) * (1.0 - float(sky.dim))
		sun.light_color *= Color(sky.tint) * Color(look.tint)
	environment.background_color = Color("101c36").lerp(Color("a9c7d8"), light)
	if light > 0.0 and light < 0.6:
		environment.background_color = environment.background_color.lerp(Color("e9a56d"), (1.0 - light / 0.6) * 0.45)
	environment.background_color = environment.background_color.lerp(Color("5d6670"), float(sky.dim) * light) # céu encoberto
	environment.ambient_light_color = NIGHT_AMBIENT.lerp(Color(0.78, 0.82, 0.9) * Color(look.tint), light)
	environment.ambient_light_energy = lerpf(NIGHT_AMBIENT_ENERGY, DAY_AMBIENT_ENERGY, light) + _flash * 1.1
	if _omen > 0.0 or _omen_flash > 0.0:
		_darken_by_omen()
	# #225: ao meio-dia (neve e chão claro) a cena estourava e a placa da cidade sumia; a exposição desce com a luz do dia e a noite
	# fica como era (a claridade mínima da noite é do motor, #225 motor). #452: saturação e contraste leves pela hora e estação.
	var graded := grade(light, night, season)
	environment.tonemap_exposure = graded.exposure
	environment.adjustment_saturation = graded.saturation
	if sky_light == null: # senão é dela: com a gradação ligada o contraste mora na curva
		environment.adjustment_contrast = graded.contrast
	if window_material != null:
		window_material.emission_energy_multiplier = (1.0 - light) * 1.3
		preload("res://Scenes/render/tower_front.gd").night((1.0 - light) * 1.3) # #1369
	if lamp_material != null:
		lamp_material.emission_energy_multiplier = (1.0 - light) * 3.0
	if lamp_glow != null:
		lamp_glow.set_level(1.0 - light)
	var drawn := sky_look(light, night, environment.background_color, sky, sun.basis, sun.light_color, sun.light_energy,
		environment.ambient_light_color, environment.ambient_light_energy)
	air = {"golden": graded.golden, "cover": drawn.cover, "sun": drawn.star_dir, "light": light, "dim": float(sky.dim)}
	if sky_light != null:
		sky_light.apply(drawn, light, _ground, SkyLight._linear(environment.ambient_light_color) * environment.ambient_light_energy) # o motor gráfico não aplica a energia à parte do céu
		sky_light.aim(SkyLight.palette(snappedf(graded.golden, 0.1), night, float(sky.dim), snappedf(_snow, 0.1), season, sky_light.place))
	if shade != null:
		shade.apply(light if sky_light == null or sky_light.place == "" else 0.0, float(drawn.cover), drawn.star_dir) # dentro de casa não há mancha
	if backdrop != null:
		drawn.haze_reach = _haze
		drawn.flash = _flash * 0.5
		if _omen > 0.0:
			drawn.zenith = (drawn.zenith as Color).lerp(_omen_tint.darkened(0.8), 0.6 * _omen)
		backdrop.apply(drawn)
