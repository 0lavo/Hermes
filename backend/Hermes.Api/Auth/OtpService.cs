using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Hermes.Api.Auth;

public enum OtpVerificationResult
{
    Success,
    Invalid,
    Expired,
    AttemptsExceeded
}

public interface IOtpService
{
    // Cria um código novo e invalida qualquer código ativo do mesmo par (utilizador, finalidade).
    Task<string> IssueAsync(int userId, OtpPurpose purpose, CancellationToken cancellationToken = default);

    Task<OtpVerificationResult> ConfirmEmailAsync(int userId, string code, CancellationToken cancellationToken = default);

    // Valida e consome o código, atualiza a password e revoga os JWT anteriores na mesma transação.
    Task<OtpVerificationResult> ResetPasswordAsync(
        int userId, string code, string newPassword, CancellationToken cancellationToken = default);

    // Trabalho HMAC equivalente para pedidos de contas inexistentes (tempo comparável, sem enumeração).
    void SimulateHashWork(OtpPurpose purpose);
}

// Geração, hash HMAC-SHA256 e consumo atómico dos códigos OTP (issue #80).
//
// - O código tem 6 dígitos gerados com RandomNumberGenerator.GetInt32 (uniforme).
// - Na BD guarda-se só HMAC-SHA256(chave, userId:finalidade:código); a comparação é feita em tempo
//   constante com CryptographicOperations.FixedTimeEquals.
// - Validade de 10 minutos e máximo de 5 tentativas por código, verificados com TimeProvider.
// - No SQL Server, a invalidação no reenvio e o consumo usam transações Serializable e updates
//   condicionais (ExecuteUpdate), para que pedidos paralelos não consumam o mesmo código nem
//   deixem dois códigos ativos. O InMemory não suporta transações/ExecuteUpdate: usa o mesmo
//   fluxo e as mesmas regras (expiração, teto de tentativas, código errado/expirado) com o
//   change tracker; a prova de corrida real está nos testes Category=SqlServer.
public sealed class OtpService : IOtpService
{
    private readonly HermesDbContext _db;
    private readonly TimeProvider _time;
    private readonly OtpOptions _options;

    public OtpService(HermesDbContext db, TimeProvider time, IOptions<OtpOptions> options)
    {
        _db = db;
        _time = time;
        _options = options.Value;
    }

    public async Task<string> IssueAsync(int userId, OtpPurpose purpose, CancellationToken cancellationToken = default)
    {
        var now = Now();
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var hash = Hash(userId, purpose, code);

        for (var attempt = 0; ; attempt++)
        {
            await using var transaction = await BeginSerializableAsync(cancellationToken);
            try
            {
                await InvalidateActiveAsync(userId, purpose, now, cancellationToken);
                _db.OneTimeCodes.Add(new OneTimeCode
                {
                    UserId = userId,
                    Purpose = purpose,
                    CodeHash = hash,
                    CreatedAt = now,
                    ExpiresAt = now.AddMinutes(_options.LifetimeMinutes)
                });
                await _db.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                return code;
            }
            catch (Exception ex) when (SqlServerErrors.IsUniqueViolation(ex) || SqlServerErrors.IsDeadlock(ex))
            {
                // Dois reenvios em paralelo: o índice único filtrado rejeita o segundo; repete-se o
                // ciclo para invalidar o código vencedor e emitir o mais recente.
                _db.ChangeTracker.Clear();
                if (attempt >= 2)
                {
                    throw;
                }
            }
        }
    }

    public Task<OtpVerificationResult> ConfirmEmailAsync(
        int userId, string code, CancellationToken cancellationToken = default)
    {
        return ConsumeAsync(
            userId,
            OtpPurpose.EmailConfirmation,
            code,
            async _ =>
            {
                var user = await _db.Users.FindAsync([userId], cancellationToken);
                if (user is not null && user.EmailConfirmedAt is null)
                {
                    user.EmailConfirmedAt = Now();
                }
            },
            cancellationToken);
    }

    public Task<OtpVerificationResult> ResetPasswordAsync(
        int userId, string code, string newPassword, CancellationToken cancellationToken = default)
    {
        var now = Now();
        // O hash BCrypt é calculado fora da transação para não segurar locks durante o hashing.
        var passwordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);

