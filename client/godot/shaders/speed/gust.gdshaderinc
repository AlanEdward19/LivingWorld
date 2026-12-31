// #1361: a rajada de quem passou correndo, em qualquer corpo. Uma vez por passagem a pessoa recebe `gust`; daí em diante a placa faz a conta sozinha, no
// relógio do mundo (`gust_now`). Sem rajada tudo é zero e nada se move. O mesmo balanço está em `speed_gusts.gd` (swing), que os testes conferem.
global uniform float gust_now;
instance uniform vec4 gust : instance_index(14) = vec4(0.0); // para onde puxa (x, z, já com a força), o instante em que chega, a altura do chão da pessoa
instance uniform vec4 gust_pull : instance_index(15) = vec4(0.0); // só em quem corre: o vento da própria corrida (x, z) e o quanto treme; no corpo de uma malha só, w é a altura da pessoa

// Sem rajada, quem chama nem faz a conta do lugar no mundo.
bool gust_on() {
	return gust.xy != vec2(0.0) || gust_pull.xy != vec2(0.0);
}

float gust_swing(float t) {
	if (t <= 0.0 || t >= 1.4) {
		return 0.0;
	}
	return 2.0 * (1.0 - exp(-14.0 * t)) * exp(-3.2 * t) * cos(5.0 * t) * (1.0 - smoothstep(1.0, 1.4, t));
}

// Quanto um ponto sai do lugar, no mundo. `at`: o ponto; `side`: para que lado da peça ele fica (x, z, tamanho até 1); `loose`: 0 onde prende, 1 na ponta;
// `reach`: até onde a ponta vai, com força 1.
vec3 gust_shift(vec3 at, vec2 side, float loose, float reach) {
	float t = gust_now - gust.z;
	vec2 push = gust.xy * gust_swing(t);
	float high = max(at.y - gust.w, 0.0);
	vec2 lean = push * 0.05 * high * high; // a pessoa inteira cede um pouco, de pé no chão
	vec2 wind = gust.xy * gust_swing(t - loose * 0.07) + gust_pull.xy; // a ponta chega depois
	float force = length(wind);
	if (loose <= 0.0 || force < 0.0001) {
		return vec3(lean.x, 0.0, lean.y);
	}
	float ahead = dot(side, wind / force); // do lado de onde vem o vento o pano encosta no corpo; do outro, voa
	float flap = sin(at.y * 23.0 + at.x * 9.0 + at.z * 7.0 - (gust_now + TIME * step(0.001, gust_pull.z)) * 31.0) * (0.12 * force * exp(-2.0 * max(t, 0.0)) * step(0.0, t) + gust_pull.z);
	float go = loose * reach * mix(0.22, 1.0, smoothstep(-0.7, 0.8, ahead));
	vec2 along = wind * go * (1.0 + flap);
	return vec3(along.x + lean.x, go * min(force, 1.6) * loose * 0.45 * (1.0 + flap), along.y + lean.y);
}

// O corpo de uma malha só (#1188) não traz dado por vértice para isto: o que é solto sai da peça (as mesmas de `person.gdshaderinc`) e da altura na pessoa.
// Uso no `vertex()`: if (gust_on()) VERTEX += inverse(mat3(MODEL_MATRIX)) * gust_person(part, (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz, mat3(MODEL_MATRIX) * VERTEX);
vec3 gust_person(int part, vec3 at, vec3 from_axis) {
	float h = (at.y - gust.w) / max(gust_pull.w, 0.1);
	float loose = 0.0, reach = 0.0;
	if (part == 3 || part == 7 || part == 12) { // camisa, saia, agasalho, avental
		loose = smoothstep(0.54, 0.26, h);
		reach = 0.22;
	} else if (part == 14) { // cabelo: o que desce da orelha
		loose = smoothstep(0.93, 0.80, h);
		reach = 0.13;
	} else if (part > 12) { // chapéu e lenço
		loose = smoothstep(0.94, 1.04, h);
		reach = 0.05;
	}
	return gust_shift(at, from_axis.xz / max(length(from_axis.xz), 0.02), loose, reach);
}
