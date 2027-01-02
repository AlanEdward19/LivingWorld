extends RefCounted
## #692 (ADR-0075): o corpo de quem tem poder à vista: a forma (`Presentation.forms`: escala, pele, cabelo, olhos, roupa, brilho, peças) e a
## pose (carregar, disparar, voar...). Só existe para quem está em forma ou em pose; o resto do mundo tem `actor.power == null` e não paga
## nada. Nada aqui conhece um poder: a forma chega pronta do dado e a pose, do que o motor projeta.

const Pose := preload("res://Scenes/body_pose.gd")
const Poses := preload("res://Scenes/power/power_poses.gd")
const Room := preload("res://Scenes/power/power_room.gd")
const FormMesh := preload("res://Scenes/power/form_mesh.gd")
const CreatureBody := preload("res://Scenes/power/creature_body.gd")
const KINDLE := preload("res://shaders/power/kindle.gdshader")

const GROW_S := 0.55 ## a troca de tamanho e o cabelo que sobe passam um pouco do ponto e assentam
const FLASH_S := 0.6
const FLASH_TOP := 0.8 ## 1 seria o branco: o bastante para esconder a troca, sem apagar a silhueta (de dia o fundo já é claro)
const CALM_BURN := 0.3 ## com "Reduzir clarões" a energia no corpo não passa deste brilho (acima de 1 seria o branco)
const SIDED: Array[String] = ["fire", "cast", "swing"] ## poses com lado: a mão que lança (ou segura o fio)
const AIMED: Array[String] = ["charge", "fire", "cast"] ## poses que se viram para `aim`
const AIM_MIN_U := 0.3 ## alvo mais perto que isto não tem rumo
const EXIT_S := 0.24 ## da pose de poder de volta à de sempre
const SKIN_MIX := 0.65 ## quanto o `tint` cobre a pele
const HEAD_RIM := 0.06
const CAPE_CLEAR := 0.045 ## a barra da capa nunca chega mais perto do chão que isto
## Onde cada âncora fica: [parte, ponto]. Mão e pé trocam de nó com o detalhe do corpo (`_holder`).
const ANCHOR_AT := {"head": Vector3.ZERO, "torso": Vector3(0, 0.62, 0), "back": Vector3(0, 0.815, -0.10), "waist": Vector3(0, 0.42, 0)}

const SOLE_POINTS: Array[Vector3] = [Vector3(0, -0.005, -0.034), Vector3(0, -0.022, -0.012), Vector3(0, -0.022, 0.09), Vector3(0, -0.005, 0.128)]

## A grossura do corpo em volta de cada trecho (u), para o que está em volta (`power_room.gd`): só com `solids` por perto.
const TRUNK_R := 0.125
const LEG_R := 0.07
const HAND_R := 0.05
const SLEEVE_R := 0.07 ## o braço de cima com a manga
const ROOM_BACK := 7.0 ## 1/s: longe da parede o desenho volta ao lugar do motor
const CRAMPED_U := 0.14 ## a pose larga que precisaria sair do lugar mais que isto não cabe aqui

static var _glowing: Dictionary = {} ## cor|brilho -> material compartilhado

var form: Dictionary = {} ## a forma vestida ({} = a de sempre)
var pose := ""
var power := 0.0 ## 0..1: a carga (ou a velocidade), para as poses
var turn := 0.0 ## rad/s: a curva inclina quem voa
var lift := 0.0 ## u acima do chão (voo, salto): só o desenho sobe
var high := 0.0 ## u acima do chão que já vêm na posição do corpo (a viagem voando de um NPC)
var heat := 0.0 ## 0..1: a energia que o corpo junta antes da troca (o efeito `transform` manda)

var climb = null ## #953: `PowerClimb` de quem escala uma parede ou está num telhado; nulo em todos os outros
var carry := Vector3.ZERO ## #953: o quanto o desenho está ao lado do lugar do motor (encostado na parede, por fora do beiral), no mundo

var solids: Array = [] ## o que está de pé por perto (`power_room.gd`), no mundo; vazio em campo aberto

var _shift := Vector3.ZERO ## o quanto o desenho saiu do lugar do motor para não entrar em nada (mundo)
var _actor
var _clock := 0.0 ## s na pose de agora
var _out := -1.0 ## s desde que a pose acabou (-1 = em pose)
var _now: Dictionary = {} ## os alvos desenhados no último quadro
var creature = null ## #1370: `CreatureBody` da forma que troca o corpo inteiro
var _parts: Array = [] ## [nó, peça, espelhada?]
var _on_rig := false
var on_skin := false ## #1188: as peças estão no corpo novo
var _swap := 1.0 ## 0..1 da troca de tamanho
var _from_scale := 1.0
var _flash := 0.0
var _overlay: ShaderMaterial = null
var _covered: Array = [] ## malhas com a camada de energia
var _base_eye: Variant = null
var _pulse := 0.0
var _last_at := Vector3.INF
var _speed := 0.0
var calm := false ## "Reduzir clarões": a troca de forma acende só o contorno (o diretor a acerta a cada quadro)


func _init(actor) -> void:
	_actor = actor
	_base_eye = actor._eye_color


## Nada mais a mostrar: o dono pode soltar.
func idle() -> bool:
	return form.is_empty() and pose == "" and _now.is_empty() and heat == 0.0 and _flash <= 0.0 and _swap >= 1.0 and lift == 0.0 and climb == null and _ends.is_empty()


func on_wall() -> bool:
	return climb != null and climb.mode == climb.WALL


## O penteado da forma é dos que se erguem (malha própria, `FormMesh.SPIKED`)?
func raises_hair() -> bool:
	return String(form.get("hair", {}).get("style", "")) in FormMesh.SPIKED


## ---- forma --------------------------------------------------------------------------------------------------------------

## Veste a forma (`{}` = volta à de sempre). `now` = já estava assim quando a pessoa entrou na cena: sem clarão nem crescimento.
func wear(next: Dictionary, now: bool = false) -> void:
	if next.get("id", "") == form.get("id", ""):
		return
	_from_scale = _scale_now()
	form = next
	_swap = 1.0 if now else 0.0
	_flash = 0.0 if now else 1.0
	heat = 0.0
	_undress()
	dress()
	_grow()


## Refaz a forma por cima do corpo: o motor mudou a roupa, o chapéu ou a idade (o ator chama depois de se vestir).
func dress() -> void:
	if form.is_empty():
		return
	var a = _actor
	var glow: Color = _glow_color()
	var strength: float = float(form.glow.strength)
	if form.outfit.color != null:
		a._shirt.albedo_color = form.outfit.color
		if a._coat != null:
			a._coat.albedo_color = form.outfit.color
	var skin: Color = a._skin_color
	if form.tint != null:
		skin = skin.lerp(form.tint, SKIN_MIX)
	a._skin_mesh.material_override = material(skin, glow, strength * 0.22, HEAD_RIM)
	if form.eyes != null:
		a._eye_color = form.eyes
	var hair: Dictionary = form.hair
	if hair.style != "":
		a._hair_mesh.mesh = FormMesh.hair(hair.style, hair.lift)
		a._hair_mesh.scale = Vector3.ONE
		if a._hat != null: # o cabelo que se ergue não cabe no chapéu
			a._hat.visible = false
		a._shade_head()
	elif hair.lift > 0.0:
		a._fit_hair() # da medida de sempre: vestir de novo (perto e longe, roupa nova) não soma
		a._hair_mesh.scale.y *= 1.0 + 0.35 * hair.lift
	if hair.color != null:
		a._hair_mesh.material_override = material(hair.color, hair.color, hair.glow * 0.4, HEAD_RIM)
	if a._rig != null:
		a._rig.refit(a)
	_build_parts()
	a._face_expression = "-"
	a._refresh_face()
	if a.skin != null: # #1188
		a.skin.due = true
	_grow()


