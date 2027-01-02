using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1585: o mundo recém-aberto não tem nenhuma conta guardada, e a primeira leitura de uma cidade fazia todas de uma vez com a trava do mundo na mão: quem acabava de entrar esperava. Aqui elas são
/// feitas antes de o mundo ser dado como aberto. Só enche caches derivados do estado (os mesmos que a primeira pergunta encheria): não muda o mundo nem o hash dele.</summary>
public static class WorldWarmup
{
    public static void Run(WorldState world)
    {
        Parallel.Invoke(
            () =>
            {
                if (world.ObjectCatalog is { } catalog) // a mobília de cada prédio só depende dele e do catálogo: vários por vez
                    Parallel.ForEach(world.Buildings, building => HomeFurniture.Of(building, catalog));
            },
            () => CarBays.Of(world)); // uma conta só, na ordem de sempre: a vaga de um prédio depende das que já foram dadas
    }
}
