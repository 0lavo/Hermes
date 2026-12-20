using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hermes.Api.Auth;
using Xunit;

namespace Hermes.Tests;

public class MeTests : IClassFixture<HermesApiFactory>
{
    private readonly HermesApiFactory _factory;

    public MeTests(HermesApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Me_SemToken_Devolve401()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_ComTokenFalso_Devolve401()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "isto.nao.e-um-token");

        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_ComTokenValido_DevolveOUtilizadorDoToken()
    {
        var (client, _, email, userId) = await _factory.CreateConfirmedUserAsync();

        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var me = await response.Content.ReadFromJsonAsync<UserDto>();
        Assert.NotNull(me);
        Assert.Equal(userId, me.Id);
        Assert.Equal(email, me.Email);
    }
}
