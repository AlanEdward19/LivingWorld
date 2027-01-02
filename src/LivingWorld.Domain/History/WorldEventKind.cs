namespace LivingWorld.Domain.History;

/// <summary>O que aconteceu no esqueleto imutável do log Tier A. Vive em Domain para
/// que <see cref="Fact"/> não dependa de Simulation.</summary>
public enum WorldEventKind
{
    Birth,
    Death,

    /// <summary>Morte por fome sustentada — kind próprio, não <see cref="Death"/> com
    /// causa no payload. Payload: <c>npcId|fome|cidade em que morreu</c> (log antigo: só <c>npcId</c>).</summary>
    Starvation,

    Hired,
    Fired,
    WageUnpaid,
    ResourceLost,
    Minted,
    Destroyed,

    /// <summary>Casamento — payload <c>spouseAId|spouseBId</c>.</summary>
    Marriage,

    /// <summary>Cortejo iniciado — payload <c>npcAId|npcBId</c>.</summary>
    CourtshipStarted,

    /// <summary>Cortejo recusado — payload <c>motivo|pretendenteId|candidatoId</c> (motivo: <c>CourtshipRejectionReason</c>;
    /// <c>MesmoNome</c>, AD-183: o mesmo nome de família sem ascendente comum conhecido pesou como sinal de parentesco).</summary>
    CourtshipRejected,

    /// <summary>Cortejo concluído — emitido antes de <see cref="Marriage"/>.</summary>
    CourtshipSucceeded,

    MaternalDeath,

    StillBirth,

    /// <summary>Fato registrado no esqueleto — meta-evento quando o
    /// <see cref="Fact"/> entra na coleção canônica.</summary>
    FactRecorded,

    /// <summary>Fato convertido em relato hop-0 — payload
    /// <c>reportId|factId|communityId</c>.</summary>
    ReportConverted,

    /// <summary>Livro perdido — payload <c>bookId|tick</c>.</summary>
    BookLost,

    /// <summary>Livro perdido redescoberto por evento agendado — payload
    /// <c>bookId|tick</c>.</summary>
    BookRediscovered,

    /// <summary>Correção compensatória do esqueleto — payload
    /// <c>correctsFactId|correctedPayload|reason</c>.</summary>
    CompensatingCorrection,

    /// <summary>Fundação de assentamento — cidade nova a partir da mãe. AD-183: registrado na fundação da cidade-filha pelo
    /// aglomerado — payload <c>cidadeId|maeId|fundadorId|nome</c> (fundador -1 = ninguém; nome: <c>mae</c>, <c>fundador</c>,
    /// <c>novo</c>, o costume que deu o nome).</summary>
    SettlementFounded,

    /// <summary>Uma cidade-filha adjacente foi absorvida pela cidade-mãe (FixT18).</summary>
    CityMerged,

    /// <summary>Tentativa de uso extraordinário; inicia uma cadeia pelo invocation id.</summary>
    ExtraordinaryUseAttempted,

    /// <summary>Custo efetivamente debitado por um uso extraordinário.</summary>
    ExtraordinaryCostPaid,

    /// <summary>Efeito extraordinário aplicado a um alvo declarado.</summary>
    ExtraordinaryEffectApplied,

    /// <summary>Uso extraordinário recusado ou resolvido como falha.</summary>
    ExtraordinaryUseFailed,

    /// <summary>Uma regra autorada concedeu uma potência a um NPC.</summary>
    ExtraordinaryAcquired,

    /// <summary>Uma aquisição foi recusada porque o gatilho não casava com o cenário.</summary>
    ExtraordinaryAcquisitionFailed,

    /// <summary>Condição autorada tornou uma manifestação ativa.</summary>
    ExtraordinaryManifested,

    /// <summary>Condição autorada deixou de valer e a manifestação ficou dormente.</summary>
    ExtraordinaryDormant,

    /// <summary>Uma cultura interpretou a manifestação segundo regra própria do cenário.</summary>
    ExtraordinaryCulturalReaction,

    /// <summary>Um uso extraordinário materializou ocupação temporária no mapa.</summary>
    ExtraordinaryConstructCreated,

    /// <summary>Um construto perdeu durabilidade sem criar ou destruir recursos econômicos.</summary>
    ExtraordinaryConstructDamaged,

    /// <summary>Um construto deixou o mundo por dano ou expiração.</summary>
    ExtraordinaryConstructRemoved,

    /// <summary>Uma intervenção explícita removeu uma potência de um portador.</summary>
    ExtraordinaryRevoked,

    /// <summary>Uma intervenção explícita alterou personalidade, relação ou ação.</summary>
    AuthoringCommandApplied,

    /// <summary>Uma intervenção explícita foi recusada sem mutar o estado canônico.</summary>
    AuthoringCommandRejected,

    /// <summary>Consequência declarada de uma resolução extraordinária não plena.</summary>
    ExtraordinaryFailureApplied,

    /// <summary>Confronto NPC-vs-NPC resolvido por poder ou encontro
    /// multi-round encerrado.</summary>
    CombatResolved,

    /// <summary>Encontro multi-round iniciado via <c>combat.engage:</c>
    /// — payload: encounterId|attackerId|defenderId.</summary>
    CombatEncounterStarted,

    /// <summary>Um round de encontro processado — payload:
    /// encounterId|round|attackerHp|defenderHp.</summary>
    CombatRound,

    /// <summary>Instanciação de NPC via poder (clone/split/reincarnate).</summary>
    NpcInstantiated,

    /// <summary>Troca de identidade observável (possessão/body-swap).</summary>
    IdentityChanged,

    /// <summary>Herança de poder no nascimento — payload:
    /// childId|parentAId|parentBId|outcome|descriptorIdsCsv</summary>
    PowerInherited,

    /// <summary>Agent escolheu/executou UsePower via utility AI —
    /// payload: npcId|powerId|mechanicToken. CauseEventId aponta ao evento de decisão.</summary>
    PowerInvoked,

    /// <summary>Planta atingiu estágio de maturidade/produção —
    /// payload: plantId.</summary>
    PlantMatured,

    /// <summary>Hospedeiro retomou controle de possessão —
    /// payload: <c>hostId|possessorId|possession-resisted</c>.</summary>
    PossessionResisted,

    /// <summary>Ajuda mútua: alguém deu dinheiro a uma casa em necessidade — payload
    /// <c>ajudanteId|receptorId|valor[|food][|motivo]</c> (<c>food</c>: comida da despensa em vez de moeda; motivo, AD-183:
    /// <c>xara</c> ou <c>linhagem</c>, quando o nome pesou; com motivo e moeda, o quarto campo vem vazio).
    /// #206: <c>ajudanteId|receptorId|horas|work</c> é a ajuda na obra da casa, lembrada quando ela fica pronta.</summary>
    AidGiven,

    /// <summary>Morte por sede sustentada — payload: <c>npcId|sede|cidade</c> (mesmo molde de <see cref="Starvation"/>).</summary>
    Dehydration,

    /// <summary>Morte por privação de sono sustentada — payload: npcId.</summary>
    Exhaustion,

    /// <summary>Primeiro contato de compra entre comprador e quem atende a oficina — payload:
    /// <c>compradorId|atendenteId|oficinaId|recursoId|valor</c>.</summary>
    Trade,

    /// <summary>Espólio de um NPC morto repartido entre os herdeiros — payload:
    /// <c>mortoId|herdeiros(ids por vírgula, vazio = tesouro da cidade)|moeda|unidadesDeEstoque|oficinasTransferidas[|xaraId|legado]</c>
    /// (AD-183: o legado ao xará, quando houve).</summary>
    EstateSettled,

    /// <summary>Morte por doença — payload: <c>npcId|doençaId</c>.</summary>
    Disease,

