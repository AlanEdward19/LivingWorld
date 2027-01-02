namespace LivingWorld.Domain.Extraordinary;

/// <summary>#1371: o que o povo veste (bloco opcional <c>Extraordinary.Study.Society.Robes</c>). A veste se compra (<see cref="Price"/>, na loja do tipo <see cref="Shop"/>), gasta em
/// <see cref="Days"/> e serve de <see cref="FromAgeYears"/> em diante: a criança menor usa uma cortada da de casa. <see cref="Uniform"/>: a de quem está na escola, com as cores da casa;
/// a casa que não diz as suas leva as da vez em <see cref="Palette"/>.</summary>
public sealed record StudyWardrobe(string Name, int Shop, int Price, int Days, int FromAgeYears, StudyRobe Uniform, IReadOnlyList<StudyRobe> Styles, IReadOnlyList<string> Palette);

/// <summary>Um modelo de veste: as cores, o chapéu (<c>pointed</c>, <c>wide</c>, <c>hood</c> ou vazio) e a capa. De quem é: de quem trabalha num destes lugares, de uma figura
/// (<see cref="Who"/>: <c>head</c>, <c>lord</c>, <c>circle</c>) ou de quem tem este traço.</summary>
public sealed record StudyRobe(string Name, string Cloth, string Trim, string Hat, bool Cape, IReadOnlyList<int> Places, string? Who, string? Trait);

/// <summary>O que a pessoa veste agora, para quem a desenha: <see cref="Scarf"/> é a segunda cor da casa, só na escola.</summary>
public sealed record StudyGarb(string Name, string Cloth, string Trim, string Hat, bool Cape, string? Scarf = null);

/// <summary>#1371: as peças de que há uma só no mundo, e a história que o povo conta delas (<c>Society.Relics</c>).</summary>
public sealed record StudyRelics(string Name, string Story, IReadOnlyList<StudyRelic> Items)
{
    public StudyRelic? Of(string artifact)
    {
        for (int i = 0; i < Items.Count; i++) if (Items[i].Artifact == artifact) return Items[i];
        return null;
    }
}

/// <summary>Uma delas: o objeto (de <c>Origins.Artifacts</c>), o nome, com quem começa (<c>head</c>, <c>lord</c> ou <c>old</c>, alguém de família antiga), a peça no lugar de que serve
/// (<see cref="As"/>) e quanto (‰) tira do erro. A que serve de arma passa a quem vence o dono.</summary>
public sealed record StudyRelic(string Artifact, string Name, string Holder, string? As, int HelpPm);

/// <summary>#1371: quem o povo inteiro conhece (<c>Society.Figures</c>): o grande mestre das escolas e quem chefia o círculo. São moradores como os outros: o título muda de dono.</summary>
public sealed record StudyFigures(StudyFigure? Head, StudyFigure? Lord);

/// <summary>O título, o nome que a pessoa assume (vazio = o dela), quem começa com ele, pelo nome (se existe neste mundo), a idade e quanto (‰) já domina.</summary>
public sealed record StudyFigure(string Title, string Assumed, string? Person, int FromAgeYears, int Skill);
