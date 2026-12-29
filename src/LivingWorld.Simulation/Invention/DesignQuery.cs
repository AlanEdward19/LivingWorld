using System.Globalization;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Invention;

/// <summary>Uma parte para o cliente desenhar: forma no vocabulário de <c>ObjectPart</c> (box [x,y,z] · cylinder [raio,altura] ·
/// sphere [raio] · capsule [raio,altura]) em metros, offset do centro em metros (Y para cima), parede, junção à mãe e material.
/// <c>Axis</c> "x": cilindro e cápsula deitados ao longo do comprimento (o cliente gira a malha, que nasce em pé).</summary>
public sealed record DesignPartView(string Shape, IReadOnlyList<double> Size, IReadOnlyList<double> Offset, string Axis, double WallM, string Joint, int Parent, int Material, int Coating);

/// <summary>Linha de <c>GET /designs</c>. <c>Function</c> (AD-147): "crossing" (atravessar água) ou "carry" (levar consigo); AD-153:
/// "haul" (levar por terra, puxado); #178: "air" (atravessar pelo ar).</summary>
public sealed record DesignListing(int Id, bool Lost, bool Works, int Knowers, int Items, string Function = "crossing");

/// <summary>Aparência de um material: cor, acabamento (0..1), grão (0..1), condutividade (0..1). O cliente deriva albedo,
/// rugosidade, metálico e textura daqui; nenhum nome, nenhum modelo.</summary>
public sealed record MaterialLookView(int Id, string Color, double Finish, double Grain, double Conductivity);

/// <summary>Contrato de <c>GET /designs/{id}</c> (AD-141): partes, materiais e o que o avaliador mediu; lápide = só a proveniência e
/// (AD-143) <c>Accounts</c>, quantos fatos e relatos da história falavam dele quando se perdeu, e <c>LostTick</c>. #47 (ADR-0081):
/// <c>UsePoints</c> e <c>Measures</c> são a descrição de <see cref="DesignObjects"/>; ausentes se o design não funciona ou é lápide.</summary>
/// <param name="Name">#61: como o povo que a descobriu a chama; nulo sem o bloco <c>EmergentNames</c>.</param>
/// <param name="VariationOf">#61: a invenção de que esta é variação; 0 = é uma invenção própria.</param>
public sealed record DesignView(
    int Id, bool Lost, long InventorId, long Tick, int ParentId, int SecondParentId, string Origin,
    IReadOnlyList<DesignPartView> Parts, IReadOnlyList<MaterialLookView> Materials,
    bool Works, string Failure, int SpeedMmS, long PayloadKg, int DraftMm, int MetacentricMm, int Knowers, int Items,
    int Accounts = 0, long LostTick = 0, string Function = "crossing", HoldsView? Holds = null, PreparationView? Preparation = null,
    long AudibleM = 0, IReadOnlyList<DesignAncestorView>? Lineage = null,
    string? Name = null, int VariationOf = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<LivingWorld.Domain.Objects.ObjectUsePoint>? UsePoints = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<LivingWorld.Domain.Objects.ObjectEffect>? Measures = null);

/// <summary>#187: um elo da cadeia de invenções: a peça, quem a concebeu, quando, a partir de qual (0 = de nenhuma) e o que ela resolve.</summary>
public sealed record DesignAncestorView(int Id, long InventorId, long Tick, int ParentId, string Function);

/// <summary>#177: o que um preparado (função "remedy" ou "contraceptive") é e o que o avaliador mediu: a doença que trata (0 = não
/// engravidar), a mistura (substância e doses), a parte dos casos que evita e a toxicidade (0..1), quem usa agora e se alguém já confirmou o que era suspeita.</summary>
public sealed record PreparationView(int Target, string TargetName, IReadOnlyList<PreparationPartView> Mix, double Efficacy, double Toxicity, int Minutes, int Users, bool Confirmed = false);

public sealed record PreparationPartView(int Substance, string Name, int Doses);

/// <summary>O que um design de carregar mede (AD-147): volume oco e a parte estanque (ml), massa própria e carga que aguenta (g), e
/// se se prende ao corpo. Nulo nos designs de travessia.</summary>
public sealed record HoldsView(long InnerMl, long WatertightMl, long MassG, long CapacityG, bool Worn);

public static class DesignQuery
{
    public const string Unknown = "Design: não existe";

