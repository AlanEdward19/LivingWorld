extends "res://tests/test_base.gd"
## #557 (AD-396): o ano da tela conta a partir de 1 (o motor conta os anos já passados: 0 no primeiro). Uma regra só (`calendar_text.gd`)
## em todo lugar que mostra o ano: relógio, pausa, datas (auditoria, crenças, tecnologias), economia, Continuar e Meus mundos.

const CalendarText := preload("res://Scenes/calendar_text.gd")
const DayCycle := preload("res://Scenes/day_cycle.gd")
const T := preload("res://tests/test_inspector.gd")


func test_the_first_year_of_the_world_is_year_one() -> void:
	eq(CalendarText.year(0), 1, "o ano 0 do motor é o primeiro ano: Ano 1")
	eq(CalendarText.year(5), 6, "o ano 5 do motor é o 6º ano")
	eq(CalendarText.year_text(0), "Ano 1")
	eq(CalendarText.year_text(99, false), "ano 100", "no meio da frase, minúsculo; o 100º ano é o ano 100")


func test_the_calendar_date_counts_the_year_from_one_like_month_and_day() -> void:
	var cycle := DayCycle.new()
	var year_hours := 24.0 * 30.0 * 12.0
	eq(cycle.date_parts(0.0), {"year": 1, "month": 1, "day": 1}, "o primeiro instante do mundo é 1/1 do Ano 1 (era Ano 0)")
	eq(cycle.date_parts(year_hours - 1.0), {"year": 1, "month": 12, "day": 30}, "a última hora do primeiro ano")
	eq(cycle.date_parts(year_hours), {"year": 2, "month": 1, "day": 1}, "e a virada")
	cycle.free()


func test_clock_dates_pause_and_economy_never_say_year_zero() -> void:
	var app = await T.make_app(tree, T.transport()) # status do motor: ano 0
	await tree.process_frame
	check(app.time_label.text.begins_with("Ano 1 · Mês 1 · Dia 1"), "o relógio do topo: " + app.time_label.text)
	check(app._date_text(5).begins_with("Ano 1 · Mês 1 · Dia 1"), "a data da auditoria, das crenças e das tecnologias: " + app._date_text(5))
	eq(app.economy.month_label(0), "Ano 1 · Mês 1", "o primeiro mês do tesouro")
	await app.pause_menu.open()
	eq(app.pause_menu.world_line.text, "Ano 1", "a pausa")
	app.queue_free()


func test_the_clock_year_turns_with_the_shown_day_not_with_the_last_status() -> void:
	# No pulo (8 h/s), o relógio suavizado passa da meia-noite do último dia do ano antes do próximo status: o ano vira junto com o
	# "Mês 1 · Dia 1" (o `year` do status ficava para trás: "Ano 0 · Mês 1 · Dia 1").
	var app = await T.make_app(tree, T.transport())
	var cycle = app.day_cycle
	var last_hour := float(cycle.hours_per_day * cycle.days_per_month * cycle.months_per_year) - 2.0
	cycle.sync(last_hour, 8.0, false)
	cycle.advance(0.75)
	app._update_time_label({"atMs": int(last_hour) * 3600000, "ticksPerSecond": 8.0, "isPaused": false, "year": 0})
	check(app.time_label.text.begins_with("Ano 2 · Mês 1 · Dia 1"), "o ano do mesmo relógio do dia e da hora: " + app.time_label.text)
	app.queue_free()