    /// <summary>Um surto começou numa cidade — payload: <c>doençaId|pacienteZeroId|cidadeId</c>.</summary>
    OutbreakStarted,

    /// <summary>Furto descoberto (pego em flagrante ou denunciado) — payload: <c>ladraoId|vitimaId|moeda|1 se levou, 0 se falhou</c>.</summary>
    TheftDiscovered,

    /// <summary>Um jogador assumiu um NPC — payload: <c>npcId|jogadorId</c>.</summary>
    PlayerIncarnated,

    /// <summary>O jogador saiu e o NPC desapareceu — payload: <c>npcId|jogadorId|cidadeId|vinculosProximos</c>.</summary>
    PlayerDisappeared,

    /// <summary>Um vínculo próximo reencontrou o desaparecido — payload: <c>npcId|buscadorId|dias</c>.</summary>
    DisappearedFound,

    /// <summary>A procura acabou sem achar e quem ficou segue em frente — payload: <c>npcId|vinculosProximos|dias</c>.</summary>
    SearchGaveUp,

    /// <summary>Aluguel de hospedagem não pago no mês — payload: <c>domicilioId|predioId|valorDevido|mesesDeAtraso</c>.</summary>
    RentUnpaid,

    /// <summary>Domicílio despejado por atraso de aluguel — payload: <c>domicilioId|predioId</c>.</summary>
    Evicted,

    /// <summary>Uma cultura concluiu um protótipo — payload: <c>cidadeId|culturaId|vetor|vetorDaTecnologiaDeQueÉVariação (vazio se nova)</c>.</summary>
    TechnologyDiscovered,

    /// <summary>Uma cidade passou a usar uma tecnologia da sua cultura — payload: <c>cidadeId|culturaId|vetor</c>.</summary>
    TechnologyAdopted,

    /// <summary>Um marco de desenvolvimento regrediu por doença — payload: <c>npcId|eixo|antes|depois|doençaId</c>.</summary>
    MilestoneRegressed,

    /// <summary>Uma criança sem adulto no domicílio foi acolhida — payload: <c>criancaId|acolhedorId|domicilioId|vinculo</c> (parente, afeto ou comunidade).</summary>
    OrphanTakenIn,

    /// <summary>Uma família autorada chegou ao mundo em andamento (#46 fatia 4) — payload: <c>domicilioId|cidadeId|npcIds (separados por vírgula)</c>.</summary>
    AuthoredImmigration,

    /// <summary>Um local de trabalho autorado foi fundado no mundo em andamento — payload: <c>localId|cidadeId|tipo|x|y</c>.</summary>
    AuthoredWorkplaceFounded,

    /// <summary>Uma união acabou em vida (AD-136) — payload: <c>quemSaiuId|quemFicouId|modo|domicilioNovoId</c> (modo: separacao,
    /// abandono, anulacao, divorcio).</summary>
    UnionEnded,

    /// <summary>Um casado começou um caso (AD-136) — payload: <c>infielId|amanteId</c>.</summary>
    AffairStarted,

    /// <summary>O traído soube do caso (AD-136) — payload: <c>traidoId|infielId|amanteId|desfecho</c> (perdao, separacao, violencia).</summary>
    AffairDiscovered,

    /// <summary>Um jovem escolheu o ofício (AD-136) — payload: <c>npcId|profissao|profissaoDaCasa|pressionado(0/1)|pressao</c>.</summary>
    VocationChosen,

    /// <summary>Um protótipo funcionou (AD-141) — payload: <c>npcId|designId|origem|designPai|segundoPai</c> (origem: 0 inventou,
    /// 1 aprendeu, 2 copiou, 3 engenharia reversa).</summary>
    DesignPrototyped,

    /// <summary>Um protótipo ou uma construção falhou (AD-141) — payload: <c>npcId|modo|construção(0/1)</c> (modo: 1 inválido,
    /// 2 afundou, 3 virou, 4 quebrou, 5 não andou).</summary>
    PrototypeFailed,

    /// <summary>Alguém aprendeu um design com quem sabia (AD-141) — payload: <c>aprendizId|mestreId|designId|origem|fidelidade‰</c>.</summary>
    DesignLearned,

    /// <summary>Morte por acidente (queda, afogamento, fogo, coice), nomeada na sobra da tábua (AD-137) — payload: <c>npcId</c>.</summary>
    Accident,

    /// <summary>Morte por velhice, nomeada na sobra da tábua (AD-137) — payload: <c>npcId</c>.</summary>
    OldAge,

    /// <summary>Um surto importado ficou sem caso (AD-137) — payload: <c>doençaId|cidadeId|tickDoInício</c>.</summary>
    OutbreakEnded,

    /// <summary>A gravidez de uma mulher sem união apareceu (AD-139) — payload: <c>maeId|paiId|desfecho</c> (casamento: o pai
    /// foi levado a casar; abandono: ele não casou; sem_pai: ele morreu).</summary>
    UnwedPregnancy,

    /// <summary>Alguém comprou no mercado uma peça feita por outro (AD-143) — payload: <c>compradorId|vendedorId|designId|preço</c>.</summary>
    DesignSold,

    /// <summary>Um adulto sem trabalho nem vaga foi embora (AD-145) — payload: <c>npcId|destino|origem</c> (destino: id da cidade do
    /// mundo para onde foi, ou <c>fora</c> quando saiu do mundo simulado; origem: a cidade que deixou, ausente em log antigo).</summary>
    Emigrated,

    /// <summary>Lucro retirado do caixa acima da reserva de giro (AD-144) — payload: <c>oficinaId|donoId|valor</c>, ou
    /// <c>oficinaId|city-cidadeId|valor</c> quando a oficina não tem dono e o excedente vai ao tesouro da cidade.</summary>
    ProfitDrawn,

    /// <summary>Um NPC abriu o próprio negócio (AD-152) — payload: <c>oficinaId|fundadorId|origem|capital|doCasal|herdado|sócios</c>;
    /// origem é <c>poupanca</c>, <c>heranca</c> ou <c>sociedade</c>; sócios é <c>id:valor,...</c> ou <c>-</c>; um 8º campo <c>reaberta</c>
    /// marca o dono que reabriu a oficina parada dele.</summary>
    VentureFounded,

    /// <summary>Um furto aconteceu, visto ou não (AD-150) — payload: <c>autorId|vitimaId|alvo|motivo|bem|quantidade|valor|desfecho|testemunhas|casoId</c>
    /// (alvo: pessoa, casa, banca, caixa; motivo: fome, miseria, oportunidade; desfecho: levou, falhou; vítima -1 = da cidade).</summary>
    TheftCommitted,

    /// <summary>Uma agressão (AD-150) — payload: <c>agressorId|vitimaId|motivo|dano|desfecho|testemunhas|casoId</c> (motivo: ofensa,
    /// ciume, traicao, heranca, denuncia, vinganca, flagrante; desfecho: ferido, morto).</summary>
    Assault,

    /// <summary>Morte por agressão (AD-150), pelo mesmo caminho das outras mortes — payload: <c>npcId</c>.</summary>
    Homicide,

    /// <summary>Alguém denunciou (AD-150) — payload: <c>denuncianteId|acusadoId|casoId|crime|culpadoDeVerdade(1/0)[|motivo]</c>
    /// (motivo, AD-183: <c>fama-da-linhagem</c> quando a suspeita, sem testemunha, pesou a fama da linhagem).</summary>
    CrimeReported,

    /// <summary>Julgamento (AD-150) — payload: <c>acusadoId|vitimaId|casoId|crime|veredito|punicao|valor|culpadoDeVerdade(1/0)</c>
    /// (veredito: culpado, inocentado; punição: multa, castigo, banimento, forca, nenhuma).</summary>
    Verdict,

