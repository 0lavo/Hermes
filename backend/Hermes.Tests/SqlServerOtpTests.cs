using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.Tests;

// Integração com SQL Server real (issue #80): esquema, migração de dados, expiração/tentativas,
// consumo único e reenvio concorrentes, reset e revogação de JWT.
[Trait("Category", "SqlServer")]
public class SqlServerOtpTests : IClassFixture<SqlServerHermesApiFactory>
{
    private const string Password = HermesApiFactory.DefaultPassword;
    private const string NewPassword = "NovaPassword2026";

    private readonly SqlServerHermesApiFactory _factory;

    public SqlServerOtpTests(SqlServerHermesApiFactory factory)
    {
        _factory = factory;
    }

    private static string Hash(int userId, OtpPurpose purpose, string code)
    {
        var key = Encoding.UTF8.GetBytes(HermesApiFactory.OtpHmacKey);
        var payload = Encoding.UTF8.GetBytes($"{userId}:{purpose}:{code}");
        return Convert.ToHexString(HMACSHA256.HashData(key, payload));
    }

    private static async Task<string> RegisterAsync(SqlServerHermesApiFactory factory, HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new { name = "Teste", email, password = Password });
        response.EnsureSuccessStatusCode();
        return factory.Email.LastCode(email, OtpPurpose.EmailConfirmation)!;
    }

    [SqlServerFact]
    public async Task Esquema_TemColunasIndicesEChaveEstrangeiraComCascata()
    {
        await using var db = _factory.CreateDbContext();

        var columns = await db.Database
            .SqlQueryRaw<string>(
                "SELECT name AS Value FROM sys.columns WHERE object_id = OBJECT_ID('Users') AND name IN ('EmailConfirmedAt','TokensValidAfterUtc')")
            .ToListAsync();
        Assert.Equal(2, columns.Count);

        var indexes = await db.Database
            .SqlQueryRaw<string>(
                "SELECT name AS Value FROM sys.indexes WHERE object_id = OBJECT_ID('OneTimeCodes') AND name IN ('IX_OneTimeCodes_UserId_Purpose','IX_OneTimeCodes_ExpiresAt')")
            .ToListAsync();
        Assert.Equal(2, indexes.Count);

        var isUniqueFiltered = await db.Database
            .SqlQueryRaw<int>(
                "SELECT CASE WHEN is_unique = 1 AND has_filter = 1 THEN 1 ELSE 0 END AS Value FROM sys.indexes WHERE name = 'IX_OneTimeCodes_UserId_Purpose'")
            .SingleAsync();
        Assert.Equal(1, isUniqueFiltered);

        var deleteAction = await db.Database
            .SqlQueryRaw<string>(
                "SELECT delete_referential_action_desc AS Value FROM sys.foreign_keys WHERE name = 'FK_OneTimeCodes_Users_UserId'")
            .SingleAsync();
        Assert.Equal("CASCADE", deleteAction);
    }

    [SqlServerFact]
    public async Task MigracaoDeDados_ContasGoogleConfirmadasEContasLocaisAntigasPorConfirmar()
    {
        var databaseName = SqlServerTestEnvironment.NewDatabaseName();
        var connectionString = SqlServerTestEnvironment.BuildConnectionString(databaseName);
        var created = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        try
        {
            var options = new DbContextOptionsBuilder<HermesDbContext>().UseSqlServer(connectionString).Options;
            await using (var db = new HermesDbContext(options))
            {
                var migrator = db.GetService<IMigrator>();
                await migrator.MigrateAsync("20261215135631_ArquivoDeSalas");

                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO Users (Name, Email, PasswordHash, GoogleSubject, CreatedAt) VALUES (N'Local', N'local@hermes.pt', N'hash', NULL, {created}), (N'Google', N'google@hermes.pt', NULL, N'sub-migracao', {created})");

                await migrator.MigrateAsync();

                db.ChangeTracker.Clear();
                var local = await db.Users.AsNoTracking().SingleAsync(u => u.Email == "local@hermes.pt");
                var google = await db.Users.AsNoTracking().SingleAsync(u => u.Email == "google@hermes.pt");

                Assert.Null(local.EmailConfirmedAt);
                Assert.NotNull(google.EmailConfirmedAt);
                Assert.Equal(created, google.EmailConfirmedAt!.Value);
                Assert.Null(local.TokensValidAfterUtc);
            }
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await using var cleanup = new HermesDbContext(new DbContextOptionsBuilder<HermesDbContext>()
                .UseSqlServer(connectionString).Options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [SqlServerFact]
    public async Task ConsumoConcorrenteDoMesmoCodigo_ApenasUmPedidoVence()
    {
        var (_, _, email, _) = await _factory.CreateConfirmedUserAsync();
        var client = _factory.CreateClient();
        (await client.PostAsJsonAsync("/api/auth/password/request", new { email })).EnsureSuccessStatusCode();
        var code = (await _factory.Email.WaitForSendAsync(email, OtpPurpose.PasswordReset)).Code;

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            _factory.CreateClient().PostAsJsonAsync("/api/auth/password/reset",
                new { email, code, newPassword = NewPassword })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));

        await using var db = _factory.CreateDbContext();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        Assert.True(BCrypt.Net.BCrypt.Verify(NewPassword, user.PasswordHash));
        Assert.NotNull(user.TokensValidAfterUtc);
    }

    [SqlServerFact]
    public async Task ConfirmacaoConcorrenteDoMesmoCodigo_ApenasUmPedidoVence()
    {
        var email = $"{Guid.NewGuid():N}@hermes.pt";
        var client = _factory.CreateClient();
        var code = await RegisterAsync(_factory, client, email);

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            _factory.CreateClient().PostAsJsonAsync("/api/auth/email/confirm", new { email, code })));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));

        await using var db = _factory.CreateDbContext();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        Assert.NotNull(user.EmailConfirmedAt);
    }

    [SqlServerFact]
    public async Task ReenviosConcorrentes_DeixamUmUnicoCodigoAtivo()
    {
        var email = $"{Guid.NewGuid():N}@hermes.pt";
        var client = _factory.CreateClient();
        await RegisterAsync(_factory, client, email);

        await using var db = _factory.CreateDbContext();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);

        async Task IssueAndSendAsync()
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var delivery = scope.ServiceProvider.GetRequiredService<IOtpDelivery>();
            await delivery.IssueAndSendAsync(user.Id, email, OtpPurpose.EmailConfirmation);
        }

        await Task.WhenAll(IssueAndSendAsync(), IssueAndSendAsync());
        Assert.Equal(3, _factory.Email.CountFor(email, OtpPurpose.EmailConfirmation));

        var active = await db.OneTimeCodes.AsNoTracking()
            .Where(c => c.UserId == user.Id && c.Purpose == OtpPurpose.EmailConfirmation && c.ConsumedAt == null)
            .ToListAsync();
        var only = Assert.Single(active);

        // O código ativo corresponde a um dos enviados; o outro foi invalidado.
        var sentCodes = _factory.Email.Sent
            .Where(s => s.Email == email && s.Purpose == OtpPurpose.EmailConfirmation)
            .Select(s => s.Code)
            .Distinct()
            .ToList();
        var matching = sentCodes.Where(code => Hash(user.Id, OtpPurpose.EmailConfirmation, code) == only.CodeHash).ToList();
        var activeCode = Assert.Single(matching);

        var confirm = await _factory.CreateClient()
            .PostAsJsonAsync("/api/auth/email/confirm", new { email, code = activeCode });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
    }

    [SqlServerFact]
    public async Task TentativasErradasEmParalelo_NaoUltrapassamOTetoDe5()
    {
        var email = $"{Guid.NewGuid():N}@hermes.pt";
        var client = _factory.CreateClient();
        var code = await RegisterAsync(_factory, client, email);
        var wrong = code == "000000" ? "111111" : "000000";

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            _factory.CreateClient().PostAsJsonAsync("/api/auth/email/confirm", new { email, code = wrong })));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));

        await using var db = _factory.CreateDbContext();
        var stored = await db.OneTimeCodes.AsNoTracking().SingleAsync(c => c.User.Email == email);
        Assert.Equal(5, stored.Attempts);
        Assert.Null(stored.ConsumedAt);
        Assert.Null((await db.Users.AsNoTracking().SingleAsync(u => u.Email == email)).EmailConfirmedAt);

        // Mesmo o código correto já não passa depois do teto.
        var correct = await _factory.CreateClient()
            .PostAsJsonAsync("/api/auth/email/confirm", new { email, code });
        Assert.Equal(HttpStatusCode.BadRequest, correct.StatusCode);
    }

    [SqlServerFact]
    public async Task CodigoExpirado_NoSqlServer_NaoConfirma()
    {
        var email = $"{Guid.NewGuid():N}@hermes.pt";
        var client = _factory.CreateClient();
        var code = await RegisterAsync(_factory, client, email);

        _factory.Time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));

        var response = await _factory.CreateClient()
            .PostAsJsonAsync("/api/auth/email/confirm", new { email, code });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Código inválido ou expirado.", await response.Content.ReadAsStringAsync());

        await using var db = _factory.CreateDbContext();
        Assert.Null((await db.Users.AsNoTracking().SingleAsync(u => u.Email == email)).EmailConfirmedAt);
    }

    [SqlServerFact]
    public async Task DoisResetsNoMesmoInstante_RevogamJwtEmRestESignalR()
    {
        var (oldClient, oldToken, email, userId) = await _factory.CreateConfirmedUserAsync();
        Assert.Equal(HttpStatusCode.OK, (await oldClient.GetAsync("/api/auth/me")).StatusCode);
        using var client = _factory.CreateClient();

        async Task ResetAsync(int count, string password)
        {
            (await client.PostAsJsonAsync("/api/auth/password/request", new { email })).EnsureSuccessStatusCode();
            var code = (await _factory.Email.WaitForSendAsync(email, OtpPurpose.PasswordReset, count)).Code;
            (await client.PostAsJsonAsync("/api/auth/password/reset",
                new { email, code, newPassword = password })).EnsureSuccessStatusCode();
        }

        async Task<string> LoginAsync(string password)
        {
            using var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<AuthResponse>())!.Token;
        }

        HubConnection BuildHub(string token, bool webSocket = false) => new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, $"/hubs/rooms?access_token={token}"), options =>
            {
                options.Transports = webSocket
                    ? Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets
                    : Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                if (webSocket)
                {
                    options.SkipNegotiation = true;
                    options.WebSocketFactory = async (context, cancellationToken) =>
                        await _factory.Server.CreateWebSocketClient().ConnectAsync(context.Uri, cancellationToken);
                }
            })
            .Build();

        await ResetAsync(1, NewPassword);
        var intermediateToken = await LoginAsync(NewPassword);
        await using var db = _factory.CreateDbContext();
        var staleUser = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        await using var openHub = BuildHub(intermediateToken, webSocket: true);
        await openHub.StartAsync();
        await openHub.InvokeAsync("LeaveRoom", "000000");
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        openHub.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };

        const string latestPassword = "UltimaPassword2026";
        await ResetAsync(2, latestPassword);
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(HttpStatusCode.Unauthorized, (await oldClient.GetAsync("/api/auth/me")).StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        // Login concorrente que leu a password anterior antes do segundo reset e só agora emite o JWT.
        var delayedToken = scope.ServiceProvider.GetRequiredService<IJwtTokenService>().CreateToken(staleUser);
        using var authenticated = _factory.CreateClient();
        foreach (var token in new[] { oldToken, intermediateToken, delayedToken })
        {
            authenticated.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await authenticated.GetAsync("/api/auth/me")).StatusCode);
            await using var hub = BuildHub(token);
            await Assert.ThrowsAsync<HttpRequestException>(() => hub.StartAsync());
        }

        var latestToken = await LoginAsync(latestPassword);
        authenticated.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", latestToken);
        Assert.Equal(HttpStatusCode.OK, (await authenticated.GetAsync("/api/auth/me")).StatusCode);
        await using var currentHub = BuildHub(latestToken, webSocket: true);
        await currentHub.StartAsync();
        scope.ServiceProvider.GetRequiredService<RevokedTokenNotifier>()
            .Publish(userId, staleUser.TokensValidAfterUtc!.Value.Ticks);
        await currentHub.InvokeAsync("LeaveRoom", "000000");
    }

    [SqlServerFact]
    public async Task FalhaAoPersistirReset_ReverteOCodigoEASessao()
    {
        await using var factory = new SqlServerHermesApiFactory();
        var (oldClient, _, email, userId) = await factory.CreateConfirmedUserAsync();
        await using var db = factory.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE dbo.Users ADD CONSTRAINT RejectPasswordReset CHECK (TokensValidAfterUtc IS NULL)");

        using var client = factory.CreateClient();
        (await client.PostAsJsonAsync("/api/auth/password/request", new { email })).EnsureSuccessStatusCode();
        var code = (await factory.Email.WaitForSendAsync(email, OtpPurpose.PasswordReset)).Code;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var otp = scope.ServiceProvider.GetRequiredService<IOtpService>();
            await Assert.ThrowsAsync<DbUpdateException>(() => otp.ResetPasswordAsync(userId, code, NewPassword));
        }

        var stored = await db.OneTimeCodes.AsNoTracking().SingleAsync(c => c.UserId == userId);
        Assert.Null(stored.ConsumedAt);
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        Assert.Null(user.TokensValidAfterUtc);
        Assert.True(BCrypt.Net.BCrypt.Verify(Password, user.PasswordHash));
        Assert.Equal(HttpStatusCode.OK, (await oldClient.GetAsync("/api/auth/me")).StatusCode);

        await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.Users DROP CONSTRAINT RejectPasswordReset");
        (await client.PostAsJsonAsync("/api/auth/password/reset", new { email, code, newPassword = NewPassword }))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldClient.GetAsync("/api/auth/me")).StatusCode);
    }
}