## Devolve o corpo ao que o motor diz (roupa, pele, cabelo, olhos, tamanho), sem resíduo da forma.
func _undress() -> void:
	var a = _actor
	for entry in _parts:
		if is_instance_valid(entry[0]):
			entry[0].free()
	_parts.clear()
	if creature != null:
		creature.free()
		creature = null
	a._eye_color = _base_eye
	a._skin_mesh.material_override = a._shared_mat(a._skin_color * a.Look.SICK_SKIN if bool(a.spec.get("ill", false)) else a._skin_color)
	a._paint_shirt()
	if a._coat != null:
		a._sync_coat()
	if a._hat != null:
		a._hat.visible = String(a.worn.get("kind", "")) != "sleep"
	a._fit_hair()
	a._paint_hair()
	a._shirt.emission = Color.BLACK
	if a._rig != null:
		a._rig.refit(a)
	a._face_expression = "-"
	a._refresh_face()
	if a.skin != null: # #1188
		a.skin.due = true


var aim: Variant = null ## o ponto do mundo a que o uso de agora vai (nulo = para onde o corpo já olha)
var other_hand := false ## lança com a mão de x negativo (a do lado aberto da câmera, em quem o jogador conduz)


## Solta tudo (a pessoa saiu de cena ou o mundo trocou de catálogo): o corpo de sempre, no mesmo quadro.
func remove() -> void:
	other_hand = false
	aim = null
	form = {}
	pose = ""
	_now = {}
	lift = 0.0
	climb = null
	carry = Vector3.ZERO
	_ends = []
	_open_palms()
	_shift = Vector3.ZERO
	_flash = 0.0
	heat = 0.0
	_swap = 1.0
	_uncover()
	if _actor._hair_mesh != null:
		_actor._hair_mesh.rotation = Vector3.ZERO
	_undress()
	_actor.scale = Vector3.ONE * _base_scale()


func _base_scale() -> float:
	return float(_actor.spec.get("scale", 1.0))


func _scale_now() -> float:
	return _actor.scale.y / maxf(_base_scale(), 0.01)


func _glow_color() -> Color:
	if form.glow.color != null:
		return form.glow.color
	for other in [form.hair.color, form.tint]:
		if other != null:
			return other
	return Color.WHITE


## O tamanho da troca: passa um pouco do alvo e volta (o corpo "estoura" na forma nova); o cabelo sobe junto.
func _grow() -> void:
	var k := _swap
	var over := 1.0 - pow(1.0 - k, 3.0) * cos(k * 9.0)
	var goal: float = float(form.get("scale", 1.0))
	_actor.scale = Vector3.ONE * _base_scale() * lerpf(_from_scale, goal, over)


## Material de peça acesa, um por cor e brilho para o mundo todo.
## `rim` = a borda clara que recorta o corpo; na cabeça ela é fraca: forte, pele e cabelo escuros viram um capacete de vidro.
static func material(color: Color, glow: Color, strength: float, rim: float = 0.28) -> StandardMaterial3D:
	var level := snappedf(strength, 0.05)
	var key := "%s|%s|%.2f|%.2f" % [color.to_html(), glow.to_html() if level > 0.0 else "", level, rim]
	if not _glowing.has(key):
		var m := StandardMaterial3D.new()
		m.albedo_color = color
		m.roughness = 0.75
		m.rim_enabled = true
		m.rim = rim * (1.0 + minf(level, 1.0) * 1.8)
		m.rim_tint = 0.45 if rim >= 0.2 else 0.85
		if level > 0.0:
			m.emission_enabled = true
			m.emission = glow
			m.emission_energy_multiplier = level
		_glowing[key] = m
	return _glowing[key]


func _build_parts() -> void:
	for entry in _parts:
		if is_instance_valid(entry[0]):
			entry[0].free()
	_parts.clear()
	_on_rig = _rigged()
	if creature != null:
		creature.free()
		creature = null
	if not form.get("creature", {}).is_empty() and _actor.skin != null:
		_uncover() # o clarão da troca passa para o corpo novo
		creature = CreatureBody.put_on(_actor, form.creature, _swap >= 1.0 and not _actor.is_inside_tree())
	on_skin = _actor.skin != null and _actor.skin.stands()
	for data in (form.get("parts", []) if creature == null or not on_skin else []): # a criatura já traz as dela
		_add_part(data, false)
		if data.mirror:
			_add_part(data, true)
	if _actor._first_person:
		_actor._own_head_layers()


func _add_part(data: Dictionary, mirrored: bool) -> void:
	var anchor: String = data.anchor
	if mirrored and anchor.right(1) in ["L", "R"]:
		anchor = anchor.left(-1) + ("R" if anchor.right(1) == "L" else "L")
	var holder := _holder(anchor)
	var side := -1.0 if mirrored else 1.0
	var node := MeshInstance3D.new()
	node.mesh = FormMesh.part(data.shape, data.size)
	var color: Color = data.color if data.color != null else _glow_color()
	node.material_override = material(color, color, data.glow)
	if data.shape in ["cape", "ring"]: # o avesso do pano e da faixa aparece
		node.material_override = _two_sided(color, data.glow)
	node.position = holder[1] + Vector3(data.at.x * side, data.at.y, data.at.z)
	var turned: Vector3 = data.rot * (PI / 180.0)
	node.rotation = Vector3(turned.x, turned.y * side, turned.z * side)
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if data.shape == "cape" else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	if data.shape == "cape":
		node.set_meta("cape", true) # #1361: a rajada de quem passa correndo a levanta
	(holder[0] as Node3D).add_child(node)
	_parts.append([node, data, mirrored])


static func _two_sided(color: Color, strength: float) -> StandardMaterial3D:
	var key := "two|%s|%.2f" % [color.to_html(), strength]
	if not _glowing.has(key):
		var m: StandardMaterial3D = material(color, color, strength).duplicate()
		m.cull_mode = BaseMaterial3D.CULL_DISABLED
		_glowing[key] = m
	return _glowing[key]


func _rigged() -> bool:
	return _actor._rig != null and _actor._rig.active


## [nó, ponto] da âncora: com o corpo articulado a mão e o pé são os de verdade; longe, a ponta do braço e da perna.
func _holder(anchor: String) -> Array:
	var a = _actor
	if on_skin: # #1188: no corpo novo, na medida dele
		return [a.skin.holder(anchor), Vector3.ZERO]
	if ANCHOR_AT.has(anchor):
		return [a._head if anchor == "head" else a._body, ANCHOR_AT[anchor]]
	var i := 0 if anchor.ends_with("L") else 1
	if anchor.begins_with("hand"):
		return [a._rig._hands[i], Vector3(0, 0.02, 0)] if _rigged() else [a._arms[i], Vector3(0, -0.29, 0)]
	return [a._rig._ankles[i], Vector3(0, 0.03, 0)] if _rigged() else [a._legs[i], Vector3(0, -0.31, 0)]


