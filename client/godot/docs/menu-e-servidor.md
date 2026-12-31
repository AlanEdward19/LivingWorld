# Cliente Godot: menu e o que vem do servidor

> Parte do [README](../README.md).

**Menu (AD-174, `Scenes/menu/`)**: título sobre uma vila do jogo girando (#575) · Continuar (só com mundo do jogador, AD-335; nome, ano,
pessoas) · Modo carreira (#1435, `career_screen.gd`: um cartão por vida pronta) · Mundo livre em passos (começo → nome e semente → pessoas → planta de `/worlds/preview`, que também vira o fundo 3D → resumo),
com Voltar/Avançar, barra e "Surpreenda-me"; "Personalizar" (mapa, vilas, prédios, famílias, retoques) é desvio opcional ·
carregamento por etapas reais · Meus mundos (jogar, apagar com confirmação pelo nome; o aberto diz à vista por que não se
apaga) · Opções em abas (#574, AD-395: **Geral** tamanho da interface, volume, efeitos, tremor, idioma só português com o aviso à vista; **Gráficos** tela cheia, vsync, resolução da janela, sombras, escala 3D e detalhe do espaço (#689); **Controles** sensibilidade e inversão do mouse, tamanho das legendas e teclas remapeáveis; tudo vale na hora e fica em `user://settings.cfg`) · Conta Claude (#329: se o servidor tem a conta do dono ligada para
conversar pelo Claude, o passo `ant auth login` e "Verificar de novo"; lê `GET /llm/status`, nunca token; ver [server.md](../../../docs/server.md)). Mouse, teclado (setas, Enter, Esc) e controle. No jogo: dicas da
primeira vez (6, puláveis, lembradas), **?**/F1 ajuda, **Esc** menu de pausa (pausa o tempo se o jogador pode).

**O que vem do servidor (AD-175)**: o cartão de cada lugar (`GET /periods` → `card`: nome, época, descrição, pessoas, vilas,
ofícios, tecnologia de partida; e em que entrada do menu fica); a lista de mundos
(`GET /worlds`: período, ano, aberto agora, quando foi jogado, origem `player`/`automatic`), que Continuar e Meus mundos usam
sem adivinhar; Renomear (`POST /worlds/{id}/rename`, o erro do servidor aparece no diálogo); as etapas da criação
(`POST /worlds/create/async` e `GET /worlds/create/jobs/{id}`, mostradas na tela de carregamento); "Salvar agora" na pausa
(`POST /world/save`, com "salvo pela última vez há…"); e o mundo criado ou aberto já rodando (`?startRunning=true`, só com o
token da sessão; o cliente não despausa mais por conta própria). Sons de interface (clique, foco, confirmar, voltar, erro)
gerados por código em `Scenes/menu/ui_sounds.gd`, no barramento Master (volume das Opções).

**#225 (AD-335)**: o mapa fala uma unidade só, metros pela escala do motor (`Grid.cell_meters`, 1,5 m por célula), do cartão
ao resumo e nos campos de Personalizar; o tamanho é o do lugar escolhido (o servidor manda), não um cartão repetido. A planta
desenha a vila e os locais de trabalho com legenda; o nome de cada tipo vem do período (`descriptors.locationType`: Lavoura,
Ferraria) ou do ofício que trabalha lá. Continuar só oferece um mundo que o jogador criou ou em que já entrou
(`played_worlds` em `user://settings.cfg`); o mundo sem nome ganha "<cidade> · <dia>" no servidor. No criador, a prévia do
boneco usa `lifeStage` (fase da vida pela regra do mundo) e o sexo da resposta, e `nameReads` dá o aviso (sem bloquear)
quando o nome escrito soa do outro sexo.

**#539 (AD-390)**: nenhum botão do título muda de lugar depois do 1º quadro (vaga fixa do Continuar; "Início rápido…" desativado
até o servidor responder). O botão do sandbox retoma o mundo do jogador daquele período e trava enquanto pede; "Novo" cria outro
("Sandbox: casal 2"). Meus mundos esconde o mundo `automatic` até o jogador entrar nele. A planta desenha os locais de trabalho
onde a criação os põe (`workplaces` de `/worlds/preview`: lote e células de cada prédio) e a água do mapa; lugares do menor ao
maior; Personalizar rola por dentro e cabe em 1280, 1600 e 1920. Passos de teste: `quick` (o botão) e `sandbox` (sempre novo).

