extends RefCounted
## #536: a primeira fumaça, o primeiro lote de prédios, a primeira pessoa e a primeira pessoa de longe juntada (#527) da sessão compilam
## programas de desenho e montam as formas guardadas (partículas; o corpo dos prédios; o material com contorno de luz das figuras; a malha
## da multidão): 40–140 ms no quadro em que a cidade aparece. Ao nascer o jogo, atrás da
## tela de entrada, um de cada é desenhado um instante numa vista que não aparece (`booth`) e some: a troca de vista encontra tudo compilado. Nada disso é do
## mundo (sem id, sem estado do motor).
## #561: (1) um item por quadro e só em quadro folgado (`FrameCost.frame_usec`): antes, tudo num quadro de 150–200 ms junto da montagem
## da interface; (2) um tipo de material por quadro (cada programa novo custa ~50 ms mesmo com o cache de shaders do disco); (3) o programa
## de um material vive enquanto existir material do mesmo tipo: soltar os bonecos soltava o programa e a 1ª pessoa da cidade compilava de
## novo (27 ms); os materiais ficam guardados (`kept`), os nós somem; (4) também o 1º prédio de verdade (placa, janela acesa), a pessoa de
## perto (`set_detail(true)`: esqueleto, rosto, objeto na mão) e vestida, e a casa por dentro (texturas de piso e móveis, vapor).