## ---- por quadro (só de quem está nisto) -------------------------------------------------------------------------------------

## O que muda com o tempo e não depende da pose: a troca de tamanho, o clarão no corpo e o brilho.
func step(dt: float) -> void:
	_pulse += dt
	if _swap < 1.0:
		_swap = minf(1.0, _swap + dt / GROW_S)
		_grow()
		if form.get("hair", {}).get("style", "") != "":
			var up := 1.0 - pow(1.0 - _swap, 3.0) * cos(_swap * 11.0)
			_actor._hair_mesh.scale = Vector3(1.0, lerpf(0.45, 1.0, up), 1.0)
	_flash = maxf(0.0, _flash - dt / FLASH_S)
	var burn := maxf(heat, 0.0) if _flash <= 0.0 else FLASH_TOP * _flash * _flash
	if calm:
		burn = minf(burn, CALM_BURN) # só o contorno, sem o branco
	if burn > 0.004:
		_cover(burn)
	elif not _covered.is_empty():
		_uncover()


func _cover(burn: float) -> void:
	if _overlay == null:
		_overlay = ShaderMaterial.new()
		_overlay.shader = KINDLE
	_overlay.set_shader_parameter("heat", burn)
	_overlay.set_shader_parameter("tint", _glow_color() if not form.is_empty() else Color("ffd9a0"))
	if _covered.is_empty():
		for found in _actor._body.find_children("*", "MeshInstance3D", true, false) + _actor._legs[0].find_children("*", "MeshInstance3D", true, false) \
				+ _actor._legs[1].find_children("*", "MeshInstance3D", true, false) \
				+ (_actor.skin.find_children("*", "MeshInstance3D", true, false) if _actor.skin != null else []):
			(found as MeshInstance3D).material_overlay = _overlay
			_covered.append(found)


func _uncover() -> void:
	for node in _covered:
		if is_instance_valid(node):
			node.material_overlay = null
	_covered.clear()


## #1188: a mão que a pose de agora usa (0 = a direita), −1 se não é de um lado só.
func acting_hand() -> int:
	return (0 if other_hand else 1) if pose in SIDED else -1


## Começa ou termina uma pose. A mesma de novo só recomeça se for golpe (`restart`).
func strike_pose(name: String, restart: bool = false) -> void:
	if name == pose and not restart:
		return
	if name == "" and pose != "":
		_out = 0.0
	elif name != "":
		_out = -1.0
	pose = name
	_clock = 0.0


## Depois de a pose de sempre estar pronta (o ator chama no fim do `_animate`): leva o corpo aos alvos da pose de poder por IK.
func apply(dt: float) -> void:
	var a = _actor
	if not form.is_empty():
		if _on_rig != _rigged() or on_skin != (a.skin != null and a.skin.stands()):
			dress() # o corpo ganhou ou perdeu as juntas: as peças da mão e do pé mudam de nó
		var glow: float = float(form.glow.strength)
		if glow > 0.0:
			a._shirt.emission = _glow_color() * glow * (0.30 + 0.06 * sin(_pulse * 5.0))
	_clock += dt
	var blown := 1.0 if pose == "charge" else (0.45 if not form.is_empty() else 0.0) # a energia sobe pelo cabelo
	a._hair_mesh.rotation = Vector3(sin(_pulse * 23.0) * 0.045 - 0.03, 0, sin(_pulse * 17.0 + 1.0) * 0.05) * blown
	if pose == "land" and _clock >= Poses.LAND_S:
		strike_pose("")
	_face_house()
	if climb != null:
		climb.turned(a.basis)
		if _ends.is_empty() and _rigged(): # começou agora: o membro parte de onde a pose de sempre o tem
			_ends = [0, 1, 2, 3].map(_read_limb)
			_drawn = Transform3D(a.basis, drawn_at())
	if pose != "" or not _now.is_empty():
		_pose(dt)
	elif lift > 0.0 or carry != Vector3.ZERO:
		_raise(lift)
	if climb != null or not _ends.is_empty():
		if climb != null and climb.treading() and not pose in Poses.AIRBORNE:
			_tilt_soles(climb.tilt())
		_clear_house(dt)
	if not _parts.is_empty():
		_hang(dt)
	_held_off = _off_now()


const CLIMB_HZ := 60.0
const FAR_HZ := 20.0 ## sem as juntas de perto
const TURNED := 0.05 ## rad: virou mais que isto: o pé já está noutro ponto da água
var _held := false ## #953: já escalava no quadro anterior
var _held_s := 0.0 ## #953: s desde que a pose de quem escala foi refeita
var _beat := 0.0
var _held_yaw := 0.0
var _touch: Array = [] ## as pontas das mãos e dos pés nela, vistas do corpo: [ponto, grossura]
var _held_off := Vector3.ZERO ## o lugar do corpo nela


## #953: com mais de 60 quadros por segundo a pose de quem escala, que confere cada membro contra a casa, é refeita 60 vezes por segundo; nos quadros
## do meio o corpo inteiro acompanha o caminho. De longe bastam 20. Quem vira, ou
## vai pôr a mão ou o pé dentro da casa, refaz na hora. Devolve o tempo que a pose tem de andar; 0 = este quadro só acompanha.
func due(dt: float) -> float:
	if climb == null or climb.mode == "":
		_held = false
		return dt
	_held_s = _held_s + dt if _held else dt
	var every := 1.0 / (CLIMB_HZ if _rigged() else FAR_HZ)
	_beat = _beat + dt if _held else every
	if _beat < every - 0.0005 and absf(angle_difference(climb.yaw, _held_yaw)) < TURNED and not climb.touches(_touch):
		_follow()
		return 0.0
	dt = _held_s
	_held_s = 0.0
	_held_yaw = climb.yaw
	_beat = clampf(_beat - every, 0.0, every) # o que passou conta para a próxima: a 75 quadros por segundo são 60 poses, não 37
	_held = true
	return dt


func _face_house() -> void:
	if climb != null and climb.mode in [climb.WALL, climb.BACK]: # #953: de frente para a parede, vá para onde for
		_actor.rotation.y = climb.yaw


func _off_now() -> Vector3:
	return Vector3(0, lift, 0) + _actor.basis.inverse() * carry


func _follow() -> void:
	_face_house()
	var by := _off_now() - _held_off
	_held_off += by
	_actor._body.position += by
	for leg in _actor._legs:
		leg.position += by
	if _rigged():
		_actor._rig._pelvis.position += by


## Onde o corpo é desenhado: a posição do motor com a altura do voo.
func drawn_at() -> Vector3:
	return _actor.position + carry + Vector3(0, lift * _actor.scale.y, 0)


func _raise(by: float) -> void: # o corpo inteiro sobe, na pose em que está
	var off: Vector3 = Vector3(0, by, 0) + _actor.basis.inverse() * carry
	_actor._body.position += off
	for leg in _actor._legs:
		leg.position += off
	if _rigged():
		_actor._rig._pelvis.position += off


const SHOE_AT: Array = [[Vector3(0, 0, 0.12), 0.014], [Vector3(0, 0, -0.03), 0.014], [Vector3(-0.036, -0.012, 0.0), 0.014], [Vector3(0.036, -0.012, 0.0), 0.014],
	[Vector3(-0.03, -0.012, 0.09), 0.014], [Vector3(0.03, -0.012, 0.09), 0.014], [Vector3(-0.025, -0.012, -0.022), 0.014], [Vector3(0.025, -0.012, -0.022), 0.014]]
