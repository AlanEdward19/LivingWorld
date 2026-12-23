extends RefCounted
## #692 (ADR-0075): o corpo de quem tem poder à vista: a forma (`Presentation.forms`: escala, pele, cabelo, olhos, roupa, brilho, peças) e a
## pose (carregar, disparar, voar...). Só existe para quem está em forma ou em pose; o resto do mundo tem `actor.power == null` e não paga
## nada. Nada aqui conhece um poder: a forma chega pronta do dado e a pose, do que o motor projeta.

const Pose := preload("res://Scenes/body_pose.gd")
const Poses := preload("res://Scenes/power/power_poses.gd")
const FormMesh := preload("res://Scenes/power/form_mesh.gd")
const KINDLE := preload("res://shaders/power/kindle.gdshader")

const GROW_S := 0.55 ## a troca de tamanho e o cabelo que sobe passam um pouco do ponto e assentam
const FLASH_S := 0.6
const EXIT_S := 0.24 ## da pose de poder de volta à de sempre
const SKIN_MIX := 0.65 ## quanto o `tint` cobre a pele
const CAPE_CLEAR := 0.045 ## a barra da capa nunca chega mais perto do chão que isto
## Onde cada âncora fica: [parte, ponto]. Mão e pé trocam de nó com o detalhe do corpo (`_holder`).
const ANCHOR_AT := {"body": Vector3.ZERO, "head": Vector3.ZERO, "torso": Vector3(0, 0.62, 0), "back": Vector3(0, 0.815, -0.10), "hips": Vector3(0, 0.42, 0)}

const SOLE_POINTS: Array[Vector3] = [Vector3(0, -0.005, -0.034), Vector3(0, -0.022, -0.012), Vector3(0, -0.022, 0.09), Vector3(0, -0.005, 0.128)]

static var _glowing: Dictionary = {} ## cor|brilho -> material compartilhado

var form: Dictionary = {} ## a forma vestida ({} = a de sempre)
var pose := ""
var power := 0.0 ## 0..1: a carga (ou a velocidade), para as poses
var turn := 0.0 ## rad/s: a curva inclina quem voa
var lift := 0.0 ## u acima do chão (voo, salto): só o desenho sobe
var heat := 0.0 ## 0..1: a energia que o corpo junta antes da troca (o efeito `transform` manda)

var _actor
var _clock := 0.0 ## s na pose de agora
var _out := -1.0 ## s desde que a pose acabou (-1 = em pose)
var _now: Dictionary = {} ## os alvos desenhados no último quadro
var _parts: Array = [] ## [nó, peça, espelhada?]
var _on_rig := false
var _swap := 1.0 ## 0..1 da troca de tamanho
var _from_scale := 1.0
var _flash := 0.0
var _overlay: ShaderMaterial = null
var _covered: Array = [] ## malhas com a camada de energia
var _base_eye: Variant = null
var _base_pants := Color() ## a calça de antes; `_form_pants` é a que a forma pôs (o que não for ela veio do motor)
var _form_pants: Variant = null
var _pulse := 0.0
var _last_at := Vector3.INF
var _speed := 0.0


func _init(actor) -> void:
	_actor = actor
	_base_eye = actor._eye_color
	_base_pants = actor._pants_color


## Nada mais a mostrar: o dono pode soltar.
func idle() -> bool:
	return form.is_empty() and pose == "" and _now.is_empty() and heat == 0.0 and _flash <= 0.0 and _swap >= 1.0 and lift == 0.0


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
	var cloth: Variant = form.outfit.primary
	if cloth == null and form.outfit.style >= 0:
		cloth = a.OUTFIT_COLORS[form.outfit.style]
	if cloth != null:
		a._shirt.albedo_color = cloth
		if a._coat != null:
			a._coat.albedo_color = cloth
	if a._pants_color != _form_pants:
		_base_pants = a._pants_color
	_form_pants = form.outfit.secondary
	if _form_pants != null:
		_pants(_form_pants)
	var skin: Color = a._skin_color
	if form.tint != null:
		skin = skin.lerp(form.tint, SKIN_MIX)
	a._skin_mesh.material_override = material(skin, glow, strength * 0.22)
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
		a._hair_mesh.scale.y *= 1.0 + 0.35 * hair.lift
	if hair.color != null:
		a._hair_mesh.material_override = material(hair.color, hair.color, hair.glow * 0.4)
	if a._rig != null:
		a._rig.refit(a)
	_build_parts()
	a._face_expression = "-"
	a._refresh_face()
	_grow()


