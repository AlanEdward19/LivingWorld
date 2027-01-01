using System.Text.Json.Nodes;

namespace LivingWorld.Api.Periods;

/// <summary>#1022 e #1020: a visita a quem está preso e a ronda da guarda ligadas em todo mundo do menu, com os números padrão delas. #1436: e o filho que não se pode ter, com o costume de uma aldeia de antes da
/// indústria: interromper é vergonha, infanticídio é crime. Só preenche o que
/// falta: quem escreveu o próprio bloco, ou desligou o crime ou a corte, fica como escreveu.</summary>
internal static class CrimeMenu
{
    internal static void Complete(JsonObject world)
    {
        if (!world.ContainsKey("Crime")) world["Crime"] = new JsonObject();
        if (world["Crime"] is not JsonObject crime) return;
        if (!crime.ContainsKey("RefusedBirth")) crime["RefusedBirth"] = new JsonObject { ["EndingNorm"] = "Shameful", ["InfanticideNorm"] = "Crime" };
        if (!crime.ContainsKey("Court")) crime["Court"] = new JsonObject();
        if (crime["Court"] is not JsonObject court) return;
        foreach (string rule in new[] { "JailVisits", "Patrol" })
            if (!court.ContainsKey(rule)) court[rule] = new JsonObject();
    }
}
