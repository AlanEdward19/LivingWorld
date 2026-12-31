shader_type canvas_item;
render_mode unshaded, blend_disabled;
// #689: assa uma vez o disco da galáxia visto de cima: rgb = raiz da luz, a = poeira. O traçado 3D e as bolhas do multiverso leem daqui.
#include "noise.gdshaderinc"
#include "galaxy.gdshaderinc"

void fragment() {
	vec2 p = (UV - 0.5) * 2.0;
	float r = length(p);
	float theta = atan(p.y, p.x);
	vec3 q = vec3(p * 5.0, galaxy_seed * 3.0);
	vec4 w = noise4(q * 0.8);
	vec4 w2 = noise4(q * 2.3 + 5.0);
	float rr = r + w.x * 0.030 + w2.x * 0.012;
	float th = theta + w.y * 0.045 + w2.y * 0.020;
	float disk = exp(-r * 2.9) * smoothstep(1.0, 0.62, r);
	float inner = smoothstep(0.12, 0.24, r);
	float arm = pow(arm_near(rr, th, 0.0), 2.6);
	float minor = pow(arm_near(rr * 1.04, th, 0.8), 5.0) * 0.45;
	float spur = fbm5(q * 2.2 + w.yzw * 0.35);
	float body = (arm + minor) * inner;
	float flock = clamp(0.70 + spur * 2.1, 0.0, 2.2);
	// barra e bojo
	float ba = galaxy_seed * -1.0 + 0.35;
	vec2 b = vec2(p.x * cos(ba) - p.y * sin(ba), p.x * sin(ba) + p.y * cos(ba));
	float bulge = exp(-pow(length(b * vec2(1.0, 1.0 + bar * 1.9)) / (0.085 + bar * 0.11), 1.15));
	vec3 old = vec3(1.0, 0.74, 0.46);
	vec3 young = vec3(0.48, 0.66, 1.0);
	vec3 col = old * disk * 0.36 * (0.8 + 0.4 * spur);
	col += mix(old, young, smoothstep(0.10, 0.46, r)) * body * flock * exp(-r * 2.1) * smoothstep(1.0, 0.70, r) * 1.05;
	col += old * bulge * 1.25;
	// aglomerados azuis e regiões rosadas no fio do braço
	float knot = pow(max(noise1(q * 6.3 + 7.0) * 1.5, 0.0), 2.5);
	float pink = pow(max(noise1(q * 9.1 + 17.0) * 1.55, 0.0), 3.2);
	float ridge = pow(arm_near(rr, th, -0.05), 9.0) * inner * smoothstep(0.98, 0.7, r);
	col += young * knot * ridge * 1.5 * exp(-r * 1.0);
	col += vec3(1.0, 0.20, 0.36) * pink * ridge * 2.1 * exp(-r * 1.0);
	// grão de estrelas por resolver
	col *= 1.0 + 0.45 * noise1(vec3(p * 110.0, 3.0)) + 0.30 * noise1(vec3(p * 47.0, 9.0));
	// poeira na beira de dentro dos braços, em penas
	float lane = pow(arm_near(rr * 0.985, th, 0.16), 7.0) * smoothstep(0.07, 0.16, r) * smoothstep(0.95, 0.5, r);
	float feather = 1.0 - abs(noise1(q * 4.2 + w2.yzw * 0.35)) * 1.6;
	float dust = lane * (0.50 + 0.75 * max(feather, 0.0)) + 0.30 * pow(max(feather, 0.0), 4.0) * arm * inner;
	dust = clamp(dust * exp(-r * 0.8) * 1.25, 0.0, 1.0);
	COLOR = vec4(sqrt(clamp(col * 0.72, 0.0, 1.0)), dust);
}
