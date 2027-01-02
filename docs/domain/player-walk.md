# Andar do jogador (#248, M1 da fatia jogável #246)

O corpo conduzido anda solto, em frações de célula, à velocidade real do corpo (AD-197k). Desde o #248 quem anda é o
**motor**: o cliente prevê e corrige, nunca decide. Código: `Simulation/Players/PlayerWalk.cs`, `PlayerWalkSystem.cs`,
`PlayerGround.cs`; cliente: `player_hud.gd`, `player_body.gd`, `ground_grid.gd`.

## Motor: o rumo mantido anda a cada tick
- `walk {dx, dy, run, wseq}` só **muda o rumo** (milésimos) e numera o comando. Com tempo fino, o motor agenda UM evento
  `player-walk` por corpo (`FinePose.PumpMs`), que a cada tick anda o corpo pelo rumo e agenda o seguinte.
- Para sozinho (rumo zerado) se: o cliente fica `PlayerRules.WalkIdleStop` sem comando (1 s reais × escala), o corpo ocupa-se
  (ação longa), perde o dono, ou o tempo deixa de ser fino (salto de tempo e sono acelerado: não anda sozinho).
- Sem tempo fino (cenários de hora em hora) vale o de antes: anda o tempo decorrido desde o comando, no máximo `WalkHold`.
- Determinístico: tudo em milésimos, tempo de mundo, evento no agendador. Só corpo de jogador paga; custo por NPC-tick igual.
- O laço do relógio anda por prazo (`LoopPacer`): ciclo longo não atrasa o mundo contra o relógio real.

## Pose e reconciliação
- A pose devolve `fx/fy`, `speedMps`, `seq` (último `wseq` aplicado) e `atMs` (instante de mundo). Contrato só aditivo.
- O cliente guarda os últimos comandos (`seq`, rumo, instante). Ao chegar a pose do comando `seq`, ele a põe no instante
  de meia ida e volta atrás e **reaplica** os comandos que o motor ainda não viu, com a mesma regra de chão
  (`_engine_now`); o corpo converge aí aos poucos (`reconcile_to`); erro > 2 células salta (teleporte do motor).

- `GET /players/{id}/pose` (canal: `pose`) devolve a mesma pose sem mandar nada: não anda, não para e não entra no registro. O cliente a
  usa quando o motor leva o corpo sem ordem (#956).

## Colisão: uma regra só
- `GET /players/{id}/ground?r=N` (canal: `ground`) devolve a máscara de passos ao redor do corpo: por célula, um bit por
  vizinha (`(dy+1)*3+(dx+1)`). É `PlayerGround.TerrainRefusal` (a mesma do passo do motor): fora do mapa, parede, só entra e
  sai pela porta a partir da soleira, entre prédios nunca, andar de cima só dentro do prédio, canto de parede na diagonal.
- O cliente anda em trechos de 0,25 célula como o motor, desliza pelo eixo livre e consulta a máscara a cada troca de
  célula; sem a máscara (ainda não chegou) usa o controle antigo. Com o #226 a parede virou aresta e só o
  motor mudou: a máscara acompanha ([house-rooms.md](house-rooms.md)).
- Gente: sem desvio nem lentidão por geometria. Só a célula cheia (`crowdLimit`, `PlayerRules.CellCrowd`) barra, como no motor.
- Desde o #226 a parede é aresta: o passo é barrado pela aresta (de fora ou de cômodo), não pela célula; motor e painel desenhado concordam.

- **Cerca do quintal** (#684): o passo que cruza a cerca é recusado nos dois sentidos (`PlayerGround.GroundRefusal` = terreno + `StreetRoutes.FenceBetween`,
  a cerca que o morador contorna), menos no portão de `lot.gates`; a máscara diz o mesmo. A conversa por cima dela segue valendo. No cliente
  o corpo desliza pela cerca, pelos mourões e pela folha desenhados (`ground_renderer.fence_rects`), sem conta por quadro com a vizinhança parada.
- **Pulo** (#1441): a altura (`PlayerJump.RiseM`) sai do músculo, do tamanho, do sono, da saúde, da carga e do embalo, que em supervelocidade chega ao triplo; o tempo no ar sai dela, no relógio de quem pula: o mundo devagar não o segura no alto (#1361).
  No meio do pulo a máscara abre a cerca a quem a alcança (`ReachM`: o que sobe mais as pernas encolhidas, até 0,3 s depois do voo), e o cliente tira essa cerca do desvio; mourão, folha
  do portão, casa e carro continuam barrando. Cansado, ferido ou carregado demais, a cerca barra também no pulo, e a frase da tela manda ao portão.
- **Quem empurra** (#1448): se o desenho já segura o corpo (cerca, poste, móvel), o cliente manda o rumo pedido com `push`: o corpo não anda, e a pose diz em `barred` o que há ali.
  No ar, só a cerca do rumo pedido deixa de segurar (`PlayerGround.OverFence`): móvel, poste e folha do portão seguram igual. Soltar a tecla manda parar na hora.
- **Preso** (#1448): num vão da rua de onde este corpo não sai andando, por uma porta nem pulando (`PlayerGround.WayOut`), empurrar o solta para o ponto mais perto a que se vai por chão
  aberto, por cima de cerca ou rente a carro, com quem leva nos braços; nunca por trás de uma casa nem para fora da cela. O desnível do chão nunca barra o passo.

## #271: a sessão que sobrevive (AD-242)
Fechar o cliente sem sair não prende o corpo. O hospedeiro (`PlayerPresence`, camada de API, relógio real, fora do motor e do hash) conta canal aberto e qualquer pedido do jogador; sem sinal por `Players.SessionDeadAfterSeconds` (dado, 45 no sandbox; ausente = 120 s, `PlayerRules.DefaultSessionDeadAfterSeconds`, e 0 = nunca solta, #225) o laço manda o comando `Release` (`PlayerService.ReleaseDead`: a pessoa volta à vontade do motor, casa e emprego ficam, nunca some; entra no registro e no replay). `Incarnate` do mesmo jogador no mesmo corpo é idempotente: reconectar com a mesma identidade recupera o corpo; outro jogador segue com 409. O cliente local manda o id que guardou em disco (`POST /sessions {playerId}`, só com o token não exigido; em servidor público a identidade é sempre a do servidor), então a próxima execução volta ao mesmo corpo (provado ao vivo: kill -9 do Godot, 409 de outro jogador, mesma identidade volta, e solto aos ~45 s). Depois de reiniciar a API quem nunca foi visto começa a contar na primeira conferência. O passo de captura `until` conta horas de mundo (limite 72 h, 3º termo muda), nunca tempo real.
#272: `PlayerDiary.ControlledSince` é o começo da posse SEGUIDA: reconectar (queda do cliente, "Continuar") sem sair, ser solto ou trocar de corpo não zera o que o jogador fez; o diário diz o uso ("Usou: Estudar no computador") e não "Agiu".

Quem encarna num personagem criado chega na rua (#225, AD-333): `ArrivalSpot` põe o corpo na célula livre mais perto da soleira da casa da família, senão da pensão, senão do prédio do largo, e `PlayerStart.Facing` diz o rumo da porta para fora (o app vira o olhar para a rua). Quem sai do agregado aparece pela mesma regra. Quem assume uma pessoa que já existe fica onde ela está; a pose fina de quando o corpo foi solto vai para onde o motor o levou (`PlayerSettle.FineToBody`).
