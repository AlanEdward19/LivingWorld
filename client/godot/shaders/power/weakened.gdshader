// #1369: o que quem enfraquece vê: a borda da tela toma a cor da pedra, veias sobem com o pulso, a imagem perde (ou ganha) cor, treme e se dobra.
shader_type canvas_item;
uniform sampler2D screen : hint_screen_texture, filter_linear_mipmap, repeat_disable;
uniform vec4 tint : source_color = vec4(0.4, 1.0, 0.3, 1.0);
uniform float strength = 0.0; // 0..1
uniform float beat = 0.0; // 0..1, o pulso de agora
uniform float veins = 1.0;
uniform float grey = 0.7; // negativo = mais cor
uniform float sway = 1.0;
uniform float dark = 0.5;
uniform float split = 0.0; // a imagem dobrada
uniform float aspect = 1.78;

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}

void fragment() {
	vec2 from = UV - 0.5;
	float r = length(from * vec2(aspect, 1.0)) / 0.9;
	float edge = smoothstep(0.35 - 0.10 * beat, 1.05, r);
	vec2 bend = vec2(noise(UV * 3.0 + TIME * 0.5) - 0.5, noise(UV * 3.0 - TIME * 0.4 + 9.0) - 0.5) * 0.018 * sway * strength;
	vec2 at = SCREEN_UV + bend * (0.3 + edge);
	float blur = edge * strength * 2.2;
	vec3 seen = textureLod(screen, at, blur).rgb;
	if (split > 0.0) {
		vec2 apart = vec2(0.012, 0.0) * split * strength * (0.6 + 0.4 * sin(TIME * 1.3));
		seen = mix(seen, textureLod(screen, at + apart, blur).rgb * vec3(1.15, 0.85, 1.0), 0.45);
	}
	float light = dot(seen, vec3(0.299, 0.587, 0.114));
	seen = mix(seen, vec3(light), grey * strength * (0.55 + 0.45 * edge));
	vec2 p = from * vec2(aspect, 1.0) * 5.0;
	float ridge = abs(noise(p * 1.4 + noise(p * 3.0) * 1.6) - 0.5) * 2.0;
	float vein = (1.0 - smoothstep(0.0, 0.07 + 0.05 * beat, ridge)) * smoothstep(0.55, 1.0, r) * veins;
	seen *= 1.0 - edge * dark * strength;
	seen += tint.rgb * strength * (edge * (0.20 + 0.22 * beat) + vein * (0.25 + 0.55 * beat));
	COLOR = vec4(seen, 1.0);
}
