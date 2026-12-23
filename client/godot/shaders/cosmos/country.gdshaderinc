// #689: a terra em volta do mapa, em metros a partir do meio dele. De perto é o chão do jogo (mesma cor, mesmo ruído, mesma estação, árvores do
// mesmo tamanho); subindo aparecem colinas, rios, matas, lavoura em faixas e estradas. Os números vêm de `cosmos_land.gd`.
uniform sampler2D edge_colors : filter_linear, repeat_disable; // a cor do chão na borda do mapa (a do horizonte do jogo, #540)
uniform vec3 average = vec3(0.4, 0.45, 0.3);
uniform vec3 tint_scale = vec3(1.0);
uniform vec3 tint_offset = vec3(0.0);
uniform float cell_m = 2.0;
uniform vec2 tree_tall = vec2(6.0, 24.0); // baixa e alta (m)
uniform float tree_wide = 0.28; // raio da copa pela altura
uniform float tree_trunk = 0.45; // fração sem galho
uniform vec4 river_out[2]; // onde o rio do mapa sai (m) e para onde
uniform int river_count = 0;
uniform float river_half = 0.0;
uniform vec3 river_color = vec3(0.16, 0.30, 0.42);
uniform float farm_m = 800.0; // raio da terra trabalhada
uniform float fringe_m = 0.0; // a faixa além da borda em que as árvores são as 3D do jogo (0 = não há)

float g_hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

float g_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(mix(g_hash(i), g_hash(i + vec2(1.0, 0.0)), u.x), mix(g_hash(i + vec2(0.0, 1.0)), g_hash(i + vec2(1.0, 1.0)), u.x), u.y);
}

// O chão do terreno do jogo (`terrain_surface.gd`, `sky_backdrop.gd`) neste ponto; `foot_m` apaga o ruído que já não cabe num pixel.
vec3 game_ground(vec2 g, vec2 half_map, float foot_m) {
	vec2 units = (g + half_map) / cell_m;
	vec2 size = vec2(textureSize(edge_colors, 0));
	vec2 inside = clamp((g + half_map) / (half_map * 2.0), vec2(0.0), vec2(1.0));
	vec4 edge = textureLod(edge_colors, (inside * (size - 1.0) + 0.5) / size, 0.0);
	float off = length(max(abs(g) - half_map, vec2(0.0))) / cell_m;
	float far = smoothstep(0.0, 16.0, off);
	vec3 base = mix(edge.rgb, average, max(far, 1.0 - edge.a));
	float fine = smoothstep(9.0, 3.0, foot_m / cell_m);
	float n = 0.5;
	if (fine > 0.0)
		n = mix(0.5, g_noise(units * 0.09) * 0.6 + g_noise(units * 0.37 + 17.0) * 0.4, fine);
	base *= 1.0 + (n - 0.5) * 0.3;
	base = mix(base, base * vec3(1.08, 1.03, 0.80), smoothstep(0.55, 0.8, n) * 0.6);
	vec3 c = base * tint_scale + tint_offset;
	float v = max(c.r, max(c.g, c.b));
	float s = v > 0.0 ? (v - min(c.r, min(c.g, c.b))) / v : 0.0;
	return s > 0.55 ? vec3(v) - (vec3(v) - c) * (0.55 / s) : c;
}

// Quanto o leito se afasta para o lado a `s` metros da borda: a MESMA conta de `course` em `cosmos_land.gd`.
float course(float s, float seed) {
	return (1.0 - exp(-s / 60.0)) * (8.0 * sin(s / 34.0 + seed) + 32.0 * sin(s / 150.0 + seed * 2.3)) + (1.0 - exp(-s / 700.0)) * 210.0 * sin(s / 900.0 + seed * 1.7);
}

// Metros até a margem do rio que sai do mapa (negativo = dentro da água).
float to_mouths(vec2 g) {
	float best = 1e6;
	for (int i = 0; i < river_count; i++) {
		vec4 m = river_out[i];
		vec2 d = g - m.xy;
		float s = dot(d, m.zw);
		if (s < 0.0 || s > 9000.0)
			continue;
		float seed = mod(m.x * 0.013 + m.y * 0.029, 6.2831853);
		float wide = river_half * (1.0 + min(s / 500.0, 2.0)) * smoothstep(9000.0, 6500.0, s);
		best = min(best, abs(dot(d, vec2(-m.w, m.z)) - course(s, seed)) - wide);
	}
	return best;
}

// E até a dos rios da região: a linha onde um ruído largo troca de sinal, longe do mapa para não brigar com o dele.
float to_region_river(vec2 g, float apart_m) {
	float open = smoothstep(500.0, 1300.0, apart_m);
	if (open <= 0.0)
		return 1e6;
	vec4 r = noise4(vec3(g / 4300.0 + noise1(vec3(g / 800.0, 3.0)) * 0.10, 6.0));
	float line = abs(r.x) / max(length(r.yz), 0.35) * 4300.0;
	return line - 15.0 * open * smoothstep(-0.5, 0.0, noise1(vec3(g / 9000.0, 2.0)));
}

