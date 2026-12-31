extends MeshInstance3D
## #540: o céu e o horizonte do mundo, num desenho só (um triângulo de tela cheia no fundo de tudo). Cada pixel que nenhum objeto cobre é
## um raio da câmera: se desce, acha o chão além da borda do mapa (a cor da borda que o motor mandou, com a mesma estação, o mesmo ruído e a
## mesma luz do terreno) e some na névoa com a distância; se sobe, vê serras ao longe, degradê do céu, sol ou lua, estrelas e nuvens. Vale na
## ortogonal e na perspectiva, em qualquer zoom, sem geometria distante, sem plano de corte e sem mapa de radiância: não sobra pixel de vazio.
## Só apresentação: o que está além da borda não existe no motor (nada para clicar) e as cores vêm do `day_cycle.gd` (hora, estação, tempo).

const Grid := preload("res://Scenes/grid.gd")
const Palette := preload("res://Scenes/render/palette.gd")
const Surface := preload("res://Scenes/render/terrain_surface.gd")

const Sea := preload("res://Scenes/render/sea_renderer.gd")
const SkyNoise := preload("res://Scenes/render/sky_noise.gd")

const SHADER := """
shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled, ambient_light_disabled;
uniform sampler2D edge_colors : filter_linear, repeat_disable; // a cor do chão por canto de célula (a mesma do terreno, sem conversão)
uniform sampler2D cloud_noise : filter_linear_mipmap, repeat_enable;
uniform vec4 map_rect = vec4(0.0, 0.0, 30.0, 30.0); // x, z, largura, fundo (unidades do mundo)
uniform vec3 average = vec3(0.4, 0.45, 0.3);
uniform vec3 tint_scale = vec3(1.0);
uniform vec3 tint_offset = vec3(0.0);
uniform vec3 water = vec3(0.2, 0.4, 0.55); // o rio que sai do mapa: segue serpenteando até se perder na névoa
uniform vec3 ground_light = vec3(1.0); // luz que o chão recebe (linear): sol de cima + ambiente
uniform float skirt = 10.0; // até aqui o chão é a malha do terreno (terrain_surface.gd SKIRT; #308: na serra, hill_mesh.gd APRON), que recebe sombra
uniform float haze_reach = 90.0; // unidades além da borda em que a névoa toma ~63% do chão
uniform vec4 horizon : source_color = vec4(0.66, 0.78, 0.85, 1.0);
uniform vec4 zenith : source_color = vec4(0.28, 0.5, 0.75, 1.0);
uniform vec4 glow : source_color = vec4(1.0, 0.7, 0.45, 1.0); // cor do céu perto do astro
uniform vec4 cloud_color : source_color = vec4(1.0);
uniform vec3 star_dir = vec3(0.0, 1.0, 0.0); // para onde está o astro da luz (sol de dia, lua à noite)
uniform float moon = 0.0;
uniform float stars = 0.0;
uniform float cover = 0.35; // 0 céu limpo, 1 encoberto
uniform vec2 drift = vec2(0.0);
uniform float flash = 0.0;
uniform float sea_level = 0.0; // #1427: no mundo com mar, o que está além da borda é ele, neste nível
varying vec2 ndc;
SEA_CHUNK
const bool AT_SEA = IS_SEA;

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float vnoise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x), u.y);
}
vec3 muted(vec3 c) {
	float v = max(c.r, max(c.g, c.b));
	float s = v > 0.0 ? (v - min(c.r, min(c.g, c.b))) / v : 0.0;
	return s > 0.55 ? vec3(v) - (vec3(v) - c) * (0.55 / s) : c;
}
vec3 land_at(vec2 p) {
	vec2 inside = clamp(p, map_rect.xy, map_rect.xy + map_rect.zw);
	float off = length(p - inside);
	vec2 size = vec2(textureSize(edge_colors, 0));
	if (off > skirt) { // o rio não segue em linha reta: a borda lida anda de lado com a distância
		vec2 out_way = (p - inside) / off;
		float bend = (textureLod(cloud_noise, vec2(off * 0.006, 0.37) + inside * 0.0007, 0.0).r - 0.5) * min(off - skirt, 40.0) * 0.8;
		inside = clamp(inside + vec2(-out_way.y, out_way.x) * bend, map_rect.xy, map_rect.xy + map_rect.zw);
	}
	vec4 edge = textureLod(edge_colors, ((inside - map_rect.xy) / map_rect.zw * (size - 1.0) + 0.5) / size, 0.0);
	float far = smoothstep(0.0, 16.0, off);
	vec3 base = mix(edge.rgb, average, far);
	float dry = mix(edge.a, 1.0, far);
	float n = textureLod(cloud_noise, p * 0.022, 0.0).r * 0.6 + textureLod(cloud_noise, p * 0.09 + 0.37, 0.0).r * 0.4; // a conta de `terrain_surface.WIDE_NOISE`
	base *= 1.0 + (n - 0.5) * 0.3 * dry;
	base = mix(base, base * vec3(1.08, 1.03, 0.80), smoothstep(0.55, 0.8, n) * 0.6 * dry);
	vec3 soil = mix(base, muted(base * tint_scale + tint_offset), dry);
	float woods = 0.0; // manchas de mata ao longe: pelo ruído pronto (uma leitura de textura no lugar de três ruídos calculados)
	if (off > skirt) {
		float forest = textureLod(cloud_noise, p * 0.0045 + 0.31, 0.0).r * 0.72 + textureLod(cloud_noise, p * 0.019 + 0.67, 0.0).r * 0.28;
		woods = smoothstep(0.46, 0.66, forest) * smoothstep(skirt, skirt + 18.0, off);
	}
	soil *= 1.0 - 0.38 * woods;
	return mix(soil, water, smoothstep(0.35, 0.75, 1.0 - edge.a)) * ground_light;
}
void vertex() {
	ndc = VERTEX.xy;
	POSITION = vec4(VERTEX.xy, CLIP_SPACE_FAR, 1.0); // o fundo de tudo: 0 no Forward+, -1 na Compatibilidade (OpenGL), onde 0 cobria a cidade
}
void fragment() {
	bool flat_view = PROJECTION_MATRIX[3][3] > 0.5; // ortogonal: raios paralelos saindo de cada ponto da tela
	vec2 slope = vec2(ndc.x / PROJECTION_MATRIX[0][0], ndc.y / PROJECTION_MATRIX[1][1]);
	vec3 origin = (INV_VIEW_MATRIX * vec4(flat_view ? vec3(slope, 0.0) : vec3(0.0), 1.0)).xyz;
	vec3 dir = normalize(mat3(INV_VIEW_MATRIX) * (flat_view ? vec3(0.0, 0.0, -1.0) : vec3(slope, -1.0)));
	vec3 col;
#ifdef HAS_SEA
	if (dir.y < -0.0004) {
		float run = (origin.y - sea_level) / -dir.y;
		vec2 p = origin.xz + dir.xz * run;
		vec2 beyond = max(max(map_rect.xy - p, p - map_rect.xy - map_rect.zw), vec2(0.0));
		float haze = 1.0 - exp(-max(length(beyond) - skirt, 0.0) / (haze_reach * 9.0)); // o horizonte do mar é limpo: a linha se vê
		col = mix(sea_shade(p, dir, 9.0, TIME, run), horizon.rgb, haze * 0.85);
#else
	if (dir.y < -0.0004) {
		vec2 p = origin.xz - dir.xz * (origin.y / dir.y);
		vec2 beyond = max(max(map_rect.xy - p, p - map_rect.xy - map_rect.zw), vec2(0.0));
		float haze = 1.0 - exp(-max(length(beyond) - skirt, 0.0) / haze_reach);
		col = haze > 0.995 ? horizon.rgb : mix(land_at(p), horizon.rgb, haze);
#endif
	} else {
		float up = dir.y;
		col = mix(horizon.rgb, zenith.rgb, pow(clamp(up, 0.0, 1.0), 0.55));
		float toward = max(dot(dir, star_dir), 0.0);
		vec2 around = normalize(dir.xz + vec2(1e-5));
		float clear_sky = 1.0 - smoothstep(0.55, 0.95, cover);
		col += glow.rgb * (pow(toward, 6.0) * 0.18 + pow(toward, 48.0) * 0.3) * mix(1.0, 0.25, moon) * clear_sky;
		if (stars > 0.01) {
			vec2 grid = vec2(atan(dir.z, dir.x) * 60.0, asin(up) * 90.0);
			vec2 id = floor(grid);
			float pick = hash(id);
			vec2 at = vec2(hash(id + 3.1), hash(id + 7.7)) * 0.6 + 0.2;
			float point = smoothstep(0.13, 0.0, length((fract(grid) - at) * vec2(max(cos(asin(up)), 0.2), 0.67)));
			col += vec3(0.85, 0.9, 1.0) * point * step(0.965, pick) * (0.3 + 0.7 * hash(id + 11.0)) * stars * clear_sky * smoothstep(0.02, 0.2, up);
		}
		float disc = mix(smoothstep(0.99935, 0.9997, toward), smoothstep(0.99955, 0.9997, toward) * (0.75 + 0.25 * vnoise(dir.xz * 160.0)), moon);
		col = mix(col, mix(vec3(5.0, 4.3, 3.1), vec3(1.15, 1.18, 1.25), moon), disc * clear_sky);
		vec2 sheet = dir.xz / (up + 0.12);
		float puff = textureLod(cloud_noise, sheet * 0.09 + drift, 0.0).r * 0.68 + textureLod(cloud_noise, sheet * 0.31 + drift * 1.7, 0.0).r * 0.32;
		float body = smoothstep(1.0 - cover, 1.0 - cover + 0.26, puff + 0.18 * cover);
		vec3 shade = mix(cloud_color.rgb * 0.72, cloud_color.rgb, smoothstep(0.35, 0.85, puff)) + glow.rgb * pow(toward, 10.0) * 0.25 * clear_sky;
		col = mix(col, shade, body * smoothstep(0.015, 0.16, up) * 0.92);
		float ridge = 0.022 + 0.05 * vnoise(around * 3.1 + 9.0) + 0.016 * vnoise(around * 13.0);
		float near_ridge = 0.008 + 0.028 * vnoise(around * 5.3 + 40.0) + 0.007 * vnoise(around * 31.0);
		if (!AT_SEA) { // serras ao longe: no mar aberto não há
		vec3 rock = average * ground_light * vec3(0.75, 0.85, 0.95);
		col = mix(col, mix(horizon.rgb, rock, 0.22), smoothstep(ridge + 0.0015, ridge - 0.0015, up));
		col = mix(col, mix(horizon.rgb, rock, 0.42), smoothstep(near_ridge + 0.0015, near_ridge - 0.0015, up) * smoothstep(-0.004, 0.006, up));
		}
		col += vec3(0.55, 0.6, 0.75) * flash * (0.4 + 0.6 * body); // o raio acende a nuvem; o chão clareia pela luz (`ground_light`)
	}
	ALBEDO = col + (hash(FRAGCOORD.xy) - 0.5) / 255.0; // quebra as faixas do degradê
}
"""

