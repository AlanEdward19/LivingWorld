extends RefCounted
## #1427: a malha de um bicho montada pelas medidas que o motor manda (`GET /world/info`, `nature.animals`): quadrúpede, ave ou peixe, com cabeça,
## orelha, chifre, cauda e asa do tamanho que o dado diz. Bicho novo é dado novo: aqui não há nome de espécie. Tudo em unidades da grade.
## O movimento é do shader: cada vértice diz de que parte do corpo é (`UV.x`) e em volta de que ponto ela gira (`UV2`: z e y; a altura da asa é o
## x dela mesma), e a instância diz o passo, a fase, quanto o corpo está deitado e quanto a cabeça está baixa (`INSTANCE_CUSTOM`).

const Grid := preload("res://Scenes/grid.gd")

const BODY := 0.0
const LEG := 1.0 ## a perna que vai à frente no primeiro tempo; a do outro tempo é LEG_B
const LEG_B := 2.0
const HEAD := 3.0 ## cabeça e pescoço
const TAIL := 4.0
const WING := 5.0
const RING := 7 ## lados do corpo

const SHADER := """
shader_type spatial;
uniform float rest = 0.0; // quanto o corpo baixa ao deitar
uniform float fold = 0.5; // quanto a asa encolhe ao recolher
uniform float spin = 1.0; // radianos por segundo em volta do lugar: não depende do raio, que muda sem o bicho saltar
varying float tone;
varying vec3 coat;
vec2 turn(vec2 v, float a) { return vec2(v.x * cos(a) - v.y * sin(a), v.x * sin(a) + v.y * cos(a)); }
void vertex() {
	float gait = INSTANCE_CUSTOM.r; // 0 parado, 1 passo, acima disso corrida; no ar, a batida da asa
	float phase = INSTANCE_CUSTOM.g * 6.2831;
	float low = INSTANCE_CUSTOM.b; // 1 deitado
	float dip = INSTANCE_CUSTOM.a; // a cabeça para baixo; negativo: no ar (asa aberta)
	bool flying = dip < -0.5;
	// a cor da instância não é cor: raio do círculo (o sinal é o lado), altura, tom e salto
	float circle = COLOR.r;
	tone = COLOR.b;
	coat = CUSTOM0.rgb; // a cor do vértice vai à parte: `COLOR` aqui é só o que a instância diz
	vec3 v = VERTEX;
	float part = UV.x;
	float t = TIME * (5.0 + 5.0 * gait) + phase;
	vec2 pivot = UV2; // z, y
	if (part > 0.5 && part < 2.5) {
		float swing = sin(t + (part > 1.5 ? 3.1416 : 0.0)) * min(gait, 1.6) * 0.42;
		vec2 leg = vec2(v.z, v.y) - pivot;
		if (flying) { leg = turn(leg, 1.35); } else { leg = turn(leg, swing); leg.y *= mix(1.0, 0.2, low); }
		v.zy = pivot + leg;
	} else if (part > 2.5 && part < 3.5) {
		float nod = flying ? 0.35 : max(dip, 0.0) * 1.25 + low * 0.35 + sin(TIME * 1.3 + phase) * 0.04 * (1.0 - low);
		vec2 head = turn(v.zy - pivot, -nod);
		v.zy = pivot + head;
		NORMAL.zy = turn(NORMAL.zy, -nod);
	} else if (part > 3.5 && part < 4.5) {
		v.x += sin(TIME * (2.0 + 6.0 * gait) + phase) * 0.12 * clamp((pivot.x - v.z) * 3.0, 0.0, 1.0) * (pivot.x - v.z);
	} else if (part > 4.5) {
		float side = sign(v.x);
		float out_way = abs(v.x);
		if (flying) { // bate e plana, cada um no seu tempo
			float power = gait * smoothstep(-0.3, 0.5, sin(TIME * 0.7 + phase * 3.0));
			v.y += out_way * (sin(TIME * 8.0 + phase) * 0.62 * power + 0.12);
			v.z -= out_way * 0.12;
		} else { // recolhida ao longo do corpo
			float hang = v.z - pivot.x;
			v.z = pivot.x - out_way * fold + hang * 0.25;
			v.y = pivot.y + hang * 0.45 - out_way * fold * 0.16;
			v.x = side * UV.y * (1.0 - 0.55 * clamp(out_way * fold * 0.4 / max(UV.y, 0.001), 0.0, 1.0));
		}
	}
	if (UV.y < -0.5) { // peixe: o corpo ondula, mais para a cauda
		v.x += sin(TIME * (3.0 + 6.0 * gait) + phase + v.z * 5.0) * 0.05 * clamp(0.5 - v.z, 0.0, 1.5);
	}
	v.y -= low * rest;
	if (abs(circle) > 0.001) { // em volta do seu lugar: no ar ou na água
		float side = sign(circle);
		float round_way = phase + side * TIME * spin;
		float wide = abs(circle) * (1.0 + 0.25 * sin(round_way * 2.0 + phase * 5.0));
		if (flying) { v.xy = turn(v.xy, side * 0.32); NORMAL.xy = turn(NORMAL.xy, side * 0.32); } // inclina para dentro da curva
		vec2 ahead = side * vec2(-sin(round_way), cos(round_way)); // para onde vai (x, z)
		v = vec3(v.x * ahead.y + v.z * ahead.x, v.y, v.z * ahead.y - v.x * ahead.x);
		NORMAL = vec3(NORMAL.x * ahead.y + NORMAL.z * ahead.x, NORMAL.y, NORMAL.z * ahead.y - NORMAL.x * ahead.x);
		v += vec3(cos(round_way) * wide, COLOR.g * (1.0 + 0.10 * sin(TIME * 0.4 + phase)) + COLOR.a * sin(TIME * 1.3 + phase), sin(round_way) * wide);
	}
	VERTEX = v;
}
void fragment() {
	ALBEDO = coat * tone;
	ROUGHNESS = 0.85;
	SPECULAR = 0.2;
}
"""

