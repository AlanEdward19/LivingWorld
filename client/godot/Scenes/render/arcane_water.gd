extends RefCounted
## #1371: a água que cai de verdade: três lençóis que correm (o desenho anda no shader, sem custo por quadro no jogo), espuma onde bate e a névoa que sobe. Em metros.

const Shared := preload("res://Scenes/render/shared_make.gd")
const WIDE := 3.2
const STEPS := 18
const REACH := 2.6 ## até onde o jato avança, da parede ao pé

const FLOW := """
shader_type spatial;
render_mode blend_mix, cull_disabled, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;
varying float down;
float grain(vec2 p) { return fract(sin(dot(p, vec2(41.3, 289.1))) * 43758.5); }
float noise(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(grain(i), grain(i + vec2(1, 0)), f.x), mix(grain(i + vec2(0, 1)), grain(i + vec2(1, 1)), f.x), f.y);
}
void vertex() {
	down = UV.y;
	float wave = noise(vec2(UV.x * 5.0 + UV2.x * 7.0, UV.y * 6.0 - TIME * 3.2));
	VERTEX += NORMAL * (wave - 0.5) * 0.5 * UV.y;
}
void fragment() {
	float speed = 1.5 + down * 1.2;
	float strands = noise(vec2(UV.x * 26.0 + UV2.x * 13.0, down * 3.0 - TIME * speed));
	float clumps = noise(vec2(UV.x * 7.0 + UV2.x * 5.0, down * 7.0 - TIME * speed * 1.7));
	float foam = smoothstep(0.42, 0.95, strands * 0.65 + clumps * 0.55 + down * 0.16);
	float side = smoothstep(0.0, 0.16, UV.x) * smoothstep(1.0, 0.84, UV.x);
	ALBEDO = mix(vec3(0.16, 0.36, 0.42), vec3(0.93, 0.98, 1.0), foam);
	ROUGHNESS = mix(0.08, 0.6, foam);
	SPECULAR = 0.6;
	EMISSION = vec3(0.10, 0.14, 0.17) * foam;
	ALPHA = clamp((0.42 + foam * 0.55) * side * smoothstep(-0.05, 0.05, 1.0 - down + clumps * 0.12), 0.0, 1.0);
}
"""
const FOAM := """
shader_type spatial;
render_mode blend_mix, cull_disabled, shadows_disabled;
float grain(vec2 p) { return fract(sin(dot(p, vec2(12.9, 78.2))) * 43758.5); }
float noise(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(grain(i), grain(i + vec2(1, 0)), f.x), mix(grain(i + vec2(0, 1)), grain(i + vec2(1, 1)), f.x), f.y);
}
void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float far = length(p);
	float rings = noise(vec2(atan(p.y, p.x) * 3.0, far * 9.0 - TIME * 1.6)) * 0.6 + noise(p * 9.0 + TIME * 0.7) * 0.5;
	ALBEDO = vec3(0.94, 0.98, 1.0);
	ROUGHNESS = 0.7;
	ALPHA = smoothstep(1.0, 0.15, far) * smoothstep(0.34, 0.8, rings + (1.0 - far) * 0.45) * 0.9;
}
"""

static var _mesh: Dictionary = {}


static func _paint(name: String, code: String) -> ShaderMaterial:
	return Shared.once("arcane_%s" % name, func() -> ShaderMaterial:
		var out := ShaderMaterial.new()
		out.shader = Shader.new()
		out.shader.code = code
		return out)


## A cascata que sai de `mouth` (metros, no chão do prédio) para o lado de fora e cai até a água em y = 0.
static func fall(mouth: Vector3) -> Node3D:
	var root := Node3D.new()
	root.transform = Transform3D(Basis(Vector3.UP, PI / 2 * signf(mouth.x)), Vector3(mouth.x, 0, mouth.z))
	var sheet := MeshInstance3D.new()
	sheet.mesh = _sheet(snappedf(mouth.y, 0.5))
	sheet.material_override = _paint("flow", FLOW)
	sheet.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	root.add_child(sheet)
	var foam := MeshInstance3D.new()
	var disc := PlaneMesh.new()
	disc.size = Vector2(WIDE * 2.6, WIDE * 1.9)
	foam.mesh = disc
	foam.material_override = _paint("foam", FOAM)
	foam.position = Vector3(0, 0.08, REACH + 0.5)
	foam.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	foam.visibility_range_end = 90.0
	root.add_child(foam)
	root.add_child(_mist())
	return root