static var _shaders := {} ## com mar e sem: o mundo sem mar não paga a conta dele

var material: ShaderMaterial
var map_rect := Rect2(0, 0, 30, 30)
var _look := {} ## o último céu mandado à placa: parado, custo zero por quadro


func _init() -> void:
	name = "SkyBackdrop"
	material = ShaderMaterial.new()
	material.shader = _shader(false)
	material.set_shader_parameter("cloud_noise", noise_texture())
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = PackedVector3Array([Vector3(-1, -1, 0), Vector3(-1, 3, 0), Vector3(3, -1, 0)]) # cobre a tela inteira
	var triangle := ArrayMesh.new()
	triangle.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	mesh = triangle
	material_override = material
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	custom_aabb = AABB(Vector3(-5000, -5000, -5000), Vector3(10000, 10000, 10000)) # nunca sai da vista
	set_land(land_of(PackedColorArray(), 0, 0), Rect2(0, 0, 30, 30))


static func _shader(at_sea: bool) -> Shader:
	if not _shaders.has(at_sea):
		_shaders[at_sea] = Shader.new()
		_shaders[at_sea].code = SHADER.replace("SEA_CHUNK", "#define HAS_SEA\n" + Sea.CHUNK if at_sea else "").replace("IS_SEA", str(at_sea))
	return _shaders[at_sea]


