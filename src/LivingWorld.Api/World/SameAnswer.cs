using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace LivingWorld.Api.World;

/// <summary>#1597: a leitura grande que o cliente repete e quase nunca muda: a resposta leva a marca do conteúdo (ETag), e quem já a tem
/// (If-None-Match) recebe 304 sem corpo. Sem o cabeçalho, a resposta é a de sempre.</summary>
internal static class SameAnswer
{
    public static IResult Of(HttpContext http, object body)
    {
        var json = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(body, json);
        var tag = new EntityTagHeaderValue($"\"{Convert.ToHexString(SHA256.HashData(plain), 0, 16)}\"");
        http.Response.Headers.ETag = tag.ToString();
        http.Response.Headers.CacheControl = "no-cache";
        bool has = http.Request.GetTypedHeaders().IfNoneMatch.Any(known => known.Compare(tag, useStrongComparison: false));
        return has ? Results.StatusCode(StatusCodes.Status304NotModified) : Results.Bytes(plain, "application/json; charset=utf-8");
    }
}
