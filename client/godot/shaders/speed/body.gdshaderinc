// #1361: a silhueta de quem corre demais para o olho, com as cores da própria pessoa (cor do vértice, gravada por speed_body.gd). As costas esticam para trás e se
// desfazem em riscos, como traço de quadrinho; a imagem que fica some risco a risco, e a borda acende na cor do poder. Opaca com furos: sem ordenar transparência.
// Por imagem: x = quanto resta 0..1, y = esticão (u do boneco), z = quanto a cor do poder tomou 0..1, w = semente.
uniform vec4 glow_color : source_color = vec4(0.6, 0.8, 1.0, 1.0);
uniform float glow = 1.0;
varying float tail;
varying vec4 mine;
varying vec3 at;

float hash(float n) { return fract(sin(n * 91.345) * 47453.5453); }
float wave(float n) { float i = floor(n); return mix(hash(i), hash(i + 1.0), smoothstep(0.0, 1.0, fract(n))); }

void vertex() {
	mine = HOW;
	at = VERTEX;
	float back = smoothstep(0.25, -0.75, NORMAL.z); // só o que dá para trás estica
	float lock = wave(VERTEX.y * 17.0 + VERTEX.x * 9.0 + mine.w * 40.0);
	float reach = 0.12 + 0.88 * lock * lock; // poucas mechas vão longe: a silhueta se lê, e o fim é fio, não tábua
	tail = back * reach * smoothstep(0.0, 0.3, mine.y);
	VERTEX.z -= back * reach * mine.y;
	VERTEX.y += back * mine.y * 0.03 * (wave(VERTEX.y * 11.0 + 5.0) - 0.5);
}

void fragment() {
	float lane = wave(at.y * 62.0 + mine.w * 31.0) * 0.65 + wave(at.y * 23.0 + at.x * 14.0 + mine.w * 17.0) * 0.35;
	float along = wave(at.y * 40.0 + at.z * 2.2 + mine.w * 9.0);
	float left = mine.x * (1.0 - 0.96 * smoothstep(0.08, 0.85, tail)) * smoothstep(1.2, 3.0, length(VERTEX)); // colada à câmera, a imagem se abre: não tapa quem corre
	if (lane * 0.8 + along * 0.2 > left * 1.12) {
		discard;
	}
	float rim = pow(1.0 - abs(dot(normalize(NORMAL), normalize(VIEW))), 2.2);
	ALBEDO = mix(PAINT, glow_color.rgb * 0.5, mine.z * 0.55);
	ROUGHNESS = 1.0;
	EMISSION = PAINT * 0.18 + glow_color.rgb * glow * (rim * (0.22 + 1.1 * mine.z) + mine.z * 0.10 + tail * 0.35);
}
