extends "res://tests/test_base.gd"
## #692 (ADR-0075): os efeitos de poder são interpretados do dado: cada `kind` desenha, um efeito que não existe no repositório aparece só com
## dado, 50 juntos cabem no orçamento declarado reaproveitando nós, e sem efeito vivo não há nó nem processo por quadro.

const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const SAMPLE := "res://tests/fixtures/power_presentation.json"


func _layer(raw: Variant = null) -> Node3D:
	var layer = PowerLayer.new()
	layer.catalog = Presentation.parse(raw if raw != null else JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	tree.root.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED # o relógio é o do teste
	return layer


func _run(layer, seconds: float) -> void:
	for _i in int(seconds * 60.0):
		layer.advance(1.0 / 60.0)


func _param(node: MeshInstance3D, name: String) -> Variant:
	return node.get_instance_shader_parameter(name)


func test_sample_covers_every_kind_without_errors() -> void:
	var catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	eq(catalog.errors, [] as Array[String], "o dado de exemplo é válido")
	var seen := {}
	for id in catalog.effects:
		seen[catalog.effects[id].kind] = true
	for kind in Presentation.KINDS:
		check(seen.has(kind), "o exemplo tem um efeito '%s'" % kind)
		check(PowerLayer.KINDS.has(kind), "há interpretador para '%s'" % kind)


func test_each_kind_draws_moves_and_ends() -> void:
	var layer = _layer()
	for id in layer.catalog.effects:
		var effect: Dictionary = layer.catalog.effects[id]
		var handle: int = layer.play(id, {"from": Vector3(1, 0.8, 1), "to": Vector3(5, 0.8, 1), "ms": 1000})
		check(handle > 0, "%s: tocou" % id)
		var fx = layer.find(handle)
		check(fx.parts.size() >= 1, "%s: tem peça" % id)
		_run(layer, 0.4)
		var shown := false
		var bright := 0.0
		for part in fx.parts:
			shown = shown or part.visible
			bright = maxf(bright, (_param(part, "fx") as Vector4).z * (_param(part, "fx") as Vector4).w)
		if effect.kind == "trail": # parado não deixa rastro: anda e aparece
			check(not shown, "rastro de quem está parado não aparece")
			for i in 30:
				fx.from += Vector3(0.09, 0, 0)
				layer.advance(1.0 / 60.0)
			shown = fx.parts[0].visible
			bright = 1.0
		check(shown and bright > 0.1, "%s: visível a meio da vida" % id)
		eq(_param(fx.parts[0], "c0"), effect.colors[0], "%s: a cor é a do dado" % id)
		check((fx.light != null) == (float(effect.light) > 0.0), "%s: ilumina só quando o dado pede luz" % id)
		_run(layer, 1.4)
		check(layer.find(handle) == null, "%s: acaba na duração dita" % id)
	eq(layer.active(), 0, "nada sobra")
	eq(layer.draws(), 0, "as peças voltaram")
	layer.free()


## Aceite: "Efeito novo aparece só com dado, sem código".
func test_effect_unknown_to_the_repository_works_from_data_alone() -> void:
	var layer = _layer({"effects": [{"id": "zz-inventado-no-teste", "kind": "beam", "colors": ["#12ab34"], "width": 1.5, "durationMs": 500, "light": 3}]})
	var handle: int = layer.play("zz-inventado-no-teste", {"from": Vector3.ZERO, "to": Vector3(6, 0, 0)})
	check(handle > 0, "o efeito do teste toca")
	_run(layer, 0.2)
	var fx = layer.find(handle)
	eq(_param(fx.parts[0], "c0"), Color.html("#12ab34"), "na cor do dado")
	check(absf((_param(fx.parts[0], "misc") as Vector4).x - 0.5) < 0.001, "na largura do dado (1,5 m = 0,5 u de meia largura)")
	check((_param(fx.parts[0], "p0") as Vector4).x == 6.0, "até o alvo dito")
	check(fx.light.light_energy > 0.0, "e ilumina")
	eq(layer.play("nao-existe"), 0, "id fora do catálogo não desenha nem quebra")
	layer.free()


## Aceite: 50 efeitos ao mesmo tempo dentro do orçamento declarado, com reaproveitamento de nós.
func test_fifty_effects_fit_the_budget_and_reuse_nodes() -> void:
	var layer = _layer()
	var ids: Array = layer.catalog.effects.keys()
	var made := 0
	for wave in 4:
		for i in 50:
			layer.play(ids[i % ids.size()], {"from": Vector3(i % 10, 0.8, i / 10), "to": Vector3(i % 10 + 3, 0.8, i / 10), "ms": 700})
		eq(layer.active(), 50, "os 50 estão vivos")
		_run(layer, 0.3)
		check(layer.draws() <= PowerLayer.MAX_DRAWS, "desenhos %d <= %d" % [layer.draws(), PowerLayer.MAX_DRAWS])
		var lights: int = layer.get_children().filter(func(n): return n is OmniLight3D and n.visible).size()
		check(lights <= PowerLayer.MAX_LIGHTS, "luzes %d <= %d" % [lights, PowerLayer.MAX_LIGHTS])
		for fx in layer._live:
			check(fx.parts.size() >= PowerLayer.MIN_PARTS, "%s desenha ao menos o essencial" % fx.data.id)
		_run(layer, 1.2)
		eq(layer.active(), 0, "onda %d acabou" % wave)
		if wave == 0:
			made = layer.get_child_count()
	eq(layer.get_child_count(), made, "quatro ondas usam os mesmos nós da primeira")
	check(made <= PowerLayer.MAX_DRAWS + PowerLayer.MAX_LIGHTS, "nós criados %d" % made)
	for i in 90:
		layer.play(ids[i % ids.size()], {"from": Vector3.ZERO, "to": Vector3.ONE, "loop": i < 5})
	check(layer.active() <= PowerLayer.MAX_EFFECTS, "passou do teto: o mais velho dá a vez")
	check(layer.draws() <= PowerLayer.MAX_DRAWS, "e os desenhos seguem no orçamento")
	eq(layer._live.filter(func(fx): return fx.life == INF).size(), 5, "quem dura (aura, escudo) fica; sai o golpe velho")
	layer.free()


func test_without_effects_there_is_no_node_nor_process() -> void:
	var layer = _layer({})
	check(layer.catalog.is_empty(), "sem bloco, catálogo vazio")
	eq(layer.get_child_count(), 0, "nenhum nó")
	check(not layer.is_processing(), "nenhum processo por quadro")
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	check(not layer.is_processing(), "catálogo carregado e nada vivo: ainda nenhum processo")
	layer.play("cratera", {"ms": 200})
	check(layer.is_processing(), "com efeito vivo, processa")
	_run(layer, 0.5)
	check(not layer.is_processing(), "acabou: para de processar")
	for node in layer.get_children():
		check(not node.visible, "e as peças guardadas não desenham")
	layer.free()


func test_follows_the_body_and_stops_when_it_leaves() -> void:
	var layer = _layer()
	var body := Node3D.new()
	tree.root.add_child(body)
	var handle: int = layer.play("aura-brasa", {"actor": body, "loop": true})
	body.position = Vector3(7, 1, 3)
	layer.advance(0.016)
	eq(layer.find(handle).parts[0].position, body.position, "a aura anda com o corpo")
	_run(layer, 6.0)
	check(layer.find(handle) != null, "em laço dura além do dado")
	body.free()
	_run(layer, 0.6)
	check(layer.find(handle) == null, "corpo saiu da cena: some sozinha")
	layer.free()


func test_impact_shakes_kicks_fov_holds_and_calm_mode_softens() -> void:
	var layer = _layer()
	var shakes: Array = []
	var fovs: Array = []
	var stages: Array = []
	layer.shake_cb = func(amount: float) -> void: shakes.append(amount)
	layer.fov_cb = func(value: float) -> void: fovs.append(value)
	layer.sounded.connect(func(fx, stage: String, _at: Vector3) -> void: stages.append([fx.data.id, stage]))
	layer.play("feixe-aurora", {"from": Vector3.ZERO, "to": Vector3(6, 0, 0)})
	eq(shakes.size(), 0, "o tremor espera a ponta chegar")
	_run(layer, 0.25)
	eq(shakes.size(), 1, "um tremor ao bater")
	check(absf(shakes[0] - 0.45) < 0.001, "do tamanho do dado")
	check(fovs.max() > 6.0, "o campo de visão abre")
	eq(stages, [["feixe-aurora", "fire"], ["feixe-aurora", "impact"]], "som no disparo e no impacto")
	layer.clear()
	eq(fovs[-1], 0.0, "e volta a zero")
	var handle: int = layer.play("estouro-solar", {"from": Vector3.ZERO})
	var before: float = layer.find(handle).age
	layer.advance(0.05)
	eq(layer.find(handle).age, before, "na pausa de impacto o desenho espera")
	layer.advance(0.05)
	check(layer.find(handle).age > before, "e segue depois dela (80 ms do dado)")
	layer.clear()
	layer.calm = true
	shakes.clear()
	var glare: int = layer.play("estouro-solar", {"from": Vector3.ZERO})
	layer.advance(0.02)
	eq(shakes.size(), 0, "clarões reduzidos: sem tremor")
	eq(layer.hold, 0.0, "nem pausa")
	check((_param(layer.find(glare).parts[1], "fx") as Vector4).z < 0.3, "e o clarão branco fica fraco")
	layer.free()


func test_shield_ripples_from_where_the_blow_came() -> void:
	var layer = _layer()
	var body := Node3D.new()
	tree.root.add_child(body)
	var shield: int = layer.play("egide", {"actor": body, "loop": true})
	layer.play("orbe-brasa", {"from": Vector3(5, 0.8, 0), "target": body, "ms": 500})
	_run(layer, 0.6)
	var fx = layer.find(shield)
	check(fx.hit_age >= 0.0, "o projétil acordou o escudo")
	check(fx.hit_from.x > 1.0, "do lado de onde ele veio")
	body.free()
	layer.free()


func test_wrong_data_names_the_field_and_never_breaks() -> void:
	var catalog = Presentation.parse({"effects": [{"kind": "beam"}, {"id": "a", "kind": "laser"}, {"id": "b", "kind": "beam", "colors": ["#fff", "roxo"], "width": "grosso", "noise": 3},
		{"id": "b", "kind": "aura"}, 7, {"id": "c", "kind": "aura", "sound": {"wave": "x"}}], "forms": [{"id": "f", "auraId": "sumiu", "parts": [{"shape": "estrela"}]}]})
	for expected in ["effects[0].id", "effects[1].kind", "effects[2].colors[1]", "effects[2].width", "effects[2].noise", "effects[3].id", "effects[4]", "effects[5].sound.wave",
			"forms[0].parts[0].shape", "forms.f.auraId"]:
		check(catalog.errors.any(func(e): return e.begins_with(expected)), "o erro cita %s" % expected)
	eq(catalog.effects.keys(), ["b", "c"], "o que dá para usar fica")
	eq(catalog.effects.b.noise, 1.0, "número fora da faixa é aparado")
	eq(catalog.effects.b.colors.size(), 3, "sempre três cores")
	check(Presentation.parse(null).is_empty() and Presentation.parse([]).is_empty(), "sem bloco: vazio")


## Revisão do #698, item 1: o que estoura longe soa e treme no lugar do estouro, não em quem lançou.
func test_a_blast_far_from_the_caster_sounds_and_shakes_where_it_bursts() -> void:
	for id in ["estouro-solar", "cratera"]:
		var layer = _layer()
		var shakes: Array = []
		var heard: Array = []
		layer.shake_cb = func(amount: float) -> void: shakes.append(amount)
		layer.sounded.connect(func(_fx, stage: String, at: Vector3) -> void: heard.append([stage, at]))
		var power: float = layer.catalog.effects[id].camera.shake
		layer.eye = func() -> Vector3: return Vector3(60, 1, 0)
		layer.play(id, {"from": Vector3.ZERO, "to": Vector3(60, 0, 0), "ms": 800})
		for entry in heard:
			check((entry[1] as Vector3).x > 59.0, "%s: %s soa no estouro (%s)" % [id, entry[0], entry[1]])
		eq(heard.filter(func(entry: Array) -> bool: return entry[0] == "impact").size(), 1, "%s: um impacto só" % id)
		check(shakes.size() == 1 and absf(shakes[0] - power) < 0.01, "%s: quem está junto do estouro sente inteiro (%s de %.2f)" % [id, shakes, power])
		layer.clear()
		shakes.clear()
		layer.eye = func() -> Vector3: return Vector3.ZERO
		layer.play(id, {"from": Vector3.ZERO, "to": Vector3(60, 0, 0), "ms": 800})
		eq(shakes, [], "%s: quem lançou, a 60 u, não sente" % id)
		layer.free()


## Revisão do #698, item 4: cheia, cada efeito ainda desenha; quem sai é o mais longe; o golpe do jogador entra sempre e inteiro.
func test_a_full_house_drops_the_farthest_and_never_the_player() -> void:
	var layer = _layer()
	layer.eye = func() -> Vector3: return Vector3.ZERO
	var ids: Array = ["estouro-solar", "feixe-aurora", "orbe-brasa", "aura-brasa"]
	for i in 64:
		layer.play(ids[i % 4], {"from": Vector3(2.0 + i * 0.6, 0, 0), "to": Vector3(3.0 + i * 0.6, 0, 0), "ms": 9000, "loop": i % 4 == 3})
		check(layer._live[-1].parts.size() >= 1, "o %dº efeito desenha" % (i + 1))
	eq(layer.active(), PowerLayer.MAX_EFFECTS, "casa cheia")
	check(layer.draws() <= PowerLayer.MAX_DRAWS, "dentro do orçamento (%d)" % layer.draws())
	var body := NpcActor.new()
	tree.root.add_child(body)
	body.setup(1, Vector2i(0, 0), 5, ActionLabels.new(), {})
	body.driven = true
	body.position = Vector3(50, 0, 0) # nem longe da câmera ele perde a vez
	var far: float = layer._live.map(func(fx) -> float: return layer.away(fx)).max()
	var mine: int = layer.play("estouro-solar", {"actor": body, "ms": 9000})
	check(mine > 0 and layer.find(mine).parts.size() == layer.find(mine).kind.parts(layer.find(mine)).size(), "o do jogador nasce inteiro")
	check(layer.find(mine).light != null, "e com a luz dele")
	check(layer._live.filter(func(fx) -> bool: return not fx.mine).map(func(fx) -> float: return layer.away(fx)).max() < far, "saiu o mais longe")
	eq(layer.play("estouro-solar", {"from": Vector3(90, 0, 0), "to": Vector3(91, 0, 0)}), 0, "o que nasceria como o mais longe não entra")
	for i in 80:
		check(layer.play("orbe-brasa", {"from": Vector3(1, 0, 0), "to": Vector3(2, 0, 0), "ms": 9000}) > 0, "perto entra")
	check(layer.find(mine) != null and layer.find(mine).parts.size() > 1, "e o do jogador continua lá")
	check(layer.draws() <= PowerLayer.MAX_DRAWS and layer.active() <= PowerLayer.MAX_EFFECTS, "o orçamento segura")
	for fx in layer._live:
		check(fx.parts.size() >= 1, "ninguém fica sem desenho")
	body.free()
	layer.free()


## Revisão do #698, D2: ligar "Reduzir clarões" vale para o que já está aceso e para o baque do pouso, sem tocar outro efeito.
func test_calm_turned_on_midway_reaches_what_is_already_lit_and_the_landing() -> void:
	var layer = _layer()
	var on := [false]
	layer.calm_of = func() -> bool: return on[0]
	var shakes: Array = []
	layer.shake_cb = func(amount: float) -> void: shakes.append(amount)
	layer.thump(Vector3.ZERO, 0.4)
	eq(shakes.size(), 1, "o pouso treme")
	on[0] = true
	layer.thump(Vector3.ZERO, 0.4)
	eq(shakes.size(), 1, "ligada com a tela vazia, o pouso seguinte já não treme")
	on[0] = false
	var aura = layer.find(layer.play("aura-brasa", {"from": Vector3.ZERO, "loop": true}))
	_run(layer, 1.0)
	var bright: float = (_param(aura.parts[0], "fx") as Vector4).w
	on[0] = true
	layer.advance(1.0 / 60.0)
	check((_param(aura.parts[0], "fx") as Vector4).w < bright * 0.8, "a aura acesa baixa no quadro seguinte (%.2f, era %.2f)" % [(_param(aura.parts[0], "fx") as Vector4).w, bright])
	layer.clear()
	layer.thump(Vector3.ZERO, 0.4)
	eq(shakes.size(), 1, "e o pouso não treme mais, mesmo sem efeito nenhum na tela")
	var peak := 0.0
	layer.play("estouro-solar", {"from": Vector3.ZERO})
	for i in 20:
		layer.advance(1.0 / 60.0)
		for lamp in layer._lights:
			peak = maxf(peak, lamp.light_energy if lamp.visible else 0.0)
	check(peak < 1.0, "a explosão não acende a rua num clarão (%.2f)" % peak)
	layer.free()


## #698, acabamento: nenhum efeito é cortado pelo chão. O portal inteiro (a borda acesa, 0,7 do quadro) fica acima dele, a onda da
## transformação nasce nos pés como cúpula, a da explosão no chão também, e no alto ela segue esfera.
func test_nothing_is_cut_by_the_ground() -> void:
	var layer = _layer()
	var portal = layer.find(layer.play("fenda", {"from": Vector3(2, 0, 2)}))
	_run(layer, 0.8)
	var half: float = (_param(portal.parts[0], "p0") as Vector4).x
	check(portal.parts[0].position.y - half * 0.7 > half * 0.2, "a borda do portal fica acima do chão (%.2f de %.2f)" % [portal.parts[0].position.y, half])
	layer.clear()
	var body := Node3D.new()
	tree.root.add_child(body)
	body.position = Vector3(3, 0, 1)
	var change = layer.find(layer.play("despertar", {"actor": body}))
	_run(layer, 1.3)
	eq(change.parts[4].position, body.position, "a onda da transformação nasce nos pés")
	eq((_param(change.parts[4], "p0") as Vector4).z, 1.0, "e é cúpula")
	layer.clear()
	for spot in [[Vector3(0, 0.3, 0), 1.0], [Vector3(0, 9, 0), 0.0]]:
		var blast = layer.find(layer.play("estouro-solar", {"from": Vector3(0, 0.3, 0), "to": spot[0]}))
		_run(layer, 0.4)
		check(absf((_param(blast.parts[4], "p0") as Vector4).z - spot[1]) < 0.01, "a onda da explosão a %.1f u" % spot[0].y)
		eq(blast.parts[6].visible, spot[1] > 0.5, "o chão só fica queimado por estouro perto dele")
		check(is_equal_approx(blast.parts[6].position.y, 0.02), "e a marca é no chão")
		layer.clear()
	body.free()
	layer.free()


## #698, acabamento: a teia deita na superfície que o fio atingiu, e só até a beira dela; no ar, sem parede nem corpo, não se abre.
func test_the_web_lies_on_what_the_thread_hit() -> void:
	var layer = _layer()
	for normal in [Vector3.RIGHT, Vector3.BACK, Vector3.LEFT]:
		var fx = layer.find(layer.play("fio-seda", {"from": Vector3(1, 0.5, 4), "to": Vector3(2, 3, 0), "normal": normal, "room": Vector4(0.2, 1, 0.1, 3)}))
		_run(layer, 0.5)
		check(fx.parts[1].visible, "a teia abriu")
		check(fx.parts[1].basis.z.normalized().dot(normal) > 0.999, "no plano da parede (%s)" % normal)
		var off: Vector3 = fx.parts[1].position - fx.to
		check(off.dot(normal) > 0.0 and off.length() < 0.05, "rente por fora")
		check(is_equal_approx((_param(fx.parts[1], "p0") as Vector4).x, 0.2), "com a beira da parede de limite")
		layer.clear()
	var loose = layer.find(layer.play("fio-seda", {"from": Vector3.ZERO, "to": Vector3(2, 3, 0)}))
	_run(layer, 0.5)
	check(not loose.parts[1].visible, "sem superfície não há teia no ar")
	layer.free()


## #698, acabamento: o rastro cobre o corpo do pé à cabeça sem tocar o chão, e quando o corpo para se apaga aos poucos, sem sumir de repente.
func test_the_trail_covers_the_body_and_fades_out_when_it_stops() -> void:
	var layer = _layer()
	var body := Node3D.new()
	tree.root.add_child(body)
	var fx = layer.find(layer.play("rastro-ciano", {"actor": body, "loop": true}))
	for _i in 40:
		body.position.x += 0.09
		layer.advance(1.0 / 60.0)
	var half: float = (_param(fx.parts[0], "misc") as Vector4).x
	check(half * 2.0 > fx.tall * 0.8, "do pé à cabeça (%.2f de %.2f)" % [half * 2.0, fx.tall])
	check(fx.parts[0].position.y - half > 0.02, "sem tocar o chão")
	var last := 0.0
	var steps := 0
	while fx.parts[0].visible and steps < 120: # parado: o trecho mais novo envelhece quadro a quadro até apagar
		layer.advance(1.0 / 60.0)
		steps += 1
		var head: float = fx.memory.material.get_shader_parameter("points")[0].w
		check(head >= last and head - last < 0.06, "apaga sem salto (%.2f depois de %.2f)" % [head, last])
		last = head
	check(steps > 25 and steps < 90, "em cerca de %d quadros" % steps)
	body.free()
	layer.free()
