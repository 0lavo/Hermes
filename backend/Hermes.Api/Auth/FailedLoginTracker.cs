using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Hermes.Api.Auth;

// Conta as tentativas de login falhadas por e-mail + IP (issue #28).
//
// O objetivo é travar quem tenta adivinhar a password de uma conta a partir do mesmo IP.
// O bloqueio é consultado em AuthController.Login antes do BCrypt: durante a janela todas as
// tentativas dessa conta a partir desse IP recebem 429 (mesmo com a password correta), sem custo
// de hashing. As tentativas recusadas não contam nem reiniciam a janela, por isso o bloqueio
// nunca dura mais do que a janela a partir da última falha. Uma password correta fora do
// bloqueio entra e limpa o contador.
//
// O estado vive em memória, no processo da API: reiniciar o servidor limpa os contadores.
public sealed class FailedLoginTracker
{
    private readonly Dictionary<string, List<DateTimeOffset>> _failures = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly IOptions<RateLimitOptions> _options;

    public FailedLoginTracker(TimeProvider time, IOptions<RateLimitOptions> options)
    {
        _time = time;
        _options = options;
    }

    // O e-mail não tem limite de tamanho na validação do pedido: o hash garante uma chave curta e fixa.
    public static string KeyFor(string email, string? clientIp) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{email}|{clientIp ?? "desconhecido"}")));

    // Devolve quanto falta até a conta poder tentar de novo neste IP, ou null se ainda não está bloqueada.
    public TimeSpan? RetryAfter(string key)
    {
        var limit = _options.Value.LoginFailures;
        var window = TimeSpan.FromSeconds(limit.WindowSeconds);
        var now = _time.GetUtcNow();

        lock (_gate)
        {
            if (!_failures.TryGetValue(key, out var attempts))
            {
                return null;
            }

            // As falhas fora da janela deixam de contar: o bloqueio abre sozinho.
            attempts.RemoveAll(failedAt => now - failedAt >= window);

            if (attempts.Count == 0)
            {
                _failures.Remove(key);
                return null;
            }

            return attempts.Count >= limit.PermitLimit ? attempts[0] + window - now : null;
        }
    }

    public void RegisterFailure(string key)
    {
        var now = _time.GetUtcNow();

        lock (_gate)
        {
            if (!_failures.TryGetValue(key, out var attempts))
            {
                attempts = new List<DateTimeOffset>();
                _failures[key] = attempts;
            }

            attempts.Add(now);
        }
    }

    // Uma password correta prova que é o dono da conta: as falhas anteriores deixam de contar.
    public void Reset(string key)
    {
        lock (_gate)
        {
            _failures.Remove(key);
        }
    }
}