static var _shader: Shader
static var _far := false


## O material da espécie: `rest` é quanto o corpo baixa ao deitar (a altura da perna).
static func material(look: Dictionary) -> ShaderMaterial:
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER
	var out := ShaderMaterial.new()
	out.shader = _shader
	out.set_shader_parameter("rest", drop_of(look))
	out.set_shader_parameter("spin", Grid.units(float(look.runMps)) * (0.7 if look.body == "bird" else 0.35) / maxf(circle_of(look), 0.4))
	out.set_shader_parameter("fold", float(look.lengthM) * 0.62 / maxf(float(look.wingspanM) * 0.5, 0.01))
	return out


## O raio médio do círculo da espécie, no ar ou na água.
static func circle_of(look: Dictionary) -> float:
	return Grid.units(clampf(float(look.wingspanM) * 7.0, 3.0, 16.0)) if look.body == "bird" else Grid.units(float(look.lengthM)) * 2.2


## Quanto o corpo de quem está deitado baixa.
static func drop_of(look: Dictionary) -> float:
	return leg_of(look) * 0.72


static func leg_of(look: Dictionary) -> float:
	return 0.0 if look.body in ["fish", "turtle"] else maxf(Grid.units(float(look.heightM)) - Grid.units(float(look.lengthM)) * float(look.girth) * (0.62 if look.body == "bird" else 0.8), 0.01)


## O que faltar no dado vale o de um bicho médio (servidor antigo, teste).
static func whole(look: Dictionary) -> Dictionary:
	var out := {"body": "quadruped", "lengthM": 0.8, "heightM": 0.5, "girth": 0.3, "head": 0.2, "snout": 0.14, "neck": 0.2, "ears": 0.1, "tail": 0.3, "tailWidth": 0.06,
		"leg": 0.06, "neckUp": 0.5, "horns": "none", "hornSize": 0.3, "wingspanM": 0.0, "flightM": 8.0, "walkMps": 0.9, "runMps": 5.0, "hops": false,
		"coat": "8a6a4a", "belly": "b89a78", "mark": "3a2e26"}
	out.merge(look, true)
	return out


## `far`: a mesma forma com menos lados e sem olhos, para quem está longe.
static func build(given: Dictionary, far := false) -> ArrayMesh:
	var look := whole(given)
	_far = far
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	tool.set_custom_format(0, SurfaceTool.CUSTOM_RGBA_HALF)
	match String(look.body):
		"bird": _bird(tool, look)
		"fish": _fish(tool, look)
		"turtle": _turtle(tool, look)
		"serpent": _serpent(tool, look)
		_: _quadruped(tool, look)
	_far = false
	tool.generate_normals()
	return tool.commit()


