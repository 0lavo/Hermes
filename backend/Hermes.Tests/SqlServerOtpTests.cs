using System.Net;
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
        var code = _factory.Email.LastCode(email, OtpPurpose.PasswordReset)!;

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

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            _factory.CreateClient().PostAsJsonAsync("/api/auth/email/request", new { email })));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));

        await using var db = _factory.CreateDbContext();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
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
    public async Task ResetNoSqlServer_RevogaJwtAnteriorEmRestESignalR()
    {
        var (oldClient, oldToken, email, _) = await _factory.CreateConfirmedUserAsync();
        Assert.Equal(HttpStatusCode.OK, (await oldClient.GetAsync("/api/auth/me")).StatusCode);

        (await _factory.CreateClient().PostAsJsonAsync("/api/auth/password/request", new { email }))
            .EnsureSuccessStatusCode();
        var code = _factory.Email.LastCode(email, OtpPurpose.PasswordReset)!;
        (await _factory.CreateClient().PostAsJsonAsync("/api/auth/password/reset",
            new { email, code, newPassword = NewPassword })).EnsureSuccessStatusCode();

        // REST: o token antigo deixa de passar em OnTokenValidated.
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldClient.GetAsync("/api/auth/me")).StatusCode);

        // SignalR: o handshake com o token antigo é recusado.
        await using var hub = new Microsoft.AspNetCore.SignalR.Client.HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, $"/hubs/rooms?access_token={oldToken}"), options =>
            {
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
            })
            .Build();
        await Assert.ThrowsAsync<HttpRequestException>(() => hub.StartAsync());
    }
}