**#106 (ADR-0070)**: no passo Começo, os pacotes de dado do servidor (`GET /packs`; `pack_picker.gd`): escolher um traz os que ele exige, o que
tem erro fica desligado com o motivo, e a prévia e a criação levam `packIds`. Servidor sem pacotes: a fileira não aparece. Sair do mapa larga a prévia em andamento (`droppable_request.gd`). Passo `pack:<id>`.
**#812**: os pacotes do período (`Packs` no cenário dele) começam marcados, no assistente e no início rápido; tirar todos manda `packIds` vazio. A fileira de lugares rola quando não cabe.

**#537 (AD-401)**: Criar mundo (assistente) pede 1× ao servidor logo depois de criar (só com o token da sessão; sem isso o mundo
corria no ritmo ocioso durante a entrada e abria de madrugada) e a primeira tela já é a vila por dentro, enquadrada inteira, sob a
cortina "Chegando a <vila>…" (`App.enter_fresh_city`, como o duplo clique). Início rápido, Continuar e Meus mundos seguem iguais.

**#575**: o fundo do título é um lugar do jogo com a arte do jogo (`menu_stage.gd` monta com os renderizadores do `world_view`) no pôr do
sol e na estação dele: a vila que vem com o jogo (`title_village.json`, retrato de um mundo real; refaça com `scripts/title-village.py`),
depois a maior cidade do mundo do Continuar (`/visual/subscribe` em `mode=Spectator`, só leitura) e, no Novo mundo, a planta. O céu, a
névoa e o lume são os do jogo; a cor da cena é escolhida (`menu_backdrop.gd` `_sunset`). A câmera vai e volta diante da vila, do lado que
`menu_village.gd` `view_angle` escolhe (rua na frente, sol na vista); a gente que passa (`menu_people.gd`) é de cena, não do mundo. Abre na
imagem parada da mesma vila (`title_still.webp`; refaça com `tools/title_still.gd` se a arte mudar) e a viva toma o lugar dela no mesmo
ângulo. Os renderizadores são lidos em segundo plano (a partida não espera, `test_boot_start_546`), cada tipo de material entra num quadro
(`menu_warm.gd`) e a montagem é escondida, uma parte por quadro; as trocas seguintes são por véu. Leitura e recorte correm fora do quadro e
param, sem espera, quando o jogador escolhe um mundo; o retrato do mundo segue para o Continuar (`App.early_world`) ou é solto em 15 s,
quando deixa de valer. Janela de 73×73 células e no máximo 48 prédios (o custo não cresce com o mundo); só entra a árvore que a câmera
alcança, e a de longe tem menos faces (`menu_trees.gd`). O 3D sai a 85% da escala do jogador, que volta inteira ao sair (`scene_scale`).
Passos: `opened`, `novsync`, `perf:S[,rótulo]`.

**#546**: a partida até o título só lê o que o título usa. `boot.gd` não faz `preload` do jogo nem dos roteiros (`test_boot_start_546`
percorre o grafo de scripts); com o título na tela, o `App` é lido em segundo plano (`_warm_app`), e quem clica antes espera só o que
falta. Enquanto o motor parte, a janela mostra o ícone no azul-escuro do espaço (`boot_splash`, `icon/splash.png`, gerado por
`scripts/make-icon.sh`). Medida e alvo (a parte do jogo, sobre
um projeto vazio: ≤ 1000 ms ociosa, ≤ 1500 ms carregada): `bash scripts/client-open.sh [--loaded]`.