## Um tubo por anéis no plano do meio do corpo: cada anel é [centro (y, z), meia largura, meia altura], de través ao caminho; a cor vai da barriga
## (para baixo) ao dorso. Com `plates`, o dorso é de escamas: uma sim, uma não na cor delas, cada uma com a sua luz.
static func _tube(tool: SurfaceTool, rings: Array, back: Color, belly: Color, part: float, pivot: Vector2, x := 0.0, sides := RING, wave := 0.0, plates := Color(0, 0, 0, 0)) -> void:
	if _far:
		sides = 4 if sides > 5 else 3
	var at: Array = []
	var tones: Array = []
	for r in rings.size():
		var way: Vector2 = ((rings[mini(r + 1, rings.size() - 1)][0] as Vector2) - (rings[maxi(r - 1, 0)][0] as Vector2)).normalized()
		var up := Vector2(way.y, -way.x) # (y, z): para cima quando o caminho vai para a frente
		var middle: Vector2 = rings[r][0]
		var row: Array = []
		var tone: Array = []
		for k in sides:
			var a := TAU * k / sides + PI / 2.0
			var off := up * sin(a) * float(rings[r][2])
			row.append(Vector3(x + cos(a) * float(rings[r][1]), middle.x + off.x, middle.y + off.y))
			tone.append(belly.lerp(back, smoothstep(-0.75, 0.05, sin(a) * up.x)))
		at.append(row)
		tones.append(tone)
	tool.set_smooth_group(-1 if plates.a > 0.0 else 0)
	for r in rings.size() - 1:
		for k in sides:
			var n := (k + 1) % sides
			var scaly := plates.a > 0.0 and (r + k) % 2 == 0 and sin(TAU * (k + 0.5) / sides + PI / 2.0) > -0.3
			for pick: Array in [[r, k], [r + 1, n], [r, n], [r, k], [r + 1, k], [r + 1, n]]:
				var tone: Color = tones[pick[0]][pick[1]]
				_put(tool, at[pick[0]][pick[1]], tone.lerp(plates, 0.6) if scaly else tone, part, pivot, wave)
	tool.set_smooth_group(0)
	for cap: int in [0, rings.size() - 1]: # as pontas fechadas
		var middle := Vector3(x, (rings[cap][0] as Vector2).x, (rings[cap][0] as Vector2).y)
		for k in sides:
			var n := (k + 1) % sides
			for v: Vector3 in [middle, at[cap][k], at[cap][n]] if cap == 0 else [middle, at[cap][n], at[cap][k]]:
				_put(tool, v, tones[cap][k], part, pivot, wave)


static func _put(tool: SurfaceTool, at: Vector3, color: Color, part: float, pivot: Vector2, wave := 0.0) -> void:
	tool.set_custom(0, color)
	tool.set_uv(Vector2(part, wave))
	tool.set_uv2(pivot)
	tool.add_vertex(at)


## Uma lâmina de dois lados (orelha, asa, cauda de ave, nadadeira): um leque de triângulos, cada face com a sua luz.
static func _blade(tool: SurfaceTool, points: Array, color: Color, part: float, pivot: Vector2, wave := 0.0) -> void:
	tool.set_smooth_group(-1)
	for i in range(0, points.size() - 2):
		for v: Vector3 in [points[0], points[i + 1], points[i + 2], points[0], points[i + 2], points[i + 1]]:
			_put(tool, v, color, part, pivot, wave)
	tool.set_smooth_group(0)


static func _color(text: Variant) -> Color:
	return Color(String(text)).srgb_to_linear()


