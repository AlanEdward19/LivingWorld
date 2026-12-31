extends "res://tests/test_base.gd"
## #1466: dias, meses e anos por segundo sem a tela piscar. Conta os ciclos de luz (claro, escuro, claro) por segundo em cada velocidade da régua:
## clarão de tela inteira a mais de 3 por segundo é risco para quem tem epilepsia fotossensível; aqui nunca passa de 1.

const S := preload("res://tests/test_street_life.gd")
const O := preload("res://tests/observable_fixtures.gd")
const W := preload("res://tests/test_weather.gd")
const DayCycle := preload("res://Scenes/day_cycle.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Lapse := preload("res://Store/time_lapse.gd")

const SECONDS := 8.0
const FPS := 60.0
## horas do mundo por segundo: tempo real a 300×, pulo, em volta do limite, dia, semana, mês, ano e além
const SPEEDS := [0.0003, 0.083, 1.0, 4.0, 8.0, 10.0, 11.9, 12.1, 16.0, 24.0, 168.0, 720.0, 8640.0, 20000.0]


func _cycle() -> Array:
	var cycle := DayCycle.new()
	var environment := Environment.new()
	var sun := DirectionalLight3D.new()
	cycle.bind(sun, environment, StandardMaterial3D.new(), StandardMaterial3D.new())
	return [cycle, environment, sun]


func _free(parts: Array) -> void:
	parts[2].free()
	parts[0].free()


## O brilho de um chão cinza: o sol pela altura dele, a ambiente e a exposição.
static func _bright(parts: Array) -> float:
	var sun: DirectionalLight3D = parts[2]
	var around: Environment = parts[1]
	var lit := sun.light_color.get_luminance() * sun.light_energy * maxf(sun.basis.z.normalized().y, 0.0)
	return (lit + around.ambient_light_color.get_luminance() * around.ambient_light_energy) * around.tonemap_exposure + around.background_color.get_luminance()


## Ciclos inteiros (ida e volta de mais de um décimo) numa série de brilhos.
static func swings(series: Array) -> float:
	var turns := 0
	var way := 0
	var edge: float = series[0]
	for value: float in series:
		if way >= 0 and value > edge or way <= 0 and value < edge:
			if way == 0 and absf(value - edge) > 0.1:
				way = 1 if value > edge else -1
				turns += 1
			if way != 0:
				edge = value
		elif way != 0 and absf(value - edge) > 0.1:
			way = -way
			turns += 1
			edge = value
	return turns / 2.0


func test_the_swing_counter_counts() -> void:
	var series: Array = []
	for i in 240:
		series.append(0.5 + 0.5 * sin(i / 60.0 * TAU * 3.0))
	check(absf(swings(series) - 12.0) <= 1.0, "3 por segundo em 4 s: %s" % swings(series))


func test_no_speed_swings_the_light_more_than_once_a_second() -> void:
	for long: bool in [false, true]:
		for speed: float in SPEEDS:
			var parts := _cycle()
			var cycle = parts[0]
			var tick := 0.0
			var series: Array = []
			for frame in int(SECONDS * FPS):
				if frame % 30 == 0: # o status, duas vezes por segundo, com a velocidade medida que oscila
					cycle.sync(tick, speed * (0.85 if frame % 60 == 0 else 1.15), false, {}, long)
				cycle.advance(1.0 / FPS)
				tick += speed / FPS
				series.append(_bright(parts))
			var most: float = 0.0
			for from in range(0, series.size() - int(FPS) + 1, 6): # qualquer janela de um segundo
				most = maxf(most, swings(series.slice(from, from + int(FPS))))
			check(most <= 1.0, "%s h/s (ritmo longo: %s): %s ciclos num segundo" % [speed, long, most])
			check(absf(cycle._tick - tick) <= speed * 0.6 + 3.0, "a data segue andando a %s h/s" % speed)
			_free(parts)


func test_the_light_goes_and_comes_back_without_a_jump_and_the_clock_tells_its_own_hour() -> void:
	var parts := _cycle()
	var cycle = parts[0]
	cycle.sync(1.0, 1.0, false)
	var hour: float = cycle.hour
	cycle.sync(1.0, 720.0, false, {}, true)
	check(cycle.steady, "o mês por segundo corre com a luz parada")
	eq(cycle.hour, hour, "nada salta ao entrar")
	for i in 300:
		cycle.advance(1.0 / FPS)
	eq(cycle.hour, DayCycle.LAPSE_HOUR)
	check(cycle.daylight() > 0.9, "a luz parada é de dia")
	cycle.sync(24.0 * 50 + 2.0, 0.0, true)
	eq(cycle.hour, DayCycle.LAPSE_HOUR, "nada salta ao sair")
	eq(cycle.clock_text(), "02:00", "mas o relógio diz a hora do motor")
	eq(cycle.phase_name(), "Noite")
	for i in 60:
		cycle.advance(1.0 / FPS)
	check(cycle.hour > 3.0 and cycle.hour < 5.0, "em pausa a luz também volta aos poucos: %s" % cycle.hour)
	for i in 120:
		cycle.advance(1.0 / FPS)
	eq(cycle.hour, 2.0)
	_free(parts)


func test_a_flash_of_the_sky_does_not_light_the_screen_while_time_runs() -> void:
	var parts := _cycle()
	parts[0].sync(0.0, 720.0, false, {}, true)
	parts[0].advance(5.0)
	var before := _bright(parts)
	parts[0].set_flash(1.0)
	parts[0].set_omen(0.0, Color.WHITE, 1.0)
	eq(_bright(parts), before)
	_free(parts)


func _status(hours: float, speed: float, rung: int) -> Dictionary:
	return {"atMs": hours * 3600000.0, "ticksPerSecond": 1.0, "tickDeltaMs": 3600000, "loopTicksPerSecond": speed, "isPaused": false, "year": 0, "speed": rung}


func test_snow_rain_windows_and_sound_do_not_blink_while_months_go_by() -> void:
	var app = await S.city_app(tree)
	app.set_process(false)
	var now := [1000]
	app.store.lapse.clock = func() -> int: return now[0]
	app._on_clock_status(_status(0.0, 720.0, -4))
	check(app.day_cycle.steady and app.store.lapse.on, "o mês por segundo é tempo corrido")
	check(not "·  " in app.time_label.text and not ":" in app.time_label.text, "só a data: " + app.time_label.text)
	var id: int = app.store.buildings.keys()[0]
	var covers: Array = []
	var seen := {"rain": false, "lit": false, "music": false, "dim": false}
	for i in 40: # 10 s, 4 envios por segundo: um dia de neve, outro de temporal
		now[0] += 250
		var snowy := i % 2 == 0
		var day := W.climate({"ground": "snow", "snowCm": 12.0, "precipitation": "snow", "storm": false}) if snowy else W.climate()
		app.stream.delta_applied.emit(O.delta({"climate": day, "buildingStateUpserts": [{"buildingId": id, "lit": snowy}]}))
		app.day_cycle.advance(0.25)
		covers.append(Season.snow_cover(app.store.climate))
		seen.rain = seen.rain or app.world_view.weather.rain.emitting or app.world_view.weather.snow.emitting
		seen.lit = seen.lit or app.world_view.buildings.lit_count(id) > 0
		seen.music = seen.music or app.ambience.music != null and app.ambience.music.falling
		seen.dim = seen.dim or float(app.day_cycle.sky.dim) > 0.0
	eq(seen, {"rain": false, "lit": false, "music": false, "dim": false}, "nem chuva, nem janela, nem som, nem céu fechado de um dia só")
	check(swings(covers) / 10.0 <= 1.0 and swings(covers) <= 3.0, "a neve do chão muda devagar: %s ciclos em 10 s" % swings(covers))

	app.stream.delta_applied.emit(O.delta({"climate": W.climate()}))
	app._on_clock_status(_status(30.0, 1.0, 1))
	eq([app.store.climate.weather.precipitation, app.store.climate.weather.ground], ["rain", "mud"], "de volta, o que o motor disse por último")
	check(":" in app.time_label.text, "e a hora: " + app.time_label.text)
	app.free()


func test_the_calm_weather_keeps_the_season_and_never_invents_one() -> void:
	eq(Lapse.calm({}), {}, "sem tempo do motor, nada")
	eq(Lapse.calm_climate({}), {})
	var said := {"season_key": "winter", "weather": {"ground": "frozen", "snow_cm": 0.0, "storm": true, "now_c": -3.0, "foliage": {"fraction": 0.0}}}
	var shown := Lapse.calm_climate(said)
	eq([shown.season_key, shown.weather.ground, shown.weather.storm, shown.weather.now_c, shown.weather.foliage], ["winter", "dry", false, -3.0, {"fraction": 0.0}])
	check(said.weather.storm, "o dado do motor não é tocado")