// A estrada que sai do mapa: metros até o meio da mais perto das três.
float to_road(vec2 g, vec2 half_map) {
	float best = 1e6;
	float turn = river_count > 0 ? atan(river_out[0].w, river_out[0].z) + 0.9 : 0.4; // nunca por cima do rio
	for (int i = 0; i < 3; i++) {
		float a = turn + float(i) * 2.1;
		vec2 way = vec2(cos(a), sin(a));
		float s = dot(g, way) - half_map.x;
		if (s > 0.0 && s < 6000.0)
			best = min(best, abs(dot(g, vec2(-way.y, way.x)) - course(s, a * 3.0) * 0.7));
	}
	return best;
}

// Faixas de lavoura como as da aldeia: quarteirões, cada um lavrado num sentido, em tiras. rgb = cor (vezes a do chão), a = quanto há.
vec4 fields(vec2 g, float apart_m, float foot_m) {
	vec2 w = g + vec2(noise1(vec3(g / 420.0, 1.0)), noise1(vec3(g / 420.0, 4.0))) * 46.0;
	w = mat2(vec2(0.94, 0.34), vec2(-0.34, 0.94)) * w;
	vec2 block = floor(w / vec2(230.0, 170.0));
	vec3 dice = hash33(vec3(block, 7.0) + 60.0);
	if (apart_m / farm_m + dice.x * 0.75 > 1.35)
		return vec4(0.0);
	vec2 in_block = w - block * vec2(230.0, 170.0);
	bool across = dice.y > 0.5;
	float strip_at = (across ? in_block.x / 230.0 : in_block.y / 170.0) * (across ? 9.0 : 7.0);
	float strip = floor(strip_at);
	float crop = hash33(vec3(block * 3.0 + strip, 11.0)).x;
	vec3 color = crop < 0.30 ? vec3(1.42, 1.22, 0.62) : (crop < 0.55 ? vec3(0.80, 1.04, 0.62) : (crop < 0.78 ? vec3(0.98, 0.78, 0.58) : vec3(1.10, 1.06, 0.82)));
	float seen = smoothstep(60.0, 14.0, foot_m); // de longe as tiras viram a cor média do quarteirão
	color = mix(vec3(1.10, 1.03, 0.68) * (0.90 + 0.22 * dice.z), color, seen);
	vec2 rim = min(in_block, vec2(230.0, 170.0) - in_block);
	float hedge = smoothstep(5.0 + foot_m, 2.0, min(rim.x, rim.y)) * smoothstep(9.0, 3.0, foot_m);
	float balk = smoothstep(0.10, 0.02, min(fract(strip_at), 1.0 - fract(strip_at))) * smoothstep(5.0, 1.5, foot_m);
	return vec4(color * (1.0 - 0.45 * hedge) * (1.0 - 0.18 * balk), 1.0);
}

// Quanto há de mata neste ponto (acima de ~0,16 é mata fechada) = a parte larga, que muda em centenas de metros, mais a miúda.
// Larga: x = valor, yz = quanto muda por metro. `woods` = a mata da grade do servidor.
vec3 wild_wide(vec2 g, float woods, vec4 hill, vec4 knoll, float foot_m) {
	float high = smoothstep(18.0, 60.0, foot_m); // de alto as manchas pequenas se juntam nas serras
	vec4 stand = noise4(vec3(g / 1300.0, 8.0));
	vec3 sum = vec3(stand.x, stand.yz / 1300.0) * 0.62 + vec3(knoll.x, knoll.yz / 520.0) * 0.40 + vec3(hill.x, hill.yz / 1700.0) * 0.35;
	return sum * (1.0 - 0.65 * high) + vec3((woods - 0.4) * mix(0.35, 0.95, high) - 0.10, 0.0, 0.0);
}

float wildness(vec2 g, float wide, float apart_m, float half_m, float water, float foot_m) {
	float fine = noise1(vec3(g / 170.0, 1.0)) * 0.45 * smoothstep(60.0, 20.0, foot_m) + noise1(vec3(g / 47.0, 5.0)) * 0.30 * smoothstep(16.0, 6.0, foot_m);
	return wide + fine + 0.85 * exp(-apart_m / max(half_m, 170.0)) + 0.30 * exp(-max(water, 0.0) / 45.0);
}

// Quanto da lavoura vale aqui: nem junto do mapa, nem na mata, nem na margem.
float tilled(vec2 g, float apart_m, float half_m, float water, float wild) {
	return smoothstep(0.7, 1.3, apart_m / max(fringe_m, half_m) + noise1(vec3(g / 90.0, 2.5)) * 0.6) * (1.0 - smoothstep(0.35, 0.75, wild)) * smoothstep(6.0, 22.0, water);
}