    /// <summary>Morte na forca por sentença (AD-150) — payload: <c>npcId</c>.</summary>
    Executed,

    /// <summary>Saiu do mundo pela justiça (AD-150) — payload: <c>npcId|casoId|crime|modo[|confiscado]</c> (modo: sentenca, fuga;
    /// #677: a moeda que foi ao caixa da cidade, quando não há família).</summary>
    Banished,

    /// <summary>Herdeiros brigaram pela partilha (AD-150) — payload: <c>herdeiroId|outroHerdeiroId|mortoId|valor</c>.</summary>
    InheritanceDisputed,

    /// <summary>Agressão dentro de casa (AD-154) — payload: <c>agressorId|vitimaId|vinculo|motivo|dano|desfecho|testemunhas|casoId</c>
    /// (vínculo: conjuge, filho, pai, outro; motivo: temperamento, fome, miseria, desemprego, ciume; desfecho: ferido, morto).</summary>
    DomesticViolence,

    /// <summary>Sequestro (AD-154) — payload: <c>autorId|vitimaId|motivo|categoria|resgate|testemunhas|casoId</c> (motivo: resgate,
    /// vinganca, posse; categoria: adulto, crianca; resgate: moeda pedida, 0 sem pedido).</summary>
    Kidnapped,

    /// <summary>Fim do cativeiro (AD-154) — payload: <c>vitimaId|autorId|desfecho|dias|valorPago|casoId</c> (desfecho: resgate, soltura,
    /// fuga, achada, morte, autor_saiu).</summary>
    KidnappingEnded,

    /// <summary>Violência sexual (AD-154), evento abstrato do motor, sem detalhe do ato — payload:
    /// <c>autorId|vitimaId|categoria|testemunhas|casoId|concepcao</c> (categoria: adulto, crianca; concepção: 1/0).</summary>
    SexualAssault,

    /// <summary>Empréstimo concedido em moeda que existe (AD-155) — payload:
    /// <c>emprestimoId|credor|tipoCredor|tomadorId|finalidade|principal|devido|parcela|prazoMeses|oficinaGarantia</c> (credor: <c>npc-ID</c> ou
    /// <c>city-ID</c>; tipo: parente, conhecido, rico, cidade; finalidade: abertura, giro, reabertura; oficina 0 = sem garantia).</summary>
    LoanGranted,

    /// <summary>Empréstimo quitado (AD-155) — payload: <c>emprestimoId|tomadorId|credor|pagoNoTotal</c>.</summary>
    LoanRepaid,

    /// <summary>Calote (AD-155) — payload: <c>emprestimoId|tomadorId|credor|saldoPerdido|penhorado|garantia</c> (garantia: oficina,
    /// penhora).</summary>
    LoanDefaulted,

    /// <summary>Oficina fechada por falência (AD-155) — payload:
    /// <c>oficinaId|donoId|caixaEVenda|aosCredores|dividaQueFica|empregadosLiberados|ficaCom</c> (ficaCom: <c>npc-ID</c>, <c>city-ID</c>).</summary>
    WorkplaceBankrupt,

    /// <summary>Sustento depois da separação (AD-165): quem não mora com o filho pequeno manda à casa dele — payload:
    /// <c>pagadorId|recebedorId|comida|moeda|filhos</c> (comida em unidades da despensa, moeda em centavos).</summary>
    SupportPaid,

    /// <summary>Espólio deixado no chão (AD-168): quem morreu longe de casa levando carga ou recipiente — payload:
    /// <c>espolioId|mortoId|casaId|herdeiroCasaId|x|y|unidades|recipiente</c> (casa -1 = sem casa; recipiente 0 = nenhum).</summary>
    LeavingsLeft,

    /// <summary>Espólio recolhido sem furto (AD-168) — payload: <c>espolioId|quemId|mortoId|unidades|recipiente|como</c> (como: casa,
    /// herdeiro, achado = sem dono vivo; recipiente 1 = levou a peça). O furto do espólio sai em <see cref="TheftCommitted"/>.</summary>
    LeavingsCollected,

    /// <summary>Obra de calçamento aberta (AD-176) — payload: <c>obraId|cidadeId|superficie|conserto|celulas|horas|quemPaga</c>
    /// (quemPaga: tesouro ou frente = as casas de frente).</summary>
    StreetWorkStarted,

    /// <summary>Obra de calçamento pronta (AD-176) — payload: <c>obraId|cidadeId|superficie|conserto|celulas|pago|x|y</c>; #184: a ponte
    /// termina em <c>|ponte</c>, aqui e na abertura.</summary>
    StreetWorkDone,

    /// <summary>Diarista entrou na turma da obra (AD-179), decisão dele pela utilidade — payload: <c>npcId|obraId|oferta</c>
    /// (oferta = o termo SiteWork, ×100).</summary>
    SiteWorkJoined,

    /// <summary>Diarista saiu da obra (AD-179) — payload: <c>npcId|obraId|motivo</c> (motivo: emprego, saiu, morto, vez, sem-pagamento).</summary>
    SiteWorkLeft,

    /// <summary>Obra de prédio aberta (AD-184): casa de família, oficina de quem empreende ou prédio da fila da cidade — payload:
    /// <c>obraId|cidadeId|tipo|x|y|quem|horas|quintal|gasto</c> (tipo: casa, oficina, predio-N; quem: casa, fundador ou cidade; na
    /// fila, quintal = id do canteiro).</summary>
    BuildWorkStarted,

    /// <summary>Obra de prédio pronta (AD-184): o prédio passa a existir — payload:
    /// <c>obraId|cidadeId|tipo|x|y|predioId|horasTurma|horasAjuda|pago|dias</c>.</summary>
    BuildWorkDone,

    /// <summary>Obra parada (AD-184): sem nenhuma hora de gente nela há dias — payload: <c>obraId|cidadeId|tipo|x|y|dias</c> (tipo
    /// também calcamento).</summary>
    WorkStalled,

    /// <summary>Obra retomada (AD-184): voltou a ter gente — payload: <c>obraId|cidadeId|tipo|x|y|diasParada</c>.</summary>
    WorkResumed,

    /// <summary>Obra abandonada (AD-184): sem mão por meses, sem dono ou sem cidade; o lote volta a ser livre — payload:
    /// <c>obraId|cidadeId|tipo|x|y|motivo|feitoPm</c>.</summary>
    WorkAbandoned,

    /// <summary>Carga de material chegou ao lote da obra (AD-194) — payload: <c>obraId|cidadeId|tipo|x|y|recurso|unidades|quem|origem</c>
    /// (origem: banca = comprado de quem vende, natureza = buscado).</summary>
    WorkMaterialArrived,

    /// <summary>A obra perdeu o dia pelo tempo (AD-194): chuva forte, neve ou chão congelado no lote, com gente na turma; uma vez por
    /// episódio — payload: <c>obraId|cidadeId|tipo|x|y|motivo</c> (motivo: chuva, neve, gelo).</summary>
    WorkWeatherLost,

    /// <summary>A obra travou por falta de material (AD-194): sem material no lote, sem quem venda ou sem como pagar, e sem como buscar
    /// — payload: <c>obraId|cidadeId|tipo|x|y|recurso|falta</c>. A volta é <see cref="WorkResumed"/> com o motivo no fim.</summary>
    WorkMaterialShort,

    /// <summary>Morte presumida (AD-196): o desaparecido não foi achado na janela que o cenário declara — payload:
    /// <c>npcId|diasSumido|1 se segue vivo e pode voltar, 0 se a declaração é a morte</c>. Com 0 vem de <c>NpcDeath</c>, como
    /// qualquer morte.</summary>
    PresumedDead,

