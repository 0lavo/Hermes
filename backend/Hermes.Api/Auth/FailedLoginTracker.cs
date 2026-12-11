using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Hermes.Api.Auth;

// Conta as tentativas de login falhadas por e-mail + IP (issue #28).
//
// O objetivo é travar quem tenta adivinhar a password de uma conta a partir do mesmo IP.
// A admissão é consultada em AuthController.Login antes do BCrypt: durante a janela todas as
// tentativas dessa conta a partir desse IP recebem 429 (mesmo com a password correta), sem custo
// de hashing. Decidir e contabilizar a tentativa acontece no mesmo lock (TryRegisterAttempt),
// para que pedidos paralelos nunca ultrapassem o limite. As tentativas recusadas não contam nem
// reiniciam a janela, por isso o bloqueio nunca dura mais do que a janela a partir da última
// falha. Uma password correta fora do bloqueio entra e limpa o contador.
//
// O estado vive em memória, no processo da API: reiniciar o servidor limpa os contadores.
public sealed class FailedLoginTracker
{
    // Poda as entradas que já expiraram, no máximo com esta periodicidade: com janelas longas a
    // memória não cresce indefinidamente com pares conta + IP que deixaram de tentar entrar.
    private static readonly TimeSpan MaxSweepInterval = TimeSpan.FromSeconds(60);

    private readonly Dictionary<string, List<DateTimeOffset>> _failures = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly IOptions<RateLimitOptions> _options;
    private DateTimeOffset _nextSweepAt = DateTimeOffset.MinValue;

    public FailedLoginTracker(TimeProvider time, IOptions<RateLimitOptions> options)
    {
        _time = time;
        _options = options;
    }

    // O e-mail não tem limite de tamanho na validação do pedido: o hash garante uma chave curta e fixa.
    public static string KeyFor(string email, string? clientIp) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{email}|{clientIp ?? "desconhecido"}")));

    // Decide e conta a tentativa no mesmo lock. Devolve quanto falta até a conta poder tentar de
    // novo neste IP (sem a contar), ou null quando a tentativa foi admitida e já está contabilizada.
    // Quem chama deve limpar com Reset se a password se revelar correta.
    public TimeSpan? TryRegisterAttempt(string key)
    {
        var limit = _options.Value.LoginFailures;
        var window = TimeSpan.FromSeconds(limit.WindowSeconds);

        // Um limite não positivo bloquearia todas as tentativas: não vale a pena guardar estado.
        if (limit.PermitLimit <= 0)
        {
            return window;
        }

        lock (_gate)
        {
            var now = _time.GetUtcNow();
            SweepExpired(now, window);

            if (!_failures.TryGetValue(key, out var attempts))
            {
                attempts = new List<DateTimeOffset>();
                _failures[key] = attempts;
            }
            else
            {
                // As falhas fora da janela deixam de contar: o bloqueio abre sozinho.
                attempts.RemoveAll(failedAt => now - failedAt >= window);

                if (attempts.Count >= limit.PermitLimit)
                {
                    return attempts[0] + window - now;
                }
            }

            // Contabilizada na admissão: pedidos paralelos já a veem antes de chegar ao BCrypt.
            attempts.Add(now);
            return null;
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

    // Só para os testes: a memória não é observável pelo comportamento HTTP.
    internal int TrackedKeyCount
    {
        get
        {
            lock (_gate)
            {
                return _failures.Count;
            }
        }
    }

    // Remoção oportunista, amortizada por _nextSweepAt e feita sob o mesmo lock da admissão.
    // Uma chave expira quando a tentativa mais recente já saiu da janela; uma lista vazia também sai.
    private void SweepExpired(DateTimeOffset now, TimeSpan window)
    {
        if (now < _nextSweepAt)
        {
            return;
        }

        _nextSweepAt = now + SweepInterval(window);

        // Recolher primeiro e remover depois: não se altera o dicionário a meio da enumeração.
        var expired = new List<string>();
        foreach (var (key, attempts) in _failures)
        {
            if (attempts.Count == 0 || now - attempts[^1] >= window)
            {
                expired.Add(key);
            }
        }

        foreach (var key in expired)
        {
            _failures.Remove(key);
        }
    }

    // Janelas curtas varrem com a mesma cadência da janela; as longas ficam pelo teto.
    private static TimeSpan SweepInterval(TimeSpan window) =>
        window < MaxSweepInterval ? window : MaxSweepInterval;
}
