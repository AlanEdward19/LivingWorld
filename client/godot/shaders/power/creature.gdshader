shader_type spatial;
// #1370: a pele das criaturas, uma por material: couro, escama, pedra, visco, casca, cristal, brasa, carapaça, vazio e circuito. COLOR = cor (linear) e, no alfa, o brilho/4.
// CUSTOM0 = o ponto no corpo parado (a textura não escorrega quando ele se mexe) e o que é: 0 pele, 1 peça dura, 2 asa/cristal, 3 olho.
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
uniform int kind = 0;
varying vec3 at;
varying float what;

void vertex() {
	at = CUSTOM0.xyz;
	what = CUSTOM0.w;
	if (kind == 6 && what < 0.5) { // a brasa treme para cima
		float up = smoothstep(1.2, 2.0, at.y) + 0.12;
		VERTEX += vec3(sin(TIME * 7.0 + at.y * 11.0), 0.6 * sin(TIME * 9.0 + at.x * 17.0), cos(TIME * 6.0 + at.y * 9.0)) * 0.05 * up;
	} else if ((kind == 3 || kind == 8) && what < 0.5) {
		VERTEX += NORMAL * 0.012 * sin(TIME * 2.3 + at.y * 9.0 + at.x * 6.0);
	}
}

vec3 hash3(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.xxy + p.yxx) * p.zyx);
}

float noise(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(hash3(i).x, hash3(i + vec3(1, 0, 0)).x, f.x), mix(hash3(i + vec3(0, 1, 0)).x, hash3(i + vec3(1, 1, 0)).x, f.x), f.y),
		mix(mix(hash3(i + vec3(0, 0, 1)).x, hash3(i + vec3(1, 0, 1)).x, f.x), mix(hash3(i + vec3(0, 1, 1)).x, hash3(i + vec3(1, 1, 1)).x, f.x), f.y), f.z);
}

vec3 cells(vec3 p) { // perto, segundo mais perto, sorteio da célula
	vec3 i = floor(p);
	vec3 f = fract(p);
	float d1 = 9.0;
	float d2 = 9.0;
	float id = 0.0;
	for (int k = 0; k < 27; k++) {
		vec3 g = vec3(float(k % 3), float((k / 3) % 3), float(k / 9)) - 1.0;
		vec3 h = hash3(i + g);
		vec3 r = g + h * 0.9 - f;
		float d = dot(r, r);
		if (d < d1) { d2 = d1; d1 = d; id = h.y; } else if (d < d2) { d2 = d; }
	}
	return vec3(sqrt(d1), sqrt(d2), id);
}

vec3 bump(vec3 n, vec3 p, float h, float strength) {
	vec3 dx = dFdx(p);
	vec3 dy = dFdy(p);
	vec3 r1 = cross(dy, n);
	vec3 r2 = cross(n, dx);
	float det = dot(dx, r1);
	vec3 grad = sign(det) * (dFdx(h) * r1 + dFdy(h) * r2);
	return normalize(abs(det) * n - strength * grad);
}