    /// <summary>Designs vivos e lápides, por id.</summary>
    public static IReadOnlyList<DesignListing> All(WorldState world)
    {
        if (world.Invention is not { } ledger || world.InventionRules is not { } rules) return [];
        return ledger.Designs.Select(d => new DesignListing(d.Id, false,
                Works(ledger, d, rules),
                ledger.Known.Count(k => k.DesignId == d.Id && world.FindNpc(new NpcId(k.NpcId)) is { IsAlive: true }),
                ledger.Items.Count(i => i.DesignId == d.Id), FunctionName(ledger.FunctionOf(d.Id))))
            .Concat(ledger.Tombstones.Select(t => new DesignListing(t.DesignId, true, false, 0, 0)))
            .Concat((ledger.Chemistry?.Preparations ?? []).Select(p => new DesignListing(p.Id, false, true,
                ledger.Chemistry!.Known.Count(k => k.DesignId == p.Id), 0, FunctionName(p))))
            .Concat((ledger.Chemistry?.Lost ?? []).Select(t => new DesignListing(t.DesignId, true, false, 0, 0)))
            .OrderBy(l => l.Id).ToList();
    }

    public static Result<DesignView> Of(WorldState world, int id)
    {
        if (world.Invention is not { } ledger || world.InventionRules is not { } rules) return Result<DesignView>.Fail(Unknown);
        if (ledger.FindDesign(id) is not { } design)
        {
            if (ledger.Chemistry?.Find(id) is { } preparation && rules.Chemistry is { } chemistry)
                return Result<DesignView>.Ok(Of(world, ledger.Chemistry, preparation, chemistry));
            foreach (var t in ledger.Tombstones.Concat(ledger.Chemistry?.Lost ?? []))
                if (t.DesignId == id)
                    return Result<DesignView>.Ok(new DesignView(id, true, t.InventorId, t.InventedTick, 0, 0, "", [], [], false, "", 0, 0, 0, 0, 0, 0,
                        t.Accounts, t.LostTick));
            return Result<DesignView>.Fail(Unknown);
        }

        var perf = ledger.PerformanceOf(design, rules);
        var parts = PartsOf(design);
        var materials = LooksOf(design, rules);
        int knowers = ledger.Known.Count(k => k.DesignId == id && world.FindNpc(new NpcId(k.NpcId)) is { IsAlive: true });
        int items = ledger.Items.Count(i => i.DesignId == id);
        bool carry = ledger.FunctionOf(id) == CarryInvention.Function;
        bool haul = ledger.FunctionOf(id) == HaulInvention.Function;
        Sounding? sound = ledger.FunctionOf(id) == SignalInvention.Function && rules.Signals is { } signals ? PhysicsEvaluator.Sound(design.Parts, rules, signals) : null;
        var held = carry ? ledger.ContainmentOf(design, rules) : default;
        var described = DesignObjects.Describe(design, ledger.FunctionOf(id), rules);
        var failure = ledger.IsAir(id) && rules.Air is not null ? ledger.FlightOf(design, rules).Failure
             : haul ? ledger.HaulageOf(design, rules).Failure : carry ? held.Failure
            : sound is { } heard ? heard.Failure : perf.Failure;
        return Result<DesignView>.Ok(new DesignView(
            design.Id, false, design.InventorId, design.Tick, design.ParentId, design.SecondParentId, design.Origin.ToString(),
            parts, materials, Works(ledger, design, rules), failure.ToString(), perf.SpeedMmS, perf.PayloadG / 1000,
            perf.DraftMm, perf.MetacentricMm, knowers, items, Function: FunctionName(ledger.FunctionOf(id)),
            Holds: carry ? new HoldsView(held.InnerMl, held.WatertightMl, held.MassG, held.CapacityG, held.Worn) : null,
            AudibleM: sound?.RangeM ?? 0, Lineage: Lineage(ledger, design),
            VariationOf: ledger.IsVariation(id) ? ledger.RootOf(id) : 0,
            UsePoints: described?.UsePoints, Measures: described?.Effects));
    }

    /// <summary>#187: a cadeia de quem veio de quem, da peça até a primeira que ainda se conhece (ou a sua lápide); nula se não veio de outra.</summary>
    internal static IReadOnlyList<DesignAncestorView>? Lineage(InventionLedger ledger, Design design)
    {
        if (design.ParentId == 0) return null;
        var chain = new List<DesignAncestorView>();
        var seen = new HashSet<int>();
        for (var d = design; d is not null && seen.Add(d.Id); d = ledger.FindDesign(d.ParentId))
        {
            chain.Add(new DesignAncestorView(d.Id, d.InventorId, d.Tick, d.ParentId, FunctionName(ledger.FunctionOf(d.Id))));
            if (d.ParentId == 0 || ledger.FindDesign(d.ParentId) is not null) continue;
            foreach (var t in ledger.Tombstones) // a peça de onde veio já se perdeu: a lápide ainda diz quem e quando
                if (t.DesignId == d.ParentId) { chain.Add(new DesignAncestorView(t.DesignId, t.InventorId, t.InventedTick, 0, "")); break; }
        }
        return chain;
    }