## A calça da forma (`outfit.secondary`): o ator guarda a cor e as pernas a vestem; `_undress` devolve a de antes.
func _pants(color: Color) -> void:
	_actor._pants_color = color
	for leg in _actor._legs:
		leg.get_child(0).material_override = _actor._shared_mat(color)


## Devolve o corpo ao que o motor diz (roupa, pele, cabelo, olhos, tamanho), sem resíduo da forma.
func _undress() -> void:
	var a = _actor
	for entry in _parts:
		if is_instance_valid(entry[0]):
			entry[0].free()
	_parts.clear()
	a._eye_color = _base_eye
	if _form_pants != null:
		_pants(_base_pants)
		_form_pants = null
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


## Solta tudo (a pessoa saiu de cena ou o mundo trocou de catálogo): o corpo de sempre, no mesmo quadro.
func remove() -> void:
	form = {}
	pose = ""
	_now = {}
	lift = 0.0
	_flash = 0.0
	heat = 0.0
	_swap = 1.0
	_uncover()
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
static func material(color: Color, glow: Color, strength: float) -> StandardMaterial3D:
	var level := snappedf(strength, 0.05)
	var key := "%s|%s|%.2f" % [color.to_html(), glow.to_html() if level > 0.0 else "", level]
	if not _glowing.has(key):
		var m := StandardMaterial3D.new()
		m.albedo_color = color
		m.roughness = 0.75
		m.rim_enabled = true
		m.rim = 0.28 + minf(level, 1.0) * 0.5
		m.rim_tint = 0.45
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
	for data in form.get("parts", []):
		_add_part(data, false)
		if "x" in data.symmetry:
			_add_part(data, true)
		if "z" in data.symmetry:
			_add_part(data, false, true)
			if "x" in data.symmetry:
				_add_part(data, true, true)
	if _actor._first_person:
		_actor._own_head_layers()


func _add_part(data: Dictionary, mirrored: bool, behind: bool = false) -> void:
	var anchor: String = data.anchor
	if mirrored: # a mão e o pé espelhados são os do outro lado
		anchor = "right" + anchor.trim_prefix("left") if anchor.begins_with("left") else ("left" + anchor.trim_prefix("right") if anchor.begins_with("right") else anchor)
	var holder := _holder(anchor)
	var side := -1.0 if mirrored else 1.0
	var node := MeshInstance3D.new()
	node.mesh = FormMesh.part(data.shape, data.size)
	var color: Color = data.color if data.color != null else _glow_color()
	node.material_override = material(color, color, data.glow)
	if data.shape in ["cape", "ring"]: # o avesso do pano e da faixa aparece
		node.material_override = _two_sided(color, data.glow)
	node.position = holder[1] + Vector3(data.at.x * side, data.at.y, -data.at.z if behind else data.at.z)
	var turned: Vector3 = data.rot * (PI / 180.0)
	node.rotation = Vector3(turned.x, turned.y * side, turned.z * side)
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if data.shape == "cape" else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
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
	if ANCHOR_AT.has(anchor):
		return [a._head if anchor == "head" else a._body, ANCHOR_AT[anchor]]
	var i := 0 if anchor.begins_with("left") else 1
	if anchor.ends_with("Hand"):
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
	var burn := maxf(heat, 0.0) if _flash <= 0.0 else 2.0 * _flash * _flash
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
				+ _actor._legs[1].find_children("*", "MeshInstance3D", true, false):
			(found as MeshInstance3D).material_overlay = _overlay
			_covered.append(found)


func _uncover() -> void:
	for node in _covered:
		if is_instance_valid(node):
			node.material_overlay = null
	_covered.clear()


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
		if _on_rig != _rigged():
			dress() # o corpo ganhou ou perdeu as juntas: as peças da mão e do pé mudam de nó
		var glow: float = float(form.glow.strength)
		if glow > 0.0:
			a._shirt.emission = _glow_color() * glow * (0.30 + 0.06 * sin(_pulse * 5.0))
	_clock += dt
	if pose == "land" and _clock >= Poses.LAND_S:
		strike_pose("")
	if pose != "" or not _now.is_empty():
		_pose(dt)
	elif lift > 0.0:
		_raise(lift)
	if not _parts.is_empty():
		_hang(dt)


func _raise(by: float) -> void: # o corpo inteiro sobe, na pose em que está
	_actor._body.position.y += by
	for leg in _actor._legs:
		leg.position.y += by
	if _rigged():
		_actor._rig._pelvis.position.y += by


