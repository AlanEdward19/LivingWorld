extends "res://tests/test_base.gd"
## #689: o que faz cada cena se ler: o sol do planeta na hora do mundo, a viagem sem trecho vazio, a órbita do cometa sem quina.

const Textures := preload("res://Scenes/cosmos/cosmos_textures.gd")
const Kit := preload("res://tests/cosmos_kit.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Bodies := preload("res://Scenes/cosmos/cosmos_bodies.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")
const Orbits := preload("res://Scenes/cosmos/cosmos_orbits.gd")


## Meio-dia no relógio é o sol no meridiano da casa; meia-noite, do outro lado; e ele sobe de manhã e desce à tarde.
func test_the_sun_over_the_house_follows_the_clock_of_the_world() -> void:
	var camera = Kit.camera(await _data())
	var model = camera.model
	for day in [0.0, 91.0, 200.0]:
		var height := {}
		for hour in [0.0, 6.0, 9.0, 12.0, 15.0, 18.0]:
			model.compute(day * 8.64e7, hour, 1.0)
			var id: String = model.data.universe.body
			var sun := M.to3(M.mul(model.positions[id], -1.0 / M.length(model.positions[id])))
			var place: Vector2 = model.site()
			height[hour] = (model.bases[id] * M.ground_basis(place.x, place.y).y).dot(sun)
		check(height[12.0] > 0.2, "dia %d: sol alto ao meio-dia (%.2f)" % [day, height[12.0]])
		check(height[0.0] < -0.0, "dia %d: noite à meia-noite (%.2f)" % [day, height[0.0]])
		check(height[9.0] > height[6.0] and height[12.0] > height[9.0] and height[15.0] < height[12.0] and height[18.0] < height[15.0], "dia %d: sobe até o meio-dia e desce" % day)
		check(absf(height[9.0] - height[15.0]) < 0.03, "dia %d: a manhã é o espelho da tarde" % day)
	model.data.close()


## Entre o planeta e o sistema, quem está em foco nunca some num ponto de menos de meio pixel, nem salta de tamanho.
func test_no_stretch_of_the_way_is_empty() -> void:
	var v = await Kit.view(tree)
	var last := -1.0
	for i in 96:
		var u := 1.0 + i * 0.01
		Kit.put(v, u)
		var px: float = Bodies.drawn_radius(v.model.body(v.model.body_id), v.model, u, v.camera.height, 540.0) / v.camera.height * 540.0
		check(px > 4.0, "em %.2f o planeta tem %.1f px" % [u, px])
		if last > 0.0:
			check(px / last > 0.72 and px / last < 1.25, "em %.2f ele vai de %.1f a %.1f px" % [u, last, px])
		last = px
	await _drop(v)


## Nas duas pontas a órbita de um cometa vira depressa: os pontos se juntam ali, e o corpo segue em cima da linha.
func test_a_comet_orbit_has_no_corner() -> void:
	var b := {"a": 1.0, "e": 0.967}
	var worst := 0.0
	var before := Vector2.ZERO
	var at := Vector2.ZERO
	for i in Orbits.STEPS + 3:
		var e := Orbits.spread(TAU * (i - 1) / Orbits.STEPS, b.e)
		var p := Vector2(cos(e) - b.e, sqrt(1.0 - b.e * b.e) * sin(e))
		p *= pow(p.length(), Model.SQUEEZE - 1.0) # como a escala do sistema a desenha
		if i >= 2:
			worst = maxf(worst, absf(rad_to_deg((at - before).angle_to(p - at))))
		before = at
		at = p
	check(worst < 5.0, "a maior quina tem %.1f graus" % worst)
	for e in [0.0, 0.7, 3.0, 5.9]:
		check(absf(Orbits.spread(Orbits.unspread(e, b.e), b.e) - e) < 1e-6, "a marca do corpo cai no ponto certo da linha")


## Uma estrela como o sol é quase branca, só um pouco quente; a fria é laranja e a quente, azulada.
func test_star_colours_follow_the_temperature() -> void:
	var sun := M.star_tint(5772.0)
	check(sun.b > 0.5 and sun.b < sun.r, "o sol não é amarelo-ovo (%s)" % sun)
	check(M.star_tint(3000.0).b < sun.b * 0.7, "a anã vermelha é laranja")
	check(M.star_tint(15000.0).b >= M.star_tint(15000.0).r, "a quente é azulada")


func _data():
	var d = Kit.data()
	await d.open()
	return d


func _drop(v: Node) -> void:
	var data = v.data
	v.queue_free()
	await tree.process_frame
	data.close()


## O gradiente do ruído entorta as nuvens: em 8 bits ele andava em degraus de 9 km, e de perto o céu virava retângulos.
func test_the_noise_has_more_steps_than_eight_bits() -> void:
	var slice: Image = Textures.noise_slices()[0]
	eq(slice.get_format(), Image.FORMAT_RGBAH)
	eq(Textures.noise_texture(Textures.noise_slices()).get_format(), Image.FORMAT_RGBAH)
