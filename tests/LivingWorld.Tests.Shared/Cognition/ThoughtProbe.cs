using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Shared.Cognition;

/// <summary>#1428: as escolhas que uma pessoa não faria, contadas de hora em hora numa vila do menu, com os primeiros casos (pessoa, dia e hora).
/// Só lê o mundo. Toda taxa é por adulto e semana, para comparar vilas de tamanho diferente.</summary>
public sealed class ThoughtProbe
{
    public sealed record Case(string Kind, long Npc, long Day, int Hour, string Text);

    private sealed class Life
    {
        public readonly Queue<ActionType> Last = new();
        public ActionType? Doing;
        public ActionType? Purpose;
        public int Same;
        public int Nothing;
        public readonly List<int[]> Days = [];
        public int[] Today = [];
        public int Profession;
        public Personality Who = null!;
        public long Out, Seen;
    }

    public readonly Dictionary<string, long> Count = [];
    public readonly List<Case> Cases = [];
    /// <summary>A pessoa seguida hora a hora, e o diário dela.</summary>
    public long Follow = -1;
    public readonly List<string> Diary = [];
    public double AdultWeeks, VarietyBetween, VarietyWithin;
    public readonly Dictionary<string, (double Hours, double Of)> Shares = [];
    private readonly SortedDictionary<long, Life> _lives = [];
    private readonly Dictionary<string, int> _shown = [];

    public static ThoughtProbe Run(string period, ulong seed, int days, int warmupDays, int stepMs = 0, Action<System.Text.Json.Nodes.JsonObject>? edit = null, BrainRules? brain = null, long follow = -1, Func<PsycheRules, PsycheRules>? mind = null)
    {
        var probe = new ThoughtProbe { Follow = follow };
        var (world, clock) = MenuWorlds.Load(period, seed, edit);
        if (brain is not null) world.UseBrain(brain);
        if (mind is not null) world.NeedsRules = world.NeedsRules with { Psyche = mind(world.NeedsRules.Psyche) };
        int hpd = world.Calendar.HoursPerDay;
        clock.Run(world, warmupDays * hpd + (hpd - world.CurrentDate.Hour) % hpd);
        for (int d = 0; d < days; d++)
            for (int h = 0; h < hpd; h++)
            {
                if (stepMs == 0) clock.Run(world, 1);
                else clock.Run(world, WorldMillis.PerHour / stepMs, stepMs);
                probe.Look(world, d, h, hpd);
            }
        probe.Close(days);
        return probe;
    }

    private void Look(WorldState world, int d, int h, int hpd)
    {
        long now = world.CurrentDate.TotalHours;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.AgeYears(world.CurrentDate) < 16 || npc.CurrentAction is not { } doing) continue;
            AdultWeeks += 1.0 / (7 * hpd);
            if (!_lives.TryGetValue(npc.Id.Value, out var life)) _lives[npc.Id.Value] = life = new Life { Profession = npc.Profession.Id };
            if (h == 0 || life.Today.Length == 0) { life.Today = new int[hpd]; Array.Fill(life.Today, -1); life.Days.Add(life.Today); }
            life.Today[h] = (int)doing;
            life.Who = npc.Personality;
            int hunger = npc.HungerAt(now), thirst = npc.ThirstAt(now), sleep = npc.SleepAt(now);
            var mood = PsycheMechanic.AffectOf(world, npc, now);
            var home = npc.Household is { } id ? world.FindHousehold(id) : null;
            long food = home is null ? 0 : world.EconomyRules.FoodIn(home.Stock);
            string State() => string.Create(CultureInfo.InvariantCulture,
                $"fome {hunger} sede {thirst} sono {sleep} social {npc.SocialAt(now)} moeda {npc.Wallet.Amount} comida {food} luto {mood.Grief:F2} medo {mood.Fear:F2} raiva {mood.Anger:F2} solidão {mood.Loneliness:F2} indo para {npc.TravelPurpose}");
            bool begins = life.Doing != doing;
            life.Same = begins ? 1 : life.Same + 1;