const SHOE_TOUCH: Array = [[Vector3(0, 0, 0.12), 0.014], [Vector3(0, 0, -0.03), 0.014], [Vector3(0, -0.012, 0.09), 0.014], [Vector3(0, -0.012, -0.022), 0.014]]
const PALM_TOUCH: Array = [[Vector3(0, -0.085, 0), 0.016]]
const TOUCH_SLACK := 0.012 ## u: o encosto que não conta
const STEADY := 0.09 ## u por quadro (a 60 por segundo): a mão e o pé não andam mais que isto em volta do corpo quando a pose troca
const LEG_AT: Array = [[-0.5, 0.06], [0.0, 0.05], [0.35, 0.045], [0.65, 0.035]] ## o que da perna não entra na casa: [onde (-1 raiz, 0 junta, 1 ponta), grossura]
const ARM_AT: Array = [[0.0, 0.055], [0.5, 0.05], [0.9, 0.035]]
const PALM_AT: Array = [[Vector3.ZERO, 0.035], [Vector3(0, -0.04, 0), 0.03], [Vector3(0, -0.085, 0), 0.016]]

const SWING := 0.35 ## rad por quadro (a 60 por segundo): o joelho e o cotovelo não giram mais que isto em volta do membro
const JOINT := 0.13 ## u por quadro: nem andam mais que isto
const FOLD := Vector2(0.47, 0.645) ## do comprimento deles: a perna e o braço que trocam de lugar não se fecham mais que isto (a junta rodopiaria)

var _ends: Array = [] ## #953: como as duas pernas e os dois braços ficaram no quadro anterior, vistos do corpo ([ponta, eixo, para onde a junta aponta, junta]); vazio em quem não escala
var _drawn := Transform3D() ## o corpo como foi desenhado no quadro anterior
var _loose := 0.0 ## s desde que largou a casa: o limite do passo do membro afrouxa até sumir


## #953: com a pose posta, o que entraria na casa sai dela (a junta gira para fora, e só depois a ponta anda) e o membro que trocou de alvo vai até ele
## sem pular; a barra da saia sobe.
func _clear_house(dt: float) -> void:
	if not _rigged() or pose in Poses.AIRBORNE:
		_ends = []
		_touch.clear()
		return
	var rig = _actor._rig
	var off: Vector3 = Vector3(0, lift, 0) + _actor.basis.inverse() * carry
	var held: bool = climb != null and climb.mode != ""
	_loose = 0.0 if held else _loose + dt
	var most := STEADY * clampf(dt * 60.0, 0.5, 3.0) * (1.0 + 12.0 * _loose)
	var was := _ends
	var late := false
	_ends = []
	_touch.clear()
	var now := Transform3D(_actor.basis, drawn_at())
	var moved := now.affine_inverse() * _drawn # do corpo de antes ao de agora: onde a mão e o pé ficariam se não saíssem do lugar
	_drawn = now
	for n in 4:
		var limb := _limb(n, off)
		var tip: Node3D = rig._hands[n % 2] if n > 1 else rig._ankles[n % 2]
		var frame: Basis = (limb.frame as Transform3D).basis
		limb["tips"] = PALM_AT if n > 1 else SHOE_AT
		limb["bones"] = ARM_AT if n > 1 else LEG_AT
		limb["turn"] = frame * limb.node.basis * limb.joint.basis * tip.basis
		var end := _end_of(limb)
		var last: Vector3 = was[n][0] if n < was.size() else end
		if n < was.size():
			var goal := _pole(limb)
			var pole := _swung(was[n], _axis(limb), goal, SWING * most / STEADY)
			if pole != goal:
				late = late or pole.angle_to(goal) > 0.02
				_bend(limb, end, pole)
		if held:
			end = _free(limb, last)
		if end.distance_to(last) > most:
			late = true
			var next := last + (end - last).limit_length(most)
			var root: Vector3 = (limb.frame as Transform3D) * (limb.node as Node3D).position - off
			var fold: float = (FOLD.y if n > 1 else FOLD.x) * (limb.upper + limb.lower)
			if next.distance_to(root) < fold and end.distance_to(root) > next.distance_to(root):
				next = root + (next - root).normalized() * fold
			_bend(limb, next, _pole(limb))
			if held:
				var got := _free(limb, last) - next
				if n < 2 and climb.treading() and Vector2(got.x, got.z).length() > 0.015: # a platibanda ou a beira no caminho do pé: primeiro ele sobe
					_bend(limb, moved * last + Vector3(0, most, 0), _pole(limb)) # de onde estava no mundo, não no corpo que anda
					_free(limb, last)
		if n < was.size() and _joint_of(limb).distance_to(was[n][3]) > JOINT * most / STEADY:
			late = true
			_ease_joint(limb, was[n], JOINT * most / STEADY)
		if held and n < was.size():
			_settle(limb, was[n], moved, most / STEADY)
		tip.basis = (frame * limb.node.basis * limb.joint.basis).inverse() * (limb.turn as Basis)
		if held:
			for t: Array in PALM_TOUCH if n > 1 else SHOE_TOUCH:
				_touch.append([_end_of(limb) + (limb.turn as Basis) * (t[0] as Vector3), t[1] - TOUCH_SLACK])
		_ends.append([_end_of(limb), _axis(limb), _pole(limb), _joint_of(limb)])
	if held and rig._hem.visible:
		_clear_hem(rig, off)
	if climb == null and not late: # tudo já no lugar da pose de sempre
		_ends = []


## A perna (0, 1) ou o braço (2, 3) em números; `off` = o quanto o corpo está fora do lugar do motor.
func _limb(n: int, off: Vector3) -> Dictionary:
	var rig = _actor._rig
	var i := n % 2
	if n > 1:
		return {"frame": _actor._body.transform, "node": _actor._arms[i], "joint": rig._elbows[i], "upper": Pose.UPPER_ARM, "lower": Pose.FOREARM, "off": off}
	return {"frame": Transform3D(), "node": _actor._legs[i], "joint": rig._knees[i], "upper": _actor.thigh, "lower": _actor.shin, "off": off}


## Para onde a junta aponta, a partir de onde apontava (`was`), sem girar mais que `most` rad: o eixo do membro mudou e ela vai com ele.
static func _swung(was: Array, axis: Vector3, goal: Vector3, most: float) -> Vector3:
	var from: Vector3 = was[2]
	var old: Vector3 = was[1]
	if old.dot(axis) > -0.99:
		from = Quaternion(old, axis) * from
	from = (from - axis * from.dot(axis)).normalized()
	var angle := from.signed_angle_to(goal, axis)
	return goal if from == Vector3.ZERO or absf(angle) <= most else from.rotated(axis, signf(angle) * most)


## A ponta do membro (tornozelo, punho) vista do corpo, sem a altura dele.
func _end_of(limb: Dictionary) -> Vector3:
	var node: Node3D = limb.node
	var joint: Node3D = limb.joint
	return (limb.frame as Transform3D) * (node.position + node.basis * (Vector3(0, -limb.upper, 0) + joint.basis * Vector3(0, -limb.lower, 0))) - limb.off


## O joelho ou o cotovelo, no mesmo referencial.
func _joint_of(limb: Dictionary) -> Vector3:
	var node: Node3D = limb.node
	return (limb.frame as Transform3D) * (node.position + node.basis * Vector3(0, -limb.upper, 0)) - limb.off