        return ConsumeAsync(
            userId,
            OtpPurpose.PasswordReset,
            code,
            async activeCode =>
            {
                var user = await _db.Users.FindAsync([userId], cancellationToken);
                if (user is null)
                {
                    return;
                }

                user.PasswordHash = passwordHash;
                user.TokensValidAfterUtc = now;

                // Invalida todos os outros códigos de recuperação ainda ativos.
                var remaining = await _db.OneTimeCodes
                    .Where(c => c.UserId == userId
                        && c.Purpose == OtpPurpose.PasswordReset
                        && c.ConsumedAt == null
                        && c.Id != activeCode.Id)
                    .ToListAsync(cancellationToken);
                foreach (var other in remaining)
                {
                    other.ConsumedAt = now;
                }
            },
            cancellationToken);
    }

    public void SimulateHashWork(OtpPurpose purpose)
    {
        _ = Hash(0, purpose, "000000");
    }

    private async Task<OtpVerificationResult> ConsumeAsync(
        int userId,
        OtpPurpose purpose,
        string code,
        Func<OneTimeCode, Task> onConsumed,
        CancellationToken cancellationToken)
    {
        var now = Now();
        var providedHash = Hash(userId, purpose, code?.Trim() ?? string.Empty);
        var maxAttempts = _options.MaxAttempts;

        if (_db.Database.IsRelational())
        {
            // ReadCommitted + updates condicionais evitam deadlocks de conversão entre pedidos
            // paralelos no mesmo código; o WHERE repetido no UPDATE garante consumo único e o
            // teto de 5 tentativas.
            await using var transaction = await _db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.ReadCommitted, cancellationToken);
            var active = await _db.OneTimeCodes.AsNoTracking()
                .Where(c => c.UserId == userId && c.Purpose == purpose && c.ConsumedAt == null)
                .OrderByDescending(c => c.CreatedAt)
                .ThenByDescending(c => c.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (active is null)
            {
                await CommitAsync(transaction, cancellationToken);
                return OtpVerificationResult.Invalid;
            }
            if (active.ExpiresAt <= now)
            {
                await CommitAsync(transaction, cancellationToken);
                return OtpVerificationResult.Expired;
            }
            if (active.Attempts >= maxAttempts)
            {
                await CommitAsync(transaction, cancellationToken);
                return OtpVerificationResult.AttemptsExceeded;
            }

            if (!HashesEqual(active.CodeHash, providedHash))
            {
                // Teto de tentativas atómico: o update condicional não passa dos 5 mesmo em paralelo.
                await _db.OneTimeCodes
                    .Where(c => c.Id == active.Id && c.ConsumedAt == null && c.Attempts < maxAttempts)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.Attempts, c => c.Attempts + 1), cancellationToken);
                await CommitAsync(transaction, cancellationToken);
                return OtpVerificationResult.Invalid;
            }

            // Consumo único: só quem afetar exatamente 1 linha vence.
            var consumed = await _db.OneTimeCodes
                .Where(c => c.Id == active.Id
                    && c.ConsumedAt == null
                    && c.ExpiresAt > now
                    && c.Attempts < maxAttempts
                    && c.CodeHash == providedHash)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, now), cancellationToken);

            if (consumed != 1)
            {
                await CommitAsync(transaction, cancellationToken);
                return OtpVerificationResult.Invalid;
            }

            await onConsumed(active);
            await _db.SaveChangesAsync(cancellationToken);
            await CommitAsync(transaction, cancellationToken);
            return OtpVerificationResult.Success;
        }

        // InMemory: mesmas regras, sem transações nem ExecuteUpdate (não suportados pelo provider).
        var activeMemory = await _db.OneTimeCodes
            .Where(c => c.UserId == userId && c.Purpose == purpose && c.ConsumedAt == null)
            .OrderByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (activeMemory is null)
        {
            return OtpVerificationResult.Invalid;
        }
        if (activeMemory.ExpiresAt <= now)
        {
            return OtpVerificationResult.Expired;
        }
        if (activeMemory.Attempts >= maxAttempts)
        {
            return OtpVerificationResult.AttemptsExceeded;
        }

        if (!HashesEqual(activeMemory.CodeHash, providedHash))
        {
            activeMemory.Attempts++;
            await _db.SaveChangesAsync(cancellationToken);
            return OtpVerificationResult.Invalid;
        }

        activeMemory.ConsumedAt = now;
        await onConsumed(activeMemory);
        await _db.SaveChangesAsync(cancellationToken);
        return OtpVerificationResult.Success;
    }

    private async Task InvalidateActiveAsync(
        int userId, OtpPurpose purpose, DateTime now, CancellationToken cancellationToken)
    {
        if (_db.Database.IsRelational())
        {
            await _db.OneTimeCodes
                .Where(c => c.UserId == userId && c.Purpose == purpose && c.ConsumedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, now), cancellationToken);
            return;
        }

        var active = await _db.OneTimeCodes
            .Where(c => c.UserId == userId && c.Purpose == purpose && c.ConsumedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var code in active)
        {
            code.ConsumedAt = now;
        }
    }

    private async Task<IDbContextTransaction?> BeginSerializableAsync(CancellationToken cancellationToken) =>
        _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;

    private static async Task CommitAsync(IDbContextTransaction? transaction, CancellationToken cancellationToken)
    {
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    private DateTime Now()
    {
        // O datetime2 não guarda fuso; truncar aos milissegundos mantém os testes determinísticos.
        var utc = _time.GetUtcNow().UtcDateTime;
        return new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }

    // Só para os testes: permite comparar o HMAC guardado com o cálculo independente.
    internal string HashForTest(int userId, OtpPurpose purpose, string code) => Hash(userId, purpose, code);

    private string Hash(int userId, OtpPurpose purpose, string code)
    {
        var key = Encoding.UTF8.GetBytes(_options.HmacKey);
        var payload = Encoding.UTF8.GetBytes($"{userId}:{purpose}:{code}");
        var mac = HMACSHA256.HashData(key, payload);
        return Convert.ToHexString(mac);
    }

    private static bool HashesEqual(string storedHash, string computedHash)
    {
        var stored = Encoding.ASCII.GetBytes(storedHash.ToUpperInvariant());
        var computed = Encoding.ASCII.GetBytes(computedHash.ToUpperInvariant());
        return stored.Length == computed.Length && CryptographicOperations.FixedTimeEquals(stored, computed);
    }
}
