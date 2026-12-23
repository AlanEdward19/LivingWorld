extends MeshInstance3D
## #912: o céu rachado de uma incursão, por cima do céu de sempre (`sky_backdrop.gd`) e só nos pixels que nenhum objeto cobre: cacos que se
## abrem a partir do ponto de encontro, a luz nas bordas e, atrás deles, o outro mundo (planeta, mares, cidades acesas à noite) sobre o vazio.
## Tudo é conta por pixel sobre a direção do olhar: sem malha distante, sem textura nova. Na vista de cima (ortogonal) não há céu: custo zero.

const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")

const PLANET_R := 600.0 ## unidades; só a razão com a distância importa ao céu, e a cidade suspensa (`rift_city.gd`) usa a mesma escala

## A mesma quebra para o céu e para a cidade suspensa: x = aberto (0..1), y = luz da borda, z = o acaso do caco.
const TORN := """
uniform vec3 toward = vec3(0.0, 1.0, 0.0); // para onde está o outro mundo, e os dois eixos em volta dele
uniform vec3 side = vec3(1.0, 0.0, 0.0);
uniform vec3 over = vec3(0.0, 0.0, 1.0);
uniform float reach = 0.0; // até onde o céu já quebrou
uniform float shard_seed = 0.0;
uniform bool rich = true;
vec2 shard_hash(vec2 p) {
	p += shard_seed;
	return fract(sin(vec2(dot(p, vec2(127.1, 311.7)), dot(p, vec2(269.5, 183.3)))) * 43758.5453);
}
vec4 torn(vec3 dir) {
	vec2 q = vec2(dot(dir, side), dot(dir, over)) / (1.0 + max(dot(dir, toward), -0.95));
	vec2 p = q * 10.0 / (0.8 + length(q)); // cacos miúdos no centro, lâminas longe dele
	vec2 cell = floor(p);
	vec2 best = vec2(8.0);
	vec2 second = vec2(8.0);
	vec2 id = cell;
	for (int y = -1; y <= 1; y++) {
		for (int x = -1; x <= 1; x++) {
			vec2 c = cell + vec2(float(x), float(y));
			vec2 r = c + shard_hash(c) - p;
			if (dot(r, r) < dot(best, best)) {
				second = best;
				best = r;
				id = c;
			} else if (dot(r, r) < dot(second, second)) {
				second = r;
			}
		}
	}
	float edge = dot(0.5 * (best + second), normalize(second - best));
	float luck = shard_hash(id + 5.3).x;
	float far = length(p + best);
	float when = 0.8 * far / max(10.0 - far, 0.05) * 1.35 + luck * 0.95; // o caco cai quando a quebra chega a ele
	float age = reach - when;
	float live = smoothstep(-0.42, -0.08, age) * step(0.001, reach);
	float gap = live * 0.012 + clamp(age, 0.0, 1.0) * 1.1;
	float open = live * smoothstep(gap + 0.012, gap - 0.004, edge);
	float rim = live * exp(-abs(edge - gap) * 26.0) * (1.0 - smoothstep(0.35, 0.8, age));
	rim += live * exp(-edge * 60.0) * 0.6 * smoothstep(0.35, 0.8, age); // o caco já caiu: fica o fio de luz onde ele estava
	return vec4(open, rim, luck, age);
}
"""

