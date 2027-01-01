shader_type spatial;
// #1369: a matéria das peças de um filme de abertura. `skin`: 0 lisa, 1 metal de painéis, 2 planeta (mar, terra e nuvem), 3 pedra, 4 prédio de luzes, 5 nuvem ou poeira.
render_mode cull_back, diffuse_burley, depth_prepass_alpha;

uniform int skin = 0;
uniform vec3 tone : source_color = vec3(0.6);
uniform vec3 second : source_color = vec3(0.3);
uniform vec3 fire : source_color = vec3(1.0, 0.45, 0.12);
uniform float glow = 0.0;
uniform float crack = 0.0; // 0 a 1: as rachaduras em brasa que tomam a peça
uniform float alpha = 1.0;
uniform float grain = 3.0;

varying vec3 at;
varying vec3 local_normal;
varying float each;

float hash(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.x + p.y) * p.z);
}

float noise(vec3 p) {
	vec3 i = floor(p);
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(hash(i), hash(i + vec3(1, 0, 0)), f.x), mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y),
		mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x), mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

float cloud(vec3 p) {
	return noise(p) * 0.52 + noise(p * 2.03 + 7.1) * 0.27 + noise(p * 4.1 + 3.7) * 0.14 + noise(p * 8.3 + 1.3) * 0.07;
}

void vertex() {
	vec3 size = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
	at = VERTEX * (skin == 2 || skin == 5 ? vec3(1.0) : size);
	local_normal = NORMAL;
	each = hash(floor(MODEL_MATRIX[3].xyz * 3.0) + 11.0);
	if (skin == 3) {
		VERTEX *= 0.72 + 0.56 * noise(VERTEX * 3.1 + each * 19.0);
	}
}

void fragment() {
	vec3 color = tone;
	float rough = 0.85;
	float metal = 0.0;
	vec3 light = vec3(0.0);
	if (skin == 1) {
		vec3 q = at * grain;
		vec3 d = abs(fract(q) - 0.5);
		vec3 n = abs(local_normal);
		vec2 seam = n.y > 0.6 ? d.xz : (n.x > 0.6 ? d.yz : d.xy);
		float line = smoothstep(0.47, 0.49, max(seam.x, seam.y));
		color = mix(tone * (0.92 + 0.12 * hash(floor(q))), second, line * 0.75);
		rough = 0.32;
		metal = 0.65;
	} else if (skin == 2) {
		vec3 p = normalize(at);
		float land = cloud(p * grain);
		float shore = smoothstep(0.50, 0.53, land);
		color = mix(second * (0.7 + 0.5 * land), tone * (0.65 + 0.8 * cloud(p * grain * 3.0)), shore);
		color = mix(color, vec3(0.93), smoothstep(0.80, 0.93, abs(p.y) + 0.12 * land));
		color = mix(color, vec3(0.95), 0.75 * smoothstep(0.54, 0.70, cloud(p * vec3(grain * 1.3, grain * 2.4, grain * 1.3) + TIME * 0.012)));
		rough = mix(0.35, 0.95, shore);
		light += mix(second, vec3(1.0), 0.35) * 0.55 * pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.5); // a beira de ar
	} else if (skin == 3) {
		color = mix(second, tone, cloud(at * grain * 0.6));
	} else if (skin == 4) {
		vec3 q = at * grain;
		float along = abs(local_normal.x) > 0.5 ? q.z : q.x;
		vec2 id = vec2(floor(along), floor(q.y * 0.6));
		vec2 f = vec2(fract(along), fract(q.y * 0.6));
		float pane = step(0.18, f.x) * step(f.x, 0.82) * step(0.25, f.y) * step(f.y, 0.8) * step(abs(local_normal.y), 0.5);
		float on = step(0.52, hash(vec3(id, each * 40.0)));
		color = tone * (0.85 + 0.15 * each);
		light += second * pane * on * (0.6 + 0.8 * hash(vec3(id.yx, 3.0)));
		rough = 0.4;
		metal = 0.3;
	} else if (skin == 5) {
		color = mix(tone, second, cloud(at * grain + each * 9.0));
	}
	if (crack > 0.0) {
		vec3 p = (skin == 2 ? normalize(at) * 2.2 : at * 0.6) + 5.0;
		float vein = abs(cloud(p * 1.9) - 0.5) * 7.0;
		float open = smoothstep(0.55 * crack, 0.0, vein) * smoothstep(0.0, 0.25, crack);
		color = mix(color, vec3(0.05), clamp(crack * 0.55, 0.0, 1.0));
		light += fire * open * (1.5 + 4.0 * crack);
	}
	ALBEDO = color;
	ROUGHNESS = rough;
	METALLIC = metal;
	EMISSION = light + tone * glow;
	if (skin == 5) {
		float edge = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
		ALPHA = alpha * smoothstep(0.05, 0.9, edge) * (0.55 + 0.45 * cloud(at * 2.0 + TIME * 0.15));
	} else if (alpha < 0.995) {
		ALPHA = alpha;
	}
}
