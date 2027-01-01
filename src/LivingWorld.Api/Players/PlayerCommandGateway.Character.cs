using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>AD-197t: o criador de personagem de verdade — o que a tela pode escolher (famílias da cidade, faixas, teto de dinheiro), a
/// prévia validada pelo motor (só lê, nada vai ao registro) e a pessoa como o motor a tem.</summary>
public sealed partial class PlayerCommandGateway
{
    /// <summary>#1368: de onde saem os poderes que a pessoa nova pode trazer; nulo só em teste sem servidor.</summary>
    public Authoring.PowerCatalogService? Catalog { get; set; }

    /// <summary>#1435: quem cria pode chegar com estes poderes e este domínio? Nulo se pode; a escolha volta com o domínio de cada um. A rota e o canal passam por aqui.</summary>
    public PlayerReply? Arrive(HttpContext? http, IConfiguration? config, ref CharacterSpec spec)
    {
        if (Catalog is not { } catalog) return null;
        (spec, var refused) = catalog.Arrive(http, config, host.Current, spec);
        return refused;
    }

    /// <summary>Prévia: a pessoa que a escolha daria, validada e com o que ficou em branco sorteado pela mesma chave. Não registra.</summary>
    public PlayerReply Preview(string playerId, CharacterSpec spec)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (Catalog is { } catalog) spec = catalog.Fill(world, spec); // #1368
            return Map(CharacterBuilder.Resolve(world, playerId, spec),
                r => new { character = CharacterView(world, r.Npc, r.Role, r.Money, r.Anchor, r.Ancestors, r.Nurse) });
        }
    }

    /// <summary>#566: a semente da primeira pessoa sugerida, só do estado do mundo: seed do mundo, cidade, hora do calendário e o próximo id
    /// de NPC (avança a cada criação e nascimento, então duas criações na mesma hora, até com o tempo pausado, partem de pessoas diferentes).
    /// Mesmo mundo no mesmo estado, mesma semente; sem relógio da máquina nem GUID novo. Cabe em 31 bits (o cliente a soma ao "Outra pessoa").</summary>
    internal static long StartSeed(WorldState world, CityId city)
    {
        ulong h = LivingWorld.Domain.Cities.Spatial.StableHash.Mix(unchecked((long)world.Seed));
        foreach (var part in new[] { CityKey(city), world.CurrentDate.TotalHours, world.NextNpcId })
            h = LivingWorld.Domain.Cities.Spatial.StableHash.Mix(unchecked((long)h) ^ part);
        return (long)(h & 0x3FFFFFFF);
    }

    private static long CityKey(CityId city)
    {
        var bytes = city.Value.ToByteArray(); // estável entre processos (GetHashCode de Guid não é garantido)
        return BitConverter.ToInt64(bytes, 0) ^ BitConverter.ToInt64(bytes, 8);
    }

    /// <summary>O que o criador oferece numa cidade: faixas de idade, altura por sexo, teto de dinheiro, ofícios, trajes, as cidades
    /// de onde se pode chegar e as famílias com, para cada membro, os papéis possíveis (e a faixa de idade de cada laço). Só lê.</summary>
    public PlayerReply CityOptions(Guid cityId)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (world.FindActiveCity(new CityId(cityId)) is not { } city)
                return new PlayerReply(StatusCodes.Status404NotFound, null, $"{PlayerCommands.NotFound} cidade ausente");
            var names = Names?.For(world);
            var growth = world.BodyRules.Growth;
            object Height(Sex sex) => growth.Enabled
                ? new
                {
                    min = Math.Round(growth.AdultHeightMean(sex) - 3.5 * growth.AdultHeightStdDev(sex), 2),
                    max = Math.Round(growth.AdultHeightMean(sex) + 3.5 * growth.AdultHeightStdDev(sex), 2),
                    typical = Math.Round(growth.AdultHeightMean(sex), 2)
                }
                : new { min = 1.40, max = 2.10, typical = sex == Sex.Male ? 1.75 : 1.65 };
            return new PlayerReply(StatusCodes.Status200OK, new
            {
                cityId = city.Id.Value,
                name = city.Name,
                ageMin = MaterializationPrior.AdultYears,
                ageMax = world.PopulationRules.LifeTable.MaxLongevityYears - 1,
                economy = world.EconomyRules.Enabled,
                typicalMoney = world.EconomyRules.Enabled ? CharacterBuilder.TypicalWealth(world, city) : 0,
                moneyCap = world.EconomyRules.Enabled ? CharacterBuilder.MoneyCap(world, city) : 0,
                heightM = new { female = Height(Sex.Female), male = Height(Sex.Male) },
                outfits = Appearance.OutfitNames,
                // #534, só acréscimo: o ofício da mulher ao lado (o criador mostra a forma do sexo escolhido)
                professions = world.PopulationCatalog.ProfessionIds.Order().Select(id => new { id, name = names?.Profession(id) ?? "", nameFemale = names?.Profession(id, Sex.Female) ?? "" }).ToList(),
                roles = CharacterRole.Kinds,
                origins = world.ActiveCities().Where(c => c.Id != city.Id).OrderBy(c => c.Name, StringComparer.Ordinal)
                    .Select(c => new { cityId = c.Id.Value, name = c.Name }).ToList(),
                startSeed = StartSeed(world, city.Id),
                ageMinMinor = CharacterFamilies.MinMinorAge,
                playableAge = CharacterFamilies.PlayableAge, // #220: abaixo disso, a criança pequena cresce com o tempo acelerado
                families = CharacterFamilies.List(world, city).Select(f => new
                {
                    householdId = f.HouseholdId,
                    head = f.Head,
                    members = f.Members.Select(m => new
                    {
                        npcId = m.NpcId,
                        name = m.Name,
                        sex = m.Sex.ToString(),
                        ageYears = m.AgeYears,
                        spouseId = m.SpouseId,
                        roles = m.Roles.ToDictionary(r => r.Key, r => new
                        {
                            available = r.Value.Available,
                            minAge = r.Value.MinAge,
                            maxAge = r.Value.MaxAge,
                            reason = r.Value.Reason,
                            ancestors = r.Value.Ancestors, // #220: o motor registra pais já falecidos para o laço
                            vias = r.Value.Vias.Select(v => new
                            {
                                npcId = v.NpcId,
                                name = v.Name,
                                ageYears = v.AgeYears,
                                minAge = v.MinAge,
                                maxAge = v.MaxAge,
                                relation = v.Relation,
                                ancestors = v.Ancestors,
                            }).ToList(),
                        }),
                    }).ToList(),
                }).ToList(),
            }, null);
        }
    }

    /// <summary>A pessoa como o motor a tem (ou a teria): o que o cliente desenha e mostra vem daqui, nunca da escolha local.</summary>
    internal object CharacterView(WorldState world, Npc npc, CharacterRole role, long money, Npc? relative, Ancestors? ancestors = null,
        CharacterNurse? nurse = null)
    {
        var names = Names?.For(world);
        var look = npc.Appearance;
        int age = npc.AgeYears(world.CurrentDate);
        string given = npc.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        var reading = LivingWorld.Simulation.Population.Naming.CultureNaming.Of(world, npc.Culture).ReadGivenName(given);
        return new
        {
            name = npc.Name,
            sex = npc.Sex.ToString(),
            ageYears = age,
            // #225: a fase da vida pela regra do mundo (a prévia desenha o corpo dela) e de que sexo o nome próprio soa aqui
            lifeStage = world.LifeStageRules.LifeStageOf(age).ToString(),
            nameReads = new { sex = reading?.Sex.ToString() ?? "", ending = reading?.Ending ?? "", ownCulture = reading?.OwnCulture ?? false },
            cityId = npc.City.Value,
            cityName = world.FindCity(npc.City)?.Name ?? "",
            professionId = npc.Profession.Id,
            profession = names?.Profession(npc.Profession.Id, npc.Sex) ?? "",
            cultureId = npc.Culture.Id,
            health = npc.Health,
            money,
            personality = npc.Personality,
            role = new { kind = role.Kind, viaId = role.ViaId ?? 0, relativeId = relative?.Id.Value ?? 0, relativeName = relative?.Name ?? "", fromCityId = role.FromCityId?.ToString() ?? "" },
            look = new
            {
                heightM = Math.Round(npc.Height, 3),
                weightKg = Math.Round(npc.Weight, 1),
                skinTone = look?.SkinTone ?? 50,
                hairTone = look?.HairTone ?? 50,
                hairCurl = look?.HairCurl ?? 50,
                build = look?.Build ?? 50,
                eyeTone = look?.EyeTone ?? 50,
                faceShape = look?.FaceShape ?? 50,
                outfit = look?.Outfit ?? 0,
            },
            outfitName = Appearance.OutfitName(look?.Outfit, npc.Sex), // #646: no sexo da pessoa
            household = npc.Household?.Value ?? 0,
            // #220: os pais já falecidos que o motor registra (nome, nascimento e morte, em anos de mundo), quem amamenta o bebê de colo
            // e, para a criança pequena, a idade a partir da qual o jogador conduz o dia
            ancestors = (ancestors is null ? Array.Empty<Npc>() : new[] { ancestors.Mother, ancestors.Father }).Select(p => new
            {
                npcId = p.Id.Value,
                name = p.Name,
                sex = p.Sex.ToString(),
                bornYear = p.BirthDate.Year,
                diedYear = p.DeathDate?.Year ?? 0,
                diedAge = p.DeathDate is { } died ? CharacterRoles.YearsSince(p.BirthDate, died) : 0,
            }).ToList(),
            nurse = nurse is null ? null : new { npcId = nurse.Nurse.Id.Value, name = nurse.Nurse.Name, mother = nurse.RecordBirth },
            playableAge = CharacterFamilies.PlayableAge,
            smallChild = age < CharacterFamilies.PlayableAge,
        };
    }
}