static func _sheet(high: float) -> ArrayMesh:
	if _mesh.has(high):
		return _mesh[high]
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	const ACROSS := 6
	var base := 0
	for layer in 3:
		var reach := REACH * (0.72 + layer * 0.2)
		var wide := WIDE * (1.0 - layer * 0.16)
		for i in STEPS + 1:
			var t := float(i) / STEPS
			var y := high * (1.0 - t * t) # cai cada vez mais depressa
			var z := 0.3 + reach * t
			var flat := Vector3(0, reach, 2.0 * high * maxf(t, 0.04)).normalized()
			for k in ACROSS + 1:
				var u := float(k) / ACROSS
				var x := (u - 0.5) * wide * (1.0 + t * 0.35)
				tool.set_normal(flat)
				tool.set_uv(Vector2(u, t))
				tool.set_uv2(Vector2(layer + 1, 0))
				tool.add_vertex(Vector3(x, y, z - absf(u - 0.5) * 0.7))
		for i in STEPS:
			for k in ACROSS:
				var a := base + i * (ACROSS + 1) + k
				var b := a + ACROSS + 1
				for id: int in [a, b, a + 1, a + 1, b, b + 1]:
					tool.add_index(id)
		base += (STEPS + 1) * (ACROSS + 1)
	_mesh[high] = tool.commit()
	return _mesh[high]


static func _mist() -> GPUParticles3D:
	var mist := GPUParticles3D.new()
	mist.amount = 26
	mist.lifetime = 2.6
	mist.preprocess = 2.6
	mist.position = Vector3(0, 0.3, REACH + 0.6)
	mist.visibility_aabb = AABB(Vector3(-5, -1, -4), Vector3(10, 7, 9))
	mist.visibility_range_end = 60.0
	mist.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	mist.process_material = Shared.once("arcane_mist", func() -> ParticleProcessMaterial:
		var way := ParticleProcessMaterial.new()
		way.emission_shape = ParticleProcessMaterial.EMISSION_SHAPE_BOX
		way.emission_box_extents = Vector3(WIDE * 0.6, 0.1, 0.5)
		way.direction = Vector3(0, 1, 0.35)
		way.spread = 32.0
		way.initial_velocity_min = 0.7
		way.initial_velocity_max = 1.9
		way.gravity = Vector3(0, -0.35, 0)
		way.scale_min = 0.7
		way.scale_max = 1.7
		var fade := Gradient.new()
		fade.colors = PackedColorArray([Color(1, 1, 1, 0), Color(1, 1, 1, 0.3), Color(1, 1, 1, 0)])
		fade.offsets = PackedFloat32Array([0.0, 0.25, 1.0])
		var ramp := GradientTexture1D.new()
		ramp.gradient = fade
		way.color_ramp = ramp
		return way)
	mist.draw_pass_1 = puff_mesh()
	return mist


static func puff_mesh() -> QuadMesh:
	return Shared.once("arcane_puff", func() -> QuadMesh:
		var puff := QuadMesh.new()
		puff.size = Vector2(1.6, 1.6)
		var paint := StandardMaterial3D.new()
		paint.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		paint.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		paint.billboard_mode = BaseMaterial3D.BILLBOARD_PARTICLES
		paint.vertex_color_use_as_albedo = true
		paint.albedo_color = Color(0.9, 0.96, 1.0, 1.0)
		var soft := GradientTexture2D.new()
		soft.fill = GradientTexture2D.FILL_RADIAL
		soft.fill_from = Vector2(0.5, 0.5)
		soft.fill_to = Vector2(0.5, 0.0)
		var round := Gradient.new()
		round.colors = PackedColorArray([Color(1, 1, 1, 1), Color(1, 1, 1, 0)])
		soft.gradient = round
		paint.albedo_texture = soft
		puff.material = paint
		return puff)