    /// <summary>Quem estava desaparecido voltou (AD-196): o jogador voltou a encarná-lo ou o motor o reassumiu — payload:
    /// <c>npcId|diasSumido|vinculosQueReagiram|como</c> (como: jogador, pool).</summary>
    Returned,

    /// <summary>A vontade da pessoa expulsou quem a possuía (AD-197f) — payload: <c>npcId|horasDePosse|resistência|controle</c>.</summary>
    PossessionExpelled,

    /// <summary>Alguém estranhou a conduta de uma pessoa e comentou (AD-197f) — payload: <c>observadorId|corpoId|estranhamento</c>.</summary>
    PossessionSuspected,

    /// <summary>Alguém concluiu que uma pessoa está possuída (crença, não verdade; AD-197f) — payload: <c>observadorId|corpoId|estranhamento</c>.</summary>
    PossessionConcluded,

    /// <summary>Quem concluiu reagiu (AD-197f) — payload: <c>observadorId|corpoId|como</c> (como: apoio, vigilia, ataque).</summary>
    PossessionConfronted,

    /// <summary>A pessoa vendeu a casa em que morava (AD-197d, ordem de quem a possui) — payload:
    /// <c>vendedorId|casaVendedoraId|casaCompradoraId|prédioId|preço</c>. Quem vende fica sem teto, quem compra muda para lá.</summary>
    HouseSold,

    /// <summary>Um pai ou uma mãe abandonou o filho dependente (AD-197d, ordem de quem o possui) — payload: <c>paiId|filhoId|casaNovaId</c>.</summary>
    ChildAbandoned,
    /// <summary>Um recém-chegado montado no criador de personagem (AD-197t) se instalou na cidade, vindo de fora — payload:
    /// <c>npcId|cidadeId|origemCidadeId (vazio = de fora do mundo)|dinheiro</c>.</summary>
    CharacterArrived,

    /// <summary>Uma pessoa montada no criador de personagem (AD-197t) entrou numa família da cidade — payload:
    /// <c>npcId|cidadeId|papel (child, sibling, spouse, relative)|parenteId|dinheiro</c>.</summary>
    CharacterJoinedFamily,

    /// <summary>#63 (AD-366): alguém que dava falta de quem voltou soube que ele está vivo — viu com os próprios olhos ou ouviu de quem
    /// sabia (crença, não verdade) — payload: <c>quemSoubeId|quemVoltouId|como (viu, ouviu)|deQuemOuviuId (-1 se viu)|diasSumido</c>.</summary>
    LearnedAlive,

    /// <summary>#688: quem vive no mundo viu um sinal no céu — payload: <c>eventoId|tipo (SolarEclipse, LunarEclipse, Comet, SolarStorm,
    /// Supernova, Impact = o corpo vindo)|força em milésimos</c>.</summary>
    SkySign,

    /// <summary>#688: um corpo do espaço caiu no planeta — payload: <c>eventoId|Mt de TNT|km daqui|frio no auge em centésimos de °C</c>.</summary>
    AsteroidImpact,

    /// <summary>#688: uma casa veio abaixo ou pegou fogo — payload: <c>causa (blast, fire; #754: collapse)|prédioId|cidadeId</c>. Quem morava nela fica sem teto.</summary>
    HouseDestroyed,

    /// <summary>#688: uma tempestade solar derrubou a rede elétrica — payload: <c>eventoId|nT|horas</c>.</summary>
    GridFailure,

    /// <summary>#688: o planeta do mundo, ou a estrela dele, acabou — payload: <c>eventoId|causa</c>.</summary>
    WorldEnded,

    /// <summary>ADR-0073: o portador de um poder trocou de forma — payload: <c>npcId|poderId|formaId|como</c> (como: assumiu, troca,
    /// vontade, prazo, energia, sono, emocao, fraqueza, poder ou o atributo que caiu).</summary>
    PowerFormChanged,

    /// <summary>ADR-0073: o portador aprendeu uma forma nova — payload: <c>npcId|poderId|formaId|regra</c> (a regra do dado que valeu).</summary>
    PowerFormLearned,

    /// <summary>ADR-0073: um prédio foi danificado — payload: <c>prédioId|cidadeId|danoEmMilésimos (o total)|autorId (0 = ninguém, o vento)|x|y</c>.</summary>
    StructureDamaged,

    /// <summary>#196: alguém começou um protótipo na bancada — payload: <c>npcId|cidadeId|etapa|x|y|minutos</c> (o lugar da montagem).</summary>
    PrototypeStarted,

    /// <summary>#196: o protótipo está há dias sem ninguém na bancada — payload: <c>npcId|cidadeId|etapa|x|y|motivo</c> (doenca, fome, sede,
    /// tempo, obra, sem-tempo).</summary>
    PrototypeStalled,

    /// <summary>#196: a pessoa voltou à bancada parada — payload: <c>npcId|cidadeId|etapa|x|y|diasParado</c>.</summary>
    PrototypeResumed,

    /// <summary>#196: o protótipo acabou — payload: <c>npcId|cidadeId|etapa|x|y|como|designId|dias</c> (como: funcionou, falhou, morte, mudou,
    /// largou; designId 0 = nenhum).</summary>
    PrototypeEnded,

    /// <summary>#690 (ADR-0068): alguém deixou este universo (para quem fica, sumiu) — payload: <c>npcId|travessia</c>.</summary>
    TravelerDeparted,

    /// <summary>#690 (ADR-0068): alguém de outro universo (ou de volta a este) está aqui — payload:
    /// <c>npcId|travessia|contraparteId (-1 = ninguém daqui é a mesma pessoa)|dinheiro</c>.</summary>
    TravelerArrived,

    /// <summary>#690 (ADR-0068): uma travessia não saiu como se queria — payload:
    /// <c>npcId|resultado (PartialSuccess, Failure, CriticalFailure)|saúde perdida</c>.</summary>
    CrossingWentWrong,

    /// <summary>#317: o vento do dia feriu prédios — payload: <c>ventoEmDécimosDeMetroPorSegundo|prédios</c>. Causa dos <see cref="StructureDamaged"/> do dia.</summary>
    WindStorm,

    /// <summary>#217: um morto voltou à vida por um poder — payload: <c>quemVoltouId|quemFezId|diasMorto|vínculos</c>.</summary>
    DeadReturned,

    /// <summary>#217: um herdeiro devolveu a parte de quem voltou, ou ficou com ela — payload: <c>quemVoltouId|herdeiroId|devolvido|herdado</c>.</summary>
    EstateReclaimed,

    /// <summary>#217: alguém percebeu um fantasma pela primeira vez — payload: <c>quemId|fantasmaId|como (viu, ouviu)</c>.</summary>
    GhostNoticed,

    /// <summary>#217: uma família deixou a casa assombrada — payload: <c>casaId|prédioId|fantasmaId</c>.</summary>
    HouseAbandoned,

    /// <summary>#217: um fantasma partiu — payload: <c>fantasmaId|como (prazo, libertado)|quemId (-1 se ninguém)</c>.</summary>
    GhostDeparted,

    /// <summary>#217: uma criança reconheceu um lugar ou uma pessoa de outra vida — payload:
    /// <c>criançaId|quemFoiId|pessoaId (-1 = o lugar)|como (lugar, acolheu, estranhou)</c>.</summary>
    PastLifeRecalled,

    /// <summary>#697: um mundo habitado longe daqui acabou, e alguém de lá veio parar neste: entra no registro quando a consequência chega —
    /// payload: <c>eventoId|causa|corpoId|espécie|população|quandoMs|anos-luz</c>.</summary>
    DistantWorldEnded,

    /// <summary>#697: quem fugia caiu aqui — payload: <c>viagemId|corpoId|partidaMs|anos a bordo|anos-luz|x|y|fimId|fimMs</c>. A causa é o fim do mundo
    /// dele; sem causa = chegou antes do fim.</summary>
    StrangerFell,

