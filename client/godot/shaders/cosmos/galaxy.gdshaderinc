// #689: a forma da galáxia, a mesma no disco assado e nas estrelas soltas. Disco de raio 1; `arms`, `bar` e a semente vêm do servidor.
uniform float arms = 4.0;
uniform float bar = 0.45;
uniform float galaxy_seed = 0.0;

uniform float wind = 3.9; // o quanto os braços se enrolam: 1 / tan(passo da espiral)

float arm_turn(float r) { // ângulo do braço no raio r
	return wind * log(max(r, 0.03) / 0.16) + galaxy_seed;
}

// quão perto do meio de um braço está o ponto: 1 no meio, 0 entre dois
float arm_near(float r, float theta, float shift) {
	float n = max(arms, 1.0);
	float x = cos((theta + arm_turn(r) + shift) * n);
	return 0.5 + 0.5 * x;
}
