using Hermes.Api.Auth;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.Tests;

// Admissão atómica e limpeza de memória do contador de falhas de login (issue #28).
// Testes unitários do tracker: o comportamento por HTTP está em FailedLoginTests.
public class FailedLoginTrackerTests
{
    private const string Key = "conta|ip";

    private static (FailedLoginTracker Tracker, TestTimeProvider Time) Create(
        int permitLimit = 10, int windowSeconds = 300)
    {
        var time = new TestTimeProvider();
        var options = Options.Create(new RateLimitOptions
        {
            LoginFailures = new AuthEndpointRateLimit(permitLimit, windowSeconds)
        });

        return (new FailedLoginTracker(time, options), time);
    }

    // A1: decidir e contar acontece no mesmo lock, por isso 40 pedidos em paralelo para a mesma
    // conta + IP deixam passar exatamente a tentativa que ainda cabia no limite.
    [Fact]
    public async Task TentativasParalelas_DeixamPassarExatamenteOLimite()
    {
        var (tracker, _) = Create();
        for (var i = 0; i < 9; i++)
        {
            Assert.Null(tracker.TryRegisterAttempt(Key));
        }

        var admitted = 0;
        using var barrier = new Barrier(40);
        var tasks = Enumerable.Range(0, 40).Select(_ => Task.Factory.StartNew(() =>
        {
            barrier.SignalAndWait();

            if (tracker.TryRegisterAttempt(Key) is null)
            {
                Interlocked.Increment(ref admitted);
            }
        }, TaskCreationOptions.LongRunning)).ToArray();

        await Task.WhenAll(tasks);

        Assert.Equal(1, admitted);
        Assert.NotNull(tracker.TryRegisterAttempt(Key));
    }

    // A2: o lock é global, mas chaves diferentes não se bloqueiam umas às outras.
    [Fact]
    public async Task ChavesDiferentes_EmParalelo_SaoTodasAdmitidas()
    {
        var (tracker, _) = Create();
        var admitted = new int[64];
        using var barrier = new Barrier(64);
        var tasks = Enumerable.Range(0, 64).Select(i => Task.Factory.StartNew(() =>
        {
            barrier.SignalAndWait();
            admitted[i] = tracker.TryRegisterAttempt($"chave-{i}") is null ? 1 : 0;
        }, TaskCreationOptions.LongRunning)).ToArray();

        await Task.WhenAll(tasks);

        Assert.All(admitted, value => Assert.Equal(1, value));
        Assert.Equal(64, tracker.TrackedKeyCount);
    }

    // B1: sem limpeza, cada par conta + IP que falhou uma vez ficava em memória para sempre.
    [Fact]
    public void EntradasExpiradas_SaoRemovidasNaTentativaSeguinte()
    {
        var (tracker, time) = Create();
        for (var i = 0; i < 100; i++)
        {
            Assert.Null(tracker.TryRegisterAttempt($"chave-{i}"));
        }

        Assert.Equal(100, tracker.TrackedKeyCount);

        // Passada a janela, a tentativa seguinte varre o que já expirou antes de contabilizar.
        time.Advance(TimeSpan.FromSeconds(301));
        Assert.Null(tracker.TryRegisterAttempt("nova"));

        Assert.Equal(1, tracker.TrackedKeyCount);

        tracker.Reset("nova");
        Assert.Equal(0, tracker.TrackedKeyCount);
    }

    // B2: a varredura remove só o que saiu da janela, não tudo o que encontra.
    [Fact]
    public void Varredura_SoRemoveOQueSaiuDaJanela()
    {
        var (tracker, time) = Create();
        Assert.Null(tracker.TryRegisterAttempt("a"));

        time.Advance(TimeSpan.FromSeconds(200));
        Assert.Null(tracker.TryRegisterAttempt("b"));

        time.Advance(TimeSpan.FromSeconds(150));

        // "a" tem 350 s (fora da janela); "b" tem 150 s e "c" é a tentativa atual.
        Assert.Null(tracker.TryRegisterAttempt("c"));
        Assert.Equal(2, tracker.TrackedKeyCount);

        // "b" continua a contar para o limite: a varredura não apagou um bloqueio a meio.
        Assert.Null(tracker.TryRegisterAttempt("b"));
        Assert.Equal(2, tracker.TrackedKeyCount);
    }

    // B3: varrer aos 70 s não pode desbloquear uma conta cuja janela ainda está a correr.
    [Fact]
    public void Varredura_NaoDesbloqueiaDentroDaJanela()
    {
        var (tracker, time) = Create();
        for (var i = 0; i < 10; i++)
        {
            Assert.Null(tracker.TryRegisterAttempt(Key));
        }

        time.Advance(TimeSpan.FromSeconds(70));

        var retryAfter = tracker.TryRegisterAttempt(Key);

        Assert.NotNull(retryAfter);
        Assert.InRange(retryAfter.Value.TotalSeconds, 1, 230);
    }

    // B4: a varredura corre sob o mesmo lock que a admissão; threads a entrar ao mesmo tempo
    // depois de a janela passar não podem rebentar nem perder contagens.
    [Fact]
    public async Task VarreduraConcorrente_NaoRebentaNemPerdeContagens()
    {
        var (tracker, time) = Create();
        for (var i = 0; i < 200; i++)
        {
            Assert.Null(tracker.TryRegisterAttempt($"chave-{i}"));
        }

        time.Advance(TimeSpan.FromSeconds(301));

        var admitted = new int[8];
        using var barrier = new Barrier(8);
        var tasks = Enumerable.Range(0, 8).Select(i => Task.Factory.StartNew(() =>
        {
            barrier.SignalAndWait();
            admitted[i] = tracker.TryRegisterAttempt($"nova-{i}") is null ? 1 : 0;
        }, TaskCreationOptions.LongRunning)).ToArray();

        await Task.WhenAll(tasks);

        Assert.All(admitted, value => Assert.Equal(1, value));
        Assert.Equal(8, tracker.TrackedKeyCount);
    }
}
