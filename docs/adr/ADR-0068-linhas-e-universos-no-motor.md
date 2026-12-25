# ADR-0068: linhas do tempo e universos no motor

- **Status**: aceito
- **Data**: 2026-12-23
- **Decisores**: Alan (dono do projeto), pelas issues [#687](https://github.com/AlanEdward19/LivingWorld/issues/687) e [#690](https://github.com/AlanEdward19/LivingWorld/issues/690)

## Contexto
ADR-0008, 0009 e 0012 decidiram ramificar, levar o ramo na chave e simular tarde; as Fases 18 e 20 deixaram
questões em aberto. Esta ADR as responde escolhendo o mais realista e barato, e fixa a forma no código.

## Decisão
O bloco `Multiverse` do cenário liga tudo; ausente, mundo, hash e custo são os de antes.

**Linha derivada.** Volta-se ao último instante **gravado** até o pedido (ou ao agora). O passado rareia com a idade
(`Multiverse.Instants`): todo dia por 30 dias, toda virada de mês por 10 anos, daí para trás toda virada de ano; o tempo
vivido sob demanda só grava a virada de mês. Nunca se poda um instante de que outra linha depende. A filha nasce do snapshot da mãe com ramo, linhagem e seed
`H(seed da mãe, instante, intervenção)`; a intervenção leva um número do registro, então repetir abre outra linha.
- **Sorteio com duas raízes**: a *sorte* (morrer, conceber, adoecer, brigar, o tempo de amanhã) sai da seed da
  linha; o que é da *pessoa* (nome, genoma, estatura, hábito) e o céu (#688) saem da seed de origem. Sem isso, ou as linhas
  seriam iguais, ou as pessoas trocariam de corpo. A lista é `BranchFortune`; finalidade esquecida fica na origem.
- **Disco**: a filha mora no arquivo da raiz, sob o ramo dela, e os primeiros diffs têm por base o bloco da mãe.
  Quando o diff passa da metade da base, ela grava base própria. Se a mãe regrava o instante exato da
  divergência, a base antiga vai para a prateleira da filha (ramo negativo). O arquivo frio segue a mesma regra: a filha
  lê do da mãe quem morreu antes da divergência e grava só os seus.
- **Profundidade**: sem teto próprio. Os tetos são os do que custa: universos (`MaxUniverses`) e disco (`MaxMegabytes`).

**Registro fora do mundo.** Fichas, relógio, âncoras e diário ficam em `{raiz}.multiverse.json`. Ramificar, coletar
ou atravessar **não é evento da mãe**: se fosse, a filha mudaria o hash dela. `MultiverseRegistry.Append` é o ponto
único por onde um acontecimento entra na história de dois universos (a #691 o usa), com a data de cada lado. Os números
já usados ficam também no cartão da raiz: registro perdido ou ilegível é refeito sem repetir número nem seed.

**Relógio.** O tempo do multiverso anda com o universo aberto; cada universo guarda a diferença. A dívida
(`agora − simulado até`) é paga na visita, em horas cheias, até `CatchUpMaxDays` por pedido. **Orçamento estourado é
sucesso parcial**: o vivido fica gravado, ninguém entra, e o próximo pedido continua dali. Só um universo roda por vez.
Cancelar para na virada do dia e guarda o vivido. A resolução é sempre a cheia: não há duas escalas para reconciliar.

**Trava.** O portão da biblioteca só é preso para ler e gravar bytes; montar mundo, comparar e simular correm fora dele. Durante
uma travessia o mundo aberto espera, e abrir ou criar outro save responde 409.

**Viajante.**
- **Já existe lá?** Dois corpos, identidades distintas, vínculo explícito (`TravelerLink.Counterpart`). O viajante
  ganha id novo, sem casa, família nem emprego: ali ele é um estranho com o rosto de alguém.
- Leva corpo, habilidades, lembranças, roupa, carga, moeda e o que sente por quem também existe lá. A moeda é
  queimada na saída e cunhada na chegada: a conta de cada universo fecha, e a diferença é o trânsito.
- Entre períodos diferentes, ofício, habilidade e carga passam pelas chaves que os dois cenários declaram (`Multiverse.Words`, #756);
  o que não tem par fica para trás com aviso, e o que ela sabe espera até existir.
- **É materializado sempre**: um viajante agregado perderia quem é.
- Em casa ele consta como sumido; na volta retoma o próprio corpo, com a idade e as marcas do que viveu.
- **Nem toda partida rende um viajante**: ninguém parte no ar. Se um impacto ainda move a pessoa, o desfecho da queda vale antes de sair; se ela morre, morre na
  origem, sem cápsula, e a passagem se fecha: quem ia junto fica, e a linha aberta só para isso se desfaz.
- Processo derrubado no meio da travessia: sem a cápsula no registro, a pessoa volta à origem; com ela, a chegada se repete sem duplicar.

**Rolagem.** Poder e artefato rolam no perfil `Dramático` contra a inércia: distância no tempo e peso dos fatos
entre o destino e agora (o escrito em livro pesa mais). O sorteio usa um **stream próprio da travessia**, na origem.
- *Falha*: não há linha; a pessoa fica e se fere. *Falha crítica*: fere o dobro e consome o meio. São distintas.
- *Sucesso parcial*: chega ferida e, na volta no tempo, em outro instante (até `DriftDays`). O admin não rola.
- **Meio**: poder com o efeito `multiverse.jump:<dias>` ou `multiverse.cross` (paga o custo e a confiabilidade dele antes), ou
  objeto de `Multiverse.Artifacts` nas mãos. Sem meio, 403 e nada se gasta.
- **NPC que atravessa sozinho**: o poder só deixa um pedido no mundo; partidas e chegadas acontecem na **virada do dia** do mundo,
  esteja ele aberto ou parado, grave-se quando for. O salto dele mira a virada de mês (ou de ano), que existe em
  qualquer mundo, e a linha não leva número: a mesma história, vivida de qualquer jeito, abre a mesma linha.

**Âncora e coleta.** Seguram: ser raiz ou universo próprio, estar aberto, ter viajante, **ser a casa de um viajante**
(a ausência não solta a âncora: sempre há para onde voltar), ter linha viva saída dela, e ser fixado. Sem âncora a
estabilidade cai até zero em `AbandonDays` e a linha fica *coletável*. **Nenhuma linha vivida é apagada sozinha**: quem apaga é o admin, uma linha
ou todas as coletáveis (da mais esquecida à mais recente, empate por id). Teto cheio recusa a linha nova com o motivo;
para um NPC, a passagem falha nele, com ferimento e notícia. *(Escolha feita na revisão do PR; falta o dono confirmar.)*

## Alternativas consideradas
- **Reescrever o passado**: rejeitada na ADR-0008.
- **Copiar o arquivo inteiro por linha**: simples, mas o disco acompanharia o mundo, não a divergência.
- **Seed nova para tudo na filha**: mudaria altura, rosto e gosto de quem já existia.
- **Reexecutar da criação até o instante pedido** (qualquer hora, sem snapshot): custa a idade do mundo a cada volta.
- **Fundir viajante e contraparte**: apagaria uma das duas vidas; conservação de pessoas deixaria de fechar.
- **Vários universos rodando juntos**: dobra o custo por NPC-tick para algo que ninguém olha.

## Consequências
- **Positivas**: mãe provadamente intocada (só é lida); parado custa zero CPU e uma ficha em memória; viver em dois
  lances dá o mesmo mundo que viver direto.
- **Negativas**: a volta cai no instante gravado, não no minuto pedido (a resposta diz qual foi); apagar a raiz apaga
  as linhas dela; quem não apaga linhas acaba no teto; a linha que um NPC abre é montada com o mundo parado (cerca de 1 s com 1.000 pessoas).
- **Follow-ups**: incursões (#691), esferas (#689), pré-aquecimento em segundo plano se a espera incomodar.