const SHADER := """
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, shadows_disabled, fog_disabled, ambient_light_disabled, depth_draw_never;
uniform sampler2D cloud_noise : filter_linear_mipmap, repeat_enable;
uniform float planet_d = 4000.0; // distância do centro do outro mundo
uniform vec4 rift : source_color = vec4(0.6, 0.35, 1.0, 1.0); // a luz que sai da rachadura
uniform vec4 other_sky : source_color = vec4(0.4, 0.7, 0.9, 1.0); // o céu de lá, que tinge a borda dos cacos
uniform vec4 horizon : source_color = vec4(0.66, 0.78, 0.85, 1.0); // a névoa e as nuvens de cá
uniform float cover_here = 0.38;
uniform vec2 drift = vec2(0.0);
uniform vec4 other_land : source_color = vec4(0.4, 0.45, 0.3, 1.0);
uniform vec4 other_sea : source_color = vec4(0.1, 0.25, 0.4, 1.0);
uniform vec3 ground_light = vec3(1.0);
uniform vec3 star_dir = vec3(0.0, 1.0, 0.0);
uniform float dark = 0.0; // 1 de noite: as cidades de lá acendem
uniform float clock = 0.0;
uniform float pulse = 0.0; // o clarão do tremor
uniform float burst = 0.0; // o fim em pedaços: 0 inteiro, 1 nada
uniform float veil = 0.0; // o fim em fusão: o clarão que cobre tudo
varying vec2 ndc;
const float R = 600.0;
""" + TORN + """
float field(vec2 p) { return textureLod(cloud_noise, p, 0.0).r; }
vec3 abyss(vec3 dir) {
	vec2 q = vec2(dot(dir, side), dot(dir, over));
	float mist = field(q * 0.45 + clock * 0.0015) * 0.6 + field(q * 1.3 - clock * 0.002) * 0.4;
	vec3 col = rift.rgb * (0.02 + 0.35 * smoothstep(0.48, 0.85, mist));
	vec2 g = q * 95.0;
	vec2 h = shard_hash(floor(g));
	col += vec3(0.9, 0.95, 1.0) * step(0.955, h.x) * smoothstep(0.16, 0.0, length(fract(g) - 0.3 - 0.4 * h.yx)) * (0.6 + 2.0 * h.y);
	return col;
}
vec3 other_world(vec3 dir) {
	float along = planet_d * dot(toward, dir);
	float miss2 = planet_d * planet_d - along * along;
	float disc = R * R - miss2;
	if (along < 0.0 || disc < 0.0) {
		float halo = along < 0.0 ? 0.0 : exp(-(sqrt(miss2) - R) / (R * 0.045));
		return abyss(dir) + mix(rift.rgb, vec3(0.7, 0.85, 1.0), 0.45) * halo * (0.25 + 0.9 * dot(ground_light, vec3(0.33)));
	}
	vec3 n = (dir * (along - sqrt(disc)) - toward * planet_d) / R;
	float facing = clamp(-dot(n, dir), 0.0, 1.0);
	vec2 uv = vec2(dot(n, side), dot(n, over)) * 4.0;
	float mid = field(uv * 0.43 + 0.3);
	float fine = field(uv * 5.3 + 0.13);
	float h = field(uv * 0.11) * 0.55 + mid * 0.31 + field(uv * 1.7) * 0.1 + fine * 0.04;
	float land = smoothstep(0.475, 0.49, h);
	vec2 sunward = normalize(vec2(dot(star_dir, side), dot(star_dir, over)) + vec2(1e-4));
	float slope = (mid - field(uv * 0.43 + 0.3 + sunward * 0.012)) * 7.0;
	if (rich) {
		slope += (fine - field(uv * 5.3 + 0.13 + sunward * 0.02)) * 2.2;
	}
	float relief = clamp(1.0 + slope, 0.45, 1.6);
	vec3 soil = mix(other_land.rgb, other_land.rgb * vec3(1.25, 0.95, 0.7), smoothstep(0.52, 0.6, h));
	soil = mix(soil, vec3(0.72, 0.75, 0.8), smoothstep(0.64, 0.7, h));
	vec3 col = mix(other_sea.rgb * (0.7 + 0.6 * smoothstep(0.38, 0.47, h)), soil * relief, land);
	float town = 0.0;
	vec3 lamps = vec3(0.0);
	if (rich) {
		town = smoothstep(0.55, 0.63, field(uv * 0.31 + 0.7)) * land;
		// bairros de forma, ângulo e quarteirão próprios; a avenida é a divisa entre eles
		vec2 bent = uv * 4.6 + vec2(field(uv * 0.9), field(uv * 0.9 + 0.5)) * 1.6;
		vec2 ward = shard_hash(floor(bent));
		vec2 rim = 0.5 - abs(fract(bent) - 0.5);
		float avenue = smoothstep(0.045, 0.008, min(rim.x, rim.y));
		float turned = ward.x * 1.57;
		vec2 g = mat2(vec2(cos(turned), sin(turned)), vec2(-sin(turned), cos(turned))) * uv * mix(24.0, 52.0, ward.y);
		vec2 lot = shard_hash(floor(g) + ward * 31.0);
		float built = town * step(lot.y, town * 1.25); // na borda os quarteirões rareiam
		float roof = 0.24 + 0.16 * lot.x + 0.1 * fine;
		col = mix(col, vec3(roof, roof * 0.98, roof * 0.96), built * 0.7);
		float glint = step(0.93, lot.x) * built * smoothstep(0.55, 0.95, facing); // um telhado ou outro devolve o sol
		col += vec3(0.5) * glint * (1.0 - dark);
		vec2 lit = shard_hash(floor(g * 5.0));
		float crowd = smoothstep(0.35, 0.75, field(uv * 2.3 + 0.4)); // bairros cheios e vazios
		lamps = vec3(1.0, 0.56, 0.2) * (avenue * 1.5 * town + step(1.0 - 0.3 * crowd, lit.x) * (0.5 + 1.3 * lit.y) * built);
		lamps *= (0.3 + 0.9 * crowd) * smoothstep(0.12, 0.5, facing);
	}
	float cloud = smoothstep(0.52, 0.76, field(uv * 0.19 + vec2(clock * 0.0009, 0.0)) * 0.65 + field(uv * 0.6 - vec2(clock * 0.0014, 0.0)) * 0.35);
	col = mix(col, vec3(0.86), cloud * 0.75);
	float wrap = clamp(dot(n, star_dir) * 0.35 + 0.75, 0.3, 1.0);
	col *= ground_light * wrap + rift.rgb * 0.05;
	col += lamps * dark * (1.0 - cloud * 0.7);
	vec3 air = mix(rift.rgb, vec3(0.55, 0.72, 0.95), 0.5) * (0.12 + 0.55 * dot(ground_light, vec3(0.33)));
	return mix(col, air, 0.12 + 0.8 * pow(1.0 - facing, 2.6));
}
void vertex() {
	ndc = VERTEX.xy;
	POSITION = vec4(VERTEX.xy, CLIP_SPACE_FAR, 1.0); // no fundo, à frente só do céu
}
void fragment() {
	if (PROJECTION_MATRIX[3][3] > 0.5) {
		discard; // vista de cima: não há céu
	}
	vec3 dir = normalize(mat3(INV_VIEW_MATRIX) * vec3(ndc.x / PROJECTION_MATRIX[0][0], ndc.y / PROJECTION_MATRIX[1][1], -1.0));
	if (dir.y < 0.004) {
		discard;
	}
	vec4 k = torn(dir);
	vec2 q = vec2(dot(dir, side), dot(dir, over)) / (1.0 + max(dot(dir, toward), -0.95));
	float r = length(q);
	float turn = atan(q.y, q.x) / TAU;
	float bend = field(vec2(r * 0.35, shard_seed * 0.013)) - 0.5;
	float bolt = abs(fract(turn * 9.0 + bend * 1.1 + 0.1 * sin(turn * TAU * 2.0 + shard_seed)) - 0.5) * r; // nove rachaduras longas, do centro para fora
	bolt = smoothstep(0.012, 0.0015, bolt) * smoothstep(0.02, 0.09, r) * (1.0 - smoothstep(reach * 0.75 + 0.02, reach * 0.75 + 0.3, r)) * step(0.001, reach);
	bolt *= 0.35 + 0.65 * step(0.45, field(q * 0.5 + 0.2));
	float hair = 0.0; // trincas finas nos cacos que ainda seguram
	if (rich && k.w > -0.4 && k.w < 0.25) {
		float vein = abs(field(q * 0.9 + k.z) - 0.5);
		hair = smoothstep(0.012, 0.0, vein) * smoothstep(-0.4, -0.05, k.w) * (1.0 - k.x);
	}
	float gone = smoothstep(k.z * 0.6, k.z * 0.6 + 0.4, burst);
	float edge_light = max(k.y, bolt * 0.9 * (1.0 - 0.65 * k.x)) + hair * 0.35 + (burst > 0.0 ? sin(gone * 3.14159) * 0.8 : 0.0);
	float shard = smoothstep(-0.3, 0.0, k.w) * (1.0 - k.x) * (0.05 + 0.2 * k.z); // o caco solto reflete um pouco da luz de lá
	float cover = max(max(k.x, shard), clamp(edge_light, 0.0, 1.0)) * (1.0 - gone);
	cover = max(cover, veil) * smoothstep(0.004, 0.2, dir.y); // a névoa de cá cobre a parte de baixo: o outro mundo está atrás dela
	if (cover < 0.004) {
		discard;
	}
	vec3 col = k.x > 0.004 ? other_world(dir) : rift.rgb * 0.5;
	col = mix(rift.rgb * 0.5, col, k.x);
	if (k.x > 0.004) { // as nuvens daqui passam na frente dele
		vec2 sheet = dir.xz / (dir.y + 0.12);
		float puff = field(sheet * 0.09 + drift) * 0.68 + field(sheet * 0.31 + drift * 1.7) * 0.32;
		float here = smoothstep(0.92 - cover_here, 1.2 - cover_here, puff + 0.18 * cover_here) * smoothstep(0.05, 0.25, dir.y);
		col = mix(col, horizon.rgb * 0.75 + ground_light * 0.25, here * 0.8 * k.x);
	}
	float near_touch = smoothstep(0.55, 0.05, dir.y) * smoothstep(0.75, 0.1, r); // junto da linha em que os mundos se tocam, a borda queima
	vec3 hot = mix(mix(rift.rgb, other_sky.rgb, clamp(0.25 + r * 1.1 + (k.z - 0.5) * 0.5, 0.0, 1.0)), vec3(1.0, 0.42, 0.12), near_touch * 0.85);
	col += (hot * 2.7 + 0.45) * edge_light * (1.0 + pulse * 1.6);
	col += rift.rgb * pulse * 0.25;
	ALBEDO = mix(col, vec3(1.5) + rift.rgb * 0.6, veil);
	ALPHA = cover;
}
"""

static var _shader: Shader ## compilado uma vez por execução, na primeira incursão


func _init() -> void:
	name = "RiftSky"
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER
	var material := ShaderMaterial.new()
	material.shader = _shader
	material.render_priority = -100 # antes de chuva, fumaça e vidro
	material.set_shader_parameter("cloud_noise", Backdrop.noise_texture())
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = PackedVector3Array([Vector3(-1, -1, 0), Vector3(-1, 3, 0), Vector3(3, -1, 0)])
	var triangle := ArrayMesh.new()
	triangle.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	mesh = triangle
	material_override = material
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	custom_aabb = AABB(Vector3(-5000, -5000, -5000), Vector3(10000, 10000, 10000))
