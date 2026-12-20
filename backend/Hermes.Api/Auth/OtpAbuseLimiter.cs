using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Hermes.Api.Auth;

public enum OtpLimitKind
{
    Allowed,
    AccountLimited,
    IpLimited,
    QueueFull
}

public readonly record struct OtpLimitDecision(OtpLimitKind Kind, TimeSpan RetryAfter)
{
    public bool IsAllowed => Kind == OtpLimitKind.Allowed;
}

// Limites de emissão/reenvio e de tentativas cumulativas de OTP por conta/e-mail e por IP (issue #80).
//
// Segue o padrão do FailedLoginTracker: estado em memória no processo, TimeProvider injetado para
// os testes avançarem as janelas, e decisão + registo no mesmo lock para pedidos paralelos não
// ultrapassarem os limites. As chaves são hashes SHA-256 de e-mail/IP (não guarda e-mails em claro).
public sealed class OtpAbuseLimiter
{
    private static readonly TimeSpan MaxSweepInterval = TimeSpan.FromSeconds(60);

    private readonly Dictionary<string, (TimeSpan Window, List<DateTimeOffset> Events)> _events = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly IOptions<RateLimitOptions> _options;
    private DateTimeOffset _nextSweepAt = DateTimeOffset.MinValue;

    public OtpAbuseLimiter(TimeProvider time, IOptions<RateLimitOptions> options)
    {
        _time = time;
        _options = options;
    }

    // Admissão de um pedido de emissão (registo, pedir ou reenviar código).
    // Conta tanto a janela por conta/e-mail como o cooldown de reenvio e o limite por IP.
    public OtpLimitDecision TryAdmitIssue(string email, string? clientIp, Func<bool>? enqueue = null)
    {
        var limits = _options.Value;
        var accountKey = KeyFor("otp-issue-account", email);
        var ipKey = KeyFor("otp-issue-ip", clientIp ?? "desconhecido");

        lock (_gate)
        {
            var now = _time.GetUtcNow();
            SweepExpired(now);

            var accountWindow = Window(limits.OtpIssueAccount);
            var accountEvents = Prune(accountKey, now, accountWindow);

            if (limits.OtpResendSeconds > 0 && accountEvents.Count > 0)
            {
                var cooldown = TimeSpan.FromSeconds(limits.OtpResendSeconds);
                var elapsed = now - accountEvents[^1];
                if (elapsed < cooldown)
                {
                    return new OtpLimitDecision(OtpLimitKind.AccountLimited, cooldown - elapsed);
                }
            }

            if (accountEvents.Count >= limits.OtpIssueAccount.PermitLimit)
            {
                return new OtpLimitDecision(
                    OtpLimitKind.AccountLimited,
                    Remaining(accountEvents[0], accountWindow, now));
            }

            var ipWindow = Window(limits.OtpIssueIp);
            var ipEvents = Prune(ipKey, now, ipWindow);
            if (ipEvents.Count >= limits.OtpIssueIp.PermitLimit)
            {
                return new OtpLimitDecision(OtpLimitKind.IpLimited, Remaining(ipEvents[0], ipWindow, now));
            }

            if (enqueue is not null && !enqueue())
            {
                return new OtpLimitDecision(OtpLimitKind.QueueFull, TimeSpan.FromSeconds(30));
            }

            accountEvents.Add(now);
            _events[accountKey] = (accountWindow, accountEvents);
            ipEvents.Add(now);
            _events[ipKey] = (ipWindow, ipEvents);
            return new OtpLimitDecision(OtpLimitKind.Allowed, TimeSpan.Zero);
        }
    }

    // Admissão de uma tentativa de confirmação/reset. Conta a tentativa na admissão (para paralelismo
    // não ultrapassar o teto); os contadores duram toda a janela.
    public OtpLimitDecision TryRegisterVerifyAttempt(string email, string? clientIp)
    {
        var limits = _options.Value;
        var accountKey = KeyFor("otp-verify-account", email);
        var ipKey = KeyFor("otp-verify-ip", clientIp ?? "desconhecido");

        lock (_gate)
        {
            var now = _time.GetUtcNow();
            SweepExpired(now);

            var accountWindow = Window(limits.OtpVerifyFailuresAccount);
            var accountEvents = Prune(accountKey, now, accountWindow);
            if (accountEvents.Count >= limits.OtpVerifyFailuresAccount.PermitLimit)
            {
                return new OtpLimitDecision(
                    OtpLimitKind.AccountLimited,
                    Remaining(accountEvents[0], accountWindow, now));
            }

            var ipWindow = Window(limits.OtpVerifyFailuresIp);
            var ipEvents = Prune(ipKey, now, ipWindow);
            if (ipEvents.Count >= limits.OtpVerifyFailuresIp.PermitLimit)
            {
                return new OtpLimitDecision(OtpLimitKind.IpLimited, Remaining(ipEvents[0], ipWindow, now));
            }

            accountEvents.Add(now);
            _events[accountKey] = (accountWindow, accountEvents);
            ipEvents.Add(now);
            _events[ipKey] = (ipWindow, ipEvents);
            return new OtpLimitDecision(OtpLimitKind.Allowed, TimeSpan.Zero);
        }
    }

    internal int TrackedKeyCount
    {
        get
        {
            lock (_gate)
            {
                return _events.Count;
            }
        }
    }

    public static string KeyFor(string prefix, string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{prefix}|{value}")));

    private static TimeSpan Window(AuthEndpointRateLimit limit) => TimeSpan.FromSeconds(limit.WindowSeconds);

    private static TimeSpan Remaining(DateTimeOffset first, TimeSpan window, DateTimeOffset now)
    {
        var remaining = first + window - now;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private List<DateTimeOffset> Prune(string key, DateTimeOffset now, TimeSpan window)
    {
        if (!_events.TryGetValue(key, out var bucket))
        {
            return new List<DateTimeOffset>();
        }

        bucket.Events.RemoveAll(at => now - at >= window);
        return bucket.Events;
    }

    private void SweepExpired(DateTimeOffset now)
    {
        if (now < _nextSweepAt)
        {
            return;
        }

        _nextSweepAt = now + MaxSweepInterval;

        var empty = new List<string>();
        foreach (var (key, bucket) in _events)
        {
            if (bucket.Events.Count == 0 || now - bucket.Events[^1] >= bucket.Window)
            {
                empty.Add(key);
            }
        }

        foreach (var key in empty)
        {
            _events.Remove(key);
        }
    }
}
