# Cliente Godot: controles

> Parte do [README](../README.md).

## Controles (#1308)

**E** = o que está na minha frente · **Tab** = quem eu sou (observando: o mundo) · **Esc** = o jogo. Todas as teclas e botões, menos o Esc, trocam
em Opções > Controles; a tela, a ajuda («?») e as dicas leem a tecla de verdade (`Scenes/play_prefs.gd`) e só dizem o que vale agora.

| Situação | Ação | Teclado e mouse | Controle |
| --- | --- | --- | --- |
| Andando | andar · olhar | WASD · mouse | analógicos |
| | correr · supervelocidade | Shift · 2 toques acendem, 2 apagam | L3 · 2 toques |
| | pular; ocupado: parar a ação; dois toques: voar, quem voa; no ar: cair | Espaço | A |
| | interagir · tudo o que dá para fazer ali | E · segurar E | X · segurar X |
| | usar o que está na mão: poder, forma ou coisa (não manda andar nem interage; o que não se desfaz pergunta antes: #1446) | clique | RT |
| | barra de atalhos: escolher; o mesmo número solta (#1452) | 1–9 · roda | direcional ←→ |
| | janela da pessoa (Mochila, Minha história, Carreira, Vida, Ficha) | Tab | Select |
| | câmera 1ª/3ª · trocar o ombro | C · segurar C | R3 · segurar R3 |
| | zoom · soltar o cursor | Alt + roda · apertar a roda | – |
| | tempo, se sozinho | F1 pausa, F2 a F7; observando, F8 a F12 são dia, semana, mês e ano por segundo e o máximo | direcional ↑↓ |
| | mapa · celular, onde há | M · T | Y · Select e Celular |
| | viajar no tempo · linhas do tempo, onde há | Tab e escolher · Esc e escolher | Select e escolher · Start e escolher |
| Em casa | construir e mobiliar · paredes | B · segurar E e escolher | segurar X e escolher |
| Briga | guarda · golpe | botão direito · clique com ela erguida, ou em quem já está na briga | LT · RT |
| | esquivar | Ctrl, com direção | B |
| Poderes | usar o da mão · roda, para pôr outro na mão | clique (segurar, nos que agem ou carregam segurando) · R | RT · RB |
| | concentrar (só quem tem) | segurar F | segurar LB |
| | esforço da supervelocidade (só a velocidade do corpo; o mundo fica sempre no mais devagar) | roda do mouse | direcional ↑↓ |
| Voando | decolar | 2 toques em Espaço | 2 toques em A |
| | subir · descer (até o chão, pousa) | segurar Espaço · Ctrl | segurar A · B |
| | esquivar no ar | guarda + Ctrl | LT + B |
| Menus | andar · escolher · voltar | setas ou mouse · Enter ou clique · Esc | direcional · A · B |
| | trocar de aba | Q/E | LB/RB |
| Comprar | girar · pôr · cancelar | Q/E · clique · botão direito | LB/RB · A · B |
| Observando | mover · girar · zoom | WASD ou arrastar com o direito · Q ou arrastar com a roda apertada · roda | analógicos · LT/RT |
| | ver · entrar | clique · duplo clique | A · A de novo |
| | ação principal da ficha · todas | E · segurar E | X · segurar X |
| | seguir (no espaço: voltar) | F | Y |
| | próximo acontecimento · só assistir | Espaço · segurar | RB · segurar |
| | camadas do mapa · janela do mundo | C · Tab | LB · Select |
| | andar do prédio | Shift + roda, ou ▲▼ na tela | direcional ↑↓ |
| Sempre | menu, fechar · ajuda | Esc · ? | Start · Start e Ajuda |

- **Dois toques em Espaço** só pedem voo a quem tem poder de voo (por dado); o primeiro já é um pulo comum, sem espera. No ar, outro toque duplo não
  derruba ninguém: pousar é descer até o chão.
- **Quem já tinha trocado teclas** fica com elas. A ação nova que perdeu a tecla vai para uma livre, e o aviso da primeira entrada diz qual
  (`Scenes/keys_notice.gd`); **Voltar às minhas teclas antigas** preenche os **atalhos diretos** (mochila, metas, paredes, lista…), que nascem
  sem tecla. Quem aperta uma tecla aposentada lê onde aquilo está, até três vezes.
- **N e H** não são tecla de fábrica de nada, e são as últimas a receber uma ação que perdeu a tecla (`PlayPrefs.FAR`): o dono as acha ruins de alcançar.
- **Dicas**: no máximo quatro, do momento (andando, em casa, briga, voo, ocupado), com o símbolo do último aparelho usado; as aprendidas saem.
- Disputa de tecla só conta entre ações da **mesma situação** (`PlayPrefs.clash`; teste `tests/test_controls_1308.gd`).

## O que cada parte faz

| Ação | Tecla / mouse |
| --- | --- |
| Quem observa (#1190) | a **barra** tem cinco controles: ◀ Mundo, o nome do lugar (abre a ficha da cidade), pausa, velocidade e **☰ Menu**; a **ficha** tem dois botões: a ação principal e **Mais ▾**. **E** faz a ação principal e, segurado, abre o Mais. O menu traz as camadas do mapa, pessoas, acontecimentos, pessoa nova, só assistir, avançar o tempo e console (só admin), som, ajuda e pausa (`Scenes/observer_menu.gd`, `Scenes/sheet_actions.gd`) |
| Subir ao espaço (#689) | afastar a roda além do fim do mapa, ou **☰ › Subir ao espaço** · Esc volta para casa ([cosmos.md](cosmos.md)) |
| Entrar na cidade | zoom até a escala de cidade, ou duplo clique na cidade · sair: afastar ou ◀ Mundo |
| Prédio | clique abre a ficha (tipo, andares, preço, quem está dentro) · duplo clique ou botão Entrar entra (andares: Shift + roda, ou ▲▼) · Esc sai |
| Pessoas | **Tab** › Pessoas (segue a cidade em foco) · clique num NPC, também dentro do interior |
| Ficha (inspetor) | um painel à direita para pessoa, prédio, cidade, processo, lavoura, animal, bando, espólio, objeto inventado, mobília, trabalho, casa e evento; lê `GET /entities/{kind}/{id}` (nome real, vínculos, história recente); atualiza sozinho; links (mãe, pai, cônjuge, todos os filhos, casa, trabalho e o prédio dele, dono, moradores, trabalhadores, envolvidos), também em Mais › Ver a ficha de · em pessoa observada, o motivo do que ela faz (o termo que mais pesou na decisão do motor) · Mais › Voltar para… · Esc ou clique no chão fecha |
| Direção | **Espaço** pula para o próximo evento (câmera no lugar, ficha aberta, segue quem está envolvido) · segurado, o modo assistir (acompanha sozinho o evento mais novo ainda não visto; sem evento, alguém na rua fazendo algo) · linha do tempo "Acontecimentos" (embaixo, clicável) |
| Seguir | F, ou Seguir na ficha (pessoa, casa ou cidade); continua ao trocar de escopo, entrar num prédio e sair da cidade |
| Janelas | cérebro, narrativa, economia, tecnologias e console convivem: encaixam lado a lado (ou em cascata) · arraste pelo título para soltar · Esc fecha a da frente · jogando, Esc fecha a janela da pessoa antes de abrir a pausa (#436) · a dica do mouse sai ao abrir janela e volta quando o mouse se mexe · com o minimapa aberto, a lista começa abaixo dele |
| Cérebro do NPC | segurar E › O que pensa abre o painel das decisões do NPC selecionado: linha do tempo + fluxo Estímulo → Ponderação → Decisão · Vigiar retém o rastro inteiro · **E se…?** simula a decisão com outros estímulos (nada é gravado) · Esc fecha |
| Conversar | segurar E › Conversar pede a conversa; o NPC pode recusar (ocupado, hostil, indisponível) · Enter envia · Esc encerra · no modo jogador, 1–9 escolhem a fala que o motor oferece (a esmaecida diz por quê) e Enter abre o texto livre (#455) |
| Narrativas | Mais › Biografia na ficha da pessoa · Crônica na ficha da cidade (mês/ano/década) · **Tab** › Histórias lista os relatos que circulam, com a confiança de cada um · Mais › O que a cidade acredita (crenças distorcidas e a distância do fato) · Esc fecha |
| Jogar | E na ficha (Jogar com esta pessoa) toma o NPC selecionado em **3ª pessoa** (o mouse olha só de mexer). **WASD** anda pelo controle local que prevê com a regra de chão do motor (máscara `GET /players/{id}/ground`; só a célula cheia de gente barra) e converge reaplicando o que o motor ainda não viu (#248), **E** faz a ação principal sob a mira (anel no alvo); segurado, abre a roda (1–9), que em casa traz também comprar (#264: câmera de cima, catálogo do motor, fantasma verde/vermelho; pausa o tempo) e as paredes. A carreira mostra emprego, desempenho, contas e vagas (#263, [careers-and-bills.md](../../../docs/domain/careers-and-bills.md)). Dentro de um prédio a casa entra em foco no lugar do prédio, **no mesmo mundo** (#249): a cidade segue desenhada e viva em volta (só o prédio em foco sai), a figura é a mesma da rua, a casa tem assinatura própria (assinada ao chegar na porta) e a parede entre a câmera e o corpo fica translúcida. Recusa vira aviso discreto com o motivo do motor (#228). Andando para fora da cidade (ou de volta) o escopo troca na borda e a câmera segue um ponto de apoio na posição do corpo até o boneco chegar (#237); a dica de fonte/mata some assim que o corpo passa do alcance que o motor diz |
| Quem joga (#1189, #1308) | em repouso, **três botões** no canto: pausa, velocidade e **☰** (a janela da pessoa, `Scenes/person_window.gd`): abas Mochila, Metas, Carreira, Vida e Ficha, que reabre na última; no alto, o que só existe às vezes (trocar de pessoa, livre-arbítrio, mente, viajar no tempo) e a fila de ações, cada uma com o seu ✕. A Ficha tem **Fixar na tela**, que vale também na luta. O botão da velocidade abre a lista: velocidades do motor, dormir até descansar ou até uma hora, crescer, acordar. Cada **dica de tecla** sai depois de três usos, e a faixa volta por 10 s quando se aperta uma tecla que não faz nada (`Scenes/player_menu.gd`, `Scenes/key_lessons.gd`, `Scenes/fight_focus.gd`) |
| Sandbox do casal (#252) | o período `sandbox-casal` saiu do menu (#1435): um mundo salvo dele abre em Meus mundos, e os roteiros o criam pelo id; "Trocar para …" (**Tab**, ou na pausa) passa a conduzir a outra pessoa da casa: o motor solta a de antes sem ela sumir e a câmera desliza até a nova; ver [docs/domain/sandbox.md](../../../docs/domain/sandbox.md) |
| Barra de atalhos (#1452) | nove espaços, sempre à vista jogando: os poderes sem tecla própria, o que ele leva e as formas entram sozinhos; o que se ganha entra no primeiro vazio e o que acaba fica apagado até voltar. **Tab** › Mochila arruma: arrastar, ou apontar e apertar o número; o botão direito tira. Fica com o personagem, no mundo salvo (`Scenes/hotbar.gd`). A roda do mouse tem um dono por vez: janela, zoom, supervelocidade ou barra (`Scenes/wheel_turn.gd`) |
| Tempo e paredes (#260) | **F1** pausa, **F2**–**F7** pela lista de velocidades que o motor declara, e o pulo (`speeds`; a ajuda e a faixa de teclas a repetem, #436) ou a lista no botão da velocidade: velocidade do tempo, só sozinho no mundo, o motor valida (recusa em frase de jogador) · segurar E › Mudar as paredes alterna paredes cortadas / inteiras / baixas (#453: no corte só fica inteira a parede atrás do corpo visto da câmera; a câmera de dentro fica 1,2 m acima do topo das paredes e, com vizinho colado ou a borda da casa atrás, gira o braço para o lado aberto em vez de encurtar; passo `wallcover` mede a tela coberta) · luz dos abajures à noite, barras com número, ícone e seta de tendência, aviso "Terminou: …" ao fim de um uso; ver [docs/domain/sandbox.md](../../../docs/domain/sandbox.md) |
| Entorno e luz (#258) | a rua pavimentada e a calçada vêm da camada `Roads` (superfície do motor); o quintal limpo, de `clear` em `GET /world/trees` (sem árvore onde o motor não aceita); o abajur acende só se o motor diz que a luz está ligada (índice da peça em `lit` do retrato e `lights` do delta do interior); usos Ligar/Desligar na roda do objeto. Passos de captura: `goto:X,Y`, `skip:S`, `speed:N`, `delta:MS`; ver [docs/domain/sandbox.md](../../../docs/domain/sandbox.md) |
| 5º passo de jogo (#268) | ler o jornal abre as vagas na roda com "Candidatar-se" (o corpo vai ao empregador pelo "ir até" e o resultado vem em aviso) · faixa "⏸ Tempo pausado (menu aberto)" quando a roda pausa · o alto da janela da pessoa liga e desliga o livre-arbítrio do corpo (`career.freeWill`) e o aviso `need-critical` desce o tempo · entrega com a hora do motor ("chega amanhã às 08:12") e "Ir à loja" na roda · "Chamar"/"Esperar terminar" no menu social de quem está num móvel · realce suave no chão do corpo conduzido visto de cima (`npc_actor.set_legible`) e câmera de rua colada em parede sobe até `STREET_VIEW_M` do corpo; ver [sandbox.md](../../../docs/domain/sandbox.md) · #298: **Sair ▸** na roda de casa (mercado com a lista, posto), a ida fora do mapa no cartão e na cena, "Casa e compras" na aba Carreira, freezer e peça quebrada; ver [groceries.md](../../../docs/domain/groceries.md) |
| Console de admin | só com `LW_ADMIN_TOKEN` (o lançador já define): Aspas (acima do Tab no teclado brasileiro) ou ☰ › Console do mundo · abas Mundo (pausa com motivo e teto, retomar, velocidade), Busca (abre a ficha) e Auditoria · a barra do topo avisa todos quando o mundo está pausado |
| Economia | Mais › Tesouro na ficha da cidade (saldo e barras de entrou/saiu por mês) · Mais › Vendas do local de trabalho na ficha de quem tem emprego (dia, recurso, quantidade, valor) · Esc fecha |
| Tecnologias | Mais › Tecnologias da cultura na ficha da pessoa (só aparece se a cultura já descobriu algo): chave, adoção e eixos ritmo/carga/alcance · Esc fecha |
| Moradores anônimos | na ficha da cidade, Mais › "Conhecer um dos N moradores anônimos" (pool agregado): abre a ficha anônima com "Ver em detalhe", que materializa o morador |
| Ler a cidade (AD-177, AD-181) | tudo junto em **C** (ou ☰ › Camadas do mapa), com a marca do que está ligado, mais os nomes dos lugares e o minimapa · **raio-x** (todos os prédios translúcidos, telhado quase some, continuam clicáveis) · **planta baixa** (lotes, ruas por superfície e uso, obras com barra, acessos, reserva do traçado como traço, **pessoas como pontos** — amarelo = andando pela rota; clique abre a ficha; Esc fecha) · **mapa de calor** do pisoteio (chão 3D e planta) · clicar de novo no mesmo ponto pega o prédio de trás · rótulo do prédio de perto (zoom ≤ 11) · clique numa rua abre a ficha dela; no quintal, a do prédio |
| Ver embaixo do chão (#308, mundo com relevo) | **C** › Corte do chão: corte do chão na linha para onde a vista olha (W/S movem a linha, arrastar move, rodinha aproxima, o mouse diz a camada e a fundura) · clique na mina abre o corte na frente de lavra · **C** › Gruta por dentro ou clique na boca: gruta por dentro (WASD, Shift corre, botão direito olha) · **Esc** volta |
| Orientação | passe o mouse (dica com ação, alvo e corpo visível; o prédio que tapa o que está sob o mouse fica translúcido até 2 s depois do último movimento, #641) · minimapa (clique/arraste) · avisos de eventos e marcador no mapa para evento com lugar (clicável, some em 30 s) · processos com barra de progresso |
| Crime | evento no mapa e na ficha (autor, vítima, caso, desfecho), sem cena nem animação; `recordOnly` (violência sexual, doméstica e contra criança) mostra **só o registro**, nunca o texto narrado (aviso, linha do tempo, dica e ficha) |
| Som | ambiente procedural com fade ao trocar de período, som da ação do NPC selecionado (catálogo `assets.json`) · **Tab** › Tempo › Som silencia |
| Relógio | pausa e velocidades na barra; avançar uma hora ou um ano em ☰ › Avançar o tempo (só admin); o céu segue a hora do mundo |
| Poderes (#692) | só com poder no corpo; o que não dá para usar diz por quê na barra; sem poder, R, F e o voo não fazem nada nem aparecem. Opções > Controles ajusta o tempo dos dois toques e permite alternar a corrida em vez de segurar ([poderes](poderes.md)) |
| Linhas do tempo (#695, #1167) | Usar o poder que atravessa (ou **E → Concentrar-se em …** com o objeto nas mãos) abre a régua dele: clique ou arraste, roda = zoom, ←/→ um dia gravado, PgUp/PgDn um fato, Home/End · **segurar** Enter, a tecla dos poderes ou o botão abre a passagem, **soltar** desiste · **Tab** › Viajar no tempo, ou a pausa: o diário do que ele sabe · sem corpo, quem criou o mundo: **Aspas → Linhas do tempo** |
| Tela na luta (#929) | golpe dado ou recebido, guarda, poder em uso ou forma que acaba: ficam só saúde, necessidade na linha vermelha, poderes, mira, relógio e avisos; 10 s depois do último, volta tudo · **Fixar na tela**, na Ficha, deixa tudo à vista · Opções > Geral desliga (`Scenes/fight_focus.gd`) |
| Teclas trocadas (#574, #1308) | Opções > Controles troca teclado, mouse e controle, em grupos (corpo, briga, poderes, observando): a tecla de outra ação da mesma situação troca as duas e diz isso; só o Esc e as teclas do sistema são reservados; "Restaurar teclas padrão" volta tudo |