    /// <summary>#697: alguém achou quem caiu — payload: <c>npcId|quemAchouId|viagemId|idade</c>.</summary>
    StrangerFound,

    /// <summary>#697: alguém passou a criar quem veio de fora — payload: <c>npcId|quemCriaId|laço (como em <see cref="OrphanTakenIn"/>)</c>.</summary>
    StrangerRaised,

    /// <summary>#697: quem caiu não foi salvo — payload: <c>viagemId|motivo (died: morreu à espera; empty: não há ninguém vivo; full: o teto de gente)</c>.</summary>
    StrangerLost,

    /// <summary>#697: um objeto caiu do céu — payload: <c>fall|objetoId|x|y</c>.</summary>
    RelicFell,

    /// <summary>#697: alguém achou um objeto que veio de fora e o levou para casa — payload: <c>npcId|objetoId|peçaId|como veio (fall, stranger)</c>.</summary>
    RelicFound,

    /// <summary>#697: alguém fez um objeto de outro — payload: <c>npcId|objetoId|peçaId|feito de</c>.</summary>
    RelicMade,

    /// <summary>#697: um poder despertou em alguém, sem herança — payload: <c>npcId|poderId|origem (biology:, exposure: ou training:)</c>.</summary>
    PowerAwakened,

    /// <summary>#317: o vendaval chegou à cidade nesta hora — payload: <c>ventoEmDécimosDeMetroPorSegundo|pessoasNaRua</c>.</summary>
    GaleBegan,

    /// <summary>#317: o vendaval feriu quem estava na rua — payload: <c>npcId|ventoEmDécimosDeMetroPorSegundo|saúdePerdida</c>.</summary>
    GaleInjury,

    /// <summary>#304: alguém fez uma peça que não existia e ela entrou no catálogo do mundo — payload: <c>npcId|objetoId|nome|motivo|peçaA|peçaB|preço|horas</c>.</summary>
    PieceInvented,

    /// <summary>#304: o protótipo não deu certo (a madeira e as horas se foram) — payload: <c>npcId|nome|motivo|porquê</c> (porquê: quebrou, lento, encaixe).</summary>
    PieceTrialFailed,

    /// <summary>#304: outra pessoa aprendeu a fazer a peça, fazendo — payload: <c>npcId|inventorId|objetoId|nome</c>.</summary>
    PieceCopied,

    /// <summary>#144: alguém próximo soube de uma morte que não viu — payload: <c>quemSoubeId|mortoId|como (testemunha, procura, conversa,
    /// vila)|deQuemOuviuId (-1 se ninguém em especial)|horasDepois</c>.</summary>
    DeathNewsHeard,

    /// <summary>#966: o céu e o mar avisam que vem vendaval — payload: <c>ventoEmDécimosDeMetroPorSegundo (o da chegada)|horasAntes</c>.</summary>
    GaleWarning,

    /// <summary>#966: o vendaval passou — payload: <c>ventoEmDécimosDeMetroPorSegundo (o maior)|horas</c>.</summary>
    GalePassed,

    /// <summary>#166: o povo reconheceu uma doença que não existia (terceiro caso) — payload:
    /// <c>doençaId|nome|origem|maeId (vazio = nenhuma)|especie (vazio = nenhuma)|cidadeId</c> (origem: Mutation, Animal).</summary>
    DiseaseEmerged,

    /// <summary>#166: a doença nova circula há anos: é da terra — payload: <c>doençaId|nome|casos|mortes</c>.</summary>
    DiseaseBecameEndemic,

    /// <summary>#166: uma doença que o mundo criou deixou de existir — payload: <c>doençaId|nome|casos|mortes|diasQueDurou</c>.</summary>
    DiseaseExtinct,

    /// <summary>#166: alguém de fora do mundo (console, cenário) soltou uma doença nele — payload:
    /// <c>doençaId|nome|cidadeId|npcIds</c>.</summary>
    DiseaseIntroduced,

    /// <summary>#166: por medo da doença, uma casa com doente se fechou — payload: <c>casaId|quemDecidiuId|doenteId|doençaId</c>.</summary>
    HouseholdQuarantined,

    /// <summary>#179: nasceu um animal de tração numa casa — payload: <c>animalId|espécie|casaId|cidadeId</c>.</summary>
    DraftAnimalBorn,

    /// <summary>#179: morreu um animal de tração — payload: <c>animalId|espécie|casaId|cidadeId|causa (fome, velhice, doenca, solto)</c>.</summary>
    DraftAnimalDied,

    /// <summary>#179: uma casa vendeu um animal de tração a outra — payload: <c>animalId|espécie|casaVendedoraId|casaCompradoraId|preço</c>.</summary>
    DraftAnimalSold,

    /// <summary>#115: a cidade ficou anos seguidos longe demais da referência da própria cultura e quem vive nela passou a se
    /// reconhecer como outro povo — payload: <c>culturaNovaId|cidadeId|culturaMaeId|distancia (pontos)|pessoas</c>.</summary>
    CultureEmerged,

    /// <summary>#1155: alguma coisa enfraqueceu um portador à vista de quem não sabia — payload: <c>npcId|tipo</c>.</summary>
    PowerWeakened,

    /// <summary>#116: gente em confiança mútua funda uma organização — payload: <c>organizacaoId|liderId|tipo|cidadeId|membros</c>.</summary>
    OrganizationFounded,
    /// <summary>#116: alguém entrou — payload: <c>organizacaoId|npcId|tipo</c>.</summary>
    OrganizationJoined,
    /// <summary>#116: alguém deixou de poder ser membro (mudou de cidade ou de ofício) — payload: <c>organizacaoId|npcId|tipo</c>.</summary>
    OrganizationLeft,
    /// <summary>#116: outro assume; a causa é a saída (ou a morte) de quem liderava — payload:
    /// <c>organizacaoId|novoLiderId|antigoLiderId|tipo|regra</c>.</summary>
    OrganizationLeaderChanged,
    /// <summary>#116: sobrou gente de menos e ela acabou; a causa é a última saída — payload:
    /// <c>organizacaoId|tipo|cidadeId|membros que restavam</c>.</summary>
    OrganizationDissolved,

    /// <summary>#194: um poço ou chafariz ficou sem água — payload: <c>poçoId|cidadeId|tipo (poco, chafariz)|x|y|motivo</c> (estiagem,
    /// sem-cuidado, uso). Vem da obra que o ergueu.</summary>
    WellDried,

    /// <summary>#194: o poço que secou voltou a dar água — mesmo payload, sem motivo.</summary>
    WellRefilled,

    /// <summary>#194: o poço que ninguém cuidou desabou e sumiu — mesmo payload.</summary>
    WellAbandoned,

    /// <summary>#165: alguém assumiu um ofício da cidade — payload: <c>npcId|cidadeId|oficio (juiz, guarda)|como (respeito, riqueza, idade, heranca, contratado)</c>.</summary>
    OfficeTaken,

    /// <summary>#165: um acusado (ou o fora da lei reconhecido) foi preso até a corte — payload: <c>npcId|casoId|crime|como (flagrante, guarda, reconhecido, entregou-se)</c>.</summary>
    Arrested,

    /// <summary>#165: alguém deixou a prisão — payload: <c>npcId|casoId|como (fianca, sem_sustento, sem_caso, inocentado, cumpriu, sentenca, fuga, fuga_asilo)|fianca paga|dias</c>.</summary>
    Released,

    /// <summary>#165: quem julga perdoou, em todo ou em parte — payload: <c>npcId|juizId|casoId|pena de antes|pena que ficou|pago</c>.</summary>
    Pardoned,

