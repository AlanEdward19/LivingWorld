shader_type canvas_item;
render_mode unshaded;
// #695/#1453: o mundo à volta de quem viaja se desfaz em grãos e dá lugar ao tempo passando: sol, lua, estrelas, nuvens e as estações no chão; do mesmo
// jeito o outro mundo se refaz. Lê a tela viva: nada é copiado para a CPU.

uniform sampler2D world : hint_screen_texture, filter_linear, repeat_disable;
uniform float undone : hint_range(0.0, 1.0) = 0.0; // 0 = mundo inteiro, 1 = só o tempo passando
uniform float film : hint_range(0.0, 1.0) = 0.0; // o mundo ainda inteiro, a correr: barras de cinema e a cor de outro tempo
uniform float turn = -1.0; // -1 volta no tempo, 1 anda para a frente
uniform float days = 0.5; // dias que o céu já andou (0,5 = meio-dia)
uniform float season = 1.0; // 0 primavera, 1 verão, 2 outono, 3 inverno
uniform float walked = 0.0; // quanto o chão já correu
uniform float calm = 0.0; // 1 = sem a troca forte de dia e noite
uniform float aspect = 1.7778;
uniform vec2 door = vec2(0.0); // de onde o outro lado entra (o portal), em alturas de tela a partir do centro
uniform float through = 0.0; // 1 = entra pelo portal; 0 = das bordas para o corpo

const float HORIZON = 0.09;

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

vec3 land(float at) {
	float s = mod(at, 4.0);
	vec3 spring = vec3(0.22, 0.36, 0.13);
	vec3 summer = vec3(0.17, 0.29, 0.09);
	vec3 autumn = vec3(0.40, 0.23, 0.07);
	vec3 winter = vec3(0.70, 0.75, 0.82);
	vec3 a = s < 1.0 ? spring : (s < 2.0 ? summer : (s < 3.0 ? autumn : winter));
	vec3 b = s < 1.0 ? summer : (s < 2.0 ? autumn : (s < 3.0 ? winter : spring));
	return mix(a, b, smoothstep(0.55, 1.0, fract(s)));
}

vec2 orbit(float angle) {
	return vec2(-sin(angle) * 0.72, HORIZON + cos(angle) * 0.46);
}