static func _quadruped(tool: SurfaceTool, look: Dictionary) -> void:
	var long := Grid.units(float(look.lengthM))
	var girth := long * float(look.girth)
	var coat := _color(look.coat)
	var belly := _color(look.belly)
	var mark := _color(look.mark)
	var leg := leg_of(look)
	var head := long * float(look.head)
	var neck := long * float(look.neck)
	var trunk := long - head * 0.55
	var mid := leg + girth * 0.42 # o eixo do tronco
	var hind := -trunk * 0.5
	var front := trunk * 0.5
	var none := Vector2.ZERO
	_tube(tool, [
		[Vector2(mid + girth * 0.05, hind), girth * 0.16, girth * 0.18],
		[Vector2(mid + girth * 0.05, hind + trunk * 0.09), girth * 0.36, girth * 0.42],
		[Vector2(mid + girth * 0.02, hind + trunk * 0.26), girth * 0.46, girth * 0.50],
		[Vector2(mid - girth * 0.02, hind + trunk * 0.52), girth * 0.48, girth * 0.52],
		[Vector2(mid + girth * 0.02, hind + trunk * 0.78), girth * 0.44, girth * 0.54],
		[Vector2(mid + girth * 0.06, hind + trunk * 0.93), girth * 0.30, girth * 0.40],
		[Vector2(mid + girth * 0.10, front), girth * 0.14, girth * 0.2]], coat, belly, BODY, none, 0.0, 9)
	# pescoço e cabeça giram juntos em volta da base do pescoço
	var root := Vector2(mid + girth * 0.16, front - trunk * 0.10)
	var rise := float(look.neckUp) * PI * 0.5
	var way := Vector2(sin(rise), cos(rise))
	var pivot := Vector2(root.y, root.x)
	var top := root + way * (neck + girth * 0.25)
	_tube(tool, [[root, girth * 0.30, girth * 0.36], [root.lerp(top, 0.55), girth * 0.22 + head * 0.08, girth * 0.24 + head * 0.1], [top, head * 0.36, head * 0.38]], coat, belly, HEAD, pivot)
	var face := top + Vector2(-0.04, 0.12) * head
	var snout := long * float(look.snout)
	_tube(tool, [
		[face + Vector2(0.05, -0.38) * head, head * 0.18, head * 0.2],
		[face + Vector2(0.06, -0.14) * head, head * 0.40, head * 0.40],
		[face + Vector2(0.03, 0.18) * head, head * 0.40, head * 0.38],
		[face + Vector2(-0.06, 0.42) * head, head * 0.26, head * 0.26],
		[face + Vector2(-0.12 * head, 0.42 * head + snout * 0.65), head * 0.19, head * 0.19],
		[face + Vector2(-0.13 * head, 0.42 * head + snout), head * 0.13, head * 0.12]], coat, belly, HEAD, pivot)
	var nose := face + Vector2(-0.08 * head, 0.42 * head + snout)
	_tube(tool, [[nose, head * 0.09, head * 0.07], [nose + Vector2(0, head * 0.06), head * 0.05, head * 0.04]], mark, mark, HEAD, pivot, 0.0, 5)
	for side: float in [-1.0, 1.0]:
		_eye(tool, Vector3(side * head * 0.355, face.x + head * 0.12, face.y + head * 0.24), head * 0.085, side, pivot)
		var ear := long * float(look.ears)
		if ear > 0.0:
			var foot := Vector3(side * head * 0.24, face.x + head * 0.34, face.y - head * 0.06)
			var tip := foot + Vector3(side * ear * 0.38, ear, -ear * 0.18)
			_blade(tool, [foot + Vector3(-side * ear * 0.16, 0, ear * 0.1), foot + Vector3(side * ear * 0.02, ear * 0.55, ear * 0.18), tip, foot + Vector3(side * ear * 0.42, ear * 0.3, -ear * 0.05), foot + Vector3(side * ear * 0.26, 0, -ear * 0.08)], coat.lerp(belly, 0.35), HEAD, pivot)
		_horn(tool, look, long, Vector3(side * head * 0.18, face.x + head * 0.36, face.y + head * 0.02), side, head, face, snout, pivot)
	# pernas: coxa, canela e pata; as da diagonal andam juntas
	var thick := long * float(look.leg)
	for side: float in [-1.0, 1.0]:
		for fore: bool in [true, false]:
			var z := front - trunk * 0.16 if fore else hind + trunk * 0.17
			var hip := Vector2(z, leg + girth * 0.18)
			var x := side * girth * 0.27
			var kind := LEG if (side > 0.0) == fore else LEG_B
			var knee := 0.12 * leg * (1.0 if fore else -1.0)
			_tube(tool, [
				[Vector2(leg + girth * 0.34, z), thick * 1.0, thick * 1.5 if fore else thick * 2.0],
				[Vector2(leg * 0.92, z), thick * 0.95, thick * 1.1 if fore else thick * 1.5],
				[Vector2(leg * 0.48, z + knee), thick * 0.55, thick * 0.6],
				[Vector2(leg * 0.10, z), thick * 0.45, thick * 0.5]], coat, coat.lerp(belly, 0.3), kind, hip, x, 5)
			_tube(tool, [[Vector2(leg * 0.11, z), thick * 0.52, thick * 0.52], [Vector2(0.0, z + thick * 0.35), thick * 0.62, thick * 0.75]], mark, mark, kind, hip, x, 5)
	var tail := long * float(look.tail)
	if tail > 0.0:
		var wide := long * float(look.tailWidth) * 0.5
		var base := Vector2(mid + girth * 0.30, hind + trunk * 0.02)
		var hang := smoothstep(0.045, 0.02, float(look.tailWidth)) # a cauda fina pende (a vaca); a peluda sai para trás
		var bend := base + Vector2(-tail * 0.08, -tail * 0.34).lerp(Vector2(-tail * 0.24, -tail * 0.10), hang)
		var low := base + Vector2(-tail * 0.26, -tail * 0.7).lerp(Vector2(-tail * 0.66, -tail * 0.13), hang)
		var tip := base + Vector2(-tail * 0.42, -tail * 0.98).lerp(Vector2(-tail * 0.95, -tail * 0.14), hang)
		_tube(tool, [
			[base, wide * 0.7, wide * 0.7], [bend, wide * 1.2, wide * 1.2],
			[low, wide * 1.1, wide * 1.1]], coat, belly.lerp(coat, 0.5), TAIL, Vector2(base.y, base.x), 0.0, 6)
		_tube(tool, [[low, wide * 1.1, wide * 1.1], [tip, wide * 0.25, wide * 0.25]],
			mark if float(look.tailWidth) < 0.12 else belly, mark if float(look.tailWidth) < 0.12 else belly, TAIL, Vector2(base.y, base.x), 0.0, 6)


static func _eye(tool: SurfaceTool, at: Vector3, size: float, side: float, pivot: Vector2) -> void:
	if _far:
		return
	var dark := Color(0.012, 0.010, 0.010)
	var out := Vector3(side * size * 0.6, 0, 0)
	var ring := [at + Vector3(0, size, 0), at + Vector3(0, 0, size), at + Vector3(0, -size, 0), at + Vector3(0, 0, -size)]
	for k in 4:
		var pair := [ring[k], ring[(k + 1) % 4]] if side > 0.0 else [ring[(k + 1) % 4], ring[k]]
		for v: Vector3 in [at + out, pair[0], pair[1]]:
			_put(tool, v, dark, HEAD, pivot)


