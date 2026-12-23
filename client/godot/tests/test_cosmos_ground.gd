extends "res://tests/test_base.gd"
## #689: a costura entre o mapa 3D e o planeta: o enquadramento da foto, a névoa que abre a partir do mapa, e nada ligado fora da passagem.

const Ground := preload("res://Scenes/cosmos/cosmos_ground.gd")
const Textures := preload("res://Scenes/cosmos/cosmos_textures.gd")


## A foto cai no chão no lugar certo: cada ponto do mapa, levado por across/up, é o mesmo que a câmera ortográfica da foto enxerga.
func test_the_photo_lands_on_the_ground_it_was_taken_of() -> void:
	var size := Vector2(60.0, 40.0)
	for yaw in [0.3, 2.4]:
		var axes := Basis.from_euler(Vector3(-0.9, yaw, 0.0))
		var box: Dictionary = Ground.framing(size, axes)
		for at in [Vector2.ZERO, Vector2(-30.0, -20.0), Vector2(30.0, 20.0), Vector2(12.0, -7.0)]:
			var world := Vector3(size.x * 0.5 + at.x, 0.0, size.y * 0.5 + at.y)
			var seen: Vector3 = (world - box.middle) * axes # nos eixos da câmera
			var want := Vector2(0.5 + seen.x / (box.half.x * 2.0), 0.5 - seen.y / (box.half.y * 2.0))
			var got := Vector2(at.x * box.across.x + at.y * box.across.y + box.across.z, at.x * box.up.x + at.y * box.up.y + box.up.z)
			check(got.distance_to(want) < 1e-4, "%s cai em %s, a câmera vê em %s" % [at, got, want])
			check(got.x >= -1e-4 and got.x <= 1.0001 and got.y >= -1e-4 and got.y <= 1.0001, "e está dentro da foto (%s)" % got)


## O mundo se abre a partir do mapa: nada além da borda com o mapa inteiro na tela, e daí só cresce.
func test_the_haze_opens_from_the_map_outwards() -> void:
	check(Ground.haze_reach(1.0, 300.0) < 1.0, "com o mapa inteiro na tela ainda não se vê além dele")
	eq(Ground.haze_left(1.0), 1.0, "e a névoa está inteira")
	var reach := 0.0
	var left := 1.0
	for i in range(1, 60):
		var risen := 1.0 + i * 0.1
		check(Ground.haze_reach(risen, 300.0) > reach and Ground.haze_left(risen) <= left, "abre sem voltar atrás (%.1f)" % risen)
		reach = Ground.haze_reach(risen, 300.0)
		left = Ground.haze_left(risen)
	eq(left, 0.0, "e acaba")


func _stage(root: Node) -> Dictionary:
	var camera := Camera3D.new()
	root.add_child(camera)
	camera.rotation = Vector3(-0.9, 0.6, 0.0)
	var label := Label3D.new()
	root.add_child(label)
	return {"environment": Environment.new(), "camera": camera, "size": Vector2(60.0, 40.0), "cell_m": 5.0, "labels": root, "label": label}


## O fundo só existe enquanto o mapa e o planeta se veem juntos; na volta a foto é outra (o mapa pode ter mudado).
func test_the_seam_only_works_during_the_passage() -> void:
	var root := Node3D.new()
	tree.root.add_child(root)
	var stage := _stage(root)
	var ground := Ground.new()
	root.add_child(ground)
	ground.setup(stage, PlaceholderTexture2D.new())
	ground.follow(0.0, false, Vector3.ONE, 0.1)
	check(not ground._back.visible and not ground._seam.visible and ground._studio == null, "no mapa: nada desenhado, nenhuma foto")
	ground.follow(0.2, false, Vector3.ONE, 0.1)
	check(ground._back.visible and ground._seam.visible and ground._studio == null, "na passagem: fundo e faixa; a foto espera o planeta inteiro por baixo")
	eq(ground._studio, null)
	check(await wait_until(func() -> bool: ground.fringe.follow(1.0, true); return ground.fringe.ready_now()), "as árvores de fora ficam prontas sem segurar o quadro")
	ground.follow(1.0, false, Vector3.ONE, 0.1)
	check(ground._studio != null, "com o planeta inteiro por baixo, uma foto")
	eq(stage.label.layers, Ground.UNSEEN, "a placa de nome não sai na foto")
	eq(ground._back.layers & ground._studio.get_child(0).cull_mask, 0, "nem o próprio fundo")
	eq(ground._seam.layers & ground._studio.get_child(0).cull_mask, 0, "nem a faixa de chão, que é o planeta")
	ground.follow(1.0, false, Vector3.ONE, 0.1)
	ground.follow(1.0, false, Vector3.ONE, 0.1)
	eq(ground._studio, null, "a foto feita solta a placa")
	ground.photo = {"texture": PlaceholderTexture2D.new()}
	ground.follow(1.0, false, Vector3.ONE, 2.0)
	eq(ground._studio, null, "e não se repete com a mesma luz")
	ground.follow(1.0, true, Vector3.ONE, 0.1)
	check(not ground._back.visible and not ground._seam.visible and not ground.fringe.visible, "mapa coberto: nada")
	ground.photo = {"texture": PlaceholderTexture2D.new()}
	ground.follow(1.0, false, Vector3.ONE, 0.1)
	check(ground._studio != null, "na descida a foto é nova")
	check(not ground.photo_now().is_empty(), "e a velha segura o chão até lá")
	root.queue_free()
	await tree.process_frame


## Vento em meia precisão: em 8 bits um degrau de 0,3 m/s aparecia como bloco nas nuvens.
func test_the_wind_reaches_the_clouds_without_steps() -> void:
	var grid := {"w": 2, "h": 1, "cloud": PackedFloat32Array([0.5, 0.5]), "east": PackedFloat32Array([4.0, 4.05]), "north": PackedFloat32Array([0.0, 0.0])}
	var image: Image = Textures.weather_image(grid)
	check(image.get_pixel(1, 0).g > image.get_pixel(0, 0).g, "5 cm/s de diferença ainda é diferença")
