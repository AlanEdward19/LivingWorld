extends "res://tests/test_base.gd"

const FrameStats := preload("res://Scenes/frame_stats.gd")


func test_the_average_hides_the_hitch_and_the_p1_shows_it() -> void:
	# #528: 98 quadros de 10 ms e 2 de 100 ms: a média ainda passa de 84 FPS, mas o p1 (percentil 99 do tempo de quadro) é 10 FPS
	var frames: Array = []
	for i in 98:
		frames.append(10.0)
	frames.append(100.0)
	frames.append(100.0)
	var stats := FrameStats.summarize(frames)
	eq(stats.frames, 100, "todos os quadros")
	check(absf(stats.fps - 1000.0 * 100 / 1180.0) < 0.01, "FPS médio = quadros / tempo: %s" % stats.fps)
	eq(stats.p99_ms, 100.0, "o p99 de 100 quadros é o 2º pior")
	eq(stats.p1_fps, 10.0, "p1 em FPS")
	eq(stats.p95_ms, 10.0, "o p95 não chega às duas travadas")
	eq(stats.p5_fps, 100.0, "p5 em FPS")
	eq(stats.worst_ms, 100.0, "pior quadro")


func test_hitches_count_frames_above_33_50_and_100_ms() -> void:
	var stats := FrameStats.summarize([16.7, 33.0, 34.0, 50.5, 99.0, 101.0, 250.0])
	eq(stats.hitch33, 5, "acima de 33 ms (abaixo de 30 FPS)")
	eq(stats.hitch50, 4, "acima de 50 ms")
	eq(stats.hitch100, 2, "acima de 100 ms")
	eq(stats.worst_ms, 250.0, "pior quadro")


func test_a_ten_percent_slower_tail_drops_the_p1_by_about_ten_percent() -> void:
	# o client-stress.sh reprova a queda de 10% no p1 (#528): a medida tem de enxergar essa queda
	var base: Array = []
	var slow: Array = []
	for i in 200:
		var ms := 20.0 if i % 25 == 0 else 8.0
		base.append(ms)
		slow.append(ms * 1.11 if i % 25 == 0 else ms)
	var drop: float = 1.0 - FrameStats.summarize(slow).p1_fps / FrameStats.summarize(base).p1_fps
	check(drop > 0.09 and drop < 0.11, "o p1 cai ~10%%: %s" % drop)


func test_no_frames_is_all_zero_and_the_fields_parse() -> void:
	var empty := FrameStats.summarize([])
	eq(empty.frames, 0, "sem quadros")
	eq(empty.p1_fps, 0.0, "sem p1")
	var line := FrameStats.fields(FrameStats.summarize([10.0, 20.0]), 2345.6, 512.4, 210.0)
	check(line.begins_with("pior_quadro_ms=20.0 p1_fps=50.0 p5_fps=50.0 "), line)
	check(" travadas_33=0 travadas_50=0 travadas_100=0 draws=2346 mem_mb=512 vmem_mb=210 quadros=2" in line, line)
