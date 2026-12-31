extends "res://tests/test_base.gd"
## #689: o que a pessoa lê na vista: nenhum código do servidor, o mesmo nome para a mesma semente, título e botão sempre de acordo.

const Kit := preload("res://tests/cosmos_kit.gd")
const Names := preload("res://Scenes/cosmos/cosmos_names.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const Steps := preload("res://Scenes/cosmos/cosmos_steps.gd")
const Contract := preload("res://tests/test_cosmos_contract.gd")
const UNIVERSE := {"id": "u-1", "seed": 77, "system": "home", "body": "home_p3", "galaxy": {"core": "nucleo"}}


func _body(id: String, kind := "rocky", parent := "", name := "") -> Dictionary:
	return {"id": id, "name": name, "kind": kind, "parent": parent, "is_star": kind in Read.STARS}


func test_a_code_never_reaches_the_screen() -> void:
	var bodies := {}
	for b in [_body("home", "star", "", "HOME"), _body("home_p3", "rocky", "home"), _body("home_p3_m1", "moon", "home_p3", "1"), _body("home_p5", "gasGiant", "home", "5"), _body("home_marte", "rocky", "home", "Marte")]:
		bodies[b.id] = b
	var system := {"bodies": bodies, "order": bodies.keys()}
	eq(Names.body(bodies.home, system, UNIVERSE, "Vale Claro"), "Estrela do mundo")
	eq(Names.body(bodies.home_p3_m1, system, UNIVERSE, "Vale Claro"), "Lua", "a única lua do planeta do mundo")
	eq(Names.body(bodies.home_marte, system, UNIVERSE, "Vale Claro"), "Marte", "o nome do servidor manda")
	eq(Names.body(bodies.home_p3, system, UNIVERSE, "Vale Claro"), "Vale Claro", "o planeta da casa tem o nome do mundo salvo")
	var giant := Names.body(bodies.home_p5, system, UNIVERSE, "Vale Claro")
	check(giant.length() >= 3 and not giant.contains("5"), "nome próprio (%s)" % giant)
	eq(Names.star("nucleo", "", UNIVERSE), "Buraco negro central")
	eq(Names.universe({"id": "u-1", "name": "u-1", "seed": 77}, "u-1"), "Nosso universo")
	check(Names.universe({"id": "u-9", "name": "", "seed": 5}, "u-1").begins_with("Universo "), "os outros, um nome próprio")


func test_the_same_seed_gives_the_same_names() -> void:
	eq(Names.proper("77/s1"), Names.proper("77/s1"))
	var seen := {}
	for i in 400:
		seen[Names.proper("77/s%d" % i)] = true
	check(seen.size() > 330, "e quase não se repetem (%d de 400)" % seen.size())
	var other := 0
	for i in 40:
		other += 1 if Names.proper("77/s%d" % i) != Names.proper("78/s%d" % i) else 0
	check(other > 36, "outra semente, outros nomes")


func test_the_title_and_the_lit_button_agree_at_every_height() -> void:
	var v = await Kit.view(tree)
	for i in 41:
		var u := i * 0.1
		Kit.put(v, u)
		var lit: Array = v.hud._rungs.filter(func(b: Button) -> bool: return b.button_pressed)
		eq(lit.size(), 1, "um botão aceso em %.1f" % u)
		eq(lit[0].text, Scale.RUNGS[Scale.rung(u)][0], "em %.1f" % u)
		if Scale.rung(u) != 1:
			eq(v.scale_name(), Scale.RUNGS[Scale.rung(u)][3], "e o título é o dele")
	for rung in Scale.RUNGS: # quem clica num botão chega onde ele fica aceso
		eq(Scale.RUNGS[Scale.rung(rung[1])][0], rung[0])
	await _drop(v)


## Uma galáxia só, sempre: o que falta na de volume é o que já há na bolha, e as duas têm o mesmo tamanho na troca.
func test_the_galaxy_becomes_the_bubble_without_a_twin() -> void:
	var real := 0.24
	for i in 101:
		var u := 3.0 + i * 0.01
		var whole := Scale.whole_galaxy(u)
		if whole > 0.0:
			check(Scale.disk_in_bubble(u, real) < real * 1.12, "em %.2f o disco da bolha ainda cobre a galáxia" % u)
	eq(Scale.whole_galaxy(3.52), 0.0)
	eq(Scale.disk_in_bubble(4.0, real), Scale.INNER_DISK, "no fim ela é uma bolha como as outras")
	var v = await Kit.view(tree)
	Kit.put(v, 3.4)
	var m: ShaderMaterial = v.multiverse._bubbles.material_override
	var galaxy: ShaderMaterial = v.heavens._galaxy.material_override
	check(absf(m.get_shader_parameter("home_inner") + galaxy.get_shader_parameter("presence") - 1.0) < 1e-4, "o que sai de uma entra na outra")
	eq(m.get_shader_parameter("home_axes"), v.model.galaxy_basis, "no mesmo plano")
	await _drop(v)


## O nome que `/cosmos/universe` dá ao universo aberto vale quando as rotas do multiverso não dizem outro; sem ele, o de reserva.
func test_the_open_universe_uses_the_name_of_the_server() -> void:
	var bare := {"id": "u-1", "name": "", "seed": "7"}
	eq(Names.universe(bare, "u-1", "Dalrinor"), "Dalrinor")
	eq(Names.universe(bare, "u-1"), "Nosso universo", "servidor antigo")
	eq(Names.universe({"id": "u-1", "name": "Aurora", "seed": "7"}, "u-1", "Dalrinor"), "Aurora", "a rota do multiverso manda")
	check(Names.universe({"id": "u-2", "name": "", "seed": "7"}, "u-1", "Dalrinor") != "Dalrinor", "o vizinho não toma o nome do nosso")
	var raw := Contract.recorded("cosmos_universe")
	eq(Read.new().universe(raw).name, "", "a gravação antiga não tem nome, e abre")
	raw["name"] = "Dalrinor"
	raw.galaxy["name"] = "Espiral de Felitis"
	var read := Read.new().universe(raw)
	eq([read.name, read.galaxy.name], ["Dalrinor", "Espiral de Felitis"])


## O corte da lista de estrelas nunca joga fora o tipo raro.
func test_the_cut_keeps_the_only_black_hole() -> void:
	var list: Array = []
	for i in Read.MAX_SYSTEMS + 50:
		list.append({"id": "s%d" % i, "kind": "star"})
	list.append({"id": "raro", "kind": "blackHole"})
	var kept: Array = Read._fitting(list)
	eq(kept.size(), Read.MAX_SYSTEMS, "no teto")
	eq(kept[0].id, "s0", "a ordem do servidor fica")
	eq(kept[-1].id, "raro", "e o raro entra")


## Um lugar que este mundo não tem é erro dito, não uma captura do planeta da casa com outro nome.
func test_a_capture_of_what_does_not_exist_fails() -> void:
	var v = await Kit.view(tree)
	Kit.put(v, 1.3)
	v.set_process(false) # a recusa espera quadros: só ela poderia mexer a câmera, não a vista assentando
	for look in [{"level": 1.0, "find": "nada"}, {"level": 1.0, "system": "nada"}]:
		check(not await Steps.go(v, v, look), "recusado")
		eq(v.camera.level, 1.3, "e a câmera não se mexe")
	await _drop(v)


func _drop(v: Node) -> void:
	var data = v.data
	v.queue_free()
	await tree.process_frame
	data.close()
