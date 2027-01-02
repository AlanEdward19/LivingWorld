extends Node3D
## #451: a água que o motor diz (camada `Rivers`: célula com água, rio, lago ou fonte) como superfície contínua. Cada célula com água
## soma uma bolha suave ao campo (raio `RADIUS`, centro da célula); o contorno do campo no limiar (marching squares numa grade de
## `SUB` pontos por célula) vira UMA malha por trecho, com cantos arredondados e diagonal sem escada. Dentro de célula sem água o campo
## é cortado: o cliente nunca põe água onde o motor não pôs (só o chanfro da diagonal corta o canto da vizinha). A malha
## nasce uma vez com o terreno; a superfície é um shader barato (cor pela profundidade, céu na borda, ondulação, gelo quando o chão do
## motor está congelado), sem textura. Só apresentação.
## #537: trecho pequeno (até `SPRING_MAX` células ligadas) é olho-d'água/fonte, não lago: fica rente ao chão plano (sem leito cavado nem
## mancha escura em volta), com borda definida (a margem de terra e pedra molhada, `RIM_THRESHOLD`) e a cor de água rasa sobre lama;
## no mapa-múndi some, como detalhe sem leitura nessa escala. Lago e rio (trecho maior) seguem como antes.

const Shared := preload("res://Scenes/render/shared_make.gd")
const Grid := preload("res://Scenes/grid.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Palette := preload("res://Scenes/render/palette.gd")
## #452: as cores da água (raso, fundo, céu refletido, gelo) passam pelo teto de saturação da paleta única.
const COLORS := {"shallow": Color(0.32, 0.56, 0.68), "deep": Color(0.10, 0.27, 0.47), "sky": Color(0.74, 0.85, 0.93),
	"ice": Color(0.84, 0.89, 0.93)}

## #537: olho-d'água: água rasa sobre lama (menos saturada que o lago), margem de terra e pedra molhada um pouco mais escura que o chão.
## O céu é o mesmo do lago; o fundo, mais cinza (lama rasa): de cima a poça rasa é sobretudo o céu refletido, nunca um buraco escuro.
const SPRING_COLORS := {"shallow": Color(0.42, 0.54, 0.61), "deep": Color(0.29, 0.41, 0.50), "sky": Color(0.74, 0.85, 0.93),
	"ice": Color(0.84, 0.89, 0.93)}
## #637 (AD-411): a margem é pedra molhada clara, perto do chão (a de antes, terra escura, lia como um contorno preto grosso em volta de cada fonte).
const RIM_COLOR := Color(0.55, 0.52, 0.47)
const SPRING_MAX := 4 ## #537: trecho de água do motor com até isto de células ligadas (8 vizinhas) é fonte/olho-d'água (#637: as nascentes raras do motor)
const RIM_THRESHOLD := 0.69 ## a margem: o mesmo campo sem o corte, num limiar menor (#637: anel de ~0,06 célula ≈ 9 cm em volta da água)
const SPRING_SUB := 6 ## #537: a fonte (1,4 m de água) vista de perto pede contorno mais fino que o do lago: 6 pontos por célula, borda redonda
const SPRING_LEVEL := 0.03 ## a fonte fica rente ao chão (o chão não desce em volta dela); a margem logo abaixo
const SUB := 3 ## pontos do campo por célula (contorno com 3 vértices por lado de célula)
const RADIUS := 1.25 ## alcance da bolha de cada célula com água, em células
const THRESHOLD := 0.75 ## campo acima disto é água: a célula sozinha vira um lago redondo de raio ~0,46 dentro dela
const EDGE := 1.0 / SUB ## dentro da célula seca, o teto do campo cai do limiar (na divisa) a zero nesta distância
const CHAMFER := 0.4 ## tamanho do chanfro de canto (soma das distâncias ao canto) numa célula seca entre duas vizinhas molhadas
const LEVEL := -0.05 ## altura da superfície (o chão em volta fica em 0; o leito desce até `-BED`)
const PRIORITY := -9 ## #926: a água é pintada antes de todo o resto que é transparente: a névoa baixa (`dawn_mist.gd`) passa por cima dela
const BED := 0.22 ## quanto o leito desce sob a água (a margem desce até ele)

## A água "Simples", a de fábrica: duas ondas e a cor pela profundidade, sem ler textura nenhuma. A de "Média" custa ~0,4 ms de placa com o rio à vista (#1320).
const PLAIN := """
shader_type spatial;
render_mode blend_mix, cull_back, depth_draw_opaque;
uniform vec4 shallow : source_color = vec4(0.32, 0.56, 0.68, 1.0);
uniform vec4 deep : source_color = vec4(0.10, 0.27, 0.47, 1.0);
uniform vec4 sky : source_color = vec4(0.74, 0.85, 0.93, 1.0);
uniform vec4 ice : source_color = vec4(0.84, 0.89, 0.93, 1.0);
uniform float ice_amount = 0.0;
uniform vec2 flow = vec2(0.0);
uniform float lag = 0.0; // #1164: segundos que a água deixou de andar enquanto o mundo esteve devagar
uniform vec4 map_rect = vec4(-100000.0, -100000.0, 200000.0, 200000.0);
varying vec3 wpos;
varying float depth;
varying float off; // unidades além da borda do mapa: ali a água some na cor do rio que o chão de fora já traz pintada
void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	off = length(max(max(map_rect.xy - wpos.xz, wpos.xz - map_rect.xy - map_rect.zw), vec2(0.0)));
	depth = UV.x;
}
void fragment() {
	float now = TIME - lag;
	vec2 p = wpos.xz - flow * now;
	float a = p.x * 2.3 + p.y * 1.1 + now * 1.3;
	float b = p.y * 2.9 - p.x * 0.7 - now * 1.1;
	float wave = (sin(a) + sin(b)) * 0.25 + 0.5;
	float still = 1.0 - ice_amount;
	vec3 n = normalize(vec3((cos(a) * 2.3 - cos(b) * 0.7) * 0.03 * still, 1.0, (cos(a) * 1.1 + cos(b) * 2.9) * 0.03 * still));
	NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
	float d = smoothstep(0.0, 1.0, depth);
	vec3 col = mix(shallow.rgb, deep.rgb, d);
	float fres = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
	col = mix(col, sky.rgb, 0.12 + 0.45 * fres);
	col += vec3(0.05) * pow(wave, 6.0) * still;
	ALBEDO = mix(col, ice.rgb, ice_amount);
	ALPHA = mix(0.75 + 0.22 * smoothstep(0.0, 0.5, depth), 1.0, ice_amount) * (1.0 - smoothstep(1.0, 8.0, off));
	ROUGHNESS = mix(0.22, 0.5, ice_amount);
	SPECULAR = 0.45;
}
"""

## #1320: a onda são duas camadas de relevo que andam uma por cima da outra (sem desenho repetido à vista). O fundo aparece torcido
## por ela e se perde com a profundidade, a espuma nasce onde a água encosta em alguma coisa (margem, pedra, poste, perna) e o que se vê de
## lado é o céu da hora. `TRUE_REFRACTION` (Opções: água "Alta") torce a cena de verdade por baixo e lê o espelho de `planar_mirror.gd`.
const SHADER := """
shader_type spatial;
render_mode blend_mix, cull_back, depth_draw_opaque;
DETAIL_CHUNK
#ifdef TRUE_REFRACTION
uniform sampler2D under : hint_screen_texture, filter_linear, repeat_disable;
uniform sampler2D behind : hint_depth_texture, filter_nearest, repeat_disable;
uniform sampler2D mirror : filter_linear, repeat_disable;
uniform float mirror_on = 0.0;
uniform float mirror_level = 0.0;
#endif
uniform float banks = 1.0; // 0: poça pequena, sem cor de margem
uniform vec4 shallow : source_color = vec4(0.32, 0.56, 0.68, 1.0);
uniform vec4 deep : source_color = vec4(0.10, 0.27, 0.47, 1.0);
uniform vec4 sky : source_color = vec4(0.74, 0.85, 0.93, 1.0);
uniform vec4 bank : source_color = vec4(0.45, 0.47, 0.32, 1.0);
uniform vec4 ice : source_color = vec4(0.84, 0.89, 0.93, 1.0);
uniform float ice_amount = 0.0;
uniform vec2 flow = vec2(0.0);
uniform float lag = 0.0; // #1164: segundos que a água deixou de andar enquanto o mundo esteve devagar
uniform vec4 map_rect = vec4(-100000.0, -100000.0, 200000.0, 200000.0);
const float FAR_SIDE = 12.0; // a que distância se supõe o que a água reflete
varying vec3 wpos;
varying float depth;
varying float broad; // a mancha larga e a onda comprida saem dos vértices (três por lado de célula): na tela seriam contas de sobra
varying vec2 wave;
varying float off; // unidades além da borda do mapa: ali a água some na cor do rio que o chão de fora já traz pintada
// A onda comprida: três cristas em rumos diferentes, entortadas por uma mancha larga para nenhuma linha se repetir à vista.
vec2 swell(vec2 p, float now, float bend) {
	float a = dot(p, vec2(1.25, 0.55)) + now * 0.9 + bend * 5.0;
	float b = dot(p, vec2(-0.60, 1.75)) - now * 1.1 + bend * 3.5;
	float c = dot(p, vec2(2.60, -1.90)) + now * 1.5 - bend * 4.0;
	return cos(a) * vec2(1.25, 0.55) * 0.050 + cos(b) * vec2(-0.60, 1.75) * 0.036 + cos(c) * vec2(2.60, -1.90) * 0.013;
}
void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	off = length(max(max(map_rect.xy - wpos.xz, wpos.xz - map_rect.xy - map_rect.zw), vec2(0.0)));
	depth = UV.x;
	vec2 p = wpos.xz - flow * (TIME - lag);
	broad = textureLod(detail, vec3(p * 0.037, WAVE_LAYER), 0.0).b;
	wave = swell(p, TIME - lag, broad);
}
void fragment() {
	float now = TIME - lag;
	vec2 p = wpos.xz - flow * now;
	float still = 1.0 - ice_amount;
	vec4 one = texture(detail, vec3(p * 0.31 + vec2(0.021, 0.013) * now, WAVE_LAYER));
	vec4 two = texture(detail, vec3(p.yx * 0.47 + vec2(-0.017, 0.024) * now, WAVE_LAYER));
	vec2 fine = (one.rg + two.gr - 1.0) * 0.55 * still;
	vec2 wide = wave * still;
	float map_view = step(0.5, PROJECTION_MATRIX[3][3]);
	float close = (1.0 - smoothstep(3.0, 10.0, length(VERTEX))) * (1.0 - map_view); // os primeiros 15 m: ali a onda miúda é que dá corpo à água
	vec2 slope = fine * (1.0 + 1.3 * close) + wide * (1.0 + 0.6 * close);
	NORMAL = normalize((VIEW_MATRIX * vec4(normalize(vec3(slope.x, 1.0, slope.y)), 0.0)).xyz);
	float d = smoothstep(0.0, 1.0, depth);
	float fres = 0.03 + 0.97 * pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 5.0);
	vec3 col = mix(shallow.rgb, deep.rgb, d);
	float alpha = 0.72 + 0.25 * smoothstep(0.0, 0.5, depth);
	float foam = 0.0;
	{
		float thick = depth * 0.27;
#ifdef TRUE_REFRACTION
		vec2 seen_at = SCREEN_UV;
		vec4 seen = INV_PROJECTION_MATRIX * vec4(seen_at * 2.0 - 1.0, textureLod(behind, seen_at, 0.0).r, 1.0);
		vec3 bottom = (INV_VIEW_MATRIX * vec4(seen.xyz / seen.w, 1.0)).xyz;
		thick = min(thick, max(wpos.y - bottom.y, 0.0)); // a espuma também em volta do que sai da água
#endif
		// o fundo torcido: areia e pedra lidas onde o raio quebrado chega, com a rede de luz que o sol faz na água rasa
		float clear = max(exp(-depth * 2.6) - 0.12, 0.0) * 1.136;
		vec2 per_x = dFdx(wpos.xz);
		vec2 per_y = dFdy(wpos.xz);
		if (clear > 0.0) { // onde já não se vê o fundo ninguém o lê
			vec3 ray = normalize((INV_VIEW_MATRIX * vec4(-VIEW, 0.0)).xyz);
			vec2 bent = wpos.xz + (ray.xz / max(-ray.y, 0.35) * 0.75 + slope * 1.6) * (0.08 + depth * 0.35);
			float bed = textureGrad(detail, vec3(bent * 0.55, BED_LAYER), per_x * 0.55, per_y * 0.55).b * 2.0;
			float net = 1.0 - abs(one.b + textureGrad(detail, vec3(bent * 0.9 - vec2(0.03, 0.02) * now, WAVE_LAYER), per_x * 0.9, per_y * 0.9).b - 1.0) * 9.0;
			col = mix(col, shallow.rgb * bed * 1.12 + vec3(0.10, 0.11, 0.08) * max(net, 0.0) * still, clear * 0.75);
		}
		alpha = mix(0.55, 0.97, smoothstep(0.0, 0.35, depth));
		float edge = 1.0 - smoothstep(0.0, 0.035 + 0.03 * one.b, thick);
		foam = edge * smoothstep(0.40, 0.62, two.b + 0.25 * sin(now * 0.9 + (wpos.x + wpos.z) * 2.2) * 0.3) * still * 0.55;
#ifdef TRUE_REFRACTION
		vec2 shift = slope * vec2(0.05, 0.03) * smoothstep(0.0, 0.3, depth);
		float there = textureLod(behind, SCREEN_UV + shift, 0.0).r;
		vec2 at = there > FRAGCOORD.z ? SCREEN_UV : SCREEN_UV + shift; // o que está na frente da água não entra na torção
		vec3 scene = textureLod(under, at, 0.0).rgb;
		vec3 haze = exp(-vec3(3.2, 1.5, 1.1) * depth);
		EMISSION = scene * haze * (1.0 - fres) * (1.0 - foam) * still;
		col *= 1.0 - haze.g * 0.8;
		alpha = 1.0;
#endif
	}
	float side = 1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	col = mix(col, sky.rgb, mix(0.06 + 0.5 * fres, 0.05 + 0.6 * side * side * side, close));
	// o dorso claro da onda. Na vista paralela do mapa ele caía em manchas redondas enfileiradas: ali vem em trechos soltos, mais rasgado e mais fraco
	float crest = smoothstep(0.02, 0.13, dot(wide, vec2(0.6, 0.8)) + mix(0.45, 1.1, map_view) * (one.b + two.b - 1.0));
	crest *= mix(1.0, 0.55 * smoothstep(0.25, 0.85, broad + 0.35 * sin(dot(p, vec2(0.41, -0.23)) + broad * 9.0)), map_view);
	col += mix(vec3(0.015), sky.rgb, 0.09) * crest * still;
#ifndef TRUE_REFRACTION
	if (banks > 0.5) { // a cor da margem na água rasa vista de lado, ondulada: sem ler a tela, que custaria uma cópia inteira dela
		float near_bank = 1.0 - smoothstep(0.05, 0.95, depth + dot(slope, vec2(1.1, 0.8)));
		col = mix(col, bank.rgb, near_bank * (0.12 + 0.55 * side * side) * still * (1.0 - map_view));
	}
#endif
#ifdef TRUE_REFRACTION
	float near_level = mirror_on * (1.0 - smoothstep(0.4, 1.8, abs(wpos.y - mirror_level)));
	if (near_level > 0.0) {
		// o rio desce e o espelho é um plano: o raio refletido de cada ponto é seguido por `FAR_SIDE` e lido onde o espelho mostra aquele lugar.
		// No nível do espelho a conta dá o próprio ponto da tela; acima e abaixo, a margem segue no lugar em vez de saltar
		vec3 from_eye = PROJECTION_MATRIX[3][3] > 0.5 ? -INV_VIEW_MATRIX[2].xyz : normalize(wpos - INV_VIEW_MATRIX[3].xyz); // na vista isométrica os raios são paralelos
		vec3 goes = reflect(from_eye, normalize(vec3(fine.x * 0.10 + wide.x * 0.35, 1.0, fine.y * 0.10 + wide.y * 0.35)));
		vec3 hit = wpos + goes * FAR_SIDE;
		vec4 clip = PROJECTION_MATRIX * VIEW_MATRIX * vec4(hit.x, 2.0 * mirror_level - hit.y, hit.z, 1.0);
		vec2 on_screen = clip.xy / clip.w * 0.5 + 0.5;
		vec2 inside = smoothstep(vec2(-0.02), vec2(0.03), on_screen) * smoothstep(vec2(-0.02), vec2(0.03), 1.0 - on_screen);
		near_level *= inside.x * inside.y;
		vec2 at_mirror = clamp(vec2(on_screen.x, 1.0 - on_screen.y), 0.002, 0.998);
		vec3 shown = textureLod(mirror, at_mirror, 0.0).rgb * 0.8; // a água come um pouco da luz que devolve
		EMISSION = mix(EMISSION, shown, clamp(0.10 + fres, 0.0, 0.92) * still * near_level);
		col *= 1.0 - fres * near_level;
	}
#endif
	col = mix(col, vec3(0.86, 0.9, 0.92), foam);
	vec3 frozen = ice.rgb * (0.9 + 0.2 * texture(detail, vec3(wpos.xz * 0.2, CRACK_LAYER)).b);
	ALBEDO = mix(col, frozen, ice_amount);
	ALPHA = mix(max(alpha, foam), 1.0, ice_amount) * (1.0 - smoothstep(1.0, 8.0, off));
	ROUGHNESS = mix(0.16 + foam * 0.6, 0.35, ice_amount);
	SPECULAR = 0.5;
}
"""
const Detail := preload("res://Scenes/render/material_detail.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const Mirror := preload("res://Scenes/render/planar_mirror.gd")
const HIGH := 2 ## nível "Alta" da água

var mesh_instance: MeshInstance3D
var lag := 0.0 ## #1164: fica depois da corrida: a onda segue de onde estava
var material: ShaderMaterial
var spring_mesh: MeshInstance3D ## #537: as fontes (trechos pequenos), uma malha só
var rim_mesh: MeshInstance3D ## #537: a margem das fontes, uma malha só
var spring_material: ShaderMaterial
var springs := {} ## #537: as células das fontes; em volta delas o chão é de praça, não de margem
var far := false ## #537: no mapa-múndi as fontes somem (detalhe sem leitura de longe)
var land: Node3D ## #1320: o chão desenhado (o espelho o mostra cortado no nível da água)
var mirror: Mirror ## #1320: só com a água em "Alta" e lago grande no mundo
var lake := AABB() ## #1320: a caixa da maior água ligada (o que o espelho reflete); vazia sem lago
const MIRROR_LOOK := 14 ## até onde se procura a água mais perto do olho (células)
var _mirror_cell := Vector2i.MAX
var _mirror_lift := 0.0
var _bodies := {}
var _lake_known := false ## a caixa só é medida quando a água "Alta" pergunta
var ice := 0.0 ## testável: 1 quando o motor diz chão congelado


## #1505: a célula é de um trecho pequeno (fonte), e não de lago ou rio? A mesma conta do `split`, só até passar do tamanho.
static func in_spring(rivers: Dictionary, from: Vector2i) -> bool:
	var piece: Array[Vector2i] = [from]
	var k := 0
	while k < piece.size():
		for dy in range(-1, 2):
			for dx in range(-1, 2):
				var next := piece[k] + Vector2i(dx, dy)
				if rivers.has(next) and next not in piece:
					piece.append(next)
					if piece.size() > SPRING_MAX:
						return false
		k += 1
	return true


## #537: separa a água do motor em trechos ligados (8 vizinhas): {bodies: lago e rio, springs: trechos de até `SPRING_MAX` células}.
## Determinístico: só depende das células.
static func split(rivers: Dictionary) -> Dictionary:
	var bodies := {}
	var springs := {}
	var seen := {}
	for start: Vector2i in rivers:
		if seen.has(start):
			continue
		var piece: Array[Vector2i] = [start]
		seen[start] = true
		var k := 0
		while k < piece.size():
			var at := piece[k]
			k += 1
			for dy in range(-1, 2):
				for dx in range(-1, 2):
					var next := at + Vector2i(dx, dy)
					if rivers.has(next) and not seen.has(next):
						seen[next] = true
						piece.append(next)
		var into: Dictionary = springs if piece.size() <= SPRING_MAX else bodies
		for cell in piece:
			into[cell] = true
	return {"bodies": bodies, "springs": springs}


## O rio (ou lago) que chega à borda do mapa segue `PAST` células para fora, reto, com a mesma largura: antes a água acabava redonda na última
## célula e o leito seco virava uma mancha bege até o horizonte. Só desenho: as células de fora não existem no motor (nada para clicar).
const PAST := 10
static func past_edge(bodies: Dictionary, terrain: Dictionary) -> Dictionary:
	if bodies.is_empty() or terrain.is_empty():
		return bodies
	var lo := Vector2i(1 << 30, 1 << 30)
	var hi := Vector2i(-(1 << 30), -(1 << 30))
	for cell: Vector2i in terrain:
		lo = Vector2i(mini(lo.x, cell.x), mini(lo.y, cell.y))
		hi = Vector2i(maxi(hi.x, cell.x), maxi(hi.y, cell.y))
	var out := bodies.duplicate()
	for cell: Vector2i in bodies:
		var way := Vector2i(-1 if cell.x == lo.x else 1 if cell.x == hi.x else 0, 0)
		if way == Vector2i.ZERO:
			way = Vector2i(0, -1 if cell.y == lo.y else 1 if cell.y == hi.y else 0)
		if way == Vector2i.ZERO:
			continue
		for k in range(1, PAST + 1):
			out[cell + way * k] = true
	return out


## A cor da água vista de cima (linear), para pintar o rio além da malha: entre o raso e o fundo, com o céu refletido; gelo quando congelada.
static func edge_color(frozen: float) -> Vector3:
	var seen := Palette.muted(COLORS.shallow).lerp(Palette.muted(COLORS.deep), 0.6).lerp(Palette.muted(COLORS.sky), 0.15).lerp(Palette.muted(COLORS.ice), frozen).srgb_to_linear()
	return Vector3(seen.r, seen.g, seen.b)


func set_map(rect: Rect2) -> void:
	if material != null:
		material.set_shader_parameter("map_rect", Vector4(rect.position.x, rect.position.y, rect.size.x, rect.size.y))


## O campo da água num ponto (em células; sem o corte das células secas): a soma das bolhas das células com água perto.
static func field_at(rivers: Dictionary, point: Vector2) -> float:
	var total := 0.0
	var inv := 1.0 / (RADIUS * RADIUS)
	var base := Vector2i(floori(point.x), floori(point.y))
	var reach := ceili(RADIUS)
	for dy in range(-reach, reach + 1):
		for dx in range(-reach, reach + 1):
			var cell := base + Vector2i(dx, dy)
			if not rivers.has(cell):
				continue
			var d2 := point.distance_squared_to(Vector2(cell.x + 0.5, cell.y + 0.5)) * inv
			if d2 < 1.0:
				total += (1.0 - d2) * (1.0 - d2)
	return total


## A malha da água: {vertices, depth (0 na margem, 1 no fundo), indices}; {} sem água. Determinística: só depende das células.
## #537: `cut` falso e `scale` > 1 dão a margem (o campo sem o corte das células secas, num limiar efetivo menor: THRESHOLD / scale).
static func build(rivers: Dictionary, cut: bool = true, scale: float = 1.0, sub: int = SUB) -> Dictionary:
	if rivers.is_empty():
		return {}
	var lo := Vector2i(1 << 30, 1 << 30)
	var hi := Vector2i(-(1 << 30), -(1 << 30))
	for cell: Vector2i in rivers:
		lo = Vector2i(mini(lo.x, cell.x), mini(lo.y, cell.y))
		hi = Vector2i(maxi(hi.x, cell.x), maxi(hi.y, cell.y))
	lo -= Vector2i(2, 2)
	hi += Vector2i(3, 3)
	var nx := (hi.x - lo.x) * sub + 1
	var ny := (hi.y - lo.y) * sub + 1
	var field := PackedFloat32Array()
	field.resize(nx * ny)
	var cw := hi.x - lo.x
	var wet := PackedByteArray() # célula com água do motor, na caixa de `lo` (consulta O(1) nos laços quentes)
	wet.resize(cw * (hi.y - lo.y))
	var cells := PackedInt32Array()
	for cell: Vector2i in rivers:
		cells.append((cell.y - lo.y) * cw + (cell.x - lo.x))
		wet[cells[-1]] = 1
	# #1505: a baía e o rio largo são quase só miolo: a 2 células da margem o campo é sempre o mesmo, e cada célula de lá vira um quadrado só.
	var deep := _inner(_inner(wet, cells, cw), cells, cw)
	var silent := _inner(_inner(deep, cells, cw), cells, cw) # tudo o que ela molha já é miolo
	var steps := PackedInt32Array() # a bolha de uma célula: os pontos que alcança, a contar do canto dela, e quanto soma em cada um
	var gains := PackedFloat32Array()
	var full := PackedFloat32Array()
	full.resize(sub * sub)
	var reach := ceili(RADIUS * sub)
	for py in range(-reach, sub + reach + 1):
		for px in range(-reach, sub + reach + 1):
			var off := Vector2(px, py) / sub - Vector2(0.5, 0.5)
			var d2 := off.length_squared() / (RADIUS * RADIUS)
			if d2 < 1.0:
				steps.append(py * nx + px)
				gains.append((1.0 - d2) * (1.0 - d2) * scale)
				full[posmod(py, sub) * sub + posmod(px, sub)] += gains[-1]
	var many := steps.size()
	for k in cells.size():
		if silent[cells[k]] == 1:
			continue
		var from := (cells[k] / cw) * sub * nx + (cells[k] % cw) * sub
		for j in many:
			field[from + steps[j]] += gains[j]
	for k in cells.size():
		if deep[cells[k]] == 1:
			var from := (cells[k] / cw) * sub * nx + (cells[k] % cw) * sub
			for py in sub + 1:
				for px in sub + 1:
					field[from + py * nx + px] = full[(py % sub) * sub + px % sub]
	var near := PackedByteArray() # célula com água em volta (3x3): só ali o campo pode passar de zero (raio < 1,5)
	near.resize(wet.size())
	for at in cells:
		near[at] = 1
		if deep[at] == 0:
			for y in range(-1, 2):
				for x in range(-1, 2):
					near[at + y * cw + x] = 1
	if cut:
		_cut_dry_cells(field, wet, near, cw, nx, sub)
	return _contour(field, near, cw, lo, nx, sub, deep)


## As células de `cells` cujo quadrado 3×3 está todo em `mask`.
static func _inner(mask: PackedByteArray, cells: PackedInt32Array, cw: int) -> PackedByteArray:
	var out := PackedByteArray()
	out.resize(mask.size())
	for at in cells:
		if mask[at] + mask[at - 1] + mask[at + 1] + mask[at - cw] + mask[at + cw] + mask[at - cw - 1] + mask[at - cw + 1] + mask[at + cw - 1] + mask[at + cw + 1] == 9:
			out[at] = 1
	return out


## Célula sem água do motor não recebe água: na borda com a vizinha molhada o campo fica no limiar (a margem reta cai na divisa) e logo
## dentro cai a zero. A única exceção é o chanfro do canto cujas duas vizinhas de lado têm água (rio em diagonal, canto de dentro de um
## L): ali a água corta o canto em 45° (`CHAMFER`), sem escada. Ponto na divisa entre células obedece à célula seca mais permissiva.
static func _cut_dry_cells(field: PackedFloat32Array, wet: PackedByteArray, near: PackedByteArray, cw: int, nx: int, sub: int = SUB) -> void:
	var ch := wet.size() / cw
	var sides := PackedByteArray() # por célula seca: 1 esquerda, 2 direita, 4 cima, 8 baixo molhadas (uma vez por célula)
	sides.resize(wet.size())
	for y in ch:
		for x in cw:
			if near[y * cw + x] == 1 and wet[y * cw + x] == 0:
				sides[y * cw + x] = (1 if x > 0 and wet[y * cw + x - 1] == 1 else 0) | (2 if x < cw - 1 and wet[y * cw + x + 1] == 1 else 0) \
					| (4 if y > 0 and wet[(y - 1) * cw + x] == 1 else 0) | (8 if y < ch - 1 and wet[(y + 1) * cw + x] == 1 else 0)
	for cell in wet.size():
		if near[cell] == 0 or wet[cell] == 1:
			continue # longe da água (campo zero) ou célula com água (sem teto; a divisa é visitada pela vizinha seca)
		var cell_x := cell % cw
		var cell_y := cell / cw
		for py in range(cell_y * sub, cell_y * sub + sub + 1):
			var cy := mini(py / sub, ch - 1)
			var y_from := cy - 1 if py % sub == 0 and cy > 0 else cy
			for px in range(cell_x * sub, cell_x * sub + sub + 1):
				var i := py * nx + px
				if field[i] <= 0.0:
					continue
				var cx := mini(px / sub, cw - 1)
				var x_from := cx - 1 if px % sub == 0 and cx > 0 else cx
				var cap := -1.0
				var any_wet := false
				for y in range(y_from, cy + 1):
					for x in range(x_from, cx + 1):
						if wet[y * cw + x] == 1:
							any_wet = true
						else:
							cap = maxf(cap, _dry_cap(sides[y * cw + x], float(px) / sub - x, float(py) / sub - y))
				if cap >= 0.0 or not any_wet:
					field[i] = minf(field[i], maxf(cap, 0.0))


## O teto do campo no ponto (`u`, `v` de 0 a 1 dentro da célula seca com as vizinhas `sides`): o limiar na divisa com vizinha molhada,
## zero logo dentro, acima do limiar só no chanfro de canto entre duas vizinhas molhadas.
static func _dry_cap(sides: int, u: float, v: float) -> float:
	if sides == 0:
		return 0.0
	var left := sides & 1 != 0
	var right := sides & 2 != 0
	var up := sides & 4 != 0
	var down := sides & 8 != 0
	var term := 0.0
	if left: term = maxf(term, 1.0 - u / EDGE)
	if right: term = maxf(term, 1.0 - (1.0 - u) / EDGE)
	if up: term = maxf(term, 1.0 - v / EDGE)
	if down: term = maxf(term, 1.0 - (1.0 - v) / EDGE)
	if left and up: term = maxf(term, 2.0 - (u + v) / CHAMFER)
	if right and up: term = maxf(term, 2.0 - (1.0 - u + v) / CHAMFER)
	if left and down: term = maxf(term, 2.0 - (u + 1.0 - v) / CHAMFER)
	if right and down: term = maxf(term, 2.0 - (2.0 - u - v) / CHAMFER)
	return THRESHOLD * term


## Marching squares: cada quadradinho do campo vira o polígono convexo do que está acima do limiar; o vértice de canto e o de aresta
## são compartilhados entre vizinhos (a malha é conexa onde a água é contínua). Sela: o centro do quadradinho decide se liga.
static func _contour(field: PackedFloat32Array, near: PackedByteArray, cw: int, lo: Vector2i, nx: int, sub: int = SUB, deep := PackedByteArray()) -> Dictionary:
	var out := {"vertices": PackedVector3Array(), "depth": PackedFloat32Array(), "indices": PackedInt32Array(), "lo": lo, "nx": nx, "sub": sub}
	var ids := PackedInt32Array() # vértice já criado: 3 por ponto do campo (canto, aresta para +x, aresta para +y); -1 = não
	ids.resize(field.size() * 3)
	ids.fill(-1)
	for cell in near.size():
		if near[cell] == 0:
			continue # longe da água: o campo é zero nos quadradinhos desta célula
		if not deep.is_empty() and deep[cell] == 1:
			_whole(out, ids, field, deep, cell, cw, nx, sub)
			continue
		for py in range((cell / cw) * sub, (cell / cw) * sub + sub):
			for px in range((cell % cw) * sub, (cell % cw) * sub + sub):
				var i0 := py * nx + px
				var v0 := field[i0]
				var v1 := field[i0 + 1]
				var v2 := field[i0 + nx + 1]
				var v3 := field[i0 + nx]
				if v0 <= THRESHOLD and v1 <= THRESHOLD and v2 <= THRESHOLD and v3 <= THRESHOLD:
					continue
				if v0 > THRESHOLD and v1 > THRESHOLD and v2 > THRESHOLD and v3 > THRESHOLD: # quadradinho todo água: dois triângulos
					var a := _corner_vertex(out, ids, i0, v0)
					var c := _corner_vertex(out, ids, i0 + nx + 1, v2)
					out.indices.append_array(PackedInt32Array([a, _corner_vertex(out, ids, i0 + 1, v1), c, a, c, _corner_vertex(out, ids, i0 + nx, v3)]))
					continue
				var corner := [i0, i0 + 1, i0 + nx + 1, i0 + nx]
				var value := [v0, v1, v2, v3]
				var mask := 0
				for k in 4:
					if value[k] > THRESHOLD:
						mask |= 1 << k
				var ring: Array = [] # vértices do polígono, em volta
				for k in 4:
					var j := (k + 1) % 4
					if value[k] > THRESHOLD:
						ring.append(_corner_vertex(out, ids, corner[k], value[k]))
					if (value[k] > THRESHOLD) != (value[j] > THRESHOLD):
						ring.append(_edge_vertex(out, ids, corner[k], corner[j], value[k], value[j]))
				if (mask == 5 or mask == 10) and (v0 + v1 + v2 + v3) * 0.25 <= THRESHOLD: # sela que não liga: dois cantos soltos
					var split := 2 if mask == 5 else 3 # 5: [e30, c0, e01] e [e12, c2, e23]; 10: [e01, c1, e12] e [e23, c3, e30]
					_fan(out.indices, [ring[5], ring[0], ring[1]] if mask == 5 else ring.slice(0, 3))
					_fan(out.indices, ring.slice(split, split + 3))
				else:
					_fan(out.indices, ring)
	out.erase("lo")
	out.erase("nx")
	out.erase("sub")
	return out


## #1505: a célula do miolo: dois triângulos; do lado de uma vizinha miúda, os pontos dela entram na borda (sem fresta), em leque do centro.
static func _whole(out: Dictionary, ids: PackedInt32Array, field: PackedFloat32Array, deep: PackedByteArray, cell: int, cw: int, nx: int, sub: int) -> void:
	var at := (cell / cw) * sub * nx + (cell % cw) * sub
	var corners := [at, at + sub, at + sub * nx + sub, at + sub * nx]
	var fine := [deep[cell - cw] == 0, deep[cell + 1] == 0, deep[cell + cw] == 0, deep[cell - 1] == 0]
	if not (fine[0] or fine[1] or fine[2] or fine[3]):
		_fan(out.indices, corners.map(func(i: int) -> int: return _corner_vertex(out, ids, i, field[i])))
		return
	var ring: Array = []
	var ways := [1, nx, -1, -nx]
	for side in 4:
		for k in sub if fine[side] else 1:
			ring.append(_corner_vertex(out, ids, corners[side] + ways[side] * k, field[corners[side] + ways[side] * k]))
	var middle: int = out.vertices.size()
	out.vertices.append(_world(out, at, Vector2(sub, sub) * 0.5))
	out.depth.append(1.0)
	for k in ring.size():
		out.indices.append_array(PackedInt32Array([middle, ring[k], ring[(k + 1) % ring.size()]]))


static func _fan(indices: PackedInt32Array, ring: Array) -> void:
	for k in range(1, ring.size() - 1):
		indices.append(ring[0]) # o anel é horário visto de cima (+Y): no Godot, a face da frente aponta para cima
		indices.append(ring[k])
		indices.append(ring[k + 1])


static func _corner_vertex(out: Dictionary, ids: PackedInt32Array, index: int, value: float) -> int:
	var key := index * 3
	if ids[key] < 0:
		ids[key] = out.vertices.size()
		out.vertices.append(_world(out, index, Vector2.ZERO))
		out.depth.append(clampf((value - THRESHOLD) / (1.0 - THRESHOLD), 0.0, 1.0))
	return ids[key]


static func _edge_vertex(out: Dictionary, ids: PackedInt32Array, a: int, b: int, va: float, vb: float) -> int:
	var low := mini(a, b)
	var along_x := absi(a - b) == 1
	var key := low * 3 + (1 if along_x else 2)
	if ids[key] < 0:
		var t := clampf((THRESHOLD - va) / (vb - va), 0.0, 1.0)
		if a > b:
			t = 1.0 - t # a posição é medida a partir do ponto menor
		ids[key] = out.vertices.size()
		out.vertices.append(_world(out, low, Vector2(t, 0.0) if along_x else Vector2(0.0, t)))
		out.depth.append(0.0)
	return ids[key]


static func _world(out: Dictionary, index: int, offset: Vector2) -> Vector3:
	var lo: Vector2i = out.lo
	var nx: int = out.nx
	var sub: int = out.sub
	return Vector3((lo.x + (index % nx + offset.x) / sub) * Grid.CELL, LEVEL, (lo.y + (index / nx + offset.y) / sub) * Grid.CELL)


## Quantos trechos separados a malha tem (triângulos ligados por vértice compartilhado); testável.
static func pieces(data: Dictionary) -> int:
	if data.is_empty():
		return 0
	var parent := PackedInt32Array()
	parent.resize(data.vertices.size())
	for i in parent.size():
		parent[i] = i
	var indices: PackedInt32Array = data.indices
	for t in range(0, indices.size(), 3):
		_join(parent, indices[t], indices[t + 1])
		_join(parent, indices[t], indices[t + 2])
	var roots := {}
	for i in indices:
		roots[_root(parent, i)] = true
	return roots.size()


static func _root(parent: PackedInt32Array, i: int) -> int:
	while parent[i] != i:
		parent[i] = parent[parent[i]]
		i = parent[i]
	return i


static func _join(parent: PackedInt32Array, a: int, b: int) -> void:
	parent[_root(parent, a)] = _root(parent, b)


## Desenha a água das células do motor (refeita só quando o terreno/rios mudam, junto com o chão). `parts`: o `split` já feito (o
## terreno usa o mesmo); vazio = calcula aqui. `bed` (Callable Vector3 -> altura do leito desenhado, #611): a cor de raso vai de onde a água
## encontra a margem até o fundo, pela profundidade de verdade; sem ele, pelo campo.
func rebuild(rivers: Dictionary, parts: Dictionary = {}, bed := Callable()) -> void:
	for old in [mesh_instance, spring_mesh, rim_mesh]:
		if old != null:
			old.free()
	mesh_instance = null
	spring_mesh = null
	rim_mesh = null
	if parts.is_empty():
		parts = split(rivers)
	_bodies = parts.bodies
	springs = parts.springs
	_mirror_cell = Vector2i.MAX
	_lake_known = false
	var data := build(parts.bodies)
	if not data.is_empty() and not data.indices.is_empty():
		if bed.is_valid():
			for i in data.depth.size():
				data.depth[i] = (LEVEL - float(bed.call(data.vertices[i]))) / (BED + LEVEL)
		if material == null:
			material = _water_material(COLORS)
		mesh_instance = _instance("Water", data, material, 0.0, parts.bodies)
	if springs.is_empty():
		return
	if spring_material == null:
		spring_material = _water_material(SPRING_COLORS)
		spring_material.set_shader_parameter("banks", 0.0)
	spring_mesh = _instance("Springs", build(springs, true, 1.0, SPRING_SUB), spring_material, SPRING_LEVEL - LEVEL)
	rim_mesh = _instance("SpringRims", build(springs, false, THRESHOLD / RIM_THRESHOLD, SPRING_SUB), _rim_material(), SPRING_LEVEL - LEVEL - 0.01)
	_apply_far()


## A margem: um material só na sessão, do mesmo tipo da cor lisa dos prédios (albedo + aspereza; o programa já vem do aquecimento #561).
static func _rim_material() -> StandardMaterial3D:
	return Shared.once("water_rim", func() -> StandardMaterial3D:
		var made := StandardMaterial3D.new()
		made.albedo_color = Palette.earthy(RIM_COLOR)
		made.roughness = 0.9
		return made)


func _water_material(colors: Dictionary) -> ShaderMaterial:
	var made := ShaderMaterial.new()
	made.shader = shader_of(Levels.of("water"))
	Detail.use(made)
	made.render_priority = PRIORITY
	made.set_shader_parameter("ice_amount", ice)
	for key: String in colors:
		made.set_shader_parameter(key, Palette.muted(colors[key]))
	return made


## #1320: o programa da água no nível das Opções: só a "Alta" lê a tela, a profundidade e o espelho.
## Um material só que leia a tela à vista já paga a cópia inteira dela (~0,4 ms de placa no rio): a "Média" pinta a margem pela distância da beira.
## Lago, rio e fonte usam o mesmo programa (#537); na fonte, `banks` em 0 tira a cor da margem.
static func shader_of(level: int) -> Shader:
	if level <= 0:
		return Shared.once("water_plain", func() -> Shader:
			var simple := Shader.new()
			simple.code = PLAIN
			return simple)
	var high := "#define TRUE_REFRACTION" if level >= HIGH else ""
	return Shared.once("water" + high, func() -> Shader:
		var code := SHADER.replace("DETAIL_CHUNK", Detail.chunk()).replace("WAVE_LAYER", "%d.0" % Detail.SNOW) \
			.replace("BED_LAYER", "%d.0" % Detail.GRAVEL).replace("CRACK_LAYER", "%d.0" % Detail.ROCK)
		code = code.replace("shader_type spatial;", "shader_type spatial;\n" + high)
		var made := Shader.new()
		made.code = code
		return made)


var _level_made := Levels.of("water") ## o nível em que os materiais nasceram


func _init() -> void:
	if Shared.on_main():
		Levels.watch(_on_level)


## O que nasceu em outro fio só passa a ouvir as Opções quando entra na cena.
func _ready() -> void:
	Levels.watch(_on_level)
	if Levels.of("water") != _level_made:
		_on_level("water")


func _on_level(key: String) -> void:
	if key != "water":
		return
	for made in [material, spring_material]:
		if made != null:
			made.shader = shader_of(Levels.of("water"))
			Detail.use(made)
	if mirror != null and Levels.of("water") < HIGH:
		mirror.free()
		mirror = null
		material.set_shader_parameter("mirror_on", 0.0)


## A caixa da maior água ligada, se passa de `Mirror.FEWEST` células; vazia sem ela.
static func lake_of(bodies: Dictionary) -> AABB:
	var best: Array[Vector2i] = []
	var seen := {}
	for start: Vector2i in bodies:
		if seen.has(start):
			continue
		var piece: Array[Vector2i] = [start]
		seen[start] = true
		var k := 0
		while k < piece.size():
			for step: Vector2i in [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]:
				var next := piece[k] + step
				if bodies.has(next) and not seen.has(next):
					seen[next] = true
					piece.append(next)
			k += 1
		if piece.size() > best.size():
			best = piece
	if best.size() < Mirror.FEWEST:
		return AABB()
	var box := AABB(Grid.flat(best[0]), Vector3.ZERO)
	for cell in best:
		box = box.expand(Grid.flat(cell))
	return box.grow(0.5)


## O espelho do quadro: nasce na primeira vez que a água "Alta" vê um lago e só desenha com ele diante da câmera.
func reflect(eye: Camera3D, environment: Environment) -> void:
	if Levels.of("water") >= HIGH and not _lake_known:
		lake = lake_of(_bodies)
		_lake_known = true
	if Levels.of("water") < HIGH or material == null or lake == AABB() or ice > 0.0 or eye == null or not eye.is_inside_tree():
		if mirror != null and mirror.active:
			mirror.run(false)
			material.set_shader_parameter("mirror_on", 0.0)
		return
	if mirror == null:
		mirror = Mirror.new()
		add_child(mirror)
		material.set_shader_parameter("mirror", mirror.get_texture())
	var level := LEVEL + (_lift_near(eye) if Grid.hilly() else 0.0)
	if level != mirror.level:
		mirror.level = level
		material.set_shader_parameter("mirror_level", level)
	var seen := _in_view(eye, AABB(Vector3(lake.position.x, mirror.level, lake.position.z), Vector3(lake.size.x, 0.1, lake.size.z)))
	if seen != mirror.active:
		mirror.run(seen)
		material.set_shader_parameter("mirror_on", float(seen))
		material.set_shader_parameter("mirror_level", mirror.level)
	if seen:
		if land != null:
			mirror.use_land(land)
		mirror.follow(eye, environment)


## #1320: a altura do leito na água mais perto do olho: o rio desce o vale, e o espelho vale para o trecho diante de quem olha.
func _lift_near(eye: Camera3D) -> float:
	var ahead := eye.global_position - eye.global_basis.z * 4.0
	var here := Grid.to_cell(ahead)
	if here == _mirror_cell:
		return _mirror_lift
	_mirror_cell = here
	for ring in MIRROR_LOOK:
		for x in range(-ring, ring + 1):
			for y: int in ([-ring, ring] if absi(x) < ring else range(-ring, ring + 1)):
				var cell := here + Vector2i(x, y)
				if _bodies.has(cell):
					var at := Grid.flat(cell)
					_mirror_lift = Grid.land_at(at.x, at.z)
					return _mirror_lift
	return _mirror_lift


static func _in_view(eye: Camera3D, box: AABB) -> bool:
	for plane in eye.get_frustum():
		var outside := true
		for k in 8:
			if not plane.is_point_over(box.get_endpoint(k)):
				outside = false
				break
		if outside:
			return false
	return true


## A altura da água no ponto: a do leito das células com água em volta, nunca acima da margem dali. Antes cada canto subia com o barranco e a
## beira do rio saía em dentes claros.
static func surface_lift(cells: Dictionary, at: Vector3) -> float:
	var bank := Grid.land_at(at.x, at.z)
	var here := Vector2(at.x, at.z) / Grid.CELL
	var base := Vector2i(here.floor())
	var sum := 0.0
	var weight := 0.0
	for dy in range(-1, 2):
		for dx in range(-1, 2):
			var cell := base + Vector2i(dx, dy)
			if cells.has(cell):
				var middle := Vector2(cell) + Vector2(0.5, 0.5)
				var w := maxf(1.0 - here.distance_squared_to(middle) / 2.25, 0.0)
				sum += w * w * Grid.land_at(middle.x * Grid.CELL, middle.y * Grid.CELL)
				weight += w * w
	return minf(bank, sum / weight) if weight > 0.0 else bank


func _instance(name_of: String, data: Dictionary, with_material: Material, lift: float, cells := {}) -> MeshInstance3D:
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	if Grid.hilly(): # #308: a água corre na altura do leito do motor
		var raised: PackedVector3Array = data.vertices
		for i in raised.size():
			raised[i].y += surface_lift(cells, raised[i])
		data.vertices = raised
	arrays[Mesh.ARRAY_VERTEX] = data.vertices
	var normals := PackedVector3Array()
	normals.resize(data.vertices.size())
	normals.fill(Vector3.UP)
	arrays[Mesh.ARRAY_NORMAL] = normals
	var uv := PackedVector2Array()
	uv.resize(data.vertices.size())
	for i in uv.size():
		uv[i] = Vector2(data.depth[i], 0.0)
	arrays[Mesh.ARRAY_TEX_UV] = uv
	arrays[Mesh.ARRAY_INDEX] = data.indices
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	var made := MeshInstance3D.new()
	made.name = name_of
	made.mesh = mesh
	made.material_override = with_material
	made.position.y = lift
	made.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	made.layers = Mirror.HIDDEN_LAYER
	add_child(made)
	return made


## #537: no mapa-múndi a fonte (1,5 m de água vista de dezenas de metros) vira ruído: some; lago e rio ficam.
func set_far(on: bool) -> void:
	far = on
	_apply_far()


func _apply_far() -> void:
	for node in [spring_mesh, rim_mesh]:
		if node != null:
			node.visible = not far


## Gelo quando o motor diz chão congelado (`weather.ground == "frozen"`); sem isso, água. Só um uniforme: a malha fica.
func apply_climate(climate: Dictionary) -> void:
	ice = 1.0 if String(Season.weather_of(climate).get("ground", "")) == "frozen" else 0.0
	for made in [material, spring_material]:
		if made != null:
			made.set_shader_parameter("ice_amount", ice)
