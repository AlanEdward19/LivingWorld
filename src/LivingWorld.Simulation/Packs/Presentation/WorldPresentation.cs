using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>#106: os efeitos visuais e as formas que o cenário declara em <c>Presentation.effects</c> e <c>Presentation.forms</c>. Só aparência: o
/// cliente desenha por aqui e nenhum sistema decide por eles. Nada é fixo no código: o id e os números são do dado.</summary>
public sealed record WorldPresentation(IReadOnlyList<PresentationEffect> Effects, IReadOnlyList<PresentationForm> Forms,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PresentationRun>? Runs = null)
{
    public static WorldPresentation Empty { get; } = new([], []);

    public PresentationEffect? Effect(string id) => Effects.FirstOrDefault(e => e.Id == id);

    public PresentationForm? Form(string id) => Forms.FirstOrDefault(f => f.Id == id);
}

/// <summary>#1361: a passagem de quem corre muito (<c>movement.trail:&lt;id&gt;</c> no poder). <see cref="Form"/> é a forma do rastro; <see cref="Discharge"/>, quanta descarga
/// salta dele; <see cref="LastsS"/>, os segundos de mundo que ele fica no ar; <see cref="Steps"/>, as quatro velocidades (m/s) em que a corrida muda de degrau.</summary>
public sealed record PresentationRun(
    string Id, string Form, IReadOnlyList<string> Colors, double Width, double Jag, double Discharge, double LastsS, double Light, double Intensity, int Bands,
    IReadOnlyList<double> Steps);

/// <summary>Um efeito. Cores em 6 dígitos hexadecimais (principal, borda, detalhe). <see cref="Width"/> em metros; <see cref="Scale"/> multiplica o
/// tamanho; <see cref="Noise"/> é a turbulência; <see cref="Light"/> é a luz lançada no lugar.</summary>
public sealed record PresentationEffect(
    string Id, string Kind, IReadOnlyList<string> Colors, double Width, double Scale, double Intensity, double Noise, double Light,
    int DurationMs, EffectSound? Sound, EffectCamera? Camera);

/// <summary>Som por síntese: onda, altura em Hz, quanto a altura varre (oitavas), mistura de ruído e volume.</summary>
public sealed record EffectSound(string Id, string Wave, double BaseHz, double Sweep, double Noise, double Gain);

/// <summary>Sensação de câmera: tremor, abertura do campo de visão em graus e pausa de impacto.</summary>
public sealed record EffectCamera(double Shake, double Fov, int HitStopMs);

/// <summary>Uma forma do corpo. Nulo = fica como a pessoa é. <see cref="AuraId"/> é um efeito de tipo <c>aura</c> do mesmo catálogo.</summary>
public sealed record PresentationForm(
    string Id, string Name, double Scale, string? Tint, FormHair? Hair, string? Eyes, FormGlow? Glow, FormOutfit? Outfit, IReadOnlyList<FormPart> Parts,
    string? AuraId, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FormCreature? Creature = null);

/// <summary>#1370: o corpo de uma criatura no lugar do da pessoa: juntas, ossos a mais, massas de carne que o cliente funde numa pele e peças duras. Medidas em metros de um corpo de
/// tamanho 1, de pé (x para a esquerda dele, y do chão para cima, z para a frente). A <see cref="CreatureFlesh.Color"/> é a posição em <see cref="Colors"/>.</summary>
public sealed record FormCreature(
    string Skin, string Gait, double Hover, IReadOnlyList<CreatureColor> Colors, IReadOnlyDictionary<string, IReadOnlyList<double>> Joints,
    IReadOnlyList<CreatureBone> Bones, IReadOnlyList<CreatureFlesh> Flesh, IReadOnlyList<CreaturePart> Parts);

public sealed record CreatureColor(string Color, double Glow);

/// <summary>Um osso a mais (rabo, asa, antena, perna). <see cref="Move"/>: ondula, bate, copia o osso <see cref="Of"/> ou fica parado.</summary>
public sealed record CreatureBone(string Id, string On, IReadOnlyList<double> At, string Move, string? Of, double Swing, double Rate, bool Mirror);

/// <summary>Uma massa de <see cref="From"/> a <see cref="To"/>, com o raio em cada ponta e quanto achata em cada eixo.</summary>
public sealed record CreatureFlesh(string On, IReadOnlyList<double> From, IReadOnlyList<double> To, IReadOnlyList<double> R, IReadOnlyList<double> Flat, int Color, bool Mirror);

public sealed record CreaturePart(string On, string Shape, IReadOnlyList<double> At, IReadOnlyList<double> Size, IReadOnlyList<double> Rot, double Bend, int Color, bool Mirror);

/// <summary>O cabelo da forma. <see cref="Style"/> é o nome do corte no cliente; <see cref="Lift"/>, quanto ele se ergue.</summary>
public sealed record FormHair(string? Color, string? Style, double Lift, double Glow);

public sealed record FormGlow(string? Color, double Strength);

public sealed record FormOutfit(string? Color, double Glow);

/// <summary>Uma peça montada no corpo: primitiva, onde se prende, tamanho e posição em metros, giro em graus. <see cref="Mirror"/> repete do outro lado.</summary>
public sealed record FormPart(
    string Shape, string Anchor, IReadOnlyList<double> Size, IReadOnlyList<double> At, IReadOnlyList<double> Rot, string? Color, double Glow, bool Mirror);