func _pose(dt: float) -> void:
	var a = _actor
	var base := _read()
	if _now.is_empty():
		_now = base
	if pose != "":
		var goal := Poses.target(pose, _clock, power, turn)
		_grip(goal)
		var w := 1.0 - exp(-float(Poses.RATE[pose]) * dt)
		_mix(goal, w)
	else:
		_out += dt
		if _out >= EXIT_S:
			_now = {}
			if lift > 0.0:
				_raise(lift)
			return
		_mix(base, clampf(dt / maxf(EXIT_S - _out + dt, dt), 0.0, 1.0))
	_draw(a)


## O que o corpo desenha agora, em alvos (para sair dele e voltar a ele sem estalo).
func _read() -> Dictionary:
	var a = _actor
	var body: Transform3D = a._body.transform
	var out := {"body": body.basis.orthonormalized().get_rotation_quaternion(), "head": a._head.quaternion, "hands": [], "feet": [], "soles": [], "knees": [Vector3(-0.15, 0, 1), Vector3(0.15, 0, 1)]}
	out.hip = body * Vector3(0, Pose.HIP_Y, 0)
	for i in 2:
		var arm: Transform3D = body * a._arms[i].transform
		var leg: Transform3D = a._legs[i].transform
		if _rigged():
			out.hands.append(arm * (Vector3(0, -Pose.UPPER_ARM, 0) + a._rig._elbows[i].basis * Vector3(0, -Pose.FOREARM, 0)))
			var shin: Basis = leg.basis * a._rig._knees[i].basis
			out.feet.append(leg * Vector3(0, -Pose.THIGH, 0) + shin * Vector3(0, -Pose.SHIN, 0))
			out.soles.append((shin * a._rig._ankles[i].basis).orthonormalized().get_rotation_quaternion())
		else:
			out.hands.append(arm * Vector3(0, -0.31, 0))
			out.feet.append(leg * Vector3(0, -0.34, 0))
			out.soles.append(Quaternion.IDENTITY)
	return out


## Os ângulos do alvo viram o mesmo formato do lido; no ar a sola acompanha o tronco.
func _grip(goal: Dictionary) -> void:
	goal.body = Quaternion.from_euler(goal.body)
	goal.head = Quaternion.from_euler(goal.head)
	goal.soles = []
	for i in 2:
		var sole := Quaternion.from_euler(Vector3(goal.toes[i], 0, 0))
		goal.soles.append(goal.body * sole if pose in Poses.AIRBORNE else sole)


func _mix(goal: Dictionary, w: float) -> void:
	_now.hip = (_now.hip as Vector3).lerp(goal.hip, w)
	_now.body = (_now.body as Quaternion).slerp(goal.body, w)
	_now.head = (_now.head as Quaternion).slerp(goal.head, w)
	for key in ["hands", "feet", "knees"]:
		_now[key] = [(_now[key][0] as Vector3).lerp(goal[key][0], w), (_now[key][1] as Vector3).lerp(goal[key][1], w)]
	_now.soles = [(_now.soles[0] as Quaternion).slerp(goal.soles[0], w), (_now.soles[1] as Quaternion).slerp(goal.soles[1], w)]


