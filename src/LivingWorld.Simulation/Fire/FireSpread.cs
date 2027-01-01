using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: um passo de todos os focos: a gente reage, o fogo cresce, a água e a chuva o seguram, ele consome e pula para o que está
/// perto conforme o material, a secura e o vento.</summary>
internal static class FireSpread
{
    internal static void Step(WorldState world, TickContext ctx, FireRules rules, long now)
    {
        var ledger = world.Fire!;
        var fires = ledger.Active.ToArray(); // o que pega neste passo começa a arder no próximo
        var crowd = new FireCrowd(world);
        foreach (var fire in fires)
        {
            var building = fire.Kind == FireTarget.Building ? world.FindBuilding(new BuildingId(fire.Target)) : null;
            var crop = fire.Kind == FireTarget.Crop ? world.FindCropAt(new CellCoord(fire.X, fire.Y)) : null;
            if (fire.Kind == FireTarget.Building && building is null || fire.Kind == FireTarget.Crop && (crop is null || crop.Id.Value != fire.Target))
            {
                Extinguish(world, ctx, fire, "fim", crowd, now);
                continue;
            }

            var weather = FireWeather.At(world, rules, new CellCoord(fire.X, fire.Y));
            var rng = ctx.OneShot($"fire-step:{fire.Id}:{now}");
            FireCrew.React(world, ctx, rules, fire, building, crowd, rng, now);
            string how = Burn(world, ctx, rules, fire, building, crop, weather, crowd, now);
            if (fire.HeatPm < rules.OutBelowPm || fire.BurntPm >= 1000) { Extinguish(world, ctx, fire, fire.BurntPm >= 985 ? "fim" : how, crowd, now); continue; }
            if (fire.HeatPm >= rules.SpreadFromPm) Jump(world, ctx, rules, fire, weather, crowd, rng, now);
        }

        world.TouchFire();
    }

    /// <summary>Cresce, é apagado e consome. Devolve o que mais o segurou neste passo (<c>agua</c>, <c>chuva</c> ou <c>fim</c>).</summary>
    private static string Burn(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Building? building, CropBatch? crop, FireWeather weather, FireCrowd crowd, long now)
    {
        double fuel = building is not null ? Fires.FuelOf(world, building) + Fires.FirewoodFuel(world, building, crowd.HomesOf(building)) : crop is not null ? Fires.FuelOf(world, crop) : rules.Fuels.WoodsPm;
        double dry = building is not null ? 0.5 + weather.Dryness / 2 : weather.Dryness; // dentro de casa o teto e a parede tiram metade do tempo
        double left = 1000 - fire.BurntPm;
        double heat = Math.Min(left, fire.HeatPm + rules.GrowthPerStep * (0.5 + fuel / 2000) * dry * fire.HeatPm * (left - fire.HeatPm) / 1000);
        double water = FireCrew.Douse(world, rules, fire, building, crowd, now), rain = rules.RainPmPerStep * weather.Rain * (building is not null ? 1 / 3.0 : 1);
        heat = Math.Max(0, heat - water - rain);
        int before = fire.BurntPm;
        fire.HeatPm = (int)heat;
        fire.BurntPm = Math.Min(1000, before + (int)Math.Ceiling(rules.BurnPmPerStep * (crop is not null ? rules.CropBurnsFaster : 1) * heat / 1000));
        if (fire.BurntPm > before) FireLosses.Consume(world, ctx, fire, building, crop, before);
        return water >= rain && water > 0 ? "agua" : rain > 0 ? "chuva" : "fim";
    }

    internal static void Extinguish(WorldState world, TickContext ctx, ActiveFire fire, string how, FireCrowd crowd, long now)
    {
        world.Fire!.Active.Remove(fire);
        int helpers = FireCrew.Release(world, fire, crowd, now);
        long out_ = ctx.LogEvent(WorldEventKind.FireOut, $"{fire.Id}|{fire.X}|{fire.Y}|{Fires.NameOf(fire.Kind)}|{fire.Target}|{fire.Cause}|{fire.BurntPm}|"
            + $"{(now - fire.StartMs) / 60_000}|{helpers}|{fire.Dead}|{how}", FireSystem.SystemName, fire.EventId);
        FireLosses.Settle(world, ctx, fire, out_, now);
        world.Fire.Scars.Add(new FireScar { Kind = fire.Kind, Target = fire.Target, X = fire.X, Y = fire.Y });
        if (!world.Fire.Burning)
        {
            world.Fire.Scars.Clear();
            world.Fire.Spent.Clear();
            FireCrew.ReleaseAll(world);
            foreach (long id in world.Fire.Opened ?? []) // de volta à cela na hora seguinte, estejam onde estiverem
                if (world.FindNpc(new NpcId(id)) is { IsAlive: true }) world.ReplaceNpcWake(id, world.CurrentDate.TotalHours + 1);
            world.Fire.Opened = null;
        }

        world.TouchFire();
    }

