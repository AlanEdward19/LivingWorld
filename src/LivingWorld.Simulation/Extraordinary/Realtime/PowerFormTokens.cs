using System.Collections.Concurrent;
using System.Globalization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>De onde vem a energia (<c>fonte:n</c>, energia por hora de mundo).</summary>
public enum PowerEnergySource { Base, Rest, Sun, Food, Training }

/// <summary>Como se aprende uma forma: perto de quem a manifesta, pelo domínio ou por uma emoção forte.</summary>
public enum PowerLearnKind { Contact, Training, Emotion }

/// <summary>O que tira a forma sem o portador querer.</summary>
public enum PowerLossKind { Stat, Sleep, Emotion, Weakness }

/// <summary>O que uma cultura sente diante de um poder à vista.</summary>
public enum PowerReactionKind { Fear, Awe, Hostility }

public readonly record struct PowerReaction(PowerReactionKind Kind, int Strength);

public readonly record struct PowerLearnRule(PowerLearnKind Kind, string Key, int Level);

public readonly record struct PowerLossRule(PowerLossKind Kind, string Key, int Level);

/// <summary>ADR-0073: o parser único (carga do cenário e motor) dos tokens de energia e de forma. O erro cita o token.</summary>
public static partial class PowerFormTokens
{
    /// <summary>O token aceito é lido uma vez: quem pergunta por hora não o reparte de novo. O recusado não fica guardado.</summary>
    private static Result<T> Read<T>(ConcurrentDictionary<string, Result<T>> read, string token, Func<string, Result<T>> parse)
    {
        if (read.TryGetValue(token, out var had)) return had;
        var parsed = parse(token);
        if (parsed.IsSuccess) read[token] = parsed;
        return parsed;
    }

    private static readonly string[] Emotions = ["fear", "anger", "joy", "grief", "shame"];

    public static Result<(PowerEnergySource Source, double PerHour)> Regen(string token) => Read(RegenRead, token, ParseRegen);

    private static readonly ConcurrentDictionary<string, Result<(PowerEnergySource Source, double PerHour)>> RegenRead = new(StringComparer.Ordinal);