## A junta gira de volta, com a ponta no lugar, até não ter andado mais que `most` desde `was`.
func _ease_joint(limb: Dictionary, was: Array, most: float) -> void:
	var end := _end_of(limb)
	var axis := _axis(limb)
	var goal := _pole(limb)
	for k in 5:
		_bend(limb, end, _swung(was, axis, goal, SWING * (4 - k) * 0.5))
		if _joint_of(limb).distance_to(was[3]) <= most:
			return


const FAULT := 0.008 ## u: até aqui o membro conta como fora da casa (a sola pisada já toca a água nisto)
const OVER_EDGE := 0.3 ## passando a beira o quadril quase não desce atrás do pé mais baixo: as coxas passam por cima dela
const GOOD := 0.004 ## o erro que ainda serve, para não procurar mais
const LEAP := 0.13 ## u por quadro: nem a ponta nem a junta andam mais que isto em volta do corpo
const LIFTS: Array[float] = [0.0, 0.025, 0.09]
const TURNS: Array[float] = [0.0, 0.4, -0.4, 1.0, -1.0]


## O quanto a posição do membro erra: o que entra na casa e o que passa do passo de um quadro. 0 = serve.
func _fault(limb: Dictionary, was: Array, pace: float) -> float:
	var end := _end_of(limb)
	var joint := _joint_of(limb)
	var over := maxf(end.distance_to(was[0]) - LEAP * pace, 0.0) + maxf(joint.distance_to(was[3]) - LEAP * pace, 0.0)
	if limb.get("clear", false): # `_free` acabou de conferir esta mesma posição
		return over
	return over + maxf(maxf(_tips_need(limb, end).length(), _bones_need(limb, end, joint).length()) - FAULT, 0.0)


## Sair da casa e andar pouco brigam na beira do telhado. Quando não coube, a ponta fica onde está e a junta gira ou se ergue da água; se ainda não
## cabe, vale a posição do quadro anterior (que estava fora da casa), parada no mundo ou um pouco acima.
func _settle(limb: Dictionary, was: Array, moved: Transform3D, pace: float) -> void:
	var best := _fault(limb, was, pace)
	if best <= 0.0:
		return
	var root: Vector3 = (limb.frame as Transform3D) * (limb.node as Node3D).position - (limb.off as Vector3)
	var kept := moved * (was[0] as Vector3)
	var joint := moved * (was[3] as Vector3) - root
	var end := _end_of(limb)
	var pole := _pole(limb)
	var clear: Vector3 = climb.tilt() * Vector3.UP if climb.treading() else Vector3.FORWARD # para longe da água, ou da parede
	for from: Vector3 in [end, kept]:
		for up in LIFTS:
			var to := from + Vector3(0, up, 0)
			var axis := (to - root).normalized()
			var side := joint - axis * joint.dot(axis)
			side = side.normalized() if side.length() > 0.005 else (pole - axis * pole.dot(axis)).normalized()
			var ways: Array = TURNS.map(func(turned: float) -> Vector3: return side.rotated(axis, turned))
			ways.append((side + clear * 1.5).normalized())
			ways.append(clear)
			for way: Vector3 in ways:
				_bend(limb, to, way)
				var fault := _fault(limb, was, pace)
				if fault < best - 0.0005:
					best = fault
					end = _end_of(limb)
					pole = _pole(limb)
					if best <= 0.0:
						return
			if best <= GOOD: # não vale procurar mais: abaixo da folga de contato
				_bend(limb, end, pole)
				return
	_bend(limb, end, pole)


## Da raiz à ponta do membro (unitário), visto do corpo.
func _axis(limb: Dictionary) -> Vector3:
	return (_end_of(limb) + limb.off - (limb.frame as Transform3D) * (limb.node as Node3D).position).normalized()


## Para onde a junta (joelho, cotovelo) aponta agora (unitário, perpendicular ao eixo), visto do corpo.
func _pole(limb: Dictionary) -> Vector3:
	var node: Node3D = limb.node
	var turn: Basis = (limb.frame as Transform3D).basis * node.basis
	var axis := _axis(limb)
	var knee: Vector3 = turn * Vector3(0, -limb.upper, 0)
	var side: Vector3 = knee - axis * knee.dot(axis)
	if side.length() < 0.005: # esticado
		side = turn.z - axis * turn.z.dot(axis)
	return side.normalized()


func _bend(limb: Dictionary, end: Vector3, pole: Vector3) -> void:
	var node: Node3D = limb.node
	var back: Transform3D = (limb.frame as Transform3D).affine_inverse()
	var sol := Pose.solve_limb(back * (end + limb.off) - node.position, limb.upper, limb.lower, back.basis * pole)
	node.basis = sol.basis
	limb.joint.basis = Basis(Vector3.RIGHT, float(sol.flex))
	limb["clear"] = false


## Tira o membro da casa, para o lugar livre mais perto de `last`; devolve onde a ponta ficou.
func _free(limb: Dictionary, last: Vector3) -> Vector3:
	for n in 10:
		var now := _end_of(limb)
		var back := last - now if n < 6 else Vector3.ZERO # não coube daquele lado: a saída mais curta
		var need := _tips_need(limb, now, back)
		var bent := _bones_need(limb, now, _joint_of(limb), back)
		if maxf(need.length(), bent.length()) < 0.001:
			limb["clear"] = true
			break
		if n > 4: # girar a junta não bastou: a ponta anda também
			need += bent * 0.4
		_bend(limb, now + need, _pole(limb) * 0.1 + bent)
	return _end_of(limb)


## De quanto a mão ou o pé, e o braço ou a perna, precisam andar para sair da casa: o maior entre os seus pontos.
func _tips_need(limb: Dictionary, end: Vector3, back: Vector3 = Vector3.ZERO) -> Vector3:
	return climb.push(limb.tips, end, limb.turn, back)


func _bones_need(limb: Dictionary, end: Vector3, joint: Vector3, back: Vector3 = Vector3.ZERO) -> Vector3:
	var root: Vector3 = (limb.frame as Transform3D) * (limb.node as Node3D).position - (limb.off as Vector3)
	var points: Array = []
	for b: Array in limb.bones:
		points.append([joint.lerp(end, b[0]) if b[0] >= 0.0 else joint.lerp(root, -b[0]), b[1]])
	return climb.push(points, Vector3.ZERO, Basis(), back)


func _clear_hem(rig, off: Vector3) -> void:
	var body: Transform3D = _actor._body.transform
	var full: Vector3 = rig._hem.scale
	for part in [1.0, 0.8, 0.6, 0.45, 0.3, 0.2, 0.1]:
		var fold: float = lerpf(rig._hem_waist / rig._hem_r, 1.0, part)
		rig._hem.scale = Vector3(full.x * fold, full.y * part, full.z * fold)
		var points: Array = []
		for k in 12:
			var around: Vector2 = Vector2.from_angle(TAU * k / 12.0) * rig._hem_r
			points.append([body * (rig._hem.transform * Vector3(around.x, -rig._hem_len, around.y * 0.8)) - off, 0.02])
		if climb.push(points, Vector3.ZERO, Basis(), Vector3.ZERO).length() < 0.012:
			break
	rig._hem_free = Vector3.ZERO # a pose de sempre refaz a dela