    /// <summary>As partes do design para desenhar, na ordem dele.</summary>
    internal static IReadOnlyList<DesignPartView> PartsOf(Design design) => design.Parts.Select(View).ToList();

    /// <summary>A aparência de cada material (e revestimento) que o design usa, por id.</summary>
    internal static IReadOnlyList<MaterialLookView> LooksOf(Design design, InventionRules rules) =>
        design.Parts.SelectMany(p => new[] { (int)p.Material, p.Coating }).Where(m => m > 0).Distinct().Order()
            .Select(m => rules.Material(m)).OfType<MaterialSpec>()
            .Select(m => new MaterialLookView(m.Id, string.Create(CultureInfo.InvariantCulture, $"#{m.ColorRgb:x6}"),
                m.FinishPm / 1000.0, m.GrainPm / 1000.0, m.ConductivityPm / 1000.0))
            .ToList();

    private static string FunctionName(Preparation p) => p.Target == ChemistryRules.Fertility ? "contraceptive" : "remedy";

    private static DesignView Of(WorldState world, ChemistryLedger ledger, Preparation p, ChemistryRules rules)
    {
        var effect = rules.Target(p.Target) is { } target ? ChemistryEvaluator.Evaluate(p.Ingredients, target, rules) : default;
        string name = p.Target == ChemistryRules.Fertility ? rules.Axes[0] : world.DiseaseRules.Find(p.Target)?.Name ?? "";
        return new DesignView(p.Id, false, p.InventorId, p.Tick, p.ParentId, 0, nameof(DesignOrigin.Invented), [], [],
            effect.Works, effect.Failure.ToString(), 0, 0, 0, 0, ledger.Known.Count(k => k.DesignId == p.Id), 0, Function: FunctionName(p),
            Preparation: new PreparationView(p.Target, name,
                p.Ingredients.Select(i => new PreparationPartView(i.Substance, rules.Substance(i.Substance)?.Name ?? "", i.Doses)).ToList(),
                effect.EfficacyPm / 1000.0, effect.ToxicityPm / 1000.0, effect.Minutes, ledger.Users.Count(u => u.PreparationId == p.Id), p.ConfirmedTick is not null));
    }

    internal static string FunctionName(byte function) =>
        function == AirInvention.Function ? "air" : function == SignalInvention.Function ? "signal" : function == HaulInvention.Function ? "haul" : function == CarryInvention.Function ? "carry" : "crossing";

    /// <summary>Funciona pela sonda da sua função: travessia, conter (AD-147) ou terra (AD-153).</summary>
    internal static bool Works(InventionLedger ledger, Design design, InventionRules rules) => ledger.FunctionOf(design.Id) switch
    {
        AirInvention.Function => rules.Air is not null && ledger.FlightOf(design, rules).Works, // #178
        HaulInvention.Function => ledger.HaulageOf(design, rules).Works,
        CarryInvention.Function => ledger.ContainmentOf(design, rules).Works,
        SignalInvention.Function => rules.Signals is { } signals && PhysicsEvaluator.Sound(design.Parts, rules, signals).Works,
        _ => ledger.PerformanceOf(design, rules).Works,
    };

    /// <summary>O design de que um fato da história fala (vivo ou lápide): é por aqui que um relato aponta para a lápide (AD-143).</summary>
    public static Result<DesignView> OfFact(WorldState world, LivingWorld.Domain.Shared.FactId factId)
    {
        if (world.FindFact(factId) is not { } fact) return Result<DesignView>.Fail(Unknown);
        int id = InventionIntake.DesignIdOf(fact.Kind, fact.Payload);
        return id > 0 ? Of(world, id) : Result<DesignView>.Fail(Unknown);
    }

    /// <summary>Converte mm do motor (X comprido, Z para cima, base em Z) para metros do cliente (Y para cima, centro).</summary>
    private static DesignPartView View(DesignPart p)
    {
        const double M = 0.001;
        IReadOnlyList<double> size = p.Shape switch
        {
            PartShape.Box => [p.LengthMm * M, p.HeightMm * M, p.WidthMm * M],
            PartShape.Sphere => [p.LengthMm * M / 2],
            _ => [p.WidthMm * M / 2, p.LengthMm * M],
        };
        string shape = p.Shape.ToString().ToLowerInvariant();
        string axis = p.Shape is PartShape.Cylinder or PartShape.Capsule ? "x" : "";
        return new DesignPartView(shape, size, [p.OffsetXMm * M, (p.OffsetZMm + p.SpanZ / 2.0) * M, p.OffsetYMm * M],
            axis, p.WallMm * M, p.Joint.ToString().ToLowerInvariant(), p.Parent, p.Material, p.Coating);
    }
}