static func _horn(tool: SurfaceTool, look: Dictionary, long: float, at: Vector3, side: float, head: float, face: Vector2, snout: float, pivot: Vector2) -> void:
	var size := long * float(look.hornSize)
	var bone := Color("cdbb98").srgb_to_linear()
	match String(look.horns):
		"curved":
			_spike(tool, [at, at + Vector3(side * size * 0.25, size * 0.6, -size * 0.1), at + Vector3(side * size * 0.45, size * 0.85, -size * 0.5)], size * 0.13, bone.darkened(0.3), pivot)
		"tusks":
			var jaw := Vector3(side * head * 0.2, face.x - head * 0.2, face.y + head * 0.42 + snout * 0.55)
			_spike(tool, [jaw, jaw + Vector3(side * size * 0.4, size * 0.3, size * 0.2), jaw + Vector3(side * size * 0.5, size, 0)], size * 0.2, bone.lightened(0.3), pivot)
		"antlers":
			var beam := [at, at + Vector3(side * size * 0.32, size * 0.42, -size * 0.16), at + Vector3(side * size * 0.46, size * 0.95, size * 0.06)]
			_spike(tool, beam, size * 0.05, bone.darkened(0.25), pivot)
			for branch: Array in [[0.35, Vector3(side * 0.04, 0.24, 0.26)], [0.8, Vector3(side * 0.2, 0.26, -0.22)], [1.0, Vector3(-side * 0.08, 0.24, 0.3)]]:
				var from: Vector3 = (beam[0] as Vector3).lerp(beam[1], float(branch[0]))
				_spike(tool, [from, from + (branch[1] as Vector3) * size * 0.6, from + (branch[1] as Vector3) * size], size * 0.035, bone.darkened(0.15), pivot)


## Uma ponta que afina por três pontos (triangular).
static func _spike(tool: SurfaceTool, path: Array, thick: float, color: Color, pivot: Vector2) -> void:
	var rows: Array = []
	for k in 2:
		var row: Array = []
		for s in 3:
			row.append((path[k] as Vector3) + Vector3(cos(TAU * s / 3.0), 0.0, sin(TAU * s / 3.0)) * thick * (1.0 - 0.35 * k))
		rows.append(row)
	for s in 3:
		var n := (s + 1) % 3
		for v: Vector3 in [rows[0][s], rows[1][n], rows[0][n], rows[0][s], rows[1][s], rows[1][n], rows[1][s], path[2], rows[1][n]]:
			_put(tool, v, color, HEAD, pivot)


static func _bird(tool: SurfaceTool, look: Dictionary) -> void:
	var long := Grid.units(float(look.lengthM))
	var girth := long * float(look.girth)
	var coat := _color(look.coat)
	var belly := _color(look.belly)
	var mark := _color(look.mark)
	var leg := leg_of(look)
	var head := long * float(look.head)
	var mid := leg + girth * 0.40
	var trunk := long * 0.72
	var hind := -trunk * 0.5
	_tube(tool, [
		[Vector2(mid + girth * 0.12, hind), girth * 0.12, girth * 0.1],
		[Vector2(mid + girth * 0.04, hind + trunk * 0.25), girth * 0.36, girth * 0.34],
		[Vector2(mid, hind + trunk * 0.55), girth * 0.48, girth * 0.48],
		[Vector2(mid + girth * 0.08, hind + trunk * 0.82), girth * 0.38, girth * 0.42],
		[Vector2(mid + girth * 0.2, hind + trunk), girth * 0.18, girth * 0.22]], coat, belly, BODY, Vector2.ZERO, 0.0, 8)
	var root := Vector2(mid + girth * 0.22, trunk * 0.40)
	var pivot := Vector2(root.y, root.x)
	var rise := float(look.neckUp) * PI * 0.5
	var top := root + Vector2(sin(rise), cos(rise)) * (long * float(look.neck) + head * 0.45)
	_tube(tool, [[root, girth * 0.22, girth * 0.24], [root.lerp(top, 0.6), minf(head * 0.3, girth * 0.22), minf(head * 0.3, girth * 0.22)], [top, head * 0.34, head * 0.34]], coat.lerp(belly, 0.4), belly, HEAD, pivot, 0.0, 6)
	_tube(tool, [
		[top + Vector2(0.06, -0.34) * head, head * 0.2, head * 0.2], [top + Vector2(0.08, 0.0) * head, head * 0.42, head * 0.42],
		[top + Vector2(0.04, 0.32) * head, head * 0.24, head * 0.26]], coat if float(look.neck) < 0.1 else belly, belly, HEAD, pivot, 0.0, 7)
	var beak := long * float(look.snout)
	var mouth := top + Vector2(0.02, 0.30) * head
	_tube(tool, [[mouth, head * 0.12, head * 0.13], [mouth + Vector2(-beak * 0.12, beak), head * 0.02, head * 0.02]], mark, mark, HEAD, pivot, 0.0, 5)
	var span := Grid.units(float(look.wingspanM)) * 0.5
	var deep := long * 0.42
	for side: float in [-1.0, 1.0]:
		_eye(tool, Vector3(side * head * 0.36, top.x + head * 0.14, top.y + head * 0.14), head * 0.09, side, pivot)
		var shoulder := Vector3(side * girth * 0.30, mid + girth * 0.26, trunk * 0.24)
		var hinge := Vector2(shoulder.z, shoulder.y)
		if span > 0.0: # a asa: braço, mão e ponta
			var elbow := shoulder + Vector3(side * span * 0.45, 0, deep * 0.10)
			var tip := shoulder + Vector3(side * span, 0, -deep * 0.35)
			_blade(tool, [shoulder, elbow, elbow + Vector3(side * span * 0.02, 0, -deep * 0.85), shoulder + Vector3(0, 0, -deep)], coat, WING, hinge, girth * 0.47)
			_blade(tool, [elbow, tip, elbow + Vector3(side * span * 0.02, 0, -deep * 0.85)], coat.lerp(mark if mark.get_luminance() < 0.2 else coat.darkened(0.6), 0.6), WING, hinge, girth * 0.48)
		var x := side * girth * 0.18
		var thick := long * float(look.leg)
		var kind := LEG if side > 0.0 else LEG_B
		var hip := Vector2(-trunk * 0.02, leg + girth * 0.1)
		_tube(tool, [[Vector2(leg + girth * 0.12, -trunk * 0.04), thick * 1.6, thick * 1.8], [Vector2(leg * 0.6, 0.0), thick * 0.5, thick * 0.5], [Vector2(leg * 0.06, 0.0), thick * 0.45, thick * 0.45]], mark, mark, kind, hip, x, 4)
		_blade(tool, [Vector3(x, 0.004, -thick), Vector3(x - thick * 1.8, 0.004, thick * 3.2), Vector3(x + thick * 1.8, 0.004, thick * 3.2)], mark, kind, hip)
	var tail := long * float(look.tail)
	var wide := long * float(look.tailWidth)
	var base := Vector3(0, mid + girth * 0.12, hind + trunk * 0.06)
	_blade(tool, [base, base + Vector3(-wide * 0.5, -tail * 0.05, -tail), base + Vector3(wide * 0.5, -tail * 0.05, -tail)], coat.darkened(0.2), BODY, Vector2.ZERO)