## #953: no telhado inclinado a sola acompanha a água.
func _tilt_soles(to: Basis) -> void:
	if not _rigged():
		return
	for i in 2:
		var shin: Basis = _actor._legs[i].basis * _actor._rig._knees[i].basis
		_actor._rig._ankles[i].basis = shin.inverse() * to * shin * _actor._rig._ankles[i].basis


var _palm := 0.0 ## #953: 0..1: o quanto a mão se espalma na parede


func _open_palms() -> void:
	if _palm > 0.0 and _actor._rig != null:
		for hand in _actor._rig._hands:
			hand.basis = Basis()
	_palm = 0.0


func _pose(dt: float) -> void:
	var a = _actor
	var base := _read()
	if _now.is_empty():
		_now = base
	if pose != "":
		var goal := _goal(pose, _clock, turn)
		_grip(goal)
		var w := 1.0 - exp(-float(Poses.RATE[pose]) * dt)
		_mix(goal, w)
	else:
		_out += dt
		if _out >= EXIT_S:
			_now = {}
			_shift = Vector3.ZERO
			_open_palms()
			if lift > 0.0 or carry != Vector3.ZERO:
				_raise(lift)
			return
		_mix(base, clampf(dt / maxf(EXIT_S - _out + dt, dt), 0.0, 1.0))
	_draw(a, dt)


func _goal(name: String, t: float, turning: float) -> Dictionary:
	if name == "climb" and climb != null and not climb.treading():
		return climb.goal(t)
	var goal: Dictionary = climb.shuffle() if name == "climb" and climb != null else Poses.target(name, t, power, turning, _actor.hip_y)
	if other_hand and name in SIDED:
		goal = Poses.mirror(goal)
	if aim != null and name in AIMED:
		var to: Vector3 = (aim - _actor.position) * Vector3(1, 0, 1)
		if to.length() > AIM_MIN_U:
			goal = Poses.face(goal, angle_difference(_actor.rotation.y, atan2(to.x, to.z)))
	if climb != null and climb.treading() and not name in Poses.AIRBORNE: # #953: o quadril desce até o pé mais baixo na água do telhado (cada pé acha a dele em `_draw`)
		var down := minf(0.0, minf(climb.rise(goal.feet[0]), climb.rise(goal.feet[1])))
		goal.hip.y += down * (OVER_EDGE if climb.shuffling() else 1.0)
		for i in 2:
			if goal.hands[i].y < 0.2: # o punho do pouso
				goal.hands[i].y += climb.rise(goal.hands[i])
	return goal


## O que o corpo desenha agora, em alvos (para sair dele e voltar a ele sem estalo).
func _read_limb(n: int) -> Array:
	var limb := _limb(n, Vector3.ZERO)
	return [_end_of(limb), _axis(limb), _pole(limb), _joint_of(limb)]


func _read() -> Dictionary:
	var a = _actor
	var body: Transform3D = a._body.transform
	var out := {"body": body.basis.orthonormalized().get_rotation_quaternion(), "head": a._head.quaternion, "hands": [], "feet": [], "soles": [], "knees": [Vector3(-0.15, 0, 1), Vector3(0.15, 0, 1)]}
	out.hip = body * Vector3(0, _actor.hip_y, 0)
	for i in 2:
		var arm: Transform3D = body * a._arms[i].transform
		var leg: Transform3D = a._legs[i].transform
		if _rigged():
			out.hands.append(arm * (Vector3(0, -Pose.UPPER_ARM, 0) + a._rig._elbows[i].basis * Vector3(0, -Pose.FOREARM, 0)))
			var shin: Basis = leg.basis * a._rig._knees[i].basis
			out.feet.append(leg * Vector3(0, -_actor.thigh, 0) + shin * Vector3(0, -_actor.shin, 0))
			out.soles.append((shin * a._rig._ankles[i].basis).orthonormalized().get_rotation_quaternion())
		else:
			out.hands.append(arm * Vector3(0, -0.31, 0))
			out.feet.append(leg * Vector3(0, Pose.ANKLE_H - _actor.hip_y, 0))
			out.soles.append(Quaternion.IDENTITY)
		if a.probe_now and _rigged(): # o chão sob cada pé entra em `_draw`: aqui ele sai, para não contar duas vezes na volta à pose de sempre
			out.feet[i].y -= a.foot_ground(out.feet[i].z, out.feet[i].x)
	return out


## Os ângulos do alvo viram o mesmo formato do lido; no ar a sola acompanha o tronco.
func _grip(goal: Dictionary) -> void:
	goal.body = Quaternion.from_euler(goal.body)
	goal.head = Quaternion.from_euler(goal.head)
	if goal.has("soles"):
		return
	goal.soles = []
	for i in 2:
		var sole := Quaternion.from_euler(Vector3(goal.toes[i], goal.get("yaw", 0.0), 0))
		goal.soles.append(goal.body * sole if pose in Poses.AIRBORNE else sole)


func _mix(goal: Dictionary, w: float) -> void:
	_now.hip = (_now.hip as Vector3).lerp(goal.hip, w)
	_now.body = (_now.body as Quaternion).slerp(goal.body, w)
	_now.head = (_now.head as Quaternion).slerp(goal.head, w)
	for key in ["hands", "feet", "knees"]:
		_now[key] = [(_now[key][0] as Vector3).lerp(goal[key][0], w), (_now[key][1] as Vector3).lerp(goal[key][1], w)]
	_now.soles = [(_now.soles[0] as Quaternion).slerp(goal.soles[0], w), (_now.soles[1] as Quaternion).slerp(goal.soles[1], w)]


## O ponto do boneco (o alvo da pose) no mundo, já com a altura do voo.
func _world(p: Vector3, off: Vector3 = Vector3.ZERO) -> Vector3:
	return _actor.position + carry + _actor.basis * (p + Vector3(0, lift, 0)) + off


## O tronco (do quadril ao alto da cabeça) e as pernas daquela pose, em trechos no mundo.
func _bones(at: Dictionary) -> Array:
	var size: float = _actor.scale.y
	var turned := Basis(at.body as Quaternion)
	var hip := _world(at.hip)
	var neck := _world(at.hip + turned * (Vector3(0, 0.86, 0) - Vector3(0, _actor.hip_y, 0)))
	var crown := _world(at.hip + turned * (Vector3(0, 0.90, 0) - Vector3(0, _actor.hip_y, 0) + Basis(at.head as Quaternion) * Vector3(0, 0.13, 0.02)))
	return [[hip, neck, TRUNK_R * size], [neck, crown, TRUNK_R * size], [hip, _world(at.feet[0]), LEG_R * size], [hip, _world(at.feet[1]), LEG_R * size]]


## A pose cabe aqui sem tirar o corpo do lugar? (quem voa deitado junto da fachada endireita)
func cramped(name: String) -> bool:
	if solids.is_empty():
		return false
	var goal := _goal(name, _clock if name == pose else 0.0, 0.0)
	goal.body = Quaternion.from_euler(goal.body)
	goal.head = Quaternion.from_euler(goal.head)
	return Room.push(_world(Vector3.ZERO), _bones(goal), solids).length() > CRAMPED_U * _actor.scale.y