    private static Result<(PowerEnergySource Source, double PerHour)> ParseRegen(string token)
    {
        int cut = token.IndexOf(':');
        PowerEnergySource? source = (cut > 0 ? token[..cut] : token) switch
        {
            "base" => PowerEnergySource.Base,
            "rest" => PowerEnergySource.Rest,
            "sun" => PowerEnergySource.Sun,
            "food" => PowerEnergySource.Food,
            "training" => PowerEnergySource.Training,
            _ => null,
        };
        return source is { } known && cut > 0
            && double.TryParse(token[(cut + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double amount)
            && double.IsFinite(amount) && amount > 0
            ? Result<(PowerEnergySource, double)>.Ok((known, amount))
            : Result<(PowerEnergySource, double)>.Fail($"token '{token}' inválido (use base|rest|sun|food|training:<n por hora>)");
    }

    /// <summary><c>contact:&lt;forma&gt;</c>, <c>training:&lt;domínio 1-100&gt;</c> ou <c>emotion:&lt;emoção&gt;:&lt;1-100&gt;</c>.</summary>
    public static Result<PowerLearnRule> Learn(string token) => Read(LearnRead, token, ParseLearn);

    private static readonly ConcurrentDictionary<string, Result<PowerLearnRule>> LearnRead = new(StringComparer.Ordinal);

    private static Result<PowerLearnRule> ParseLearn(string token)
    {
        var parts = token.Split(':');
        if (parts is ["contact", { Length: > 0 } form]) return Result<PowerLearnRule>.Ok(new(PowerLearnKind.Contact, form, 0));
        if (parts is ["training", var mastery] && Level(mastery, out int need)) return Result<PowerLearnRule>.Ok(new(PowerLearnKind.Training, "", need));
        if (parts is ["emotion", var emotion, var level] && Emotions.Contains(emotion) && Level(level, out int strong))
            return Result<PowerLearnRule>.Ok(new(PowerLearnKind.Emotion, emotion, strong));
        return Result<PowerLearnRule>.Fail($"token '{token}' inválido (use contact:<forma>, training:<1-100> ou emotion:<fear|anger|joy|grief|shame>:<1-100>)");
    }

    /// <summary><c>&lt;atributo&gt;:&lt;abaixo de&gt;</c> (qualquer um de <see cref="NpcStatAccessors"/>), <c>asleep</c>, <c>emotion:&lt;emoção&gt;:&lt;1-100&gt;</c> ou <c>weakness</c>.</summary>
    public static Result<PowerLossRule> Loss(string token) => Read(LossRead, token, ParseLoss);

    private static readonly ConcurrentDictionary<string, Result<PowerLossRule>> LossRead = new(StringComparer.Ordinal);

    private static Result<PowerLossRule> ParseLoss(string token)
    {
        var parts = token.Split(':');
        if (parts is ["asleep"]) return Result<PowerLossRule>.Ok(new(PowerLossKind.Sleep, "", 0));
        if (parts is ["weakness"]) return Result<PowerLossRule>.Ok(new(PowerLossKind.Weakness, "", 0));
        if (parts is [var stat, var floor] && NpcStatAccessors.TryGet(stat, out _) && Level(floor, out int below))
            return Result<PowerLossRule>.Ok(new(PowerLossKind.Stat, stat, below));
        if (parts is ["emotion", var emotion, var level] && Emotions.Contains(emotion) && Level(level, out int strong))
            return Result<PowerLossRule>.Ok(new(PowerLossKind.Emotion, emotion, strong));
        return Result<PowerLossRule>.Fail($"token '{token}' inválido (use <atributo>:<1-100>, asleep, weakness ou emotion:<fear|anger|joy|grief|shame>:<1-100>)");
    }

    /// <summary><c>fear</c>, <c>awe</c> ou <c>hostility</c>, com a força: <c>fear:60</c>.</summary>
    public static Result<PowerReaction> Reaction(string token) => Read(ReactionRead, token, ParseReaction);

    private static readonly ConcurrentDictionary<string, Result<PowerReaction>> ReactionRead = new(StringComparer.Ordinal);

    private static Result<PowerReaction> ParseReaction(string token)
    {
        if (token.Split(':') is [var kind, var level] && Level(level, out int strength))
        {
            if (kind == "fear") return Result<PowerReaction>.Ok(new(PowerReactionKind.Fear, strength));
            if (kind == "awe") return Result<PowerReaction>.Ok(new(PowerReactionKind.Awe, strength));
            if (kind == "hostility") return Result<PowerReaction>.Ok(new(PowerReactionKind.Hostility, strength));
        }
        return Result<PowerReaction>.Fail($"token '{token}' inválido (use fear|awe|hostility:<1-100>)");
    }

    /// <summary>#1158: <c>wound:&lt;1-100&gt;</c>, <c>health|sight|hearing:&lt;1-100&gt;</c> ou <c>age:&lt;1-100 anos&gt;</c>.</summary>
    public static Result<(string Kind, int Amount)> Harm(string token) => Read(HarmRead, token, static t =>
        t.Split(':') is [Wound or Age or BodyHarm.Health or BodyHarm.Sight or BodyHarm.Hearing, var level] && Level(level, out int amount)
            ? Result<(string, int)>.Ok((t[..t.IndexOf(':')], amount))
            : Result<(string, int)>.Fail($"token '{t}' inválido (use wound|health|sight|hearing|age:<1-100>)"));

    public const string Wound = "wound", Age = "age";

    private static readonly ConcurrentDictionary<string, Result<(string, int)>> HarmRead = new(StringComparer.Ordinal);

    private static bool Level(string text, out int level) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out level) && level is >= 1 and <= 100;
}