func _draw(a) -> void:
	var rig = a._rig if _rigged() else null
	var turned := Basis(_now.body as Quaternion)
	var hip: Vector3 = _now.hip + Vector3(0, lift, 0)
	var leg_x: float = rig._leg_x if rig != null else a.LEG_X
	a._body.rotation = turned.get_euler()
	a._body.position = hip - turned * Vector3(0, Pose.HIP_Y, 0)
	a._head.rotation = Basis(_now.head as Quaternion).get_euler()
	for i in 2:
		var side := -1.0 if i == 0 else 1.0
		var arm: Node3D = a._arms[i]
		var hand: Vector3 = a._body.transform.affine_inverse() * (_now.hands[i] + Vector3(0, lift, 0)) - arm.position
		var root: Vector3 = hip + turned * Vector3(side * leg_x, 0, 0)
		var foot: Vector3 = _now.feet[i] + Vector3(0, lift, 0)
		foot.y = maxf(foot.y, _sole_need(Basis(_now.soles[i] as Quaternion)))
		var leg: Node3D = a._legs[i]
		leg.position = root
		if rig == null:
			arm.basis = _point(hand)
			leg.basis = _point(_clear_of_ground(foot - root, root.y))
			continue
		var sol := Pose.solve_limb(hand, Pose.UPPER_ARM, Pose.FOREARM + 0.01, Vector3(side * 0.6, -0.55, -0.55))
		arm.basis = sol.basis
		rig._elbows[i].basis = Basis(Vector3.RIGHT, float(sol.flex))
		sol = Pose.solve_limb(foot - root, Pose.THIGH, Pose.SHIN, turned * (_now.knees[i] as Vector3) if pose in Poses.AIRBORNE else _now.knees[i])
		leg.basis = sol.basis
		var knee := Basis(Vector3.RIGHT, float(sol.flex))
		rig._knees[i].basis = knee
		rig._ankles[i].basis = ((sol.basis as Basis) * knee).inverse() * Basis(_now.soles[i] as Quaternion)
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
	for step_down in range(1, 9):
		var v: float = (rig._hem_len - TOP) * step_down / 8.0
		var need := 0.0
		for i in 2:
			var down: Vector3 = (inverse * _actor._legs[i].basis * Vector3.DOWN).normalized() # a coxa vista do tronco
			var reach: float = minf(v / maxf(-down.y, 0.05), Pose.THIGH)
			var x: float = (-1.0 if i == 0 else 1.0) * rig._leg_x + down.x * reach
			need = maxf(need, sqrt(x * x + pow(down.z * reach / DEEP, 2.0)) + THIGH_R)
		var ratio: float = need / (rig._hem_waist + slope * (v + TOP))
		if ratio > WIDEST:
			length = v + TOP - (rig._hem_len - TOP) / 8.0
			break
		wide = maxf(wide, ratio)
	var free: Vector3 = _actor._torso_base
	rig._hem.scale = Vector3(free.x * wide, minf(rig._hem.scale.y, clampf(length / rig._hem_len, 0.35, 1.0)), free.z * wide)
	rig._hem_free = Vector3.ZERO # a pose de sempre refaz a dela


## Membro inteiro (corpo simples): aponta a ponta para o alvo.
static func _point(to: Vector3) -> Basis:
	return Basis(Quaternion(Vector3.DOWN, to.normalized())) if to.length_squared() > 0.0001 else Basis()


## A perna inteira não dobra: abre o que for preciso para a ponta não passar do chão.
static func _clear_of_ground(to: Vector3, height: float) -> Vector3:
	var dir := to.normalized()
	var most := clampf((height - 0.055) / 0.36, 0.0, 1.0)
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
		var at: Vector3 = a._body.transform * node.position
		var length: float = entry[1].size.y
		var open: float = 0.10 + 0.05 * sin(_pulse * 2.1) + clampf(_speed * 0.16, 0.0, 1.15)
		var room: float = at.y - CAPE_CLEAR - 0.03
		if room < length: # agachado ou no chão: a barra arrasta para trás, por cima dele
			open = maxf(open, acos(clampf(room / length, -1.0, 1.0)))
		var body: Basis = a._body.basis.orthonormalized()
		var lean := body.get_euler().x
		if a._body.basis.y.y < 0.75: # deitado no voo: o pano segue as costas
			open = maxf(open, lean + 0.10 + 0.06 * sin(_pulse * 7.0))
		node.basis = body.inverse() * Basis(Vector3.UP, 0.0) * Basis(Vector3.RIGHT, open)


## ---- onde os efeitos nascem -----------------------------------------------------------------------------------------------

## Ponto do corpo no mundo, relativo a `actor.position` (`PowerLayer._socket`).
static func socket(a, name: String) -> Vector3:
	var at := Vector3.ZERO
	match name:
		"chest":
			at = a._body.transform * Vector3(0, 0.68, 0.02)
		"eyes":
			at = a._body.transform * (a._head.transform * Vector3(0, 0.026, 0.12))
		"hands":
			var ends: Array = []
			for i in 2:
				var arm: Transform3D = a._body.transform * a._arms[i].transform
				var end := Vector3(0, -0.36, 0)
				if a._rig != null and a._rig.active:
					end = Vector3(0, -Pose.UPPER_ARM, 0) + a._rig._elbows[i].basis * Vector3(0, -Pose.FOREARM - 0.05, 0)
				ends.append(arm * end)
			var one: bool = a.power != null and a.power.pose == "cast"
			at = ends[1] if one else (ends[0] + ends[1]) * 0.5
			at += Vector3(0, 0, 0.05)
	return a.basis * at
