shader_type spatial;
// #1188: pele, rosto, olho, pano, couro e curativo de uma pessoa num material só. COLOR: parte/16, vão, caimento, amassado.
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
#include "person.gdshaderinc"
