extends "res://tests/test_base.gd"
## #591 (AD-400): os passos da gravação de gameplay (`scripts/gameplay-reel.sh`): o ritmo que prende o mundo ao vídeo e os passos
## que o dev_steps e o menu_steps entregam a ela.

const ReelSteps := preload("res://Scenes/dev/reel_steps.gd")
const App := preload("res://Scenes/app.gd")


func test_the_frame_budget_is_the_slow_frame_with_room_and_never_faster_than_the_video() -> void:
	var samples: Array = []
	for i in 100:
		samples.append(80000 + i * 100) # 80 a 89,9 ms por quadro gravado
	eq(ReelSteps.frame_budget_us(samples), int(89000 * 1.15), "o percentil 90 com 15% de folga: quase todo quadro cabe")
	eq(ReelSteps.frame_budget_us([10000, 12000, 11000]), ReelSteps.FRAME_US, "máquina rápida: o quadro leva 1/30 s, o mundo não corre à frente do vídeo")
	eq(ReelSteps.frame_budget_us([]), ReelSteps.FRAME_US, "sem amostra: o quadro do vídeo")


func test_the_client_clock_runs_in_video_time_while_the_engine_runs_k_times_real_time() -> void:
	# O motor anda k× o tempo real (k× os ticks); o quadro gravado leva 1/k do tempo real: por segundo de VÍDEO o relógio do cliente anda
	# o ritmo de 1× de sempre. Sem dividir por k ele andava k² e o relógio do motor o puxava (gente pulando no vídeo).
	var real_time := {"tickDeltaMs": 50, "loopTicksPerSecond": 20.0, "playerSpeed": 1}
	var hour_per_second := 50.0 / 3600000.0 * 20.0
	eq(App.hours_per_second(real_time), hour_per_second, "fora da gravação: o ritmo do motor")
	ReelSteps.pace = 0.25
	var paced := {"tickDeltaMs": 50, "loopTicksPerSecond": 20.0 * 0.25, "playerSpeed": 1}
	check(absf(App.hours_per_second(paced) - hour_per_second) < 1e-12, "gravando a 1/4 do tempo real: o relógio do vídeo anda o 1× de sempre")
	eq(App.hours_per_second({"tickDeltaMs": 50, "loopTicksPerSecond": 5.0, "playerSpeed": 0}), 0.0, "pausado segue parado")
	ReelSteps.pace = 1.0


func test_steps_the_dispatchers_do_not_know_go_to_the_reel() -> void:
	var app := Node.new()
	check(not await ReelSteps.run_step(app, "nao-existe", ""), "passo desconhecido não é da gravação")
	check(not await ReelSteps.run_menu_step(app, "nao-existe", ""), "nem no menu")
	for name in ["rec", "cut", "snap", "orbit", "dolly", "tilt", "walk", "pace"]:
		check(name in ReelSteps.GAME_STEPS, "%s é passo do jogo" % name)
	for name in ["rec", "cut", "snap", "worldseed", "createplay"]:
		check(name in ReelSteps.MENU_STEPS, "%s é passo do menu" % name)
	app.free()
