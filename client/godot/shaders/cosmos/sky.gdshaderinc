// #689: o céu de fundo: a faixa da galáxia assada uma vez (`sky_tex`, equiretangular) e estrelas nítidas por célula.
uniform sampler2D sky_tex : source_color, repeat_enable, filter_linear;

// Estrelas em células das faces de um cubo: cada uma cabe inteira na sua, então nenhuma sai cortada em traço. `w` = rad por pixel ali.
vec3 sky_stars(vec3 d, float density, float w) {
	vec3 sum = vec3(0.0);
	for (int l = 0; l < 2; l++) {
		float n = l == 0 ? 58.0 : 132.0;
		vec2 in_cell;
		vec3 cell = cube_cell(d, n, in_cell);
		vec3 h = hash33(cell + float(l) * 17.0 + 3.0);
		vec3 h2 = hash33(cell.zxy + 5.0 + float(l) * 9.0);
		if (h2.y > density * (l == 0 ? 0.30 : 0.34))
			continue;
		float mag = pow(h2.x, 34.0) * 2.6 + pow(h2.x, 5.0) * 0.16; // muitas fracas, poucas fortes
		float off = length(d - cube_dir(cell, n, 0.25 + 0.5 * h.xy));
		float size = w * (0.66 + 0.55 * sqrt(mag)); // redonda, de um a três pixels, conforme o brilho
		size = min(size, 0.36 / n);
		float t = h2.z; // da anã laranja à azul
		vec3 tint = t < 0.5 ? mix(vec3(1.0, 0.62, 0.36), vec3(1.0, 0.95, 0.88), t * 2.0) : mix(vec3(1.0, 0.95, 0.88), vec3(0.58, 0.74, 1.0), t * 2.0 - 1.0);
		sum += tint * mag * exp(-off * off / (size * size));
	}
	return sum;
}

vec3 sky_color(vec3 d, float lod) {
	vec2 uv = vec2(atan(-d.z, d.x) / 6.2831853 + 0.5, 0.5 - asin(clamp(d.y, -1.0, 1.0)) / 3.1415927);
	vec3 c = textureLod(sky_tex, uv, lod).rgb;
	return c * c * 1.0;
}
