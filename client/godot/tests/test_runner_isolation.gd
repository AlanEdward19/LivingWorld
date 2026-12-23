extends "res://tests/test_base.gd"
## #689: a pausa é uma variável estática do boneco. O corredor a desliga antes de cada teste: sem isso, quem rodasse depois de um app
## pausado falhava ou passava conforme o relógio (test_pose_lod no CI, test_state_appearance numa rodada local). A ordem importa.

const NpcActor := preload("res://Scenes/npc_actor.gd")


func test_1_a_test_may_end_with_the_world_paused() -> void:
	NpcActor.frozen = true
	check(NpcActor.frozen)


func test_2_the_next_one_starts_with_the_people_moving() -> void:
	check(not NpcActor.frozen, "a pausa do teste anterior não passa para este")