## O corpo inteiro sai da parede de uma vez e volta aos poucos; depois cada mão que ainda entraria dobra o braço.
func _fit(dt: float) -> Array:
	var hands: Array = [_now.hands[0], _now.hands[1]]
	if solids.is_empty() and _shift == Vector3.ZERO:
		return hands
	var home := _world(Vector3.ZERO)
	_shift *= exp(-ROOM_BACK * dt)
	if _shift.length() < 0.002:
		_shift = Vector3.ZERO
	var bones := _bones(_now).map(func(bone: Array) -> Array: return [bone[0] + _shift, bone[1] + _shift, bone[2]])
	_shift += Room.push(home, bones, solids)
	var inverse: Basis = _actor.basis.inverse()
	for i in 2:
		var shoulder: Vector3 = _now.hip + Basis(_now.body as Quaternion) * (_actor._arms[i].position - Vector3(0, _actor.hip_y, 0))
		for _turn in (1 if _rigged() else 3): # o braço inteiro (corpo simples) não encolhe: gira até a ponta caber
			if not _rigged():
				hands[i] = shoulder + (hands[i] - shoulder).normalized() * 0.36
			hands[i] += inverse * Room.push(home, [[_world(shoulder, _shift), _world(hands[i], _shift), HAND_R * _actor.scale.y]], solids)
	return hands


## O lado para onde o cotovelo aponta: o de sempre, ou o primeiro que não entra em nada.
func _elbow(i: int, arm: Vector3, hand: Vector3) -> Dictionary:
	var side := -1.0 if i == 0 else 1.0
	var first := {}
	for pole in [Vector3(side * 0.6, -0.55, -0.55), Vector3(side * 0.1, -0.7, -0.7), Vector3(-side * 0.3, -0.9, 0.3), Vector3(0, 0.2, -1), Vector3(0, 0.8, 0.6)]:
		var sol := Pose.solve_limb(hand, Pose.UPPER_ARM, Pose.FOREARM + 0.01, pole)
		if first.is_empty():
			first = sol
		if solids.is_empty():
			return sol
		var joint: Vector3 = _actor._body.transform * (arm + sol.basis * Vector3(0, -Pose.UPPER_ARM, 0))
		var at: Vector3 = _actor.position + _actor.basis * joint
		if Room.push(_world(Vector3.ZERO), [[at, at, HAND_R * _actor.scale.y]], solids) == Vector3.ZERO:
			return sol
	return first


## Com os membros no lugar, o que ainda entraria (cotovelo, joelho, ombro, ponta do pé, barra do casaco) leva o corpo junto para fora.
func _settle_joints(a, rig, hip: Vector3) -> Vector3:
	var size: float = a.scale.y
	var at := func(p: Vector3) -> Vector3: return a.position + a.basis * p
	var body: Transform3D = a._body.transform
	var wide := 0.13
	var skirt: Vector3 = hip + body.basis * Vector3(0, -0.10, 0)
	if rig != null and rig._hem.visible: # a barra do casaco abre com a passada (`_fold_hem`)
		wide = rig._hem_r * maxf(rig._hem.scale.x, 1.15)
		skirt = hip + body.basis * Vector3(0, 0.07 - rig._hem_len, 0)
	var bones: Array = [[at.call(body * a._arms[0].position), at.call(body * a._arms[1].position), 0.075 * size], [at.call(hip), at.call(skirt), wide * size]]
	for i in 2:
		var arm: Transform3D = body * a._arms[i].transform
		var leg: Transform3D = a._legs[i].transform
		if rig == null:
			bones.append([at.call(arm.origin), at.call(arm * Vector3(0, -0.36, 0)), HAND_R * size])
			bones.append([at.call(leg.origin), at.call(leg * Vector3(0, -_actor.hip_y, 0)), LEG_R * size])
			continue
		var elbow: Vector3 = arm * Vector3(0, -Pose.UPPER_ARM, 0)
		var knee: Vector3 = leg * Vector3(0, -_actor.thigh, 0)
		var shin: Basis = leg.basis * rig._knees[i].basis
		var ankle: Vector3 = knee + shin * Vector3(0, -_actor.shin, 0)
		var sole: Basis = shin * rig._ankles[i].basis
		bones.append([at.call(arm.origin), at.call(elbow), SLEEVE_R * size])
		bones.append([at.call(elbow), at.call(elbow + arm.basis * rig._elbows[i].basis * Vector3(0, -Pose.FOREARM - 0.05, 0)), HAND_R * size])
		bones.append([at.call(leg.origin), at.call(knee), LEG_R * size])
		bones.append([at.call(knee), at.call(ankle), LEG_R * size])
		bones.append([at.call(ankle + sole * Vector3(0, 0, -0.03)), at.call(ankle + sole * Vector3(0, 0, 0.12)), 0.045 * size])
	var out := Room.push(_world(Vector3.ZERO), bones, solids)
	if out == Vector3.ZERO:
		return out
	_shift += out
	var by: Vector3 = a.basis.inverse() * out
	a._body.position += by
	for leg in a._legs:
		leg.position += by
	return by


func _draw(a, dt: float) -> void:
	var rig = a._rig if _rigged() else null
	var hands := _fit(dt)
	var walled := on_wall()
	var roofed: bool = climb != null and climb.treading()
	if _palm > 0.0 and climb == null: # largou a parede: a mão volta ao de sempre
		_open_palms()
	elif climb != null:
		_palm = move_toward(_palm, 1.0 if walled else 0.0, dt * 6.0)
	var off: Vector3 = Vector3(0, lift, 0) + a.basis.inverse() * (_shift + carry)
	var turned := Basis(_now.body as Quaternion)
	var hip: Vector3 = _now.hip + off
	var leg_x: float = rig._leg_x if rig != null else a.LEG_X
	a._body.rotation = turned.get_euler()
	a._body.position = hip - turned * Vector3(0, _actor.hip_y, 0)
	a._head.rotation = Basis(_now.head as Quaternion).get_euler()
	for i in 2:
		var side := -1.0 if i == 0 else 1.0
		var arm: Node3D = a._arms[i]
		var hand: Vector3 = a._body.transform.affine_inverse() * (hands[i] + off) - arm.position
		var root: Vector3 = hip + turned * Vector3(side * leg_x, 0, 0)
		var foot: Vector3 = _now.feet[i] + off
		foot.y = maxf(foot.y, (lift if roofed else 0.0) + _sole_need(Basis(_now.soles[i] as Quaternion)))
		if roofed: # #953: e no telhado, a água dele
			foot.y += climb.rise(_now.feet[i], true)
		elif rig != null and a.probe_now: # #611: na margem cada pé da pose acha o chão dele
			foot.y += a.foot_ground(foot.z, foot.x)
		var leg: Node3D = a._legs[i]
		leg.position = root
		if rig == null:
			arm.basis = _point(hand)
			leg.basis = _point(_clear_of_ground(foot - root, root.y, _actor.hip_y))
			continue
		var sol := _elbow(i, arm.position, hand)
		arm.basis = sol.basis
		rig._elbows[i].basis = Basis(Vector3.RIGHT, float(sol.flex))
		if climb != null:
			var bare: Basis = (turned * (sol.basis as Basis) * rig._elbows[i].basis).orthonormalized()
			rig._hands[i].basis = Basis(Quaternion.IDENTITY.slerp((bare.inverse() * climb.palm(i)).get_rotation_quaternion(), _palm))
		sol = Pose.solve_limb(foot - root, _actor.thigh, _actor.shin, turned * (_now.knees[i] as Vector3) if pose in Poses.AIRBORNE else _now.knees[i])
		leg.basis = sol.basis
		var knee := Basis(Vector3.RIGHT, float(sol.flex))
		rig._knees[i].basis = knee
		rig._ankles[i].basis = ((sol.basis as Basis) * knee).inverse() * Basis(_now.soles[i] as Quaternion)
	if not solids.is_empty():
		hip += _settle_joints(a, rig, hip)
	if rig != null:
		rig._pelvis.rotation = a._body.rotation
		rig._pelvis.position = hip
		if rig._hem.visible:
			rig._drape_hem(a, false, not a.probe_now)
			_fold_hem(rig)


