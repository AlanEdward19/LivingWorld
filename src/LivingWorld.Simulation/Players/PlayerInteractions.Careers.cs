using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// Parte de PlayerInteractions: o emprego e as contas da casa (#263). O corpo oferece a si mesmo "ir ao trabalho" (na janela do turno), candidatar-se às vagas que a busca listou
// e pagar as contas abertas em casa. Tudo validado contra a oferta do mesmo instante, como o resto.
public static partial class PlayerInteractions
{
    public const string JobKind = "job";
    public const string BillsKind = "bills";
    public const string WillKind = "will";

    /// <summary>#427: consertar a peça quebrada da casa que o corpo sabe consertar (verbo <c>repair:&lt;peça&gt;</c>).</summary>
    public const string RepairKind = "repair";

    private static Result<InteractionResult> FreeWillSwitch(WorldState world, TickContext ctx, Npc npc, string verb)
    {
        if (verb is not ("freewill:on" or "freewill:off") || (Objects.CriticalNeeds.RulesOf(world) is null && !BodyCare.IsOwn(npc))) return Fail("interact: will só aceita freewill:on ou freewill:off, e só com necessidades críticas no cenário");
        bool on = verb == "freewill:on";
        bool caring = BodyCare.Underway(world, npc);
        Objects.CriticalNeeds.SetFreeWill(world, npc, on);
        BodyCare.Switched(world, ctx, npc, on, caring);
        return Result<InteractionResult>.Ok(new InteractionResult(WillKind, npc.Id.Value, verb, 0, 0, "done", on ? "Livre-arbítrio ligado: o corpo sem ordem se cuida sozinho" : "Livre-arbítrio desligado: o corpo só faz o que você manda"));
    }

    private static void CareerOffers(WorldState world, Npc npc, CellCoord at, BuildingId? inside, Household? household, List<InteractionOffer> offers)
    {
        if (CareerWork.CatalogOf(world) is not { } catalog || world.Careers is not { } ledger) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        var verbs = new List<string>();
        var uses = new List<OfferUse>(); // o texto de cada verbo, do dado: o cliente só o mostra
        string label = "";
        if (ledger.JobOf(npc.Id.Value) is { } job && catalog.Find(job.Career) is { } def)
        {
            label = def.Levels[Math.Clamp(job.Level, 0, def.Levels.Count - 1)].TitleFor(npc.Sex);
            if (CareerWork.CannotGo(world, npc, nowMs) is null) { verbs.Add("go"); uses.Add(new OfferUse("go", $"Ir ao trabalho · {label}", 0, null, false)); }
        }
        else if (CareerWork.SearchIsValid(world, catalog, npc, nowMs))
        {
            foreach (var vacancy in CareerWork.Vacancies(world, npc))
            {
                string verb = $"apply:{vacancy.Career.Id}@{vacancy.Employer.Id.Value}";
                verbs.Add(verb);
                uses.Add(new OfferUse(verb, $"Candidatar-se: {vacancy.Entry.TitleFor(npc.Sex)} ({vacancy.Career.Name}, {vacancy.Entry.WagePerHour}/h)", 0, null, false));
            }

            label = "Vagas";
        }

        if (verbs.Count > 0) offers.Add(Offer(JobKind, npc.Id.Value, label, verbs, at) with { Uses = uses });
        if (household is null || inside is null || household.Dwelling != inside) return;
        if (Objects.HomeRepair.Fixable(world, npc) is { Count: > 0 } fixable) // #427: a mesma regra do NPC (a habilidade da peça, a peça comprada); a hora é do jogador
        {
            bool fetch = Objects.HomeRepair.RulesOf(world)?.Shop is not null; // #430: a peça ainda não comprada se busca na loja antes
            offers.Add(Offer(RepairKind, household.Id.Value, "Consertar", fixable.Select(f => $"repair:{f.Piece}").ToList(), at) with
            {
                Uses = fixable.Select(f => new OfferUse($"repair:{f.Piece}", f.Part <= 0 ? $"Consertar {f.Name}" : fetch ? $"Buscar a peça e consertar {f.Name} (peça: {f.Part})" : $"Consertar {f.Name} (peça: {f.Part})", 0, null, false)).ToList(),
            });
        }

        var open = ledger.Bills.Where(b => b.Household == household.Id.Value && b.Open > 0).ToList();
        if (open.Count > 0)
            offers.Add(Offer(BillsKind, household.Id.Value, "Contas", open.Select(b => $"pay:{b.Bill}").ToList(), at) with
            {
                Uses = open.Select(b => new OfferUse($"pay:{b.Bill}", $"Pagar {catalog.FindBill(b.Bill)?.Name ?? b.Bill}: {b.Open + b.Fee}", 0, null, false)).ToList(),
            });
    }

    private static Result<InteractionResult> CareerInteract(WorldState world, TickContext ctx, Npc npc, string kind, long id, string verb)
    {
        var offer = Offers(world, npc).FirstOrDefault(o => o.Kind == kind && o.Verbs.Contains(verb) && (kind == JobKind ? o.Id == id : true));
        if (offer is null) return Fail($"{PlayerCommands.Conflict} interact: {kind} {verb} indisponível agora");
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (kind == RepairKind)
        {
            if (!verb.StartsWith("repair:", StringComparison.Ordinal) || !int.TryParse(verb["repair:".Length..], out int piece)) return Fail("interact: verbo de conserto desconhecido");
            var started = Objects.HomeRepair.StartBy(world, ctx, npc, piece);
            return started.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult(kind, id, verb, 0, 0, "done", started.Value!)) : Fail(started.Error!);
        }

        if (kind == BillsKind)
        {
            var paid = CareerWork.PayBill(world, ctx, npc, verb["pay:".Length..], nowMs);
            return paid.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult(kind, id, verb, 0, 0, "done", paid.Value)) : Fail(paid.Error!);
        }

        if (verb == "go")
        {
            var went = CareerWork.Depart(world, ctx, npc, nowMs);
            return went.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult(kind, id, verb, 0, 0, "done", "Foi trabalhar")) : Fail(went.Error!);
        }

        int at = verb.IndexOf('@');
        if (!verb.StartsWith("apply:", StringComparison.Ordinal) || at < 0 || !long.TryParse(verb[(at + 1)..], out long workplace)) return Fail("interact: verbo de trabalho desconhecido");
        var applied = CareerWork.BeginApply(world, ctx, npc, verb["apply:".Length..at], workplace, nowMs);
        return applied.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult(kind, id, verb, 0, 0, applied.Value.Outcome, applied.Value.Note)) : Fail(applied.Error!);
    }
}