    /// <summary>#165: um banido voltou escondido para a casa dos seus — payload: <c>npcId|casoId|casaId|dias fora</c>.</summary>
    OutlawReturned,

    /// <summary>#165: um acusado que fugia entrou no asilo do lugar que o cenário declara — payload: <c>npcId|casoId|crime</c>.</summary>
    AsylumTaken,

    /// <summary>#151: o corpo não dá mais para o trabalho pesado e a pessoa larga o ofício — payload: <c>npcId|capacidade (0–100)</c>.</summary>
    RetiredFromWork,

    /// <summary>#151: um idoso que depende de cuidado foi morar com quem cuide dele — payload: <c>idosoId|acolhedorId|casaId|laco</c>.</summary>
    ElderTakenIn,

    /// <summary>#1166: quem atravessa entrou numa etapa — payload: <c>npcId|passagem|etapa (Prepare, Open, Pass, Arrive)|x|y</c>.</summary>
    PassageStage,

    /// <summary>#1166: algo interrompeu a travessia — payload: <c>npcId|causa (Injury, Held, Energy, GiveUp)|etapa|saúde perdida|1 se foi levado
    /// assim mesmo|quem segurou (0 = ninguém)</c>.</summary>
    PassageBroken,

    /// <summary>#1166: alguém percebeu a passagem e reagiu — payload: <c>npcId|quemAtravessaId|como (Light, Sound, Tremor)|reação (Flee, Stop,
    /// Follow)|etapa</c>. Quem só guardou na lembrança não gera evento.</summary>
    PassageWitnessed,

    /// <summary>#187: uma casa pede socorro a quem mora longe — payload: <c>quemPede|aQuem|cidadeId|meio|x|y|designId|minutos</c> (meio: a-pe, toque;
    /// designId 0 = a pé; minutos até chegar).</summary>
    HelpAsked,

    /// <summary>#187: o pedido chegou — payload: <c>quemOuviu|quemPediu|meio|designId|casasQueRepetiram|minutos</c>; causa: o pedido.</summary>
    HelpHeard,

    /// <summary>#172: alguém sem emprego foi chamado por dia — payload: <c>npcId|tipo (ceifa, casa)|oficinaId ou casaId|jornal</c>.</summary>
    DayJobTaken,

    /// <summary>#172: o trato por dia acabou — payload: <c>npcId|tipo|oficinaId ou casaId|motivo (fim, emprego, preso, corpo, cuidado…)|horas|pago</c>.</summary>
    DayJobEnded,

    /// <summary>#172: parado há muito, alguém achou vaga em outra cidade e partiu com a casa — payload: <c>npcId|cidadeId|oficinaId|moradores</c>.</summary>
    MovedForWork,

    /// <summary>#168: a casa comprou peças de ferro (faca, panela, ferramenta de quintal) da oficina — payload:
    /// <c>casaId|oficinaId|recursoId|unidades|moeda</c>.</summary>
    HomeWaresBought,

    /// <summary>#168: a cidade repartiu parte do que passa da reserva do cofre entre as casas — payload: <c>cidadeId|moeda|moradores|porMorador</c>.</summary>
    CommonsShared,

    /// <summary>#170: o salário de uma oficina passou por um décimo da tabela do ofício — payload: <c>oficinaId|ofícioId|antesPm|depoisPm</c>
    /// (milésimos da tabela).</summary>
    WageChanged,

    /// <summary>#171: uma casa, uma parcela de terra ou uma cota de sócio mudou de dono — payload: <c>bem (casa, terra, cota)|id|deId|paraId|como
    /// (obra, venda, heranca, partida, penhora)|preço (na cota, a parte em décimos de milésimo)|cidadeId</c>; −1 = a comuna.</summary>
    PropertyTransferred,

    /// <summary>#171: uma família passou a morar numa casa, ou o trato dela mudou — payload: <c>prédioId|famíliaId|donoId|trato (propria, familia,
    /// aluguel, abrigo)|aluguel</c>.</summary>
    HouseOccupied,

    /// <summary>#171: a fazenda pagou a renda do ano ao dono da parcela — payload: <c>parcelaId|donoId|fazendaId|moeda|grão|como</c>.</summary>
    LandRentPaid,

    /// <summary>#171: a corte mandou pagar uma dívida em parcelas — payload: <c>emprestimoId|tomadorId|credor|saldo|parcela|decisão</c>.</summary>
    DebtJudged,

    /// <summary>#1191: um impacto derrubou ou lançou alguém — payload: <c>npcId|quem empurrou (-1 = ninguém)|caido ou lancado|causa (golpe, disparo, estouro, corpo,
    /// veiculo, vento, desabamento)|velocidade em cm/s|dano do choque|x|y|prédio em que bateu (-1 = nenhum)|1 se desmaiou</c>.</summary>
    BodyThrown,

    /// <summary>#1163: alguém viu passar quem corre rápido demais — payload: <c>quem viu|quem corria (-1 = só viu um rastro)|x|y|velocidade em m/s|como reagiu</c>
    /// (<c>Look</c>, <c>Startle</c>, <c>Fear</c> ou <c>Awe</c>; ausente nos mundos de antes da #1361).</summary>
    StreakSeen,

    /// <summary>#955: a vida propôs algo a quem um jogador conduz — payload: <c>npcId|tipo|quemPropõe (0 = ninguém)|valor</c>.</summary>
    LifeProposalMade,

    /// <summary>#955: a resposta — payload: <c>npcId|tipo|quemPropôs|aceitou, recusou, sem-resposta ou partiu (um dos dois deixou este universo, #691)</c>.</summary>
    LifeProposalAnswered,

    /// <summary>#208: quem concluiu possessão foi atrás de quem saiba tratar — payload: <c>quemProcuraId|corpoId|quemTrataId (-1 = a
    /// cidade não tem ninguém que saiba)</c>.</summary>
    RiteSought,

    /// <summary>#208: um ritual sobre quem se crê possuído acabou — payload: <c>quemTrataId|corpoId|quemChamouId|como</c> (como: fortaleceu,
    /// falhou, escapou = o corpo não ficou, material = não havia, paga = quem chamou não tinha, recusou = o jogador que conduz o corpo não quis,
    /// interrompido = quem trata ou o corpo foi preso, ou quem trata caiu ou morreu).</summary>
    RiteHeld,

    /// <summary>#691 (ADR-0069): outro universo se aproxima deste, e a incursão entrou numa etapa — payload:
    /// <c>testemunhaId (ou x)|incursão|etapa|causa|o outro universo</c>.</summary>
    IncursionStage,

    /// <summary>#691 (ADR-0069): a incursão acabou — payload: <c>testemunhaId (ou x)|incursão|tipo do desfecho|desfecho</c>.</summary>
    IncursionEnded,

    /// <summary>#691 (ADR-0069): uma leva de quem fugiu de um universo que acabou chegou a este — payload:
    /// <c>quem vem à frente|incursão|leva (a partir de 1)|pessoas|famílias|o universo que acabou</c>.</summary>
    RefugeesArrived,

    /// <summary>#1188: alguém levou o corpo de quem morreu — payload: <c>mortoId|quemId|1 se era da família|x|y|prédio (-1 = na rua)</c>.</summary>
    BodyTaken,

    /// <summary>#192: um jovem foi servir na casa de outra família (cama, comida e soldada, contrato de um ano) — payload:
    /// <c>jovemId|chefeId|casaId|casaDeOrigemId</c> (-1 = sem casa).</summary>
    ServiceBegan,

    /// <summary>#192: o serviço acabou — payload: <c>jovemId|casaId|anosDeServiço|motivo</c> (casa -1 = nenhuma; motivo: casou, idade, voltou, gravidez,
    /// sem-paga, casa-acabou, mudanca, partiu, morte, saiu).</summary>
    ServiceEnded,

