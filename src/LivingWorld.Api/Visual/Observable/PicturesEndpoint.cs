using System.Text.Json.Serialization;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Press;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#1371: uma pessoa como sai na foto, com o que o cliente precisa para desenhar o corpo dela (o mesmo de quem está na rua).</summary>
public sealed record PicturePerson(long Id, Appearance? Look, NpcObservable Observable, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StudyGarb? Garb);

/// <summary>As fotos que se mexem do mundo aberto e as pessoas que aparecem nelas. <c>Mask</c> = a roupa de quem tem o rosto coberto.</summary>
public sealed record PicturesView(StudyPictures Shown, IReadOnlyList<PicturePerson> People, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StudyGarb? Mask);

/// <summary>Só leitura. 204 onde não há fotos, para o corpo que não as acha e para quem não diz com que corpo olha (negativo = só assiste, e vê tudo).</summary>
public static class PicturesEndpoint
{
    public static void MapPicturesEndpoint(this WebApplication app, WorldHost host, PresentationNameResolver names, object gate) =>
        app.MapGet("/extraordinary/pictures", (long? playerNpcId) =>
        {
            lock (gate)
            {
                var world = host.Current;
                if (playerNpcId is null || StudyPictures.Of(world, ScopeVeil.PlacesFor(world, playerNpcId)) is not { } shown) return Results.NoContent();
                var ctx = new ObservableContext(world, names.For(world));
                var ids = shown.Stories.Concat(shown.Wanted).Select(p => p.Who).OfType<long>().Concat(shown.Portraits).Concat(PressViews.Pictured(world)).Distinct().Order();
                var people = ids.Select(id => world.FindNpc(new NpcId(id))).OfType<Npc>().Select(n => new PicturePerson(n.Id.Value, n.Appearance, ObservableProjector.Npc(ctx, n), StudyPictures.GarbOf(world, n))).ToList();
                return Results.Ok(new PicturesView(shown, people, StudyPictures.Mask(world)));
            }
        });
}
