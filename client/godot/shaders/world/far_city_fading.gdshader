shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
// #1600: a mesma cara, recortada ponto a ponto: só o quadrado em que um prédio está dando lugar ao modelo completo (o recorte tira da placa a rejeição antecipada).
#define FADING
#include "res://shaders/world/far_city.gdshaderinc"
