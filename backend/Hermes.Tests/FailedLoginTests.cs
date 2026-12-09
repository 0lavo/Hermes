using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Auth;
using Xunit;

namespace Hermes.Tests;

// Bloqueio por tentativas falhadas de login, por conta + IP (issue #28).
// O teto geral por IP fica largo: estes testes medem só o contador de falhas.
public class FailedLoginTests
{
    private const string Password = "Hermes2026";
    private const string WrongPassword = "Errada2026";
    private const string SchoolIp = "203.0.113.20";

    private sealed class FailureLimitsFactory : HermesApiFactory
    {
        protected override void ConfigureRateLimits(RateLimitOptions limits)
        {
            limits.Login = new AuthEndpointRateLimit(1000, 60);
            limits.Register = new AuthEndpointRateLimit(1000, 60);
            limits.Google = new AuthEndpointRateLimit(1000, 60);
            limits.LoginFailures = new AuthEndpointRateLimit(10, 300);
        }
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });

    // Gasta as 10 falhas permitidas e confirma que a tentativa seguinte já vem bloqueada.
    private static async Task AssertBlockedAsync(HttpClient client, string email)
    {
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await LoginAsync(client, email, WrongPassword)).StatusCode);
        }

        var response = await LoginAsync(client, email, WrongPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task FalhasRepetidas_NaMesmaContaEIp_Devolvem429ComRetryAfter()
    {
        using var factory = new FailureLimitsFactory();
        var email = factory.SeedPasswordUsers(1)[0];
        var client = factory.CreateClientFromIp(SchoolIp);

        await AssertBlockedAsync(client, email);

        var response = await LoginAsync(client, email, WrongPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.Contains("Retry-After"), "O bloqueio deve dizer quando tentar de novo.");

        var retryAfter = response.Headers.RetryAfter!.Delta!.Value;
        Assert.InRange(retryAfter.TotalSeconds, 1, 300);
    }

    [Fact]
    public async Task PasswordCorreta_DuranteOBloqueio_EntraELimpaOContador()
    {
        using var factory = new FailureLimitsFactory();
        var email = factory.SeedPasswordUsers(1)[0];
        var client = factory.CreateClientFromIp(SchoolIp);

        await AssertBlockedAsync(client, email);

        // O dono da conta não pode ficar de fora por causa de quem falhou no mesmo IP.
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, Password)).StatusCode);

        // Com o contador limpo, uma falha volta a ser uma simples 401.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await LoginAsync(client, email, WrongPassword)).StatusCode);
    }

    [Fact]
    public async Task Bloqueio_NaoAtingeOMesmoAlunoNoutroIp()
    {
        using var factory = new FailureLimitsFactory();
        var email = factory.SeedPasswordUsers(1)[0];
        var banned = factory.CreateClientFromIp("198.51.100.7");
        var other = factory.CreateClientFromIp("198.51.100.8");

        await AssertBlockedAsync(banned, email);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await LoginAsync(other, email, WrongPassword)).StatusCode);
    }

    [Fact]
    public async Task Bloqueio_NaoAtingeOutraContaNoMesmoIp()
    {
        using var factory = new FailureLimitsFactory();
        var emails = factory.SeedPasswordUsers(2);
        var client = factory.CreateClientFromIp(SchoolIp);

        await AssertBlockedAsync(client, emails[0]);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await LoginAsync(client, emails[1], WrongPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, emails[1], Password)).StatusCode);
    }

    [Fact]
    public async Task ContaInexistente_SegueOMesmoCaminhoDeUmaContaExistente()
    {
        using var factory = new FailureLimitsFactory();
        var email = factory.SeedPasswordUsers(1)[0];
        var client = factory.CreateClientFromIp(SchoolIp);
        const string missing = "nao-existe@hermes.pt";

        // Sem diferenca de respostas, o bloqueio nao serve para descobrir que e-mails existem.
        var existing = await LoginAsync(client, email, WrongPassword);
        var unknown = await LoginAsync(client, missing, WrongPassword);
        Assert.Equal(existing.StatusCode, unknown.StatusCode);
        Assert.Equal(
            await existing.Content.ReadAsStringAsync(),
            await unknown.Content.ReadAsStringAsync());

        // Noutro IP, a conta inexistente percorre a sequência toda: 10 falhas e depois o bloqueio.
        await AssertBlockedAsync(factory.CreateClientFromIp("198.51.100.9"), missing);
    }

    [Fact]
    public async Task Bloqueio_ExpiraQuandoAJanelaPassa()
    {
        using var factory = new FailureLimitsFactory();
        var email = factory.SeedPasswordUsers(1)[0];
        var client = factory.CreateClientFromIp(SchoolIp);

        await AssertBlockedAsync(client, email);

        // A tentativa bloqueada não conta nem prolonga o bloqueio: passados os 300 s volta a 401.
        factory.Time.Advance(TimeSpan.FromSeconds(301));

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await LoginAsync(client, email, WrongPassword)).StatusCode);
    }

    [Fact]
    public async Task FalhasDeUmaConta_NaoBloqueiamOsColegasDaTurma()
    {
        using var factory = new FailureLimitsFactory();
        var emails = factory.SeedPasswordUsers(60);
        var client = factory.CreateClientFromIp(SchoolIp);

        // Alguém (ou um atacante) gasta as falhas da primeira conta a partir do IP da escola.
        await AssertBlockedAsync(client, emails[0]);

        // Os outros 59 alunos entram normalmente no mesmo IP e na mesma janela.
        foreach (var email in emails.Skip(1))
        {
            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, Password)).StatusCode);
        }
    }

    [Fact]
    public async Task RespostaDoBloqueio_EMensagemJsonSemDetalhesDaConta()
    {
        using var factory = new FailureLimitsFactory();
        var email = factory.SeedPasswordUsers(1)[0];
        var client = factory.CreateClientFromIp(SchoolIp);

        await AssertBlockedAsync(client, email);
        var response = await LoginAsync(client, email, WrongPassword);

        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var message = body.RootElement.GetProperty("message").GetString();
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.DoesNotContain(email, message, StringComparison.OrdinalIgnoreCase);
    }
}
