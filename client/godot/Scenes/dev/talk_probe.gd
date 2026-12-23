extends RefCounted
## #631/#658: a conversa do corpo na tela, medida. `measure` diz, em px da tela, se quem conversa com o corpo está inteiro no quadro e a
## quantos px das bordas do painel, se o painel cobre o corpo de quem joga, se o realce/anel do corpo aparece e se o rótulo do andar cruza o
## painel. `talk_near` abre a conversa como no jogo: com quem mora junto e está mais perto, indo até a pessoa e puxando conversa pelo E (o
## motor valida o alcance). Só medição e gravação (passo `talkhome`, `talkframe`) e os testes; o jogo não depende disto.

const Grid := preload("res://Scenes/grid.gd")

const BODY_M := 1.7 ## altura do corpo de escala 1 (o adulto mediano da câmera, 170 cm)
const HALF_W_M := 0.25 ## meia largura do corpo (ombros)
const REACH_POLL_S := 0.5
const REACH_TRIES := 40 ## ~20 s de caminhada até ficar ao lado


## O retângulo na tela da caixa do corpo (pés à cabeça, ombro a ombro); vazio se algum canto está atrás da câmera.
static func body_rect(camera: Camera3D, actor: Node3D) -> Rect2:
	if camera == null or actor == null or not actor.is_inside_tree():
		return Rect2()
	var base: Vector3 = actor.global_position
	var k: float = actor.global_transform.basis.get_scale().y
	var tall := Grid.units(BODY_M) * k
	var half := Grid.units(HALF_W_M) * k
	var rect := Rect2()
	var first := true
	for x in [-half, half]:
		for z in [-half, half]:
			for y in [0.0, tall]:
				var corner := base + Vector3(x, y, z)
				if camera.is_position_behind(corner):
					return Rect2()
				var at := camera.unproject_position(corner)
				rect = Rect2(at, Vector2.ZERO) if first else rect.expand(at)
				first = false
	return rect


## Px entre dois retângulos (a menor folga entre as bordas); negativo quando se cruzam.
static func gap(a: Rect2, b: Rect2) -> float:
	var apart := maxf(maxf(b.position.x - a.end.x, a.position.x - b.end.x), maxf(b.position.y - a.end.y, a.position.y - b.end.y))
	if apart >= 0.0:
		return apart
	return -minf(minf(a.end.x - b.position.x, b.end.x - a.position.x), minf(a.end.y - b.position.y, b.end.y - a.position.y))


static func measure(app: Node) -> Dictionary:
	var out := {"open": false}
	var talk = app.conversation
	if talk == null or not talk.is_open:
		return out
	out.open = true
	var camera: Camera3D = app.rig.camera
	var view: Rect2 = camera.get_viewport().get_visible_rect()
	var panel: Rect2 = talk.get_global_rect()
	var own: Node3D = app.player_actor() if app.player_hud != null and app.player_hud.is_active else null
	var other: Node3D = _actor(app, talk.npc_id)
	var them := body_rect(camera, other)
	var me := body_rect(camera, own) if app.rig.mode != app.rig.FIRST else Rect2()
	out.view = view
	out.panel = panel
	out.partner = them
	out.partner_drawn = other != null and other.is_visible_in_tree()
	out.partner_in_view = them.size != Vector2.ZERO and view.encloses(them)
	out.partner_gap = gap(them, panel) if them.size != Vector2.ZERO else -INF
	var head := Vector3.INF
	if other != null and other.is_inside_tree():
		head = other.global_position + Vector3.UP * Grid.units(BODY_M * 0.93) * other.global_transform.basis.get_scale().y
	var head_at: Vector2 = camera.unproject_position(head) if head != Vector3.INF and not camera.is_position_behind(head) else Vector2.INF
	out.head_in_view = head_at != Vector2.INF and view.has_point(head_at) # o rosto de quem fala (na 1ª pessoa, de perto, o corpo inteiro não cabe)
	out.head_gap = gap(Rect2(head_at, Vector2.ZERO), panel) if head_at != Vector2.INF else -INF
	out.body = me
	out.pair_gap = gap(them, me) if them.size != Vector2.ZERO and me.size != Vector2.ZERO else -INF # #665: os dois corpos sem um tapar o outro
	out.body_in_view = me.size != Vector2.ZERO and view.encloses(me)
	out.least_tall = minf(them.size.y, me.size.y)
	out.arm = app.rig.arm
	out.body_hits_panel = me.size != Vector2.ZERO and me.intersects(panel)
	var halo = own.get("_halo") if own != null else null
	var ring = own.get("_ring") if own != null else null
	out.halo = halo != null and is_instance_valid(halo) and halo.is_visible_in_tree()
	out.ring = ring != null and is_instance_valid(ring) and ring.is_visible_in_tree()
	var label: Label = app.stage.floor_label if app.stage != null else null
	out.floor_shown = label != null and label.is_visible_in_tree()
	out.floor_hits_panel = out.floor_shown and label.get_global_rect().intersects(panel)
	return out