    /// <summary>#192: os pais deram o dote no casamento — payload: <c>quemDáId|filhoId|cônjugeId|moedas</c>.</summary>
    DowryPaid,

    /// <summary>#1186: quem espera o casamento perguntou, cobrou, magoou-se, deu o ultimato ou desistiu — payload:
    /// <c>quemEsperaId|quemNãoRespondeId|degrau (EngagementStage)|diasEsperados</c>, e na desistência o motivo (EngagementMotive).</summary>
    EngagementStrained,

    /// <summary>#201: a pequena que ainda não anda ficou só fora de casa — payload: <c>criançaId|quemId|x|y</c>; a causa é a morte, o sequestro ou o sumiço de quem a levava, se foi isso.</summary>
    ChildStranded,

    /// <summary>#201: alguém achou a pequena que estava só e a tomou nos braços — payload: <c>criançaId|quemId|x|y|horasSó</c>.</summary>
    ChildFound,

    /// <summary>#148: alguém passou a querer algo da vida — payload: <c>npcId|tipo|meta|causa (trait:Nome, home, envy, lived:Tipo, chance)|deQuemId (-1 = ninguém)</c>.</summary>
    AspirationFormed,

    /// <summary>#148: o desfecho do que alguém queria — payload: <c>npcId|tipo|desfecho (achieved, abandoned, changed)|causa|dias desde que quis</c>.
    /// A causa do evento é o <see cref="AspirationFormed"/> dela.</summary>
    AspirationEnded,

    /// <summary>#149: um casamento, uma morte ou um nascimento chamou família e vizinhos — payload:
    /// <c>npcId (quem recebe)|costume (Wedding, Funeral, Christening)|chamados|tick em que começa|x|y</c>. Vem do fato que o convocou.</summary>
    CustomCalled,

    /// <summary>#96: uma prática virou ofício (ou um ofício esquecido voltou) — payload: <c>ofícioId|habilidadeId|cidadeId|fundadorId|chave</c>.</summary>
    TradeEmerged,

    /// <summary>#96: ninguém mais exerce nem sabe um ofício nascido no mundo — payload: <c>ofícioId|habilidadeId|cidadeId|-1|chave</c>.</summary>
    TradeForgotten,

    /// <summary>#61: uma cultura deu nome a uma coisa que nasceu no mundo — payload: <c>quem (-1 = ninguém em particular)|culturaId|coisa|token</c>.</summary>
    ThingNamed,

    /// <summary>#61: um povo isolado virou linhagem própria — payload: <c>linhagemId|de onde saiu (0 = a de todos)|cidadeId|pessoas|distância ‰</c>.</summary>
    LineageSplit,

    /// <summary>#61: alguém fundou uma ideologia — payload: <c>ideologiaId|fundadorId|cidadeId|o que ela muda</c>. A causa é o acontecimento que marcou a cidade.</summary>
    IdeologyFounded,

    /// <summary>#61: alguém aderiu a uma ideologia — payload: <c>ideologiaId|npcId|quemContouId</c> (-1 = ninguém: chegou sozinho ao mesmo). A causa é a fundação dela.</summary>
    IdeologyAdopted,

    /// <summary>#61: ninguém mais segue uma ideologia — payload: <c>ideologiaId|cidadeId|quantos já a seguiram</c>.</summary>
    IdeologyFaded,

    /// <summary>#178: alguém caiu de uma peça que o levava pelo ar — payload: <c>npcId|designId|altura em mm|dano|morto ou ferido</c>.</summary>
    FlightFell,

    /// <summary>#186: uma casa passou a atender gente de fora — payload: <c>prédioId|casaId|quemAtendeId|lugares|camas|falta|nome</c>
    /// (falta: <c>companhia:N</c> e <c>cama:N</c>, a que levou a isso). Vem da obra que a preparou.</summary>
    HouseOpened,

    /// <summary>#186: a casa deixou de atender — payload: <c>prédioId|casaId|motivo (sem-gente, sem-dono)|atendidos|nome</c>.</summary>
    HouseClosed,

    /// <summary>#186: alguém alugou uma cama numa casa aberta — payload: <c>npcId|prédioId|casaNovaId|aluguel|motivo (aperto, sem-teto)</c>.</summary>
    BedTaken,

    /// <summary>#186: o hóspede deixou a cama — payload: <c>casaId|prédioId|motivo (saiu, atraso)</c>.</summary>
    BedLeft,

    /// <summary>#218: uma parte de um prédio passou a ser feita com a técnica da cidade — payload:
    /// <c>prédioId|casaId|parte|nível|tecnologia|como (tentativa, reforma, casa-nova)</c>.</summary>
    BuildingImproved,

    /// <summary>#204: alguém chegou a passeio ao bairro denso de outra cidade — payload: <c>npcId|cidadeDele|cidadeVisitada|x|y|horasDeCaminho</c>.</summary>
    VisitorArrived,

    /// <summary>#204: o visitante foi embora — payload: <c>npcId|cidadeDele|cidadeVisitada|x|y|horasLá|noites|moedaDaCama|moedaDoMercado|motivo
    /// (tempo, trabalho, medo, comida, cama, cidade, preso, interrompida; #151: cuida-de-idoso, ajuda-em-casa, dependente, resguardo)</c>.</summary>
    VisitorLeft,

    /// <summary>#1361: o primeiro espanto com quem corre por poder, de quem nunca viu nem ouviu falar disso: vira fato e corre de boca em boca — payload:
    /// <c>quem corria (-1 = só se viu um rastro)|quem viu|x|y|velocidade em m/s|como reagiu</c>.</summary>
    RunnerSeen,

    /// <summary>#1361: alguém passou da velocidade do som, e a onda foi com ele — payload: <c>x|y|velocidade em m/s</c>. O vidro que quebrar aponta para este fato.</summary>
    SonicBoom,

    /// <summary>#1361: alguém foi visto armando o chão contra quem corre por poder — payload: <c>quem armou|x|y|o quê (rope, grease, ice, sand)</c>. Contra quem, só ele e quem ouvir dele.</summary>
    SnareSet,

    /// <summary>#189: a casa amanheceu com frio e sem lenha nenhuma para queimar — payload: <c>casaId|grausAbaixoDoConforto×100</c>.</summary>
    HouseWentCold,

    /// <summary>#189: alguém da casa acabou uma roupa de inverno — payload: <c>quemFezId|paraQuemId|recursoDoMaterial</c>.</summary>
    WinterGarmentMade,
    /// <summary>#167: um animal foi caçado por gente — payload: <c>animalId|caçadorId|espécie|unidadesDeCarne</c>.</summary>
    AnimalHunted,

    /// <summary>#167: quem caçava voltou ferido — payload: <c>caçadorId|saúdePerdida</c>.</summary>
    HuntingAccident,

    /// <summary>#167: o dono do celeiro vendeu o que não valia guardar — payload: <c>fazendaId|anosGuardadosMilli|celeiro|àsCasas|raçãoECerveja</c>.</summary>
    GranarySale,

    /// <summary>#210: começou um incêndio — payload: <c>focoId|x|y|o quê (building, crop, woods)|alvoId|causa|0</c>.</summary>
    FireStarted,

    /// <summary>#210: o fogo pulou para outro lugar — payload: <c>focoId|x|y|o quê|alvoId|causa|foco de onde veio</c>.</summary>
    FireSpread,

    /// <summary>#210: um foco acabou — payload: <c>focoId|x|y|o quê|alvoId|causa|queimado (milésimos)|minutos|quantos apagaram|mortos|como
    /// (agua, chuva, fim)</c>.</summary>
    FireOut,