// O tempo passando: o céu corre, o chão muda de estação.
vec3 between(vec2 p) {
	float angle = 6.2831853 * days;
	float up = -cos(angle);
	float light = mix(smoothstep(-0.3, 0.4, up), 0.45 + 0.2 * smoothstep(-0.3, 0.4, up), calm);
	float golden = exp(-pow(up / 0.3, 2.0)) * mix(1.0, 0.4, calm);
	float h = HORIZON - p.y;
	vec3 low = mix(vec3(0.05, 0.07, 0.17), vec3(0.60, 0.71, 0.84), light);
	low = mix(low, vec3(0.98, 0.52, 0.24), golden * 0.7);
	vec3 color = mix(low, mix(vec3(0.012, 0.018, 0.06), vec3(0.15, 0.31, 0.60), light), smoothstep(0.0, 0.55, h));
	if (h > 0.0) {
		// estrelas em arcos, em volta do polo
		vec2 q = p - vec2(0.0, -0.75);
		float far = length(q);
		float around = atan(q.x, q.y) + angle * 0.35;
		vec2 cell = vec2(floor(around * 26.0), floor(far * 60.0));
		float star = step(0.93, hash(cell)) * smoothstep(0.5, 0.1, abs(fract(far * 60.0) - 0.5)) * smoothstep(0.0, 0.25, fract(around * 26.0)) * smoothstep(1.0, 0.55, fract(around * 26.0));
		color += vec3(0.8, 0.88, 1.0) * star * (1.0 - light) * 0.75 * smoothstep(0.02, 0.2, h);
		// sol e lua, com o rastro de onde estiveram
		for (int i = 0; i < 6; i++) {
			float ago = float(i) * 0.075 * -turn;
			float fade = 1.0 - float(i) / 6.0;
			float sun = length(p - orbit(angle + ago));
			color += vec3(1.0, 0.80, 0.50) * (smoothstep(0.052, 0.040, sun) * (i == 0 ? 1.0 : 0.16) + exp(-sun * 9.0) * 0.10) * fade;
			float moon = length(p - orbit(angle + 3.1415927 + ago));
			color += vec3(0.78, 0.86, 1.0) * (smoothstep(0.036, 0.029, moon) * (i == 0 ? 0.9 : 0.12) + exp(-moon * 14.0) * 0.04) * fade * (1.0 - light * 0.8);
		}
		// nuvens que correm
		vec2 sky = vec2(p.x * 0.9 / (h + 0.22) - days * 5.0, 1.1 / (h + 0.22));
		float cloud = smoothstep(0.52, 0.82, noise(sky * vec2(0.8, 2.2)) * 0.6 + noise(sky * vec2(2.1, 5.0) + 7.0) * 0.4);
		color = mix(color, mix(vec3(0.10, 0.12, 0.22), mix(vec3(0.92, 0.94, 0.97), vec3(1.0, 0.70, 0.48), golden), light), cloud * 0.55 * smoothstep(0.0, 0.12, h));
	}
	float lit = mix(0.16, 1.0, light);
	vec3 soil = land(season);
	float hills = 0.030 + 0.050 * noise(vec2(p.x * 2.3 + 3.0, 1.0)) + 0.018 * noise(vec2(p.x * 7.0, 4.0));
	if (h < hills) {
		color = mix(mix(soil * lit * 0.55, low, 0.45), low, smoothstep(-0.02, hills, h) * 0.35);
	}
	if (h < 0.0) {
		float z = 0.11 / max(-h, 0.0035);
		vec2 at = vec2(p.x * z * 5.0, z * 5.0 + walked);
		float grain = noise(at * vec2(1.0, 0.7)) * 0.6 + noise(at * vec2(4.0, 1.6)) * 0.4;
		vec3 ground = soil * (0.62 + 0.75 * grain) * lit * mix(vec3(1.0), vec3(1.25, 0.92, 0.72), golden * 0.7);
		color = mix(ground, mix(soil * lit * 0.55, low, 0.55), smoothstep(1.2, 14.0, z));
		color *= mix(0.55, 1.0, smoothstep(0.035, 0.11, length((p - vec2(0.0, 0.284)) * vec2(1.0, 3.4)))); // a sombra de quem caminha
	}
	return color * (1.0 - 0.30 * smoothstep(0.55, 1.1, length(p)));
}

void fragment() {
	vec2 p = (SCREEN_UV - 0.5) * vec2(aspect, 1.0);
	float r = length(p);
	float grain = noise(p * 34.0) * 0.55 + hash(floor(p * 260.0)) * 0.45;
	// das bordas para o corpo, que fica por último; pelo portal, do portal para fora
	float hold = clamp(grain * 0.34 + mix(1.0 - r / 1.05, length(p - door) / 1.25, through) * 0.66, 0.0, 1.0);
	float front = undone * 1.16 - 0.08;
	float gone = smoothstep(hold - 0.05, hold + 0.03, front);
	float pull = smoothstep(hold - 0.45, hold + 0.05, front);
	vec2 toward = mix(p, p - door, through);
	vec3 kept = texture(world, clamp((p + toward * pull * 0.14) / vec2(aspect, 1.0) + 0.5, vec2(0.002), vec2(0.998))).rgb;
	if (film > 0.0) { // o ar se arrasta para fora, e a cor é a de outro tempo
		vec3 blur = kept;
		for (int i = 1; i < 5; i++) {
			blur += texture(world, clamp(p * (1.0 - float(i) * 0.012 * film * smoothstep(0.18, 0.85, r)) / vec2(aspect, 1.0) + 0.5, vec2(0.002), vec2(0.998))).rgb;
		}
		kept = mix(kept, blur / 5.0, film);
	}
	float gray = dot(kept, vec3(0.3, 0.59, 0.11));
	vec3 aged = vec3(gray) * (turn < 0.0 ? vec3(1.08, 0.93, 0.74) : vec3(0.82, 0.97, 1.12));
	kept = mix(kept, aged, max(pull * 0.7, film * 0.38)) * (1.0 - film * 0.45 * smoothstep(0.45, 1.05, r));
	vec3 color = kept;
	if (gone > 0.001) {
		color = mix(kept, between(p), gone);
	}
	color += (turn < 0.0 ? vec3(1.0, 0.72, 0.34) : vec3(0.45, 0.75, 1.0)) * gone * (1.0 - gone) * mix(2.2, 0.9, calm);
	color *= 1.0 - step(0.5 - 0.085 * film, abs(p.y));
	COLOR = vec4(color, 1.0);
}