## A borda do chão ({image, middle}) pela cor por canto de célula (`terrain_surface.build`), para o mapa seguir para fora sem emenda.
## Vazio = cor de capim. Só dados, qualquer fio: o terreno a monta na tarefa dele (`terrain_renderer._job`).
static func land_of(colors: PackedColorArray, nx: int, ny: int) -> Dictionary:
	var image: Image
	var middle := Palette.earthy(Palette.GRASS)
	if colors.is_empty() or colors.size() < nx * ny: # depois dos cantos podem vir outros vértices (o meio das células de água)
		image = Image.create(1, 1, false, Image.FORMAT_RGBA8)
		image.fill(middle)
	else:
		image = Image.create(nx, ny, false, Image.FORMAT_RGBA8)
		for i in Surface.edge_indices(nx, ny): # só a borda é vista de fora
			image.set_pixel(i % nx, i / nx, colors[i])
		middle = Surface.edge_average(colors, nx, ny)
	return {"image": image, "middle": middle}


func set_land(land: Dictionary, rect: Rect2) -> void:
	map_rect = rect
	var at_sea := not Grid.sea.is_empty()
	if material.shader != _shader(at_sea):
		material.shader = _shader(at_sea)
	if at_sea:
		material.set_shader_parameter("sea_level", Grid.sea_level)
	var middle: Color = land.middle
	material.set_shader_parameter("average", Vector3(middle.r, middle.g, middle.b))
	material.set_shader_parameter("edge_colors", ImageTexture.create_from_image(land.image))
	material.set_shader_parameter("skirt", float(land.get("skirt", Surface.SKIRT)))
	material.set_shader_parameter("map_rect", Vector4(rect.position.x, rect.position.y, maxf(rect.size.x, 0.01), maxf(rect.size.y, 0.01)))


## A estação e o chão do tempo, os mesmos dois uniformes do terreno.
func set_season(tint: Array, water: Vector3) -> void:
	material.set_shader_parameter("water", water)
	material.set_shader_parameter("tint_scale", tint[0])
	material.set_shader_parameter("tint_offset", tint[1])


## O céu de agora (`day_cycle.sky_look`): só vai à placa o que mudou desde o último.
func apply(look: Dictionary) -> void:
	for name_of in look:
		var value: Variant = look[name_of]
		if _look.get(name_of) != value:
			_look[name_of] = value
			material.set_shader_parameter(name_of, value)
			if name_of in Sea.LOOK:
				Sea.shared().set_shader_parameter(name_of, value)


func set_drift(offset: Vector2) -> void:
	material.set_shader_parameter("drift", offset)


## O ruído das nuvens: 128×128, repete sem emenda, sempre o mesmo (`sky_noise.gd`).
static func noise_texture() -> ImageTexture:
	return SkyNoise.texture()