    /// <summary>#210: um prédio se perdeu no fogo — payload: <c>prédioId|x|y|focoId|casaId (-1 = ninguém morava)|obraId (-1 = sem obra)|causa</c>.</summary>
    BuildingBurned,

    /// <summary>#1444: alguém subiu de nível no domínio de um dos seus poderes — payload: <c>npcId|nível (id do dado)|poderId</c>.</summary>
    PowerMastered,

    /// <summary>#1444: alguém ensinou outro a lidar com o poder — payload: <c>npcId|mestreId|poderId</c>.</summary>
    PowerTaught,

    /// <summary>#1371: o feitiço errado voltou contra quem lançou — payload: <c>quem|poder|dano</c>.</summary>
    SpellBackfired,

    /// <summary>#1371: uma turma teve aula — payload: <c>quem ensinou|turma|quantos aprenderam</c>.</summary>
    PowerLessonHeld,

    /// <summary>#1371: gente de fora viu — payload: <c>quem mostrou|poder|quantas testemunhas|multa paga</c>.</summary>
    PowerSecretBroken,

    /// <summary>#1371: a testemunha esqueceu — payload: <c>quem apagou|testemunhaId</c>.</summary>
    PowerSecretErased,

    /// <summary>#1371: uma poção saiu do fogo — payload: <c>quem|poção|força (‰)|veneno (‰)</c>.</summary>
    PotionBrewed,

    /// <summary>#1371: alguém bebeu — payload: <c>quem|poção|força (‰)|veneno (‰)</c>.</summary>
    PotionDrunk,

    /// <summary>#1371: a carta chegou, e a pessoa entrou numa escola do povo — payload: <c>quem|escola|casa</c>.</summary>
    PowerSchoolEntered,

    /// <summary>#1371: a pessoa fez a prova — payload: <c>quem|escola|nota (‰)|passou (1 ou 0)</c>.</summary>
    PowerExamHeld,

    /// <summary>#1371: a casa com mais pontos ganhou a taça — payload: <c>escolaId|casa|pontos</c>.</summary>
    PowerCupWon,

    /// <summary>#1371: duas casas jogaram no ar — payload: <c>escolaId|casa|pontos|outra casa|pontos</c>.</summary>
    PowerMatchPlayed,

    /// <summary>#1371: o conselho julgou quem lançou o proibido — payload: <c>quem|poder|testemunhas|dias de pena (0 = absolvido)</c>.</summary>
    PowerTrialHeld,

    /// <summary>#1371: alguém entrou para o círculo que usa o proibido — payload: <c>quem|quem chamou (-1 = ninguém)</c>.</summary>
    PowerCircleJoined,

    /// <summary>#1371: o mal que muda o corpo passou numa mordida — payload: <c>quem|mal|agressorId</c>.</summary>
    PowerCurseCaught,

    /// <summary>#1371: abriu uma escola fundada no jogo — payload: <c>quem|escolaId|local de trabalho (-1 = no largo)|cidade</c>.</summary>
    PowerSchoolFounded,

    /// <summary>#1371: uma escola veio abaixo — payload: <c>escolaId|prédio</c>.</summary>
    PowerSchoolFell,

    /// <summary>#739: uma oficina ou um prédio público veio abaixo e ficou em ruína no lugar — payload: <c>causa (blast)|prédioId|x|y</c>. Nada se produz ali até o
    /// conserto, que é de quem trabalha nele.</summary>
    BuildingWrecked,

    /// <summary>#1174: o guardião do jogo agiu — payload: <c>quemId (-1 = ainda não se sabe quem)|observadorId (o agente; -1 = nenhum)|degrau|resultado</c>.</summary>
    GuardianActed,

    /// <summary>#1444: alguém pediu ajuda a outra pessoa — payload: <c>quemPede|paraQuemId|tipo|pedidoId</c>.</summary>
    FavorAsked,

    /// <summary>#1444: a resposta a um pedido, ou o que foi feito dele — payload: <c>ajudanteId|quemPede|tipo|pedidoId|Promised, Refused, Claimed, Kept, Broken ou Caught</c>.</summary>
    FavorAnswered,

    /// <summary>#1444: um pedido acabou — payload: <c>quemPede|ajudanteId|tipo|pedidoId|cumprido, resolvido ou prazo</c> (ajudante -1 = ninguém).</summary>
    FavorEnded,

    /// <summary>#1022: alguém visitou quem está preso — payload: <c>visitanteId|presoId|porções de comida que deixou|casoId</c>.</summary>
    PrisonVisited,

    /// <summary>#754: um prédio danificado foi interditado — payload: <c>prédioId|cidadeId|x|y|casaId (-1 = ninguém morava)|dano (milésimos)</c>.</summary>
    BuildingClosed,

    /// <summary>#1461: quem morreu foi enterrado — payload: <c>mortoId|quemId (-1 = a cidade)|1 se era da família|x|y|marca</c>.</summary>
    Buried,

    /// <summary>#1433: um veículo bateu — payload: <c>quemId|donoId (ou quem foi atingido; -1 = ninguém)|x|y|em quê (person, vehicle, tree, building, none)|alvoId|causa (sono, chuva, noite, pressa, impericia, distracao)|estrago do veículo (milésimos)|saúde perdida
    /// por quem dirigia|desfecho (pagou, deve, fugiu, nada)</c>.</summary>
    VehicleCrashed,

    /// <summary>#1433: o veículo da casa voltou do conserto — payload: <c>casaId|x|y|moedas|estrago que sobrou (milésimos)</c>.</summary>
    VehicleMended,

    /// <summary>#1566: um jornal publicou — payload: <c>matériaId|jornal|assunto|quemId (-1 = não se diz)|vitimaId (-1 = não se diz)|x|y|o que se sabe de quem fez (0 a 4)|repórterId (-1 = ninguém)|cidadeId</c>.</summary>
    NewsPublished,

    /// <summary>#1566: alguém cobrou para calar um segredo — payload: <c>autorId|vitimaId|quantia|resposta (pagou, recusou, denunciou, confrontou)</c>.</summary>
    SecretBlackmailed,

    /// <summary>#1566: um segredo foi vendido — payload: <c>vendedorId|compradorId|de quem é o segredo|quantia</c>.</summary>
    SecretSold,

    /// <summary>#1426: a prefeitura mudou o aperto do imposto — payload: <c>cidadeId|aperto antes (milésimos)|aperto agora|bolsa|reserva pretendida|subiu ou baixou</c>.</summary>
    CityTaxChanged,

    /// <summary>#164: quem apanhava em casa fugiu — payload: <c>npcId|agressorId|laco (filho, pai, outro)|casaId nova|para (parente, vizinho, outra-vila)|donoDaCasaId (-1 em outra vila)</c>.</summary>
    FledHome,

    /// <summary>#164: apareceu a gravidez que veio de violência, e a casa e a vila reagiram — payload: <c>maeId|autorId|reacao (marido-aceita, marido-rejeita, marido = é de quem joga, sozinha, casamento)</c>.</summary>
    UnwantedPregnancy,

    /// <summary>#164: a mãe decidiu sobre a criança que veio de violência — payload: <c>criancaId|maeId|decisao (aceita, entregue, sem-quem-acolha)|casaId</c>.</summary>
    UnwantedChild,

    /// <summary>#1436: uma gestante decidiu interromper a gestação — payload: <c>maeId|paiId|causa|desfecho (interrompida, seguiu, morte)|saúdePerdida|quantosSouberam|casoId (-1 = nenhum)</c>.</summary>
    PregnancyEnded,

    /// <summary>#1436: um recém-nascido que ninguém acolheu não foi deixado viver — payload: <c>criancaId|maeId|causa|quantosSouberam|casoId (-1 = nenhum)</c>.</summary>
    NewbornRefused,
}