## A tartaruga: casco abaulado de placas, barriga chata, cabeça, cauda curta e quatro nadadeiras que remam (as da frente, maiores).
static func _turtle(tool: SurfaceTool, look: Dictionary) -> void:
	var long := Grid.units(float(look.lengthM))
	var tall := Grid.units(float(look.heightM))
	var wide := long * float(look.girth) * 0.5
	var deep := long * 0.40
	var coat := _color(look.coat)
	var belly := _color(look.belly)
	var mark := _color(look.mark)
	var none := Vector2.ZERO
	var sides := 6 if _far else 12
	var rows: Array = []
	for ring: Vector2 in [Vector2(0.86, 0.10), Vector2(1.0, 0.26), Vector2(0.86, 0.62), Vector2(0.50, 0.90), Vector2(0.0, 1.0)]: # parte do raio, altura
		var row: Array = []
		for k in sides:
			var a := TAU * k / sides
			row.append(Vector3(sin(a) * ring.x * wide, ring.y * tall, cos(a) * ring.x * deep * (1.0 + 0.12 * cos(a)))) # mais larga na frente
		rows.append(row)
	for r in rows.size() - 1:
		tool.set_smooth_group(-1 if r > 0 else 0) # cada placa com a sua luz
		for k in sides:
			var n := (k + 1) % sides
			var plate := belly.lerp(coat, 0.35) if r == 0 else (coat if (k / 2 + r) % 2 == 0 else mark)
			for v: Vector3 in [rows[r][k], rows[r + 1][k], rows[r + 1][n], rows[r][k], rows[r + 1][n], rows[r][n]]:
				_put(tool, v, plate, BODY, none)
	tool.set_smooth_group(0)
	var under := Vector3(0, tall * 0.06, 0)
	for k in sides:
		for v: Vector3 in [under, rows[0][k], rows[0][(k + 1) % sides]]:
			_put(tool, v, belly, BODY, none)
	var skin := coat.lerp(belly, 0.35)
	var head := long * float(look.head)
	var root := Vector2(tall * 0.34, deep * 0.90)
	var pivot := Vector2(root.y, root.x)
	var top := root + Vector2(tall * 0.16, long * float(look.neck))
	_tube(tool, [[root, head * 0.30, head * 0.28], [top, head * 0.34, head * 0.30], [top + Vector2(0.06, 0.35) * head, head * 0.42, head * 0.40],
		[top + Vector2(0.0, 0.75) * head, head * 0.30, head * 0.28], [top + Vector2(-0.08, 1.0) * head, head * 0.10, head * 0.12]], skin, belly, HEAD, pivot, 0.0, 7)
	for side: float in [-1.0, 1.0]:
		_eye(tool, Vector3(side * head * 0.36, top.x + head * 0.14, top.y + head * 0.52), head * 0.09, side, pivot)
		var y := tall * 0.20
		var arm := Vector3(side * wide * 0.72, y, deep * 0.62)
		_blade(tool, [arm, arm + Vector3(side * long * 0.16, y * 0.1, long * 0.10), arm + Vector3(side * long * 0.36, -y * 0.75, -long * 0.06),
			arm + Vector3(side * long * 0.40, -y * 0.85, -long * 0.20), arm + Vector3(side * long * 0.14, -y * 0.3, -long * 0.08)], skin, LEG if side > 0.0 else LEG_B, Vector2(arm.z, arm.y))
		var foot := Vector3(side * wide * 0.62, y, -deep * 0.68)
		_blade(tool, [foot, foot + Vector3(side * long * 0.15, -y * 0.5, 0.0), foot + Vector3(side * long * 0.19, -y * 0.8, -long * 0.14),
			foot + Vector3(side * long * 0.04, -y * 0.6, -long * 0.15)], skin, LEG_B if side > 0.0 else LEG, Vector2(foot.z, foot.y))
	var tail := long * float(look.tail)
	if tail > 0.0:
		_tube(tool, [[Vector2(tall * 0.2, -deep * 0.82), tail * 0.35, tail * 0.3], [Vector2(tall * 0.12, -deep * 0.86 - tail), tail * 0.06, tail * 0.06]], skin, belly, TAIL, Vector2(-deep * 0.82, tall * 0.2), 0.0, 5)


