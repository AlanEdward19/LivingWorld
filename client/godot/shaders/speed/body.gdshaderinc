// #1361: quem corre demais para o olho, com as cores da própria pessoa (cor do vértice, gravada por speed_body.gd): nítido na frente, com um traço escuro na borda, e o
// que dá para trás escorre e some. As cópias de trás (`speed_trail.gd`) são a mesma pessoa cada vez mais rala; a imagem que fica toma a cor do poder.
// Por imagem: x = opacidade 0..1, y = quanto o que dá para trás escorre (u do boneco), z = quanto a cor do poder tomou 0..1, w = semente.
#include "res://shaders/speed/keep.gdshaderinc"
uniform vec4 glow_color : source_color = vec4(0.6, 0.8, 1.0, 1.0);
uniform float glow = 1.0;
varying float tail;
varying vec4 mine;

float hash(float n) { return fract(sin(n * 91.345) * 47453.5453); }
float wave(float n) { float i = floor(n); return mix(hash(i), hash(i + 1.0), smoothstep(0.0, 1.0, fract(n))); }

void vertex() {
	mine = HOW;
	float back = smoothstep(0.15, -0.85, NORMAL.z); // só o que dá para trás escorre
	float reach = 0.75 + 0.25 * wave(VERTEX.y * 2.5 + mine.w * 40.0);
	tail = back * reach * smoothstep(0.0, 0.12, mine.y);
	VERTEX.z -= back * reach * mine.y;
}

void fragment() {
	float seen = mine.x * (1.0 - smoothstep(0.35, 1.0, tail)) * smoothstep(1.2, 3.0, length(VERTEX)) * clear_of(VERTEX, (VIEW_MATRIX * vec4(keep.xyz, 1.0)).xyz); // colada à câmera, a imagem se abre: não tapa quem corre
	float rim = 1.0 - abs(dot(normalize(NORMAL), normalize(VIEW)));
	float ink = smoothstep(0.62, 0.92, rim) * (1.0 - smoothstep(0.0, 0.3, mine.z)) * mine.x;
	ALBEDO = mix(PAINT, glow_color.rgb * 0.5, mine.z * 0.6) * (1.0 - 0.75 * ink);
	ROUGHNESS = 1.0;
	EMISSION = PAINT * 0.10 * (1.0 - ink) + glow_color.rgb * glow * mine.z * (0.10 + 1.0 * rim * rim);
	ALPHA = seen;
}
