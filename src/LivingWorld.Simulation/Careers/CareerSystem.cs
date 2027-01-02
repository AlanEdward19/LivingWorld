using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Careers;

/// <summary>#263: dono da capacidade CAREERS. De hora em hora, no dado do catálogo <c>Careers</c>: avisa quem o jogador conduz (a hora do trabalho), manda para o turno quem ninguém
/// conduz, registra a falta de quem não saiu a tempo, emite e cobra as contas da casa e faz quem está sem emprego e é de casa de carreira procurar vaga. A volta do turno é evento
/// agendado no instante exato (<see cref="HandleEvent"/>). Sem o bloco <c>Careers</c> no cenário ou sem ninguém no livro, nada roda (o hash do mundo não muda).</summary>
[LivingCapability("CAREERS", Events = [WorldEventKind.PieceInvented, WorldEventKind.PieceTrialFailed, WorldEventKind.PieceCopied, WorldEventKind.CityTaxChanged], Consumers = ["economy.wages", "player.career-card"])]
// O despejo do locador (#355) reusa WorldEventKind.Evicted, classificado uma vez em LODGING (como Fired, que fica em EMPLOYMENT).
[RunsAfter(typeof(BehaviorDecisionSystem))]
public sealed class CareerSystem : ISimulationSystem
{
    public const string SystemName = "careers";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.Careers is not { } ledger || CareerWork.CatalogOf(world) is not { } catalog) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        long dayMs = (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;
        long day = nowMs / dayMs;
        int hod = (int)(nowMs % dayMs / WorldMillis.PerHour);

        RunDue(world, nowMs); // #246: a entrevista marcada
        if (hod == 0 && ledger.Rhythms is { Count: > 0 } rhythms && rhythms.RemoveAll(x => world.FindNpc(new NpcId(x.Npc)) is not { IsAlive: true }) > 0) world.CareersChanged(); // #281: o livro de ritmo de quem morreu (ou saiu do mundo) não fica para sempre

        foreach (var job in ledger.Jobs.ToList()) TickJob(world, ctx, ledger, catalog, job, nowMs);
        LivingWorld.Simulation.Objects.Making.Hourly(world, ctx, ledger, catalog, nowMs); // #304: quem tem oficina e um motivo começa um protótipo
        Workshop.Hourly(world, ledger, catalog, nowMs); // #498: as encomendas da freguesia de fora chegam à oficina

        LivingWorld.Simulation.Objects.Vehicles.Hourly(world, nowMs); // #1426: a casa nova escolhe o veículo dela
        LivingWorld.Simulation.Objects.CarCrash.Hourly(world, ctx, nowMs); // #1433: o conserto do que bateu
        if (hod == catalog.Rules.BillHour) CareerWork.TickBills(world, ctx, nowMs);
        if (hod == catalog.Rules.BillHour) Phones.RentalWork.Daily(world, nowMs); // #1366: as moradias para alugar
        Phones.PhoneWork.Hourly(world, ctx, nowMs, hod); // #1366: as mensagens do celular
        if (hod == catalog.Rules.BillHour) { LivingWorld.Simulation.Objects.Visits.Prune(world); LivingWorld.Simulation.Objects.HomePlan.Prune(world); } // #278: a intenção de quem morreu ou se mudou, o hábito de quem morreu e a compra de casa sem moradores saem do livro
        if (catalog.Plain is { } plain && world.ObjectCatalog?.Needs is not null) // #279: o turno comum (sem carreira) tem pausas e efeitos hora a hora; só quem tem catálogo de necessidades (o sandbox)
            foreach (var npc in world.AliveNpcIndex.Alive)
                if (npc.ExtraNeeds is not null) CareerWork.ApplyPlain(world, npc, plain, nowMs);
        CareerWork.MeterLights(world);
        LivingWorld.Simulation.Objects.HomeRepair.Hourly(world, ctx, nowMs); // #427: quem conserta a peça quebrada (o morador que sabe, o ofício chamado)
        if (hod == 10) IdleSearch(world, ctx, ledger, catalog, nowMs);
    }

    /// <summary>A passada de um emprego: a ida (o despertador, o aviso, a saída na janela) e a falta. #263: a saída é no minuto de <see cref="CareerWork.LeaveMs"/> (o começo menos a caminhada e a folga):
    /// no mundo de minuto a passada da hora agenda o evento <c>w</c> para esse minuto, e o evento roda esta mesma passada (o despertador e o aviso são de outra hora, a falta também).</summary>
    private static void TickJob(WorldState world, TickContext ctx, CareerLedger ledger, CareerCatalog catalog, CareerJob job, long nowMs)
    {
        long dayMs = (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;
        long day = nowMs / dayMs;
        int hod = (int)(nowMs % dayMs / WorldMillis.PerHour);
        if (world.FindNpc(new NpcId(job.Npc)) is not { IsAlive: true } npc) { ledger.RemoveJob(job.Npc); world.CareersChanged(); return; }
        if (catalog.Find(job.Career) is not { } def) return;
        var level = def.Levels[Math.Clamp(job.Level, 0, def.Levels.Count - 1)];
        CareerWork.RefreshCommute(world, npc, job, def); // #278: o tempo de ida do emprego é do livro (renovado uma vez por dia), não conta a cada leitura
        if (def.OnSite) { CareerWork.TickOnSite(world, ctx, npc, job, def, level, catalog, nowMs); return; } // #285: o posto no bairro: o corpo vai a pé e trabalha no mapa
        if (job.ReturnMs > 0) { CareerWork.ApplyAway(world, npc, job, level, nowMs, nowMs); return; } // #270: o turno em curso dá fome, bexiga e pausas hora a hora
        if (!CareerWork.IsWorkday(world, catalog, level, day) || job.ShiftDay == day || LivingWorld.Simulation.Cities.Works.UnsafeBuildings.ShutOut(world, npc)) return; // #754: com o prédio fechado não há turno nem falta
        int leave = CareerWork.LeaveHour(world, npc, def, level, job.Employer);
        long leaveMs = CareerWork.LeaveMs(world, npc, def, level, job.Employer, day);
        if (world.FineTime && nowMs < leaveMs && leaveMs - nowMs < WorldMillis.PerHour) ctx.ScheduleEventAtMs(leaveMs, SystemName, $"w|{npc.Id.Value}|{leaveMs}"); // #263: sai no minuto da caminhada
        if (catalog.Rules.AlarmLeadHours > 0 && hod == leave - catalog.Rules.AlarmLeadHours) CareerWork.Alarm(world, ctx, npc, level, nowMs); // #271: o despertador (dado) acorda quem dorme a tempo de se arrumar e sair
        if (npc.ControllerId is not null)
        {
            if (hod == leave - catalog.Rules.NoticeLeadHours && catalog.Rules.NoticeLeadHours > 0)
            {
                ledger.Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, "shift-soon",
                    $"Hora do trabalho em {catalog.Rules.NoticeLeadHours} h: {level.TitleFor(npc.Sex)}, às {level.StartHour:00}:00.", 0, "go", catalog.Rules.NoticeKeep);
                world.CareersChanged();
            }

            // playtest 7: com o livre-arbítrio ligado (dado) e sem ordem de andar ou usar, o corpo sai para o turno sozinho, como o parceiro: o jogador que não conduz não perde o emprego em 3 dias
            // #272: a hora de sair é uma janela até o começo do turno, não um instante: o corpo que comia ou tomava banho justo na hora cheia (8º teste: comia às 07:00) saía depois, em vez de faltar
            // #275: na última hora da janela quem ainda está num uso longo (o telefone de 8º teste: 06:05 a 08:25) larga o uso e sai: a hora de sair não espera o fim da conversa. Só a ordem de andar ou agir do jogador vence
            if (catalog.Rules.FreeWillGoes && nowMs >= leaveMs && hod <= level.StartHour && LivingWorld.Simulation.Objects.CriticalNeeds.FreeWill(world, npc)
                && npc.ControlledAction is null or ActionType.Idle or ActionType.Sleep && (hod >= level.StartHour || LivingWorld.Simulation.Players.PlayerTasks.Of(world, npc) is null))
            {
                if (!CareerWork.CallInSick(world, npc, nowMs, ctx)) CareerWork.Depart(world, ctx, npc, nowMs); // #320: com o sintoma que faz faltar, avisa e fica
                return;
            }
        }
        else if (nowMs >= leaveMs && hod <= level.StartHour) // playtest 15: uma janela até o começo do turno, não a hora exata: o mundo que começa NA hora de sair (07:00, a primeira passada horária é a das 08:00) fazia a professora faltar ao primeiro dia
        {
            if (!CareerWork.CallInSick(world, npc, nowMs, ctx)) CareerWork.Depart(world, ctx, npc, nowMs); // #320
            return;
        }

        if (hod == level.StartHour + catalog.Rules.GraceHours) CareerWork.Absent(world, ctx, npc, nowMs);
    }

    /// <summary>#246 (AD-237): as entrevistas marcadas cuja hora chegou correm agora. #281: a de uma viagem do motor (<c>LeaveMs</c> posto) tem o evento <c>i</c> dela, que corre depois da ida <c>a</c>, com o corpo no empregador: com o passo grosso a hora cheia
    /// rodava antes dos eventos de 1 min antes e a entrevista caía com o corpo ainda em casa ("você não estava"). Se o evento nunca correu, `InterviewLateHours` (#284) depois ela roda mesmo assim.</summary>
    internal static void RunDue(WorldState world, long nowMs)
    {
        if (world.Careers is not { } ledger) return;
        long grace = (CareerWork.CatalogOf(world)?.Rules.InterviewLateHours ?? 1) * (long)WorldMillis.PerHour; // a rede de segurança: a viagem cujo evento `i` se perdeu (mundo recarregado no meio, evento descartado) roda depois do valor próprio do dado (#284: não a tolerância do turno)
        foreach (var search in ledger.Searches.Where(x => x.InterviewAtMs > 0 && x.InterviewAtMs <= nowMs && (x.LeaveMs == 0 || x.InterviewAtMs + grace < nowMs)).ToList()) CareerWork.RunInterview(world, search, nowMs);
    }

    /// <summary>Quem ninguém conduz, adulto, sem emprego e de casa de carreira, olha as vagas de vez em quando (a chance do dado por dia) e se candidata: o mesmo caminho do jogador.</summary>
    private static void IdleSearch(WorldState world, TickContext ctx, CareerLedger ledger, CareerCatalog catalog, long nowMs)
    {
        if (catalog.Rules.IdleSearchPerDay <= 0) return;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.ControllerId is not null || npc.Household is not { } home || !ledger.HasAccount(home.Value) || ledger.JobOf(npc.Id.Value) is not null) continue;
            if (LivingWorld.Simulation.Extraordinary.Study.StudyTradesLife.Holds(world, npc)) continue; // #1371
            if (CareerWork.IsAway(world, npc) || ledger.SearchOf(npc.Id.Value) is { PendingCareer: not null } or { BackMs: > 0 }) continue; // a caminho de uma candidatura (ou já com uma marcada): não recomeça no meio
            if (!CareerWork.WorkingAge(world, catalog, npc)) continue; // a idade de trabalhar é do dado (a mesma do jornal e da candidatura)
            if (world.Rng.OneShot($"job-idle-{npc.Id.Value}-{nowMs}").NextDouble() >= catalog.Rules.IdleSearchPerDay) continue;
            CareerWork.Search(world, npc, nowMs);
            CareerWork.Pursue(world, ctx, npc, nowMs); // #279: o mesmo caminho do jogador (a ida e o horário do empregador)
        }
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        var parts = evt.Payload?.Split('|');
        if (parts is { Length: 3 } && parts[0] is "a" or "i" or "b" && long.TryParse(parts[1], out long tripNpc) && long.TryParse(parts[2], out long tripAt) && world.FindNpc(new NpcId(tripNpc)) is { IsAlive: true } traveller)
        {
            if (parts[0] == "a") CareerWork.LeaveToApply(world, ctx, traveller, tripAt);
            else CareerWork.TripEvent(world, ctx, traveller, parts[0], tripAt);
            return;
        }

        if (parts is { Length: 3 } && parts[0] == "w" && long.TryParse(parts[1], out long goer) && world.Careers is { } careers && careers.JobOf(goer) is { ReturnMs: 0, ArriveMs: 0 } shift && CareerWork.CatalogOf(world) is { } cat)
        {
            TickJob(world, ctx, careers, cat, shift, world.CurrentDate.TotalMilliseconds); // #263: a hora de sair a pé chegou (no minuto)
            return;
        }

        if (parts is { Length: 3 } && parts[0] == OutsideCall.Event && long.TryParse(parts[1], out long caller) && long.TryParse(parts[2], out long callBack) && world.FindNpc(new NpcId(caller)) is { IsAlive: true } tradesman)
        {
            OutsideCall.Return(world, ctx, tradesman, callBack); // #491: a volta do chamado de fora
            return;
        }

        if (parts is { Length: 3 } && parts[0] == LivingWorld.Simulation.Objects.HomeRepair.PollEvent && long.TryParse(parts[1], out long repairer) && world.FindNpc(new NpcId(repairer)) is { IsAlive: true } pro)
        {
            LivingWorld.Simulation.Objects.HomeRepair.OnPoll(world, ctx, pro); // #427: o ofício a caminho do chamado
            return;
        }

        if (parts is not { Length: 3 } || parts[0] != "r" || !long.TryParse(parts[1], out long npcId) || !long.TryParse(parts[2], out long returnMs)) return;
        if (world.Careers?.JobOf(npcId) is not { } job || job.ReturnMs != returnMs || world.FindNpc(new NpcId(npcId)) is not { IsAlive: true } npc) return;
        if (Transit.TransitRides.Missed(world, ctx, npc, world.CurrentDate.TotalMilliseconds)) return; // #1541: o ônibus da volta não veio
        CareerWork.Return(world, ctx, npc, world.CurrentDate.TotalMilliseconds);
    }
}