const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const FarMerge := preload("res://Scenes/render/npc_far_merge.gd")
const Avenue := preload("res://Scenes/render/avenue_layer.gd")
const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")
const Props := preload("res://Scenes/npc_props.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const FurnitureModels := preload("res://Scenes/render/furniture_models.gd")
const UseFx := preload("res://Scenes/render/use_fx.gd")
const Feedback := preload("res://Scenes/feedback.gd")
const Damage := preload("res://Scenes/power/structure_damage.gd")
const CosmosWarm := preload("res://Scenes/cosmos/cosmos_warm.gd")
const EffectsWarm := preload("res://Scenes/render/prewarm_effects.gd")
const SkipVeil := preload("res://Scenes/skip_veil.gd")
const SpeedWarm := preload("res://Scenes/speed/speed_warm.gd")
const FirstDraw := preload("res://Scenes/render/first_draw.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

const SECONDS := 1.5
const BUSY_USEC := 12000 ## #561: quadro com mais que isto já medido (interface, cena) não recebe item do aquecimento…
const WAIT_FRAMES := 4 ## …por no máximo tantos quadros (o aquecimento acaba antes de a tela de entrada abrir)
const LIMIT_MS := 20000 ## #1361: numa máquina lenta, o que não coube até aqui compila quando aparecer: a vista não fica desenhando por trás do jogo
const SETTLED := "prewarm_settled"
const BEHIND := Vector3(0, 0, 12) ## atrás da câmera da vista escondida: a placa prepara, ninguém espera
const PEOPLE := "people_ready" ## o desenho das pessoas já existe
const HURRY := "hurry" ## alguém espera por ele: sem procurar quadro folgado
const NOTICE := "notice" ## quem mostra o aviso (texto vazio: tira)
const WHOLE := "whole" ## devolve por inteiro quem estava esmaecendo
const WAIT_MS := 60000 ## no máximo isto à espera, se algo der errado
const MAIN := "Prewarm" ## a vista do aquecimento do mundo
## O prédio do aquecimento (sem id do motor): 2×2 em dois andares, porta, paredes de pedra e madeira, chaminé; uma oficina acesa (placa).
const BUILDING := {"id": -1, "cell": Vector2i(-2, 0), "floors": 2, "type": -1, "footprint": [{"cell": Vector2i(0, 0), "material": 2},
	{"cell": Vector2i(1, 0), "material": 0}, {"cell": Vector2i(0, 1), "material": 1}, {"cell": Vector2i(1, 1), "material": 0}]}
const BUILDING_STATE := {"function": "workplace", "type_name": "Oficina", "lit": true, "workers": [1]}
## A pessoa vista de perto e vestida: adulta, com ofício (chapéu e ferramenta), carga, objeto na mão, grávida e com emoção no rosto.
const PERSON_OBS := {"age": 30, "sex": "Female", "profession_id": 0, "dominant": "joy", "pregnancy": 0.5,
	"carried": [{"resource_id": 1, "name": "trigo", "quantity": 3}], "held": {"design": -1}}
const OUTFIT := {"kind": "work", "color": "#7a5a3a", "dirt": 20, "condition": 80, "outer": {"kind": "coat", "color": "#4a5a6a", "dirt": 0, "condition": 100}}

static var kept: Array = [] ## materiais de cada tipo usado: o programa de desenho deles não é solto na sessão


## Começa o aquecimento (um item por quadro) e devolve o nó dele; `buildings` (opcional) desenha o prédio de exemplo.
static func run(camera: Node3D, labels, buildings: Node = null, notice := Callable()) -> Node3D:
	if camera == null or not camera.is_inside_tree():
		return null
	var holder := booth(camera, MAIN)
	holder.set_meta(NOTICE, notice)
	_drive(holder, steps(holder, labels, buildings))
	return holder


static func _say(holder: Node3D, text: String) -> void:
	var notice: Callable = holder.get_meta(NOTICE, Callable())
	if notice.is_valid():
		notice.call(text)


## O corpo novo que aguarda atrás da câmera não faz sombra: a do sol o desenharia mesmo dali.
static func _cast(people: Array, yes: bool) -> void:
	if people.is_empty() or people[0].skin == null or people[0].skin.fig == null:
		return
	people[0].skin.fig.mesh_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if yes else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF


## #1188: o mundo não abre com o desenho das pessoas por fazer (ele prenderia a tela com o mundo à vista). Volta na hora se já existe.
static func wait_people(holder) -> void:
	var until := Time.get_ticks_msec() + WAIT_MS
	while is_instance_valid(holder) and holder.is_inside_tree() and not holder.get_meta(PEOPLE, false) and Time.get_ticks_msec() < until:
		holder.set_meta(HURRY, true)
		await holder.get_tree().process_frame


## #1361: o lugar do aquecimento: uma vista de poucos pontos, com o mundo dela, que ninguém vê. Diante da câmera do jogo, quem assumia uma pessoa depressa via as peças e as
## letras no meio da sala. A vista copia o desenho da tela (suavização, ambiente, sol com sombra): o programa compilado é o mesmo.
static func booth(camera: Node3D, title: String, holder: Node3D = null) -> Node3D:
	var port := SubViewport.new()
	port.name = title
	port.size = Vector2i(32, 32)
	port.own_world_3d = true
	port.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	var screen := camera.get_viewport()
	port.msaa_3d = screen.msaa_3d
	port.screen_space_aa = screen.screen_space_aa
	port.use_taa = screen.use_taa
	port.use_hdr_2d = screen.use_hdr_2d
	port.use_debanding = screen.use_debanding
	var eye := Camera3D.new()
	port.add_child(eye)
	var sun := DirectionalLight3D.new()
	sun.shadow_enabled = true
	sun.rotation = Vector3(-0.9, 0.5, 0.0)
	port.add_child(sun)
	if holder == null:
		holder = Node3D.new()
	holder.name = "Shown"
	holder.position = Vector3(0, -0.5, -4)
	eye.add_child(holder)
	camera.add_child(port)
	return holder


## O ambiente da tela pode nascer depois do aquecimento: vale o de agora.
static func _same_air(holder: Node3D) -> void:
	var port := holder.get_viewport() as SubViewport
	if port != null and port.get_parent() is Node3D and port.get_parent().is_inside_tree():
		port.find_world_3d().environment = (port.get_parent() as Node3D).get_world_3d().environment


## #1188: de cima (isométrica) o jogo desliga a oclusão, e a placa desenha tudo por outro programa: a vista escondida mostra as mesmas peças também assim.
static func _other_air(holder: Node3D) -> bool:
	var port := holder.get_viewport() as SubViewport
	if port == null or not port.own_world_3d or port.find_world_3d().environment == null:
		return false
	var other: Environment = port.find_world_3d().environment.duplicate()
	other.ssao_enabled = not other.ssao_enabled
	port.find_world_3d().environment = other
	return true


## Os itens do aquecimento, na ordem (cada um ~10–60 ms, num quadro só dele).
static func steps(holder: Node3D, labels, buildings: Node = null) -> Array[Callable]:
	var out: Array[Callable] = []
	var people := [] # nascem no item delas (um aquecimento interrompido não deixa boneco solto)
	out.append(func():
		var person := NpcActor.new()
		people.append(person)
		holder.add_child(person)
		person.setup(-1, Vector2i.ZERO, 0, labels)
		person.position = BEHIND
		_unpick(person))
	out.append(func(): # vestida e com o corpo do motor (forma, chapéu, carga, barriga)
		people[0].apply_observable(PERSON_OBS)
		people[0].apply_outfit(OUTFIT))
	out.append(func(): people[0].set_detail(true)) # de perto: esqueleto, rosto, barba, ferramenta e objeto na mão
	out.append(func(): # #1188: o corpo novo dela: lê o molde, monta e envia uma malha, e a placa começa a montar o desenho da pele, da roupa e do cabelo
		if PersonSkin.on:
			PersonSkin.put_on(people[0])
		_cast(people, false))
	out.append(func(): # #1188: o mesmo corpo meio transparente (some perto da câmera e no limite da vista): outro desenho para a placa
		if PersonSkin.on:
			var ghost: Node3D = people[0].skin.echo()
			holder.add_child(ghost)
			ghost.global_transform = Transform3D.IDENTITY
			ghost.position = BEHIND
			for part: GeometryInstance3D in ghost.get_children():
				part.transparency = 0.5
			people.append(ghost))
	out.append(func(): holder.add_child(BuildingRenderer._smoke(Vector3.ZERO)))
	out.append(func(): holder.add_child(BuildingRenderer._smoke_at(PackedVector3Array([Vector3.ZERO, Vector3(0.5, 0, 0)]))))
	out.append(func(): # o corpo dos prédios em lote (cor por vértice) e os moldes de caixa e prisma (lidos da placa uma vez)
		var wall := MeshInstance3D.new()
		wall.mesh = BoxMesh.new()
		wall.material_override = Merge.body_material()
		wall.position = Vector3(-1, 0, 0)
		holder.add_child(wall)
		MeshArrays.indexed(wall.mesh)
		MeshArrays.indexed(PrismMesh.new()))
	# Um tipo de material por quadro (cada programa novo custa ~50 ms mesmo com o cache de shaders no disco; o prédio e a pessoa juntos
	# traziam 3–4 tipos num quadro só, 150–200 ms). Cores e números não contam: só o tipo (cor lisa, brilho, contorno de luz, sem luz…).
	out.append(func(): _swatch(holder, BuildingRenderer._shared_flat(Color("8a6a43")), 0))
	if buildings != null:
		out.append(func(): _swatch(holder, buildings.window_material, 1)) # janela acesa e lâmpada (brilho próprio)
	out.append(func(): _swatch(holder, NpcActor._rim_material(Color("c08a6a")), 2)) # a roupa e a pele (contorno de luz)
	out.append(func(): _swatch(holder, Props.material(Color.WHITE, true), 3)) # olhos e brilhos (sem luz)
	out.append(func(): _swatch(holder, FarMerge.material(), 4)) # a multidão de longe (cor no vértice e contorno)
	for glowing in [false, true]: # #214: o poste e a placa de perto, que se abrem diante da câmera
		out.append(func(): _swatch(holder, Avenue._street_paint(glowing, true), 4))
	for surface in ["planks", "tiles", "plaster", "wood"]: # a casa por dentro: piso, azulejo, reboco e madeira (textura no espaço do mundo)
		out.append(func(): _swatch(holder, InteriorView.surface_material(Color("c9b896"), surface), 5))
	for kind in ["wood", "fabric", "glass"]: # os móveis: veio, trama e vidro
		out.append(func(): _swatch(holder, FurnitureModels._mat(kind, Color("8a6a43")), 6))
	out.append(func(): _swatch(holder, UseFx._puff(0.2).material, 7)) # vapor, fumaça e espuma dos móveis em uso
	out.append(func(): _swatch(holder, Feedback.dust_mesh().material, 7)) # #1441: a poeira do passo e do pouso, à luz da cena
	out.append(func(): # #642: o balão de conversa (cor no vértice, sem luz, de frente para a câmera)
		var balloon := MeshInstance3D.new()
		balloon.mesh = Props.talk_balloon(3)
		balloon.material_override = Props.balloon_material()
		balloon.position = Vector3(-2.0 + 8 * 0.6, 0.8, 0)
		holder.add_child(balloon))
	out.append(func(): # #650: o contorno de cada chapéu (o cabelo achatado sob ele), medido uma vez antes do 1º chapéu da cena
		for kind in ["straw", "cap", "cloth", "helmet", "hood"]:
			Props.hat_shell(kind))
	out.append(func(): holder.add_child(_label(false))) # placa e "Z" do sono
	out.append(func(): holder.add_child(_label(true))) # nome e fala por cima de tudo
	var standing := []
	if buildings != null:
		out.append(func(): # o prédio peça a peça (peças, janela acesa, poste, placa) e o mesmo prédio mesclado (formas do lote)
			var shown: Node3D = buildings.make_building(BUILDING, BUILDING_STATE)
			_unpick(shown)
			shown.position = Vector3(-3, -1, -2)
			holder.add_child(shown)
			standing.append(shown))
		out.append(func(): # #1361: a parede ferida: a primeira batida de quem corre travava 100 ms compilando-a
			Damage.dress(standing[0], {"damage_pm": 1000}))
		out.append(func():
			var merged: Node3D = buildings.make_building(BUILDING, BUILDING_STATE)
			Merge.collapse(merged)
			merged.free())
	# #1188: o corpo novo nasceu no começo da lista, atrás da câmera da vista: a placa monta o desenho dele à parte, enquanto o resto do mundo
	# carrega. Aqui ele vem para a frente, e o quadro só espera o que ainda faltar, com o aviso já na tela.
	out.append(func(): _say(holder, FirstDraw.text()))
	out.append(func(): pass) # o aviso chega à tela antes do quadro que pode demorar
	out.append(func():
		if people.is_empty():
			return
		people[0].position = Vector3(1, 0, 0)
		if people.size() > 1:
			people[1].position = Vector3.ZERO)
	out.append(func(): _cast(people, true))
	out.append(func(): # #1188: a sombra do abajur é feita noutro molde que a do sol: sem isto, a primeira pessoa numa sala acesa travava a tela
		var lamp := OmniLight3D.new()
		lamp.shadow_enabled = true
		lamp.omni_shadow_mode = OmniLight3D.SHADOW_DUAL_PARABOLOID
		lamp.omni_range = 6.0
		lamp.position = Vector3(0.5, 1.5, 1.5)
		holder.add_child(lamp))
	out.append(func(): pass)
	out.append(func(): # pronto: quem espera para abrir o mundo pode abrir
		_say(holder, "")
		FirstDraw.done()
		holder.set_meta(PEOPLE, true))
	out.append(func(): # a pessoa de longe numa malha só (material da multidão e formas das peças guardadas)
		var far := NpcActor.new()
		people.append(far)
		holder.add_child(far)
		far.setup(-2, Vector2i.ZERO, 0, labels)
		far.position = Vector3(2, 0, 0)
		_unpick(far)
		far.set_far(true)
		FarMerge.new().refresh(far))
	out.append_array(EffectsWarm.steps(holder)) # #1320: folha, água, capim, pegada, blocos, feixe, borrão
	out.append_array(SpeedWarm.steps(holder, people)) # #1361: a corrida extrema e a rajada, que nascem no meio do jogo
	var veils := []
	for i in [0, -1]: # #1361: quem some ou volta aos poucos (`skip_veil.gd`) é outro desenho para a placa: a primeira pessoa a esmaecer travava 100 ms
		out.append(func():
			veils.append(SkipVeil.new())
			veils[-1]._fade(people[i], 0.5))
	holder.set_meta(WHOLE, func(): # #1188: no outro ambiente o corpo inteiro também precisa ser visto, não só esmaecendo
		for i in veils.size():
			veils[i]._fade(people[0 if i == 0 else -1], 1.0))
	out.append(func(): # e o que a pessoa do aquecimento não tem: a peça sem lista de índices e o nome
		var loose := MeshInstance3D.new()
		loose.mesh = SpeedWarm._loose()
		loose.material_override = NpcActor._rim_material(Color("c08a6a"))
		loose.position = Vector3(1.6, 0.8, 0)
		var shirt := MeshInstance3D.new() # #1396: a camisa de quem é visto sem o corpo novo (contorno e brilho próprio); a do aquecimento está sob o casaco
		shirt.mesh = NpcMesh.torso("male")
		var cloth := NpcActor._rim_material(Color("7a5a3a"))
		cloth.emission_enabled = true
		shirt.material_override = cloth
		shirt.position = Vector3(-1.6, 0.8, 0)
		for piece: GeometryInstance3D in [loose, shirt, _label(false), _label(true)]:
			piece.transparency = 0.5
			holder.add_child(piece))
	out.append_array(CosmosWarm.steps(holder)) # #689: os shaders do espaço, para o fim do zoom não travar a vila
	return out


## Um item por quadro; depois de `SECONDS` à vista guarda os materiais e solta os nós.
static func _drive(holder: Node3D, items: Array[Callable], limit_ms := LIMIT_MS) -> void:
	holder.add_user_signal(SETTLED)
	var until := Time.get_ticks_msec() + limit_ms
	for item in items:
		if Time.get_ticks_msec() >= until and (holder.get_meta(PEOPLE, false) or not holder.has_meta(NOTICE)): # #1188: quem espera pelas pessoas nunca fica sem elas
			break
		for wait in WAIT_FRAMES: # o quadro em que a interface ou a cena já montaram algo pesado fica para eles
			await holder.get_tree().process_frame
			if not is_instance_valid(holder):
				return
			(func(): if is_instance_valid(holder): holder.emit_signal(SETTLED)).call_deferred() # depois de todos os que acordam no quadro
			await Signal(holder, SETTLED)
			if FrameCost.frame_usec() < BUSY_USEC or holder.get_meta(HURRY, false):
				break
		if not is_instance_valid(holder) or not holder.is_inside_tree():
			return
		var started := Time.get_ticks_usec()
		_same_air(holder)
		item.call()
		FrameCost.add("prewarm", started)
	if not is_instance_valid(holder) or not holder.is_inside_tree():
		return
	await holder.get_tree().create_timer(SECONDS).timeout
	if is_instance_valid(holder) and _other_air(holder):
		for i in 8:
			if i == 4:
				holder.get_meta(WHOLE, func(): pass).call()
			await holder.get_tree().process_frame
			if not is_instance_valid(holder):
				return
	if is_instance_valid(holder):
		if holder.get_viewport().name == MAIN and Time.get_ticks_msec() < until: # aqueceu tudo: os do mundo anterior já não fazem falta (o dos poderes e o do céu só somam)
			kept.clear()
		keep(holder)
		var port := holder.get_viewport()
		(port if port is SubViewport else holder).queue_free()


## Guarda os materiais de tudo o que o aquecimento desenhou (o programa de desenho de cada tipo fica vivo na sessão).
static func keep(root: Node) -> void:
	for node in [root] + root.find_children("*", "", true, false):
		var found: Array = []
		if node is GeometryInstance3D:
			found.append((node as GeometryInstance3D).material_override)
			found.append((node as GeometryInstance3D).material_overlay)
		if node is MeshInstance3D and (node as MeshInstance3D).mesh != null:
			var mesh := (node as MeshInstance3D).mesh
			for surface in mesh.get_surface_count():
				found.append(mesh.surface_get_material(surface))
		if node is GPUParticles3D:
			found.append((node as GPUParticles3D).process_material)
			var pass_mesh := (node as GPUParticles3D).draw_pass_1
			if pass_mesh != null:
				for surface in pass_mesh.get_surface_count():
					found.append(pass_mesh.surface_get_material(surface))
		for material in found:
			if material != null and not kept.has(material):
				kept.append(material)


static func _swatch(holder: Node3D, material: Material, slot: int) -> void:
	var swatch := MeshInstance3D.new()
	swatch.mesh = BoxMesh.new()
	swatch.material_override = material
	swatch.position = Vector3(-2.0 + slot * 0.6, 0.8, 0)
	swatch.scale = Vector3.ONE * 0.2
	holder.add_child(swatch)


## O texto em pé (placa, nome): o material dele é do motor (um por combinação, guardado na sessão) e as letras são desenhadas aqui.
static func _label(over_all: bool) -> Label3D:
	var label := Label3D.new()
	label.text = "Oficina Ana 0123456789"
	label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
	label.pixel_size = 0.006
	label.font_size = 22
	label.outline_size = 8
	label.no_depth_test = over_all
	label.position = Vector3(0, 1.4 if over_all else 1.2, 0)
	return label


## Sem colisão: o boneco e o prédio do aquecimento não são achados pelo clique nem pelo corpo do jogador.
static func _unpick(root: Node) -> void:
	for body in root.find_children("*", "CollisionObject3D", true, false):
		body.get_parent().remove_child(body)
		body.free()
