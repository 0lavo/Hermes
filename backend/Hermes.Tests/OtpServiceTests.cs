using System.Security.Cryptography;
using System.Text;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.Tests;

// Testes unitários do serviço de OTP (issue #80): geração, hash HMAC, validade, tentativas,
// finalidade, utilização única e efeitos do reset, em InMemory.
public class OtpServiceTests
{
    private const string HmacKey = "chave-otp-de-testes-hermes-com-mais-de-32-caracteres";

    private static (OtpService Service, HermesDbContext Db, TestTimeProvider Time, OtpOptions Options) CreateService(
        string? key = null)
    {
        var options = new OtpOptions
        {
            HmacKey = key ?? HmacKey,
            LifetimeMinutes = 10,
            MaxAttempts = 5
        };
        var db = new HermesDbContext(
            new DbContextOptionsBuilder<HermesDbContext>()
                .UseInMemoryDatabase($"otp-unit-{Guid.NewGuid()}")
                .Options);
        var time = new TestTimeProvider();
        var service = new OtpService(db, time, Options.Create(options), new RevokedTokenNotifier());
        return (service, db, time, options);
    }

    private static User AddUser(HermesDbContext db, string? passwordHash = null)
    {
        var user = new User
        {
            Name = "Aluno",
            Email = $"{Guid.NewGuid():N}@hermes.pt",
            PasswordHash = passwordHash ?? BCrypt.Net.BCrypt.HashPassword("Hermes2026", workFactor: 4)
        };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    [Fact]
    public async Task Issue_GeraCodigoDe6DigitosEGuardaSoHashHmac()
    {
        var (service, db, _, _) = CreateService();
        var user = AddUser(db);

        var code = await service.IssueAsync(user.Id, OtpPurpose.EmailConfirmation);

        Assert.Matches("^[0-9]{6}$", code);
        var stored = await db.OneTimeCodes.SingleAsync();
        Assert.Equal(64, stored.CodeHash.Length);
        Assert.NotEqual(code, stored.CodeHash);
        Assert.Equal(OtpPurpose.EmailConfirmation, stored.Purpose);
        Assert.Equal(0, stored.Attempts);
        Assert.Null(stored.ConsumedAt);
        Assert.Equal(TimeSpan.FromMinutes(10), stored.ExpiresAt - stored.CreatedAt);

        // O hash é HMAC-SHA256(chave, userId:finalidade:código), em hex maiúsculo.
        var expected = Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(HmacKey),
            Encoding.UTF8.GetBytes($"{user.Id}:{OtpPurpose.EmailConfirmation}:{code}")));
        Assert.Equal(expected, stored.CodeHash);
    }

    [Fact]
    public async Task Hash_MudaComUtilizadorFinalidadeEChave()
    {
        var (service, db, _, _) = CreateService();
        var (otherKeyService, _, _, _) = CreateService("outra-chave-otp-de-testes-com-mais-de-32-caracteres");

        var same = service.HashForTest(7, OtpPurpose.PasswordReset, "123456");
        Assert.Equal(same, service.HashForTest(7, OtpPurpose.PasswordReset, "123456"));
        Assert.NotEqual(same, service.HashForTest(8, OtpPurpose.PasswordReset, "123456"));
        Assert.NotEqual(same, service.HashForTest(7, OtpPurpose.EmailConfirmation, "123456"));
        Assert.NotEqual(same, service.HashForTest(7, OtpPurpose.PasswordReset, "123457"));
        Assert.NotEqual(same, otherKeyService.HashForTest(7, OtpPurpose.PasswordReset, "123456"));
    }

    [Fact]
    public async Task ConfirmEmail_ValidoConfirmaEConsomeCodigo()
    {
        var (service, db, _, _) = CreateService();
        var user = AddUser(db);
        var code = await service.IssueAsync(user.Id, OtpPurpose.EmailConfirmation);

        var result = await service.ConfirmEmailAsync(user.Id, code);

        Assert.Equal(OtpVerificationResult.Success, result);
        db.ChangeTracker.Clear();
        Assert.NotNull((await db.Users.FindAsync(user.Id))!.EmailConfirmedAt);
        var stored = await db.OneTimeCodes.SingleAsync();
        Assert.NotNull(stored.ConsumedAt);

        // Utilização única: o mesmo código não volta a ser aceite.
        var again = await service.ConfirmEmailAsync(user.Id, code);
        Assert.Equal(OtpVerificationResult.Invalid, again);
    }

    [Fact]
    public async Task Reenvio_InvalidaCodigoAnterior()
    {
        var (service, db, _, _) = CreateService();
        var user = AddUser(db);

        var first = await service.IssueAsync(user.Id, OtpPurpose.EmailConfirmation);
        var second = await service.IssueAsync(user.Id, OtpPurpose.EmailConfirmation);

        Assert.NotEqual(first, second);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await db.OneTimeCodes.CountAsync(c => c.ConsumedAt == null));

        Assert.Equal(OtpVerificationResult.Invalid, await service.ConfirmEmailAsync(user.Id, first));
        Assert.Equal(OtpVerificationResult.Success, await service.ConfirmEmailAsync(user.Id, second));
    }

    [Fact]
    public async Task CodigoExpirado_Apos10Minutos_NaoConfirma()
    {
        var (service, db, time, _) = CreateService();
        var user = AddUser(db);
        var code = await service.IssueAsync(user.Id, OtpPurpose.EmailConfirmation);

        time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        var result = await service.ConfirmEmailAsync(user.Id, code);

        Assert.Equal(OtpVerificationResult.Expired, result);
        Assert.Null((await db.Users.FindAsync(user.Id))!.EmailConfirmedAt);
        Assert.Null((await db.OneTimeCodes.SingleAsync()).ConsumedAt);
    }

    [Fact]
    public async Task CincoTentativasErradas_EsgotamCodigoEQuintaSextaFalham()
    {
        var (service, db, _, _) = CreateService();
        var user = AddUser(db);
        var code = await service.IssueAsync(user.Id, OtpPurpose.EmailConfirmation);
        var wrong = code == "000000" ? "111111" : "000000";

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(OtpVerificationResult.Invalid,
                await service.ConfirmEmailAsync(user.Id, wrong));
        }

        // Teto de 5: mesmo o código correto já não é aceite e as tentativas não passam de 5.
        Assert.Equal(OtpVerificationResult.AttemptsExceeded,
            await service.ConfirmEmailAsync(user.Id, code));
        db.ChangeTracker.Clear();
        var stored = await db.OneTimeCodes.SingleAsync();
        Assert.Equal(5, stored.Attempts);
        Assert.Null(stored.ConsumedAt);
        Assert.Null((await db.Users.FindAsync(user.Id))!.EmailConfirmedAt);
    }

    [Fact]
    public async Task FinalidadesSeparadas_CodigoDeResetNaoConfirmaEmailENemViceVersa()
    {
        var (service, db, _, _) = CreateService();
        var user = AddUser(db);

        var confirmation = await service.IssueAsync(user.Id, OtpPurpose.EmailConfirmation);
        var reset = await service.IssueAsync(user.Id, OtpPurpose.PasswordReset);

        Assert.Equal(OtpVerificationResult.Invalid,
            await service.ConfirmEmailAsync(user.Id, reset));
        Assert.Equal(OtpVerificationResult.Invalid,
            await service.ResetPasswordAsync(user.Id, confirmation, "NovaPassword2026"));

        Assert.Equal(OtpVerificationResult.Success,
            await service.ConfirmEmailAsync(user.Id, confirmation));
        Assert.NotNull((await db.Users.FindAsync(user.Id))!.EmailConfirmedAt);
    }

    [Fact]
    public async Task CodigoDeOutroUtilizador_NaoServe()
    {
        var (service, db, _, _) = CreateService();
        var first = AddUser(db);
        var second = AddUser(db);
        var code = await service.IssueAsync(first.Id, OtpPurpose.EmailConfirmation);
        await service.IssueAsync(second.Id, OtpPurpose.EmailConfirmation);

        var result = await service.ConfirmEmailAsync(second.Id, code);

        Assert.Equal(OtpVerificationResult.Invalid, result);
        Assert.Null((await db.Users.FindAsync(second.Id))!.EmailConfirmedAt);
    }

    [Fact]
    public async Task ResetPassword_AtualizaHashRevogaTokensEInvalidaCodigosSemConfirmarEmail()
    {
        var (service, db, time, _) = CreateService();
        var user = AddUser(db);
        var resetCode = await service.IssueAsync(user.Id, OtpPurpose.PasswordReset);

        time.Advance(TimeSpan.FromSeconds(5));
        var result = await service.ResetPasswordAsync(user.Id, resetCode, "NovaPassword2026");

        Assert.Equal(OtpVerificationResult.Success, result);
        db.ChangeTracker.Clear();
        var stored = await db.Users.FindAsync(user.Id);
        Assert.NotNull(stored);
        Assert.True(BCrypt.Net.BCrypt.Verify("NovaPassword2026", stored!.PasswordHash));
        Assert.False(BCrypt.Net.BCrypt.Verify("Hermes2026", stored.PasswordHash));
        Assert.Equal(time.GetUtcNow().UtcDateTime.Date, stored.TokensValidAfterUtc!.Value.Date);
        Assert.NotNull(stored.TokensValidAfterUtc);
        Assert.Null(stored.EmailConfirmedAt); // reset não verifica o e-mail implicitamente
        Assert.All(await db.OneTimeCodes.ToListAsync(), c => Assert.NotNull(c.ConsumedAt));
    }
}