static func line(m: Dictionary) -> String:
	if not m.get("open", false):
		return "talkframe: conversa fechada"
	return "talkframe: interlocutor_no_quadro=%s desenhado=%s folga_do_painel=%.0f px rosto_no_quadro=%s folga_rosto=%.0f px corpo_sob_painel=%s realce=%s anel=%s andar_visivel=%s andar_sob_painel=%s interlocutor=%s corpo=%s painel=%s tela=%s folga_do_par=%.0f px menor_altura=%.0f px corpo_no_quadro=%s braco=%.2f" % [
		m.partner_in_view, m.partner_drawn, m.partner_gap, m.head_in_view, m.head_gap, m.body_hits_panel, m.halo, m.ring, m.floor_shown, m.floor_hits_panel, m.partner, m.body, m.panel, m.view, m.pair_gap, m.least_tall, m.body_in_view, m.arm]


## A figura desenhada da pessoa (a da casa em foco, se ela está lá); o mesmo critério do app (`talk_actor`).
static func _actor(app: Node, id: int) -> Node3D:
	if app.has_method("talk_actor"):
		return app.talk_actor(id)
	if app.stage != null and app.stage.active:
		var inner = app.stage.interior_view.occupant_nodes.get(id)
		if inner != null and is_instance_valid(inner) and inner.is_visible_in_tree():
			return inner
	return app._actor_by_id(id)


## Quem mora junto e está mais perto do corpo (a figura desenhada); sem ninguém desenhado, o próximo da casa.
static func nearest_housemate(app: Node) -> int:
	var own: Node3D = app.player_actor()
	var best := -1
	var best_d := INF
	for mate in app.player_hud.housemates:
		var node: Node3D = _actor(app, int(mate.id))
		if own == null or node == null or not node.is_visible_in_tree():
			continue
		var d := own.global_position.distance_to(node.global_position)
		if d < best_d:
			best_d = d
			best = int(mate.id)
	return best if best >= 0 else int(app.player_hud.next_housemate().get("id", -1))


static func _can_talk(app: Node, id: int) -> bool:
	var reach: Dictionary = await app.api.player_reach(app.player_hud.player_id)
	if not reach.ok or not (reach.body is Dictionary):
		return false
	for offer in reach.body.get("offers", []):
		if String(offer.get("kind", "")) == "person" and int(offer.get("id", -1)) == id and "talk" in offer.get("verbs", []):
			return true
	return false


## O jeito do jogo: o corpo vai até a pessoa (o motor leva) e puxa conversa pelo E; o motor diz se ela está ao alcance e se aceita.
static func talk_near(app: Node) -> int:
	var hud = app.player_hud
	var mate := nearest_housemate(app)
	if mate < 0 or hud == null or not hud.is_active:
		return -1
	var name: String = app.registry.person_name(mate)
	for attempt in REACH_TRIES:
		if await _can_talk(app, mate):
			break
		if attempt == 0:
			await hud._go({"npcId": mate}, name, {})
		await app.get_tree().create_timer(REACH_POLL_S).timeout
	await hud.interact({"text": "Conversar", "kind": "person", "id": mate, "verb": "talk", "resource": -1})
	return mate