            // vaivém: A, B, A, B em quatro mudanças seguidas de hora
            if (begins)
            {
                life.Last.Enqueue(doing);
                if (life.Last.Count > 4) life.Last.Dequeue();
                var l = life.Last.ToArray();
                if (l.Length == 4 && l[0] == l[2] && l[1] == l[3] && l[0] != l[1]) { Note("vaivem", npc, d, h, $"{l[0]}/{l[1]} duas vezes; {State()}"); life.Last.Clear(); }
            }
            // ida largada: saiu para algo, e na hora seguinte está indo para outra coisa sem ter feito a primeira
            if (life.Doing == ActionType.Travel && life.Purpose is { } wanted and not ActionType.Idle && doing != wanted
                && (doing != ActionType.Travel || npc.TravelPurpose is { } other && other != wanted))
                Note("ida-largada", npc, d, h, $"ia {wanted}, agora {doing}; {State()}");
            life.Purpose = doing == ActionType.Travel ? npc.TravelPurpose : null;

            if (doing == ActionType.Work && h is >= 22 or < 4) Note("trabalha-de-madrugada", npc, d, h, State());
            life.Seen++;
            if (home is not null && home.Location != npc.CurrentLocation && doing != ActionType.Work) life.Out++;
            if (Follow == npc.Id.Value) Diary.Add($"dia {d} {h:D2}h {doing}; {State()} em {npc.CurrentLocation.X},{npc.CurrentLocation.Y} casa {home?.Location.X},{home?.Location.Y} moradores {home?.Members.Count} emprego {npc.Employer?.Value} ofício {npc.Profession.Id}");
            if (doing == ActionType.Eat && life.Same == 3) Note("comendo-3h", npc, d, h, State());
            if (doing == ActionType.Eat && hunger > 90 && thirst > 90) Note("come-saciado", npc, d, h, State());
            if (doing is ActionType.Work or ActionType.Socialize or ActionType.Idle && food > 0 && hunger < 20) Note("fome-com-comida", npc, d, h, $"{doing}; {State()}");
            if (doing is ActionType.Work or ActionType.Socialize or ActionType.Idle && sleep < 10) Note("sono-no-fim", npc, d, h, $"{doing}; {State()}");
            if (doing == ActionType.Work && life.Same == 14) Note("turno-14h", npc, d, h, State());
            if (doing == ActionType.Idle && life.Same == 8) Note(npc.Employer is null ? "parado-8h-sem-emprego" : "parado-8h", npc, d, h, State());
            // à toa de verdade: nem na mata atrás de lenha ou caça, nem com as mãos ocupadas em casa
            bool nothing = doing == ActionType.Idle && !LivingWorld.Simulation.Hearth.HearthNow.Afield(world, npc) && FreeHands.Of(world, npc, out _) == FreeHands.Task.None;
            life.Nothing = nothing ? life.Nothing + 1 : 0;
            if (life.Nothing == 8) Note("sem-fazer-nada-8h", npc, d, h, State());
            Share("sem-fazer-nada-de-dia", h is >= 7 and < 18, nothing);
            if (doing == ActionType.Idle && npc.Employer is null && npc.Wallet.Amount == 0 && food < 1 && h is > 8 and < 17) Note("sem-nada-e-parado", npc, d, h, State());
            if (doing == ActionType.Socialize)
            {
                bool company = false;
                foreach (var o in world.AliveNpcIndex.Alive)
                    if (o.Id != npc.Id && Math.Abs(o.CurrentLocation.X - npc.CurrentLocation.X) <= 3 && Math.Abs(o.CurrentLocation.Y - npc.CurrentLocation.Y) <= 3) { company = true; break; }
                bool inside = home is not null && home.Location == npc.CurrentLocation;
                if (!company) Note((h is >= 22 or < 6 ? "conversa-sozinho-de-noite" : "conversa-sozinho") + (inside ? "" : "-fora") + (npc.SocialAt(now) < 30 ? "-carente" : ""), npc, d, h, State());
            }

