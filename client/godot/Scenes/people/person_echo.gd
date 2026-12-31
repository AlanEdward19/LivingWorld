extends MeshInstance3D
## #1361: a pessoa parada num instante, por fora dela: a mesma malha, o mesmo material e as mesmas cores, com uma cópia dos ossos de agora.
## Nada é remontado. Quem pede é dono: põe no mundo, troca o material se quiser, e apaga.

var _skel := RID()


static func of(fig) -> MeshInstance3D:
	var out: MeshInstance3D = load("res://Scenes/people/person_echo.gd").new()
	out.mesh = fig.mesh_node.mesh
	out.custom_aabb = fig.mesh_node.custom_aabb.merge(fig.ground_box) # quem guarda a caixa para outros instantes também a usa no chão
	out.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	for key in fig.form.paint:
		out.set_instance_shader_parameter(key, fig.form.paint[key])
	out.set_instance_shader_parameter("aura", fig.mesh_node.get_instance_shader_parameter("aura"))
	out._skel = fig.rig.copy()
	RenderingServer.instance_attach_skeleton(out.get_instance(), out._skel)
	return out


func _notification(what: int) -> void:
	if what == NOTIFICATION_ENTER_TREE and _skel.is_valid():
		RenderingServer.instance_attach_skeleton(get_instance(), _skel)
	elif what == NOTIFICATION_PREDELETE and _skel.is_valid():
		RenderingServer.free_rid(_skel)
