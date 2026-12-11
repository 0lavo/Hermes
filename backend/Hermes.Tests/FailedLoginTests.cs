using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.Extensions.DependencyInjection;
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
    public async Task PasswordCorreta_AntesDoLimite_EntraELimpaOContador()
    {
        using var factory = new FailureLimitsFactory();
        var email = factory.SeedPasswordUsers(1)[0];
        var client = factory.CreateClientFromIp(SchoolIp);

        for (var i = 0; i < 9; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await LoginAsync(client, email, WrongPassword)).StatusCode);
        }

        // Antes do limite, quem sabe a password prova que é o dono: entra e limpa as falhas.
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, Password)).StatusCode);

        // Com o contador limpo, uma falha volta a ser uma simples 401 (e não 429).
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await LoginAsync(client, email, WrongPassword)).StatusCode);
    }

    [Fact]
    public async Task DuranteOBloqueio_AteAPasswordCorretaRecebe429_EODonoVoltaDepoisDaJanela()
    {
        using var factory = new FailureLimitsFactory();
        var email = factory.SeedPasswordUsers(1)[0];
        var client = factory.CreateClientFromIp(SchoolIp);

        await AssertBlockedAsync(client, email);

        // O bloqueio é avaliado antes do BCrypt, para não gastar CPU com hashing: durante a janela
        // todas as tentativas são recusadas, incluindo esta com a password certa.
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await LoginAsync(client, email, Password)).StatusCode);

        // Passada a janela, o dono entra e o contador fica limpo: o bloqueio não é permanente.
        factory.Time.Advance(TimeSpan.FromSeconds(301));

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await LoginAsync(client, email, WrongPassword)).StatusCode);
    }

    [Fact]
    public async Task TentativasBloqueadas_NaoContamNemProlongamABloqueio()
    {
        using var factory = new FailureLimitsFactory();
        var email = factory.SeedPasswordUsers(1)[0];
        var client = factory.CreateClientFromIp(SchoolIp);

        await AssertBlockedAsync(client, email);

        // 250 s depois do bloqueio, uma rajada de tentativas rejeitadas.
        factory.Time.Advance(TimeSpan.FromSeconds(250));
        for (var i = 0; i < 20; i++)
        {
            var rejected = await LoginAsync(client, email, WrongPassword);

            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);

            // A janela continua ancorada na última falha contabilizada, não nesta tentativa.
            var retryAfter = rejected.Headers.RetryAfter!.Delta!.Value;
            Assert.InRange(retryAfter.TotalSeconds, 1, 60);
        }

        // Aos 301 s do bloqueio original a conta volta a tentar: 401, não 429.
        factory.Time.Advance(TimeSpan.FromSeconds(51));
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await LoginAsync(client, email, WrongPassword)).StatusCode);
    }

    [Fact]
    public async Task Bloqueio_NaoChegaACorrerOBCrypt()
    {
        using var factory = new FailureLimitsFactory();
        const string email = "hash-invalido@hermes.pt";

        // Hash de propósito inválido: o BCrypt.Net lança com um salt inválido, por isso um 429
        // limpo no pedido bloqueado prova que a verificação da password não chegou a correr.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
            db.Users.Add(new User { Name = "Aluno", Email = email, PasswordHash = "nao-e-um-hash-bcrypt" });
            db.SaveChanges();
        }

        var client = factory.CreateClientFromIp(SchoolIp);

        // Controlo, a partir de outro IP (sem bloqueio): o mesmo pedido chega ao BCrypt e rebenta,
        // porque o hash é inválido. É essa a prova de que no pedido bloqueado o BCrypt não corre.
        var otherIp = factory.CreateClientFromIp("198.51.100.30");
        try
        {
            var unblocked = await LoginAsync(otherIp, email, WrongPassword);
            Assert.Fail($"O hash inválido devia impedir o login sem bloqueio (devolveu {unblocked.StatusCode}).");
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.FailException)
        {
            // O TestServer propaga a exceção do BCrypt: confirma explicitamente a premissa.
        }

        // O bloqueio é semeado diretamente no tracker: qualquer tentativa por HTTP chegaria ao
        // BCrypt e rebentava com o hash inválido, que é precisamente o que não deve acontecer.
        var tracker = factory.Services.GetRequiredService<FailedLoginTracker>();
        var key = FailedLoginTracker.KeyFor(email, SchoolIp);
        for (var i = 0; i < 10; i++)
        {
            Assert.Null(tracker.TryRegisterAttempt(key));
        }

        var blocked = await LoginAsync(client, email, WrongPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.True(blocked.Headers.Contains("Retry-After"));
    }

    // A corrida real era entre pedidos: cada um consultava o bloqueio e só contava a falha depois
    // do BCrypt, por isso 40 pedidos em paralelo passavam todos. Agora a admissão decide e conta
    // no mesmo lock, e o limite tem de ser exatamente respeitado.
    [Fact]
    public async Task PedidosParalelos_NaoUltrapassamOLimiteDeFalhas()
    {
        using var factory = new FailureLimitsFactory();
        var email = factory.SeedPasswordUsers(1)[0];
        var client = factory.CreateClientFromIp(SchoolIp);

        var responses = await Task.WhenAll(Enumerable.Range(0, 40)
            .Select(_ => LoginAsync(client, email, WrongPassword)));

        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));
        Assert.Equal(30, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.All(responses, response => Assert.True(
            response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests,
            $"Resposta inesperada: {(int)response.StatusCode}"));

        // E o bloqueio ficou mesmo fechado: a tentativa seguinte, já sem paralelismo, é 429.
        var blocked = await LoginAsync(client, email, WrongPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.InRange(blocked.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 300);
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
