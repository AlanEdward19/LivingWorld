using System.Net;
using System.Net.Http.Headers;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#1597: a lista das árvores relida sem mudança volta sem corpo; a que mudou volta inteira, com outra marca.</summary>
public class SameTreesTests(LivingWorldApiFactory factory) : IClassFixture<LivingWorldApiFactory>
{
    [Fact]
    public async Task The_trees_that_did_not_change_come_back_without_a_body()
    {
        var client = factory.CreateClient();
        var first = await client.GetAsync("/world/trees");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var tag = first.Headers.ETag!;

        var again = await Ask(client, tag);
        Assert.Equal(HttpStatusCode.NotModified, again.StatusCode);
        Assert.Empty(await again.Content.ReadAsByteArrayAsync());

        var changed = await Ask(client, new EntityTagHeaderValue("\"outra\""));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(tag, changed.Headers.ETag);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await changed.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> Ask(HttpClient client, EntityTagHeaderValue known)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/world/trees");
        request.Headers.IfNoneMatch.Add(known);
        return client.SendAsync(request);
    }
}
