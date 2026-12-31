// #1426: a lataria de um veículo, numa malha só por modelo: a cor, o desgaste e a distância rodada são de cada um (instância). O vértice traz a cor (COLOR.rgb), o brilho
// (COLOR.a), a matéria (UV.x: 0 comum, 1 pintura, 2 luz), a fase (UV.y) e o movimento (CUSTOM0: o eixo x, y, radianos por metro e a amplitude; amplitude 0 gira sem parar).
shader_type spatial;
instance uniform vec4 paint : source_color, instance_index(0) = vec4(0.36, 0.5, 0.65, 1.0);
instance uniform float wear : instance_index(1) = 0.0;
instance uniform float roll : instance_index(2) = 0.0;
varying vec3 at;
varying flat vec2 kind;

void vertex() {
	kind = UV;
	if (CUSTOM0.z != 0.0) {
		float turn = CUSTOM0.w > 0.0 ? CUSTOM0.w * sin(CUSTOM0.z * roll + UV.y) : -CUSTOM0.z * roll;
		mat2 spin = mat2(vec2(cos(turn), sin(turn)), vec2(-sin(turn), cos(turn)));
		VERTEX.xy = CUSTOM0.xy + spin * (VERTEX.xy - CUSTOM0.xy);
		NORMAL.xy = spin * NORMAL.xy;
	}
	at = VERTEX;
}

float grain(vec3 p) {
	vec3 i = floor(p), f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	vec4 h = fract(sin(vec4(0.0, 157.0, 113.0, 270.0) + dot(i, vec3(1.0, 157.0, 113.0))) * 43758.5453);
	vec4 g = fract(sin(vec4(1.0, 158.0, 114.0, 271.0) + dot(i, vec3(1.0, 157.0, 113.0))) * 43758.5453);
	vec4 x = mix(h, g, f.x);
	vec2 y = mix(x.xz, x.yw, f.y);
	return mix(y.x, y.y, f.z);
}

void fragment() {
	vec3 color = COLOR.rgb;
	float gloss = COLOR.a;
	if (kind.x > 0.5 && kind.x < 1.5) color = paint.rgb * COLOR.rgb;
	if (kind.x < 1.5 && wear > 0.01) {
		float dull = dot(color, vec3(0.3, 0.6, 0.1));
		color = mix(color, vec3(dull * 0.8 + 0.12), wear * 0.35 * step(0.5, kind.x)); // a pintura desbota
		float low = 1.0 - smoothstep(0.15, 0.95, at.y);
		float dirt = clamp(low * 0.8 + grain(at * 3.0) * 0.5 - 0.35, 0.0, 1.0) * wear;
		color = mix(color, vec3(0.2, 0.15, 0.1), dirt * 0.7);
		float rust = smoothstep(1.1 - wear * 0.5, 1.22 - wear * 0.5, grain(at * 4.0) * 0.55 + grain(at * 11.0) * 0.25 + low * 0.4) * step(0.5, kind.x);
		color = mix(color, vec3(0.18, 0.065, 0.025), rust);
		gloss *= 1.0 - max(max(dirt, rust), wear * 0.6);
	}
	ALBEDO = color;
	METALLIC = 0.25 * gloss;
	ROUGHNESS = mix(0.88, 0.36, gloss);
	EMISSION = kind.x > 1.5 ? color * 0.3 : vec3(0.0);
}
