namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>#106 (ADR-0070): os efeitos e as formas que o cenário declara em <c>Presentation</c>. Só aparência: nenhum sistema decide por eles.
/// O cliente desenha pelo dado e os poderes apontam para os ids. Cores em hexadecimal de 6 dígitos, minúsculas, sem <c>#</c>.</summary>
public sealed record WorldPresentation(IReadOnlyList<PresentationEffect> Effects, IReadOnlyList<PresentationForm> Forms)
{
    public static WorldPresentation Empty { get; } = new([], []);

    public PresentationEffect? Effect(string id) => Effects.FirstOrDefault(e => e.Id == id);

    public PresentationForm? Form(string id) => Forms.FirstOrDefault(f => f.Id == id);
}

/// <summary>Um efeito visível. <see cref="Kind"/> escolhe o desenho (<see cref="PresentationLoader.Kinds"/>); <see cref="Width"/> em metros;
/// <see cref="Light"/> é a força da luz que ele joga em volta (0 = nenhuma); <see cref="DurationMs"/> 0 = dura enquanto estiver ativo.</summary>
public sealed record PresentationEffect(
    string Id, string Kind, IReadOnlyList<string> Colors, double Width, double Scale, double Intensity, double Noise, double Light,
    int DurationMs, EffectSound? Sound, EffectCamera? Camera);

/// <summary>Som por síntese: onda, tom em Hz, <see cref="Sweep"/> em oitavas do começo ao fim, ruído misturado e volume (0 a 1).</summary>
public sealed record EffectSound(string Id, string Wave, double BaseHz, double Sweep, double Noise, double Gain);

/// <summary>Sensação de impacto: tremor (0 a 1), variação do campo de visão em graus e pausa de impacto em milissegundos.</summary>
public sealed record EffectCamera(double Shake, double Fov, int HitStopMs);

/// <summary>Uma forma do corpo. Campo de cor nulo = a cor da própria pessoa; <see cref="AuraId"/> aponta um efeito de tipo <c>aura</c>.</summary>
public sealed record PresentationForm(
    string Id, double Scale, string? Tint, string? Hair, string? Eyes, string? Glow, FormOutfit? Outfit, IReadOnlyList<FormPart> Parts, string? AuraId);

/// <summary>A roupa da forma: <see cref="Style"/> é o índice de <c>Appearance.OutfitNames</c> (nulo = o corte que a pessoa já veste).</summary>
public sealed record FormOutfit(int? Style, string? Primary, string? Secondary);

/// <summary>Uma peça presa ao corpo, no mesmo formato das partes de <c>Objects[].shape</c>, mais o ponto do corpo em que ela fica.</summary>
public sealed record FormPart(string Shape, IReadOnlyList<double> Size, IReadOnlyList<double> Offset, string Color, string Symmetry, string Anchor);