## A serpe: corpo comprido e baixo que ondula, do pescoço à ponta da cauda no chão, de escamas, com crista, quatro pernas curtas abertas e, se o dado
## dá envergadura, um par de asas de membrana meio abertas.
static func _serpent(tool: SurfaceTool, look: Dictionary) -> void:
	var long := Grid.units(float(look.lengthM))
	var thick := long * float(look.girth) * 0.5
	var coat := _color(look.coat)
	var belly := _color(look.belly)
	var mark := _color(look.mark)
	var dark := coat.darkened(0.45)
	var leg := leg_of(look)
	var mid := leg + thick * 0.8
	var hind := -long * 0.5
	var front := long * 0.18
	var tail := long * float(look.tail)
	var none := Vector2.ZERO
	var rings: Array = []
	var ends := 4 if _far else 9
	for k in ends:
		var t := float(k) / ends
		var r := thick * lerpf(0.05, 0.74, t)
		rings.append([Vector2(lerpf(r, mid, smoothstep(0.35, 1.0, t)), hind - tail * (1.0 - t)), r, r])
	var middle := 3 if _far else 8
	for k in middle + 1:
		var s := float(k) / middle
		var r := thick * (0.74 + 0.26 * sin(PI * s))
		rings.append([Vector2(mid, lerpf(hind, front, s)), r * 1.08, r * 0.92])
	_tube(tool, rings, coat, belly, BODY, none, 0.0, 8, -1.0, dark)
	# o pescoço em S e a cabeça de cobra, chata e larga atrás
	var head := long * float(look.head)
	var neck := long * float(look.neck)
	var rise := float(look.neckUp) * PI * 0.5
	var root := Vector2(mid, front - thick * 0.3)
	var pivot := Vector2(root.y, root.x)
	var top := root + Vector2(sin(rise), cos(rise)) * neck
	var bow := Vector2(-cos(rise), sin(rise)) * neck * 0.14
	_tube(tool, [[root, thick * 0.78, thick * 0.72], [root.lerp(top, 0.25) + bow, thick * 0.66, thick * 0.62], [root.lerp(top, 0.5) + bow, thick * 0.56, thick * 0.54],
		[root.lerp(top, 0.75), thick * 0.50, thick * 0.48], [top, head * 0.26, head * 0.24]], coat, belly, HEAD, pivot, 0.0, 8, 0.0, dark)
	var snout := long * float(look.snout)
	_tube(tool, [[top + Vector2(0.02, -0.18) * head, head * 0.20, head * 0.16], [top + Vector2(0.05, 0.12) * head, head * 0.42, head * 0.26],
		[top + Vector2(0.02, 0.42) * head, head * 0.32, head * 0.22], [top + Vector2(-0.06 * head, 0.42 * head + snout * 0.7), head * 0.19, head * 0.13],
		[top + Vector2(-0.08 * head, 0.42 * head + snout), head * 0.11, head * 0.07]], coat, belly, HEAD, pivot, 0.0, 8, 0.0, dark)
	for side: float in [-1.0, 1.0]:
		_eye(tool, Vector3(side * head * 0.34, top.x + head * 0.12, top.y + head * 0.30), head * 0.08, side, pivot)
		_horn(tool, look, long, Vector3(side * head * 0.2, top.x + head * 0.22, top.y + head * 0.02), side, head, top, snout, pivot)
		for fore: bool in [true, false]:
			var z := front - long * 0.08 if fore else hind + long * 0.08
			var out := side * thick
			var limb := long * float(look.leg)
			var kind := LEG if (side > 0.0) == fore else LEG_B
			var hip := Vector2(z, mid)
			_tube(tool, [[Vector2(mid, z), limb * 1.1, limb * 1.3], [Vector2(leg * 0.5, z + leg * 0.15), limb * 0.8, limb * 0.8], [Vector2(0.01, z), limb * 0.6, limb * 0.6]], coat, belly, kind, hip, out * 1.05, 5)
			_blade(tool, [Vector3(out * 1.05, 0.006, z - limb), Vector3(out * 1.05 - limb * 1.5, 0.006, z + limb * 2.6), Vector3(out * 1.05 + limb * 1.5, 0.006, z + limb * 2.6)], mark, kind, hip)
		var span := Grid.units(float(look.wingspanM)) * 0.5
		if span > 0.0: # a asa: braço para cima e para fora, três dedos e a membrana entre eles
			var shoulder := Vector3(side * thick * 0.55, mid + thick * 0.7, front - long * 0.12)
			var wrist := shoulder + Vector3(side * span * 0.5, span * 0.62, long * 0.03)
			var back := shoulder + Vector3(side * thick * 0.1, -thick * 0.1, -long * 0.26)
			_blade(tool, [wrist, shoulder + Vector3(side * span, span * 0.5, -long * 0.10), shoulder + Vector3(side * span * 0.72, span * 0.26, -long * 0.17),
				shoulder + Vector3(side * span * 0.66, span * 0.14, -long * 0.30), shoulder + Vector3(side * span * 0.34, span * 0.06, -long * 0.22), back, shoulder], mark, BODY, none)
			_blade(tool, [shoulder + Vector3(0, 0, long * 0.02), wrist + Vector3(0, long * 0.015, long * 0.01), wrist - Vector3(0, long * 0.01, long * 0.02), shoulder - Vector3(0, 0, long * 0.03)], dark, BODY, none)
	if not _far:
		for k in range(4, rings.size() - 1, 1): # a crista do dorso
			var foot: Vector2 = rings[k][0] + Vector2(float(rings[k][2]) * 0.9, 0)
			var tall := thick * 0.42 * clampf(float(rings[k][2]) / thick, 0.2, 1.0)
			_blade(tool, [Vector3(0, foot.x, foot.y + tall * 0.7), Vector3(0, foot.x + tall, foot.y - tall * 0.5), Vector3(0, foot.x, foot.y - tall * 0.7)], mark, BODY, none, -1.0)