    // ---------------------------------------------------------------- de um para o outro

    private static void Jump(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, FireWeather weather, FireCrowd crowd, WorldRng rng, long now)
    {
        var box = Fires.BoxOf(world, fire);
        double reach = rules.SpreadCells + rules.SpreadCellsPerWindMs * weather.WindMs;
        int guards = 0;
        foreach (var hand in fire.Crew)
            if (hand.ArrivesMs <= now) guards++;
        double strength = rules.SpreadPerStep * fire.HeatPm / 1000.0 * weather.Dryness / (1 + guards * rules.GuardPerHand);

        double Chance((int X0, int Y0, int X1, int Y1) other, double fuelPm, bool wall = false)
        {
            double gap = Fires.Gap(box, other);
            if (gap > reach) return 0;
            double near = 1 - gap / (reach + 1);
            // o vento leva a fagulha; o calor de uma casa em chamas passa sozinho para a parede do lado
            double radiant = wall && fire.Kind == FireTarget.Building ? rules.RadiantPush * (1 - gap / (rules.RadiantCells + 1)) : 0;
            return strength * fuelPm / 1000 * near * near * Math.Max(radiant, weather.Along(rules, (other.X0 + other.X1 - box.X0 - box.X1) / 2.0, (other.Y0 + other.Y1 - box.Y0 - box.Y1) / 2.0));
        }

        int far = (int)reach + 40; // o canto de um prédio fica no máximo a isto da borda dele
        List<Building>? caught = null;
        foreach (var other in crowd.BuildingsNear(box, far))
        {
            if (other.Position is not { } at || other.UnderWork is not null || other.Id.Value == fire.Target && fire.Kind == FireTarget.Building
                || at.X < box.X0 - far || at.X > box.X1 + far || at.Y < box.Y0 - far || at.Y > box.Y1 + far) continue;
            double p = Chance(Fires.BoxOf(other), Fires.FuelOf(world, other), wall: true);
            if (p > 0 && rng.NextDouble() < p) (caught ??= []).Add(other);
        }

        if (caught is not null)
            foreach (var other in caught)
                if (world.Fire!.DamageOf(other.Id.Value) < rules.RuinPm)
                    Fires.Start(world, ctx, FireTarget.Building, other.Id.Value, other.Position!.Value, fire.Cause, null, fire, null, now);

        List<CropBatch>? fields = null;
        foreach (var crop in crowd.CropsNear(box, reach + Fires.CropRadius))
        {
            var at = crop.Plot;
            if (Fires.FuelOf(world, crop) is var fuel and > 0
                && Chance((at.X - Fires.CropRadius, at.Y - Fires.CropRadius, at.X + Fires.CropRadius, at.Y + Fires.CropRadius), fuel) is var p and > 0
                && rng.NextDouble() < p) (fields ??= []).Add(crop);
        }

        if (fields is not null)
            foreach (var crop in fields)
                Fires.Start(world, ctx, FireTarget.Crop, crop.Id.Value, crop.Plot, fire.Cause, null, fire, null, now);

        // mata: sorteia primeiro com a mata fechada e só conta as árvores do quadro sorteado
        const int B = Fires.WoodsBlock;
        var first = Fires.BlockOf(new CellCoord(box.X0 - (int)reach, box.Y0 - (int)reach));
        var last = Fires.BlockOf(new CellCoord(box.X1 + (int)reach, box.Y1 + (int)reach));
        for (int y = first.Y; y <= last.Y; y += B)
            for (int x = first.X; x <= last.X; x += B)
            {
                double p = Chance((x, y, x + B - 1, y + B - 1), rules.Fuels.WoodsPm);
                if (p <= 0) continue;
                double u = rng.NextDouble();
                if (u < p && u < p * Fires.WoodsFuel(world, new CellCoord(x, y)) / Math.Max(1, rules.Fuels.WoodsPm))
                    Fires.Start(world, ctx, FireTarget.Woods, 0, new CellCoord(x, y), fire.Cause, null, fire, null, now);
            }
    }
}
