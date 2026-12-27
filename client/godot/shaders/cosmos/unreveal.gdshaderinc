// #689: da cor de tela (a vista do cosmos, pronta) para a luz da cena do mapa: a conta inversa da revelação dele.
uniform float exposure = 1.0;
uniform float white = 1.0;
uniform float contrast = 1.0;
uniform float saturation = 1.0;
varying flat mat3 v_from_rrt; // as inversas saem do vértice, uma vez só
varying flat mat3 v_from_odt;

const mat3 TO_RRT = mat3(vec3(0.59719, 0.07600, 0.02840), vec3(0.35458, 0.90834, 0.13383), vec3(0.04823, 0.01566, 0.83777));
const mat3 TO_RGB = mat3(vec3(1.60475, -0.10208, -0.00327), vec3(-0.53108, 1.10813, -0.07276), vec3(-0.07367, -0.00605, 1.07602));

vec3 curve(vec3 v) {
	return (v * (v + 0.0245786) - 0.000090537) / (v * (0.983729 * v + 0.4329510) + 0.238081);
}

vec3 uncurve(vec3 y) {
	vec3 a = 1.0 - 0.983729 * y;
	vec3 b = 0.0245786 - 0.4329510 * y;
	vec3 c = -0.000090537 - 0.238081 * y;
	return (-b + sqrt(max(b * b - 4.0 * a * c, vec3(0.0)))) / (2.0 * a);
}

vec3 unreveal(vec3 seen) {
	float mean = dot(seen, vec3(0.33333));
	seen = clamp((mean + (seen - mean) / max(saturation, 0.05) - 0.5) / max(contrast, 0.05) + 0.5, vec3(0.0), vec3(0.985));
	vec3 light = mix(pow((seen + 0.055) / 1.055, vec3(2.4)), seen / 12.92, lessThan(seen, vec3(0.04045)));
	vec3 full = TO_RGB * curve(TO_RRT * vec3(white * 1.8));
	return max(v_from_rrt * uncurve(max(v_from_odt * (light * full), vec3(0.0))), vec3(0.0)) / (1.8 * exposure);
}