static func _fish(tool: SurfaceTool, look: Dictionary) -> void:
	var long := Grid.units(float(look.lengthM))
	var tall := Grid.units(float(look.heightM)) * 0.5
	var wide := long * float(look.girth) * 0.5
	var coat := _color(look.coat)
	var belly := _color(look.belly)
	var mark := _color(look.mark)
	var none := Vector2.ZERO
	var nose := long * float(look.snout)
	var mid := tall
	_tube(tool, [
		[Vector2(mid, long * 0.5), wide * 0.14, tall * 0.14], [Vector2(mid, long * 0.5 - nose), wide * 0.4, tall * 0.4],
		[Vector2(mid, long * 0.28), wide * 0.86, tall * 0.88], [Vector2(mid, long * 0.05), wide, tall],
		[Vector2(mid, -long * 0.22), wide * 0.62, tall * 0.62], [Vector2(mid, -long * 0.42), wide * 0.2, tall * 0.22]], coat, belly, BODY, none, 0.0, 8, -1.0)
	var tail := long * float(look.tail)
	var fan := long * float(look.tailWidth) * 0.5
	var root := Vector3(0, mid, -long * 0.40)
	var flat := float(look.lengthM) > 1.2 # o golfinho e a baleia têm a cauda deitada
	var up := Vector3(1, 0, 0) if flat else Vector3(0, 1, 0)
	_blade(tool, [root, root + Vector3(0, 0, -tail) + up * fan, root + Vector3(0, 0, -tail * 0.55), root + Vector3(0, 0, -tail) - up * fan], mark, BODY, none, -1.0)
	_blade(tool, [Vector3(0, mid + tall * 0.85, long * 0.08), Vector3(0, mid + tall * 1.7, -long * 0.08), Vector3(0, mid + tall * 0.7, -long * 0.14)], mark, BODY, none, -1.0)
	for side: float in [-1.0, 1.0]:
		_blade(tool, [Vector3(side * wide * 0.8, mid - tall * 0.3, long * 0.2), Vector3(side * (wide + long * 0.13), mid - tall * 0.7, long * 0.04), Vector3(side * wide * 0.8, mid - tall * 0.4, long * 0.08)], mark, BODY, none, -1.0)
		_eye(tool, Vector3(side * wide * 0.62, mid + tall * 0.2, long * 0.36), tall * 0.14, side, none)