// A mata e as árvores soltas: 0 = nenhuma, 0,95 = copa com copa.
float tree_cover(float wild, float farm, float water, float road, float foot_m) {
	float mass = smoothstep(-0.06 - foot_m * 0.002, 0.16 + foot_m * 0.002, wild) * (1.0 - farm); // a mata tem beira, não é uma névoa verde
	return (0.05 * (1.0 - farm * 0.6) + 0.90 * mass) * smoothstep(4.0, 8.0, road) * smoothstep(1.0, 4.0, water);
}

// As árvores daqui só começam onde as 3D do jogo rareiam.
float beyond_fringe(vec2 g, float apart_m) {
	if (fringe_m <= 0.0)
		return smoothstep(0.0, 8.0, apart_m);
	return apart_m > fringe_m * 1.4 ? 1.0 : smoothstep(0.25, 1.0, apart_m / fringe_m + noise1(vec3(g / 60.0, 5.0)) * 0.25);
}

// A mesma conta no pé de uma árvore a poucos metros do pixel: ela existe inteira ou não existe (decidido por pixel, sobravam pedaços soltos na
// beira da mata). O que muda devagar vem do pixel: `wide` (valor e inclinação), `block` (há quarteirão lavrado)
// e, a mais de 60 m deles, `water` e `road`.
float cover_at(vec2 g, vec2 shift, vec2 half_map, vec3 wide, float block, float water, float road) {
	float apart_m = length(max(abs(g) - half_map, vec2(0.0)));
	if (water < 60.0 && apart_m < 9000.0)
		water = min(to_mouths(g), apart_m > 500.0 ? water : 1e6);
	if (road < 60.0)
		road = to_road(g, half_map);
	float wild = wildness(g, wide.x + dot(wide.yz, shift), apart_m, half_map.x, water, 1.0);
	return tree_cover(wild, block > 0.0 ? tilled(g, apart_m, half_map.x, water, wild) : 0.0, water, road, 1.0) * beyond_fringe(g, apart_m);
}

// Árvores uma a uma, enquanto se distinguem. `away` = para onde a câmera olha no chão, `lift` = metros de chão que um metro de altura tapa.
// `most` = a maior mata possível por perto: acima disso nem se faz a conta.
// xyz = cor (vezes a da copa; tronco escuro), w = quanto cobre. Da árvore mais perto da câmera para a mais longe, para na primeira que tapa.
vec4 forest_at(vec2 g, vec2 away, float lift, vec2 half_map, vec3 wide, float block, float water, float road, float most, vec2 sun_way, float foot_m) {
	const float CELL = 8.0;
	const int ROWS = 6;
	vec2 side = vec2(-away.y, away.x);
	float far = tree_tall.y * lift;
	float nearest = 1e9;
	vec4 best = vec4(0.0);
	for (int row = ROWS - 1; row >= 0; row--) {
		if (float(row) * CELL > far + CELL)
			continue;
		vec2 mid = floor((g - away * float(row) * CELL) / CELL - 0.5);
		for (int k = 0; k < 4; k++) {
			vec2 cell = mid + vec2(float(k & 1), float(k >> 1));
			vec3 dice = hash33(vec3(cell, 3.0) + 200.0);
			if (dice.z > most)
				continue;
			vec2 foot_at = (cell + 0.15 + dice.xy * 0.7) * CELL;
			float rank = dot(foot_at, away);
			if (rank >= nearest)
				continue;
			float tall = mix(tree_tall.x, tree_tall.y, sqrt(fract(dice.x * 7.0 + dice.y * 3.0)));
			vec2 d = g - foot_at;
			float along = dot(d, away) / (tall * lift); // 0 = pé, 1 = ponta
			if (along < -0.02 || along > 1.02)
				continue;
			float across = dot(d, side);
			bool bole = along < tree_trunk * 0.92;
			float half_wide = bole ? tall * 0.018 : tall * tree_wide * (1.0 - along) / (1.0 - tree_trunk * 0.92);
			float hit = smoothstep(half_wide + foot_m * 0.5, half_wide - foot_m * 0.5, abs(across));
			if (hit > 0.3 && dice.z <= cover_at(foot_at, foot_at - g, half_map, wide, block, water, road)) {
				nearest = rank;
				float turn = clamp(across / max(half_wide, 0.1), -1.0, 1.0);
				vec2 out_way = side * turn - away * sqrt(max(1.0 - turn * turn, 0.0));
				vec3 tone = bole ? vec3(0.16, 0.13, 0.13) : vec3(0.40 + 0.42 * max(dot(out_way, sun_way), 0.0) + 0.14 * dice.x);
				best = vec4(tone * mix(vec3(1.0), vec3(1.12, 1.0, 0.8), dice.y * 0.5), hit);
			}
		}
		if (best.w > 0.9)
			break;
	}
	return best;
}