            _worth += BrainMechanic.ValueOf(world, npc, now).Total;
            _looks++;
            Share("sem-gente(social<=20)", true, npc.SocialAt(now) <= 20);
            Share("sem-gente-cronico(social<=5)", true, npc.SocialAt(now) <= 5);
            Share("solitario(>=0,2)", true, mood.Loneliness >= 0.2);
            Share("fome-critica", true, hunger <= 20);
            Share("sono-critico", true, sleep <= 20);
            Share("trabalho|calmo", mood is { Grief: < 0.1, Fear: < 0.1, Anger: < 0.1 }, doing == ActionType.Work);
            Share("trabalho|luto", mood.Grief >= 0.3, doing == ActionType.Work);
            Share("convivio|calmo", mood is { Grief: < 0.1, Fear: < 0.1, Anger: < 0.1 }, doing == ActionType.Socialize);
            Share("convivio|luto", mood.Grief >= 0.3, doing == ActionType.Socialize);
            if (npc.Employer is not null && h is >= 7 and < 12)
            {
                // a perda de filho, cônjuge ou pai: a manhã de quem tem emprego, nos primeiros dias e depois
                long since = npc.Psyche?.Memories.Where(m => m.Kind is LifeEventKind.ChildDied or LifeEventKind.SpouseDied or LifeEventKind.ParentDied).Select(m => now - m.Tick).DefaultIfEmpty(-1).Min() ?? -1;
                Share("manha-no-posto|sem-perda", since < 0, doing == ActionType.Work);
                Share("manha-no-posto|perda-3-dias", since is >= 0 and < 72, doing == ActionType.Work);
                Share("manha-no-posto|perda-4-a-10-dias", since is >= 72 and < 240, doing == ActionType.Work);
                Share("manha-no-posto|perda-depois", since >= 240, doing == ActionType.Work);
            }
            bool night = h is >= 20 or < 6, home2 = home is not null && Math.Abs(home.Location.X - npc.CurrentLocation.X) <= 6 && Math.Abs(home.Location.Y - npc.CurrentLocation.Y) <= 6;
            Share("fora-de-noite|calmo", night && mood.Fear < 0.1, !home2);
            Share("fora-de-noite|medo", night && mood.Fear >= 0.3, !home2);
            bool owes = world.Credit?.Loans is { } loans && loans.Any(x => x.Borrower == npc.Id.Value) || world.Food?.Debts is { } debts && debts.Any(x => x.Borrower == npc.Id.Value);
            Share("trabalho|devendo", owes, doing == ActionType.Work);
            Share("trabalho|sem-divida", !owes, doing == ActionType.Work);
            Share("convivio|devendo", owes, doing == ActionType.Socialize);
            Share("convivio|sem-divida", !owes, doing == ActionType.Socialize);
            if (npc.Spouse is { } sp && world.FindNpc(sp) is { IsAlive: true } spouse && h is >= 17 and < 22)
            {
                double love = world.Relationships.TryGetValue(new(npc.Id, sp), out var rel) ? rel.Affection : 0;
                bool together = Math.Abs(spouse.CurrentLocation.X - npc.CurrentLocation.X) <= 6 && Math.Abs(spouse.CurrentLocation.Y - npc.CurrentLocation.Y) <= 6;
                Share("noitinha-junto|ama", love >= 70, together);
                Share("noitinha-junto|nao-ama", love < 40, together);
            }
            life.Doing = doing;
        }

        void Share(string name, bool of, bool hit)
        {
            if (!of) return;
            var s = Shares.GetValueOrDefault(name);
            Shares[name] = (s.Hours + (hit ? 1 : 0), s.Of + 1);
        }
    }

    private void Note(string kind, Npc npc, int d, int h, string text)
    {
        Count[kind] = Count.GetValueOrDefault(kind) + 1;
        if (_shown.GetValueOrDefault(kind) >= 5) return;
        _shown[kind] = _shown.GetValueOrDefault(kind) + 1;
        Cases.Add(new(kind, npc.Id.Value, d, h, text));
    }

    /// <summary>Quanto o dia muda: entre dois adultos do mesmo ofício no mesmo dia, e entre dois dias seguidos da mesma pessoa (fração das horas).</summary>
    private void Close(int days)
    {
        Tell(days);
        Traits["valor-do-estado"] = _worth / Math.Max(1, _looks); // o que o cérebro tenta melhorar: corpo, despensa, moeda e humor (AD-160b)
        double between = 0, within = 0;
        long pairs = 0, turns = 0;
        foreach (var life in _lives.Values)
            for (int i = 1; i < life.Days.Count; i++, turns++) within += Differ(life.Days[i], life.Days[i - 1]);
        foreach (var trade in _lives.Values.Where(l => l.Days.Count == days).GroupBy(l => l.Profession))
        {
            var people = trade.ToList();
            for (int i = 0; i < people.Count; i++)
                for (int j = i + 1; j < people.Count; j++)
                    for (int k = 0; k < days; k++, pairs++) between += Differ(people[i].Days[k], people[j].Days[k]);
        }
        (VarietyBetween, VarietyWithin) = (between / Math.Max(1, pairs), within / Math.Max(1, turns));
    }

    /// <summary>Quanto cada traço aparece no que a pessoa faz (correlação entre adultos), e quantas vezes a semana de uma pessoa se parece mais com a
    /// semana anterior dela do que com a de qualquer outra do mesmo ofício (<c>reconhecida</c>; <c>acaso</c> é o que a sorte daria).</summary>
    private void Tell(int days)
    {
        var people = _lives.Values.Where(l => l.Days.Count == days).ToList();
        if (people.Count < 5) return;
        double Part(Life l, params ActionType[] acts) => l.Days.Sum(d => d.Count(a => acts.Contains((ActionType)a))) / (double)(days * l.Today.Length);
        var trades = people.GroupBy(l => l.Profession).ToDictionary(g => g.Key, g => g.Average(l => Part(l, ActionType.Work))); // cada um contra a média do ofício
        Traits["extroversao~convivio"] = Correlation(people, l => l.Who.Extroversion, l => Part(l, ActionType.Socialize));
        Traits["disciplina~trabalho"] = Correlation(people, l => l.Who.Conscientiousness, l => Part(l, ActionType.Work));
        Traits["disciplina-impulso~trabalho"] = Correlation(people, l => l.Who.Conscientiousness - l.Who.Impulsivity, l => Part(l, ActionType.Work) - trades[l.Profession]);
        Traits["ambicao~trabalho"] = Correlation(people, l => l.Who.Ambition, l => Part(l, ActionType.Work));
        Traits["abertura~fora-de-casa"] = Correlation(people, l => l.Who.Openness, l => l.Out / (double)l.Seen);
        int known = 0, asked = 0;
        double luck = 0;
        foreach (var trade in people.GroupBy(l => l.Profession))
        {
            var mates = trade.ToList();
            if (mates.Count < 2) continue;
            for (int w = 0; (w + 2) * 7 <= days; w += 2)
                foreach (var me in mates)
                {
                    var mine = Week(me, w + 1);
                    double own = Apart(Week(me, w), mine);
                    if (mates.All(o => ReferenceEquals(o, me) || Apart(Week(o, w), mine) > own)) known++;
                    asked++;
                    luck += 1.0 / mates.Count;
                }
        }
        if (asked > 0) (Traits["reconhecida"], Traits["acaso"]) = (known / (double)asked, luck / asked);

        static double[] Week(Life l, int week)
        {
            int hpd = l.Days[0].Length;
            var v = new double[hpd * 16];
            for (int d = week * 7; d < week * 7 + 7; d++) for (int h = 0; h < hpd; h++) if (l.Days[d][h] is >= 0 and < 16 and var a) v[h * 16 + a]++;
            return v;
        }
        static double Apart(double[] a, double[] b) { double s = 0; for (int i = 0; i < a.Length; i++) s += Math.Abs(a[i] - b[i]); return s; }
    }

    public readonly Dictionary<string, double> Traits = [];
    private double _worth, _looks;

    private static double Correlation(List<Life> people, Func<Life, double> x, Func<Life, double> y)
    {
        double mx = people.Average(x), my = people.Average(y);
        double xy = people.Sum(p => (x(p) - mx) * (y(p) - my)), xx = people.Sum(p => (x(p) - mx) * (x(p) - mx)), yy = people.Sum(p => (y(p) - my) * (y(p) - my));
        return xx * yy == 0 ? 0 : xy / Math.Sqrt(xx * yy);
    }

    private static double Differ(int[] a, int[] b)
    {
        int n = 0, different = 0;
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
            if (a[i] >= 0 && b[i] >= 0) { n++; if (a[i] != b[i]) different++; }
        return n == 0 ? 0 : different / (double)n;
    }

    public IEnumerable<string> Lines(string head, bool cases)
    {
        var inv = CultureInfo.InvariantCulture;
        yield return string.Create(inv, $"{head} adultos-semana={AdultWeeks:F0} entre-pessoas={VarietyBetween:F3} entre-dias={VarietyWithin:F3} ")
            + string.Join(" ", Count.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => string.Create(inv, $"{c.Key}={c.Value / AdultWeeks:F2}")));
        yield return $"{head} fração: " + string.Join(" ", Shares.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => string.Create(inv, $"{s.Key}={s.Value.Hours / s.Value.Of:F3}({s.Value.Of:F0})")));
        yield return $"{head} pessoas: " + string.Join(" ", Traits.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => string.Create(inv, $"{t.Key}={t.Value:F3}")));
        foreach (var line in Diary) yield return $"{head} DIÁRIO {Follow} {line}";
        if (!cases) yield break;
        foreach (var c in Cases.OrderBy(c => c.Kind, StringComparer.Ordinal)) yield return $"{head} CASO {c.Kind} pessoa {c.Npc} dia {c.Day} {c.Hour:D2}h: {c.Text}";
    }
}
