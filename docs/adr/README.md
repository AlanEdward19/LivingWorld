# docs/adr/ — Architecture Decision Records (para HUMANOS)

Uma decisão por arquivo: `ADR-NNNN-<slug>.md`. ADR é **imutável** — para reverter, crie
um novo com status "substitui ADR-NNNN". O `AGENTS.md` só aponta para cá; não copie
conteúdo de ADR para dentro dele.

**Gatilho**: dependência nova ou decisão de arquitetura. Use `ADR.template.md`.

| ADR | Decisão | Status |
|---|---|---|
| [0001](ADR-0001-monolito-modular-dotnet.md) | Monólito modular em .NET 10, uma solution, camadas por projeto | aceito |
| [0002](ADR-0002-sqlite-agora-postgres-depois.md) | SQLite agora, Postgres depois — sem recurso exclusivo de SQLite | aceito |
| [0003](ADR-0003-cliente-web-react-ts.md) | Cliente web em React + TypeScript, separado da API | substituído pelo 0022 |
| [0004](ADR-0004-abstracao-de-provider-llm.md) | Interface `ILlmProvider` agora, provider concreto na Fase 11 | aceito |
| [0005](ADR-0005-simulacao-deterministica-semeada.md) | Simulação determinística com RNG semeado por stream | aceito |
| [0006](ADR-0006-snapshot-mais-event-log.md) | Persistência por snapshot periódico + event log append-only | aceito |
| [0007](ADR-0007-memoria-historica-degradavel.md) | História como relato degradável (especializa a retenção do 0006) | aceito |
| [0008](ADR-0008-ramificacao-como-modelo-temporal.md) | Ramificação como único modelo de viagem no tempo — sem paradoxo, sem fusão | aceito |
| [0009](ADR-0009-branchid-no-esquema-desde-a-fase-3.md) | `BranchId` no esquema e no hash desde a Fase 3 | aceito |
| [0010](ADR-0010-potencia-como-modificador-unificado.md) | Potência (mutante, deus, mago, alien) como modificador unificado | aceito |
| [0011](ADR-0011-primitivo-unico-de-resolucao.md) | Um primitivo de resolução (o "d20"), com variância declarada por domínio | aceito |
| [0012](ADR-0012-catchup-preguicoso-de-branch.md) | Catch-up preguiçoso de branch dormente — determinismo compra preguiça | aceito |
| [0013](ADR-0013-emergencia-aberta-motor-estrutura-llm-nome.md) | Emergência aberta: o motor cria a estrutura, a LLM só nomeia | aceito |
| [0014](ADR-0014-canonico-vs-volatil.md) | Canônico se alimenta uma decisão; volátil se é recomputável ou cosmético | aceito |
| [0015](ADR-0015-pausa-global-e-auditoria-de-admin.md) | Pausa global de admin; auditoria de leitura separada da intervenção | aceito |
| [0016](ADR-0016-provider-llm-real.md) | Ollama `qwen3.5:4b` como provider LLM real | aceito |
| [0017](ADR-0017-identidade-publica-do-mundo.md) | `WorldId` como hash puro da seed (nunca persistido); nome do mundo como campo volátil novo | aceito |
| [0018](ADR-0018-endereco-espacial-com-andar-e-escala-de-dominio.md) | Endereço espacial (`SpaceKind`+`FloorLevel`+`CellCoord`) e escala World/City/Building como dado de domínio, não do cliente | aceito |
| [0019](ADR-0019-cidade-fundida-como-tombstone-historico.md) | Cidade fundida sai da simulação ativa, mas permanece como tombstone histórico | aceito |
| [0020](ADR-0020-mapa-inicial-dimensionado-pela-populacao.md) | Mapa procedural inicial reserva espaço físico conforme a população | aceito |
| [0021](ADR-0021-locomocao-e-construtos-extraordinarios.md) | Potência estende movimento e ocupação existentes | aceito |
| [0022](ADR-0022-godot-substitui-cliente-web.md) | Godot como motor gráfico; cliente web aposentado do gate | aceito |
| [0023](ADR-0023-snapshot-binario-posicional.md) | Snapshot binário posicional, base completa mais diffs por campo | aceito |
| [0024](ADR-0024-familias-autoradas-no-cenario.md) | Famílias autoradas no cenário (`AuthoredHouseholds`), só ao criar mundo | aceito |
| [0025](ADR-0025-godot-substitui-cliente-3d-da-fase-14.md) | Godot substitui o cliente 3D da Fase 14; Unreal e voz adiados | aceito |
| [0026](ADR-0026-rota-decision-sandbox.md) | Rota `POST /npcs/{id}/decision-sandbox` ("E se…?", só leitura) | aceito |
| [0027](ADR-0027-identidade-do-mundo-e-pausa-publica.md) | `GET /world/info`, `periodId` na criação e pausa de admin visível a todos | aceito |
| [0028](ADR-0028-desenvolvimento-por-npc-no-snapshot.md) | Estado de desenvolvimento por NPC no snapshot; ontogenia ligada por padrão | aceito |
| [0029](ADR-0029-janela-critica-e-exposicao-binaria.md) | Exposição binária, janela crítica por teto e aquisição sem sorteio | aceito |
| [0030](ADR-0030-idioma-de-criacao-e-regressao-por-doenca.md) | Idioma de criação, regressão por doença e adultos no pool | aceito |
| [0031](ADR-0031-acolhimento-de-orfaos-e-criacao-adotiva.md) | Acolhimento de órfãos, choro atendido, exposição graduada e criação adotiva | aceito |
| [0032](ADR-0032-aparencia-herdada-e-autoria-de-pessoa.md) | Aparência herdada opt-in por período, habilidades iniciais autoradas, consumidor no cortejo | aceito |
| [0033](ADR-0033-criacao-ao-vivo-de-familia-e-local-de-trabalho.md) | Criação ao vivo de família e local de trabalho por rotas de autoria de admin | aceito |
| [0034](ADR-0034-catalogo-de-objetos-no-cenario.md) | Catálogo de objetos no cenário (formato versionado, interior servido por id) | aceito |
| [0035](ADR-0035-mundos-salvos-por-arquivo.md) | Mundos salvos em SQLite por mundo, identidade por seed e troca pausada | aceito |
| [0036](ADR-0036-diversidade-genetica-calibrada.md) | Diversidade genética calibrada e correções demográficas de FAM-32 (antes 0034 nesta branch) | aceito |
| [0037 — história](ADR-0037-historia-nos-mundos-do-catalogo.md) | História ligada no catálogo, gravação síncrona de fatos e crenças causais com custo limitado | aceito |
| [0037 — objetos](ADR-0037-uso-de-objeto-pose-e-ponto-de-uso.md) | Uso de objeto: pose e ponto de uso declarados, objeto em uso informado pelo servidor | aceito |
| [0038](ADR-0038-interacoes-e-efeitos-de-objeto-no-motor.md) | Interações e efeitos de objeto aplicados pelo motor (duração de dormir e comer, conforto na decisão) | aceito |
| [0039](ADR-0039-recursos-do-cenario-como-objetos.md) | Recursos do cenário como objetos (efeito ao consumir vem do descritor) | aceito |
| [0040](ADR-0040-parser-unico-de-primitivas-do-extraordinario.md) | Parser único por primitiva do extraordinário: a carga aceita o que a invocação aceita | aceito |
| [0042](ADR-0042-indicadores-da-cidade-sem-fonte-ficam-nulos.md) | Indicadores da cidade: saúde é média; sem fonte fica nulo | aceito |
| [0043](ADR-0043-blocos-de-doenca-clima-e-furto-no-cenario.md) | Blocos Disease, Climate e Theft no cenário JSON | aceito |
| [0044](ADR-0044-corrida-compartilhada-entre-testes.md) | Uma corrida de simulação compartilhada entre testes (revoga a proibição da phase-16) | aceito |
| [0045](ADR-0045-invencao-por-composicao-fisica.md) | Invenção por composição física, concebida pelo NPC (substitui o vetor de eixos da cidade) | aceito |
| [0046](ADR-0046-cerebro-com-ganhos-sinapticos-aprendidos.md) | Cérebro legível com ganhos sinápticos herdados e aprendidos sobre a utilidade | aceito |
| [0047](ADR-0047-cliente-godot-orientado-a-entidades.md) | Cliente Godot orientado a entidades sobre uma projeção do observável | aceito |
| [0048](ADR-0048-identidade-do-jogador-e-ordem-de-aplicacao.md) | Identidade do jogador por sessão e ordem única de aplicação | aceito |
| [0049](ADR-0049-modo-jogador-em-terceira-e-primeira-pessoa.md) | Modo jogador em 3ª/1ª pessoa com controle direto (emenda o 0047) | aceito |
| [0050](ADR-0050-mundo-em-tempo-real-com-duracao-de-tick-variavel.md) | Mundo em tempo real com duração de tick variável | aceito |
| [0051](ADR-0051-camera-e-controle-do-modo-jogador.md) | Câmera, controle e interação do modo jogador (emenda o 0047) | aceito |
| [0052](ADR-0052-escala-unica-da-celula.md) | Escala única de 1,5 m por célula (tudo em metros reais) | aceito |
| [0053](ADR-0053-criador-de-personagem-pelo-motor.md) | Criador de personagem pelo motor (amostra do agregado, registrada) | aceito |
| [0054](ADR-0054-plano-do-dia-como-dado.md) | Plano do dia como dado: hábitos, antecipação, metas de gasto e visita que insiste | proposto |
| [0056](ADR-0056-sintomas-e-desmaio.md) | Sintomas do corpo como estado em dado (curva, efeitos na decisão) e desmaio de verdade | proposto |
| [0057](ADR-0057-conversa-com-npc-pelo-claude.md) | Conversa com NPC pelo Claude: SDK oficial, chave só no ambiente ou segredo local, orçamento e reserva no provedor de regras | proposta |
| [0058](ADR-0058-roupa-como-estado.md) | Roupa como estado do corpo e posse da pessoa (guarda-roupa, sujeira preguiçosa, lavar, comprar) | proposto |
| [0060](ADR-0060-doencas-do-sandbox-no-passo-fino.md) | Doenças do sandbox como catálogo do passo fino (contágio no evento de contato, corpo pelo gancho da #320), não extensão do OutbreakSystem | proposto |
| [0061](ADR-0061-conexao-por-contexto-e-wal.md) | Uma conexão por contexto no banco do host da API (nunca uma conexão dividida), WAL no arquivo | aceito |
| [0062](ADR-0062-astronomia-do-planeta.md) | Astronomia do planeta como dado: corpo, órbita e lua derivam dia, ano, estação e maré | proposto |
| [0064](ADR-0064-tectonica-do-planeta.md) | Tectônica do planeta como dado: placas derivam relevo de continente, terra e mar, vulcão e sismo | proposto |
| [0065](ADR-0065-ritmo-pessoal-no-mundo-grande.md) | Ritmo pessoal no mundo grande (estado, turno do lugar, luz do motor), sem tabela global de horas nem janela de saída | proposto |
| [0066](ADR-0066-pacote-distribuivel.md) | Pacote distribuível: zip por plataforma, servidor self-contained, dados na pasta do usuário, release por tag | aceito |
| [0082](ADR-0082-cultura-como-estado.md) | Cultura como estado: valores por pessoa e por cidade em eixos de dado, deriva anual e cisão; desligada por padrão | aceito |
| [0083](ADR-0083-organizacao-como-primitivo.md) | Organização como primitivo único: tipo como dado do cenário, sucessão, caixa e reputação; guilda como primeiro uso, desligada por padrão | aceito |
| [0089](ADR-0089-tempo-de-quem-corre.md) | O mundo só desacelera para quem corre quando ele joga sozinho; com mais jogadores, sem escala e com ajuda de mira | aceito |
| [0090](ADR-0090-de-onde-vem-o-caixa-do-servico.md) | O escritório vende para fora as horas cumpridas e a escola recebe da cidade por aluno; quem paga é o tesouro da cidade, sem moeda nova | aceito |
| [0092](ADR-0092-poder-chega-a-um-mundo-vivo.md) | Um poder chega a um mundo que já vive: o recorte do pacote vai no registro do comando, e o mundo segue sem depender do arquivo | aceito |
| [0093](ADR-0093-idioma-no-cliente-pela-frase-em-portugues.md) | O jogo é traduzido no cliente, com a frase em português como chave e modelos casados num ponto só; o mundo e o hash não sabem o idioma | aceito |
| [0094](ADR-0094-poder-que-se-estuda.md) | Um poder que se estuda é um bloco opcional sobre os poderes, objetos, lugares e química que o cenário já define | aceito |
| [0095](ADR-0095-morador-de-fundo-por-conta-fechada.md) | O morador de fundo é uma conta fechada sobre o agregado da cidade (#257) | proposto |