void fragment() {
	vec3 n = FRONT_FACING ? NORMAL : -NORMAL;
	vec3 col = COLOR.rgb;
	float glow = COLOR.a * 4.0;
	float h = 0.0;
	float strength = 0.0;
	float rough = 0.65;
	float shine = 0.4;
	vec3 lit = vec3(0.0);
	float rim = pow(1.0 - clamp(dot(n, VIEW), 0.0, 1.0), 3.0);
	if (what > 2.5) {
		float r = length(UV);
		float px = fwidth(r) + 0.01;
		float slit = length(UV * vec2(2.3, 0.95));
		vec3 ball = mix(col * 0.12, col, smoothstep(1.0 + px, 0.88, r)) * mix(0.75, 1.15, smoothstep(0.5, -0.7, UV.y));
		ball = mix(ball, col * 0.35, smoothstep(0.08, 0.0, abs(r - 0.9)));
		col = mix(vec3(0.01), ball, smoothstep(0.50 - px, 0.50 + px, slit));
		lit = col * (glow * 0.6 + 0.25);
		rough = 0.08;
		shine = 0.7;
	} else if (what > 1.5) {
		rough = 0.25;
		lit = col * (glow + rim * 0.6);
		col *= 0.75 + 0.5 * noise(at * vec3(9.0, 26.0, 9.0));
	} else if (what > 0.5) {
		rough = 0.45;
		col *= 0.8 + 0.35 * noise(at * 24.0);
		lit = col * glow;
	} else {
		float soft = noise(at * 5.0) * 0.6 + noise(at * 13.0) * 0.4;
		if (kind == 1) {
			vec3 c = cells(at * vec3(26.0, 20.0, 26.0));
			h = smoothstep(0.0, 0.35, c.y - c.x);
			col *= mix(0.45, 1.05, h) * (0.85 + 0.3 * c.z);
			strength = 0.010; rough = 0.42;
		} else if (kind == 2) {
			vec3 c = cells(at * 6.5 + noise(at * 9.0) * 0.5);
			float crack = smoothstep(0.0, 0.10, c.y - c.x);
			h = crack * (0.6 + 0.6 * c.z) + noise(at * 40.0) * 0.12;
			col *= mix(0.22, 1.0, crack) * (0.72 + 0.5 * c.z);
			strength = 0.035; rough = 0.92; shine = 0.2;
		} else if (kind == 3) {
			float wave = noise(at * 7.0 + vec3(0.0, -TIME * 0.35, 0.0));
			col = mix(col, col * 1.7, smoothstep(0.55, 0.75, wave));
			h = wave; strength = 0.01; rough = 0.12; shine = 0.7;
			lit = col * (rim * 0.9 + 0.12);
		} else if (kind == 4) {
			float grain = noise(at * vec3(26.0, 5.0, 26.0)) * 0.7 + noise(at * vec3(60.0, 9.0, 60.0)) * 0.3;
			h = smoothstep(0.25, 0.7, grain);
			col *= mix(0.38, 1.1, h);
			strength = 0.03; rough = 0.95; shine = 0.1;
		} else if (kind == 5) {
			vec3 c = cells(at * 8.0);
			vec3 tilt = hash3(vec3(c.z * 91.0, c.z * 37.0, c.z * 13.0)) - 0.5;
			n = normalize(n + tilt * 0.9);
			col *= 0.7 + 0.6 * c.z;
			lit = col * (0.10 + rim * 1.1);
			rough = 0.08; shine = 0.9;
		} else if (kind == 6) {
			vec3 c = cells(at * 9.0 - vec3(0.0, TIME * 0.12, 0.0));
			float crack = 1.0 - smoothstep(0.02, 0.22, c.y - c.x);
			float beat = 0.75 + 0.35 * sin(TIME * 3.0 + at.y * 8.0);
			col = mix(col, vec3(1.0, 0.42, 0.06), crack);
			lit = vec3(1.0, 0.34, 0.05) * crack * 2.4 * beat;
			h = -crack; strength = 0.015; rough = 0.85;
		} else if (kind == 7) {
			float band = 0.5 + 0.5 * sin(at.y * 46.0 + soft * 5.0);
			col *= 0.78 + 0.3 * band;
			h = band * 0.5 + soft; strength = 0.012; rough = 0.24; shine = 0.6;
		} else if (kind == 8) {
			float mist = noise(at * 4.0 + vec3(0.0, -TIME * 0.2, TIME * 0.07));
			vec3 star = cells(at * 17.0);
			float dot_ = smoothstep(0.16, 0.04, star.x) * step(0.62, star.z) * (0.6 + 0.4 * sin(TIME * 4.0 + star.z * 40.0));
			col = mix(col * 0.55, col * 1.9, smoothstep(0.45, 0.8, mist));
			lit = col * rim * 2.2 + vec3(0.85, 0.85, 1.0) * dot_ * 1.6;
			rough = 0.2; shine = 0.6;
		} else if (kind == 9) { // trilhas que correm em linha reta e dobram em ângulo
			vec3 q = at * 13.0;
			vec3 cell = floor(q);
			vec3 pick = hash3(cell);
			vec3 f = abs(fract(q) - 0.5);
			float line = pick.x < 0.36 ? max(f.x, f.z) : (pick.x < 0.7 ? max(f.y, f.z) : 1.0);
			float trace = smoothstep(0.17, 0.10, line) * step(0.35, pick.y);
			float run = 0.45 + 0.55 * smoothstep(0.75, 1.0, sin(TIME * 2.5 - at.y * 9.0 + pick.z * 2.0));
			lit = vec3(1.0, 0.36, 0.05) * trace * run * 1.8;
			h = -trace; strength = 0.01; rough = 0.22; shine = 0.7;
		} else {
			h = soft + noise(at * 45.0) * 0.25;
			col *= 0.78 + 0.42 * soft;
			strength = 0.012; rough = 0.6;
		}
		if (strength > 0.0) { n = bump(n, VERTEX, h, strength); }
		lit += col * glow;
	}
	NORMAL = n;
	ALBEDO = col;
	ROUGHNESS = rough;
	SPECULAR = shine;
	RIM = 0.25;
	RIM_TINT = 0.6;
	EMISSION = lit;
}