## A altura que o tornozelo precisa para a sola, girada assim, não passar do chão (o contorno de `NpcMesh.shoe`: calcanhar, planta e ponta).
static func _sole_need(sole: Basis) -> float:
	var need := Pose.ANKLE_H
	for p in SOLE_POINTS:
		need = maxf(need, -(sole * (p as Vector3)).y)
	return need


## A saia é um cone que não se dobra sozinho: a roda abre com a passada larga e a barra sobe acima do joelho que se ergue, em vez de a coxa
## sair por dentro do pano.
func _fold_hem(rig) -> void:
	const THIGH_R := 0.07
	const TOP := 0.07 ## o cós fica isto acima do quadril
	const DEEP := 0.8 ## a roda é achatada na frente e atrás
	const WIDEST := 1.4
	var slope: float = (rig._hem_r - rig._hem_waist) / rig._hem_len
	var inverse: Basis = _actor._body.basis.inverse()
	var wide := 1.0
	var length: float = rig._hem_len
	var free: Vector3 = _actor._torso_base
	for step_down in range(1, 9):
		var v: float = (rig._hem_len - TOP) * step_down / 8.0
		var need := 0.0
		var opened: float = 1.0 + rig._hem_open * rig.HEM_STEP * clampf(v / (rig._hem_len * 0.55), 0.0, 1.0) # #1213: a roda já aberta pela passada (`NpcMesh.skirt`)
		for i in 2:
			var down: Vector3 = (inverse * _actor._legs[i].basis * Vector3.DOWN).normalized() # a coxa vista do tronco
			var reach: float = minf(v / maxf(-down.y, 0.05), _actor.thigh)
			var x: float = (-1.0 if i == 0 else 1.0) * rig._leg_x + down.x * reach
			need = maxf(need, sqrt(pow(x / free.x, 2.0) + pow(down.z * reach / (DEEP * opened * free.z), 2.0)) + THIGH_R / (DEEP * opened * free.z * maxf(-down.y, 0.4))) # #592: na roda deste corpo; a coxa inclinada ocupa mais que o raio
		var ratio: float = need / (rig._hem_waist + slope * (v + TOP))
		if ratio > WIDEST:
			length = v + TOP - (rig._hem_len - TOP) / 8.0
			break
		wide = maxf(wide, ratio)
	rig._hem.scale = Vector3(free.x * wide, minf(rig._hem.scale.y, clampf(length / rig._hem_len, 0.35, 1.0)), free.z * wide)
	rig._hem_free = Vector3.ZERO # a pose de sempre refaz a dela


## Membro inteiro (corpo simples): aponta a ponta para o alvo.
static func _point(to: Vector3) -> Basis:
	return Basis(Quaternion(Vector3.DOWN, to.normalized())) if to.length_squared() > 0.0001 else Basis()


## A perna inteira não dobra: abre o que for preciso para a ponta não passar do chão.
static func _clear_of_ground(to: Vector3, height: float, leg: float) -> Vector3:
	var dir := to.normalized()
	var most := clampf((height - 0.055) / leg, 0.0, 1.0)
	if -dir.y <= most:
		return dir
	var flat := Vector2(dir.x, dir.z)
	flat = (flat if flat.length() > 0.01 else Vector2(0, 1)).normalized() * sqrt(1.0 - most * most)
	return Vector3(flat.x, -most, flat.y)


## A capa pende do ombro no mundo, não no tronco: abre para trás com a velocidade e nunca encosta no chão.
func _hang(dt: float) -> void:
	var a = _actor
	if dt > 0.0:
		var v := 0.0 if _last_at == Vector3.INF else minf(a.position.distance_to(_last_at) / dt, 12.0)
		_speed = Pose.approach(_speed, v, 5.0, dt)
	_last_at = a.position
	for entry in _parts:
		if entry[1].shape != "cape" or not is_instance_valid(entry[0]):
			continue
		var node: MeshInstance3D = entry[0]
		var hung: Transform3D = a._body.transform if not on_skin else a.skin.transform * (node.get_parent() as Node3D).transform
		var at: Vector3 = hung * node.position
		var length: float = entry[1].size.y * (hung.basis.get_scale().y if on_skin else 1.0)
		var open: float = 0.10 + 0.05 * sin(_pulse * 2.1) + clampf(_speed * 0.16, 0.0, 1.15)
		var room: float = at.y - CAPE_CLEAR - 0.03
		if room < length: # agachado ou no chão: a barra arrasta para trás, por cima dele
			open = maxf(open, acos(clampf(room / length, -1.0, 1.0)))
		var body: Basis = hung.basis.orthonormalized()
		var lean := body.get_euler().x
		if body.y.y < 0.75: # deitado no voo: o pano segue as costas
			open = maxf(open, lean + 0.10 + 0.06 * sin(_pulse * 7.0))
		node.basis = body.inverse() * Basis(Vector3.UP, 0.0) * Basis(Vector3.RIGHT, open)


## ---- onde os efeitos nascem -----------------------------------------------------------------------------------------------

## Ponto do corpo no mundo, relativo a `actor.position` (`PowerLayer._socket`).
static func socket(a, name: String) -> Vector3:
	var at := Vector3.ZERO
	if a.power != null and a.power.creature != null: # #1370: da mão, do olho ou do peito da criatura
		var spot: Variant = a.power.creature.point({"chest": "chest", "eyes": "eyes", "eye_l": "eyes", "eye_r": "eyes"}.get(name, "handL" if a.power.other_hand else "handR"))
		if spot != null:
			return a.global_basis.orthonormalized() * (a.global_transform.affine_inverse() * spot) * a.scale if a.is_inside_tree() else a.basis * (a.transform.affine_inverse() * spot)
	match name:
		"chest":
			at = a._body.transform * Vector3(0, 0.68, 0.02)
		"eyes":
			at = a._body.transform * (a._head.transform * Vector3(0, 0.026, 0.12))
		"eye_l", "eye_r": # #1361: cada olho do rosto desenhado (`NpcProps.face`)
			at = a._body.transform * (a._head.transform * Vector3(-0.047 if name == "eye_l" else 0.047, 0.026, 0.12))
		"hands":
			var ends: Array = []
			for i in 2:
				var arm: Transform3D = a._body.transform * a._arms[i].transform
				var end := Vector3(0, -0.36, 0)
				if a._rig != null and a._rig.active:
					end = Vector3(0, -Pose.UPPER_ARM, 0) + a._rig._elbows[i].basis * Vector3(0, -Pose.FOREARM - 0.05, 0)
				ends.append(arm * end)
			# só a pose de disparo junta as duas mãos; em qualquer outra o meio delas é a barriga: sai da mão que lança
			at = (ends[0] + ends[1]) * 0.5 if a.power != null and a.power.pose == "fire" else ends[0 if a.power != null and a.power.other_hand else 1]
			at += Basis(Vector3.UP, a._body.rotation.y) * Vector3(0, 0, 0.05)
	return a.basis * at
