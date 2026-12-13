extends "res://tests/test_base.gd"
## #452: paleta única dessaturada (teto de saturação HSV), luz por hora e estação (exposição, saturação e altura do sol) e
## rótulos do mundo legíveis de dia e de noite; o anel do jogador continua acima do teto (se destaca dos NPCs).

const Palette := preload("res://Scenes/render/palette.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const DayCycle := preload("res://Scenes/day_cycle.gd")
const Terrain := preload("res://Scenes/render/terrain_renderer.gd")
const Buildings := preload("res://Scenes/render/building_renderer.gd")
const BuildingLabels := preload("res://Scenes/render/building_labels.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")

const SEASONS := ["", "spring", "summer", "autumn", "winter"]
const CEILING := Palette.MAX_SATURATION + 0.005 ## folga do hexadecimal de 8 bits


func _base_colors() -> Array:
	var colors: Array = [Palette.EARTH, Palette.GRASS, Palette.TRUNK, Palette.ROCK, Palette.WALL_STONE, Palette.WALL_WOOD,
		Palette.BOOT]
	for list in [Palette.ROOFS, Palette.CLOTH, Palette.JEANS, Palette.HOSE, Palette.SNEAKERS, Palette.WEAR.values(),
			Buildings.ROOF_COLORS, Buildings.WALL_COLORS.values(), NpcLook.CLOTH_PALETTE, NpcLook.WEAR_COLORS.values()]:
		colors.append_array(list)
	return colors


func test_base_palette_stays_under_the_saturation_ceiling() -> void:
	for color in _base_colors():
		check(color.s <= CEILING, "cor base %s com saturação %.2f > %.2f" % [color.to_html(false), color.s, Palette.MAX_SATURATION])


func test_ground_and_crowns_are_muted_in_every_season() -> void:
	for key in SEASONS:
		var climate := {} if key == "" else {"season_key": key}
		for base in Terrain.TERRAIN_COLORS:
			var ground := Season.ground(base, climate)
			check(ground.s <= CEILING, "chão %s em '%s' com saturação %.2f" % [base.to_html(false), key, ground.s])
	var autumn := {"season_key": "autumn", "weather": {"foliage": {"fraction": 1.0, "turning": 1.0, "phase": "turning"}}}
	for roll in [0.0, 0.3, 0.6, 0.9]:
		var crown := Season.crown(Color.from_hsv(0.3, 0.55, 0.55), autumn, roll)
		check(crown.s <= CEILING, "copa de outono com saturação %.2f" % crown.s)


func _cycle() -> Array:
	var cycle := DayCycle.new()
	var environment := Environment.new()
	var sun := DirectionalLight3D.new()
	cycle.bind(sun, environment, StandardMaterial3D.new())
	return [cycle, environment, sun]


func _at(parts: Array, hour: float) -> Dictionary:
	parts[0].hour = hour
	parts[0]._apply()
	return {"exposure": parts[1].tonemap_exposure, "saturation": parts[1].adjustment_saturation, "sun": parts[2].rotation.x,
		"color": parts[2].light_color}


func test_exposure_and_grading_follow_the_hour() -> void:
	var parts := _cycle()
	var noon := _at(parts, 12.0)
	var dawn := _at(parts, 5.6)
	var dusk := _at(parts, 18.3)
	var night := _at(parts, 1.0)
	check(noon.exposure < dusk.exposure and dusk.exposure < night.exposure, "meio-dia < entardecer < noite: %s %s %s" % [noon.exposure, dusk.exposure, night.exposure])
	check(noon.exposure < dawn.exposure, "o amanhecer também é mais exposto que o meio-dia")
	check(is_equal_approx(night.exposure, DayCycle.NIGHT_EXPOSURE), "a claridade mínima da noite fica como era (#225)")
	check(parts[1].adjustment_enabled, "a gradação de cor está ligada")
	check(dusk.saturation > noon.saturation, "o entardecer é mais quente (mais cor) que o meio-dia")
	check(night.saturation < noon.saturation, "à noite o olho perde cor")
	check(dusk.color.b < noon.color.b, "a luz do entardecer é mais quente (menos azul)")
	parts[2].free()
	parts[0].free()


func test_season_changes_the_sun() -> void:
	var parts := _cycle()
	parts[0].set_season("summer")
	var summer := _at(parts, 12.0)
	parts[0].set_season("winter")
	var winter := _at(parts, 12.0)
	check(winter.sun > summer.sun, "no inverno o sol do meio-dia fica mais baixo: %s > %s" % [winter.sun, summer.sun])
	check(winter.color.b / winter.color.r > summer.color.b / summer.color.r, "e a luz do inverno é mais fria")
	check(winter.saturation < summer.saturation, "e mais pálida")
	parts[2].free()
	parts[0].free()


func _shown(fill: Color, exposure: float) -> Color:
	var linear := fill.srgb_to_linear() * exposure
	return Color(linear.r, linear.g, linear.b).linear_to_srgb()


func test_world_labels_are_legible_by_day_and_night() -> void:
	var label := Label3D.new()
	label.font_size = 40
	label.outline_size = 12
	BuildingLabels.fit_to_screen(label, 50.0) # a fonte sobe para 64: o contorno acompanha
	Palette.legible(label)
	check(float(label.outline_size) / float(label.font_size) >= Palette.LABEL_OUTLINE_RATIO - 0.01,
		"contorno proporcional à fonte: %d em %d" % [label.outline_size, label.font_size])
	check(is_equal_approx(label.outline_modulate.a, 1.0), "contorno opaco")
	for exposure in [DayCycle.NOON_EXPOSURE, DayCycle.NIGHT_EXPOSURE]:
		var ratio := Palette.contrast(_shown(label.modulate, exposure), label.outline_modulate)
		check(ratio >= Palette.LABEL_MIN_CONTRAST, "contraste do rótulo %.1f com exposição %s" % [ratio, exposure])
	label.free()


func test_player_ring_still_stands_out_from_the_muted_crowd() -> void:
	check(Palette.PLAYER_MARK.s > Palette.MAX_SATURATION + 0.1, "o anel do jogador fica acima do teto da paleta")
	for cloth in Palette.CLOTH:
		check(absf(Palette.luminance(Palette.PLAYER_MARK) - Palette.luminance(cloth)) > 0.2, "e mais claro que a roupa %s" % cloth.to_html(false))
