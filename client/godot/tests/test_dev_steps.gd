extends "res://tests/test_base.gd"

const DevSteps := preload("res://Scenes/dev_steps.gd")


func test_the_argument_is_everything_after_the_first_colon() -> void:
	# #280: `until:2 07:30` virava "2 07" (get_slice parava no segundo ":") e esperava 07:00
	eq(DevSteps.split_step("until:2 07:30"), ["until", "2 07:30"], "os minutos do until ficam")
	eq(DevSteps.split_step("until:2 07:30 60"), ["until", "2 07:30 60"], "o limite em horas também")
	eq(DevSteps.split_step("wait:2"), ["wait", "2"], "passo simples")
	eq(DevSteps.split_step("shot"), ["shot", ""], "sem argumento")
