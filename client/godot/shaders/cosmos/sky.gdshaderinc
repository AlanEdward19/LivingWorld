// #689: o céu de fundo: a faixa da galáxia assada uma vez (`sky_tex`, equiretangular) e estrelas nítidas por célula.
uniform sampler2D sky_tex : source_color, repeat_enable, filter_linear;

vec3 sky_stars(vec3 d, float density) {
	vec3 sum = vec3(0.0);
	for (int l = 0; l < 2; l++) {
		float f = l == 0 ? 34.0 : 78.0;
		vec3 p = d * f;
		vec3 cell = floor(p);
		vec3 h = hash33(cell + float(l) * 17.0);
		vec3 at = cell + 0.2 + 0.6 * h;
		float off = length(cross(normalize(at), d)) * f;
		vec3 h2 = hash33(cell.zxy + 5.0 + float(l) * 9.0);
		float mag = pow(h2.x, 24.0) * 3.2 + pow(h2.x, 6.0) * 0.22;
		float on = step(h2.y, density * (l == 0 ? 0.42 : 0.55));
		float size = clamp(fwidth(off) * 0.8, 0.012 * (l == 0 ? 1.0 : 2.0), 0.05);
		vec3 tint = mix(vec3(1.0, 0.72, 0.50), vec3(0.62, 0.76, 1.0), h2.z);
		tint = mix(tint, vec3(1.0), 0.45);
		sum += tint * mag * on * exp(-off * off / (size * size)) * 0.9;
	}
	return sum;
}

vec3 sky_color(vec3 d, float lod) {
	vec2 uv = vec2(atan(-d.z, d.x) / 6.2831853 + 0.5, 0.5 - asin(clamp(d.y, -1.0, 1.0)) / 3.1415927);
	vec3 c = textureLod(sky_tex, uv, lod).rgb;
	return c * c * 1.0;
}
