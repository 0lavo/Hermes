using Hermes.Api.Data;
using Hermes.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Hermes.Tests;

// Garante que as invariantes que o InMemory não valida existem mesmo no esquema do SQL Server:
// índices únicos, índice filtrado da sessão ativa, chaves compostas, limites de colunas e as
// cascatas das chaves estrangeiras. Cada teste usa a base de dados descartável da sua classe.
[Trait("Category", "SqlServer")]
public class SqlServerSchemaTests : IClassFixture<SqlServerHermesApiFactory>
{
    private readonly SqlServerHermesApiFactory _factory;
    private static int _nextCode = 100000;

    public SqlServerSchemaTests(SqlServerHermesApiFactory factory)
    {
        _factory = factory;
    }

    [SqlServerFact]
    public async Task Migracoes_CriamAsTabelasDoModelo()
    {
        await using var db = _factory.CreateDbContext();

        var tables = await db.Database
            .SqlQueryRaw<string>(
                "SELECT name AS Value FROM sys.tables WHERE name IN ('Users','Rooms','Sessions','Participants','Questions','Votes','OneTimeCodes')")
            .ToListAsync();

        Assert.Equal(7, tables.Count);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [SqlServerFact]
    public async Task MigracaoNeedsClarification_DuvidasExistentesComSinalizacaoDesativada()
    {
        await using var factory = new SqlServerHermesApiFactory();
        await using var db = factory.CreateDbContext();
        var seed = await SeedAsync(db);

        await db.GetService<IMigrator>().MigrateAsync("20261220175252_OtpRecuperacaoEmail");
        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();

        var question = await db.Questions.Include(q => q.Votes).SingleAsync(q => q.Id == seed.QuestionId);
        Assert.False(question.NeedsClarification);
        Assert.Equal(QuestionStatus.Pending, question.Status);
        Assert.Single(question.Votes);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [SqlServerFact]
    public async Task CodigoDeSalaDuplicado_EBarradoPeloIndiceUnico()
    {
        await using var db = _factory.CreateDbContext();
        var code = NewRoomCode();

        db.Rooms.AddRange(NewRoom(NewUser(), code), NewRoom(NewUser(), code));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [SqlServerFact]
    public async Task SegundaSessaoAtivaNaMesmaSala_EBarradaPeloIndiceFiltrado()
    {
        await using var db = _factory.CreateDbContext();
        var seed = await SeedAsync(db);

        db.Sessions.Add(new Session { RoomId = seed.RoomId, StartedAt = DateTime.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        // Com a primeira sessão encerrada, a sala aceita uma sessão nova (reabrir).
        db.ChangeTracker.Clear();
        await db.Sessions.Where(s => s.Id == seed.SessionId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.EndedAt, DateTime.UtcNow));
        db.Sessions.Add(new Session { RoomId = seed.RoomId, StartedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        Assert.Equal(2, await db.Sessions.CountAsync(s => s.RoomId == seed.RoomId));
    }

    [SqlServerFact]
    public async Task SegundaEntradaDoMesmoAlunoNaSessao_EBarradaPeloIndiceUnico()
    {
        await using var db = _factory.CreateDbContext();
        var seed = await SeedAsync(db);

        db.Participants.Add(new Participant
        {
            SessionId = seed.SessionId,
            UserId = seed.ParticipantUserId,
            IsAnonymous = true,
            JoinedAt = DateTime.UtcNow
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [SqlServerFact]
    public async Task SegundoVotoDoMesmoParticipante_EBarradoPelaChavePrimariaComposta()
    {
        await using var db = _factory.CreateDbContext();
        var seed = await SeedAsync(db);

        db.Votes.Add(new Vote
        {
            QuestionId = seed.QuestionId,
            ParticipantId = seed.ParticipantId,
            CreatedAt = DateTime.UtcNow
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [SqlServerFact]
    public async Task DuvidaComMaisDe500Caracteres_EBarradaPeloLimiteDaColuna()
    {
        await using var db = _factory.CreateDbContext();
        var seed = await SeedAsync(db);

        db.Questions.Add(new Question
        {
            SessionId = seed.SessionId,
            AuthorId = seed.ParticipantId,
            Text = new string('a', 501),
            IsAnonymous = false,
            CreatedAt = DateTime.UtcNow
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [SqlServerFact]
    public async Task EncerrarASessao_EliminaParticipantesDuvidasEVotosEmCascata()
    {
        await using var db = _factory.CreateDbContext();
        var seed = await SeedAsync(db);

        // Stub destacado: quem apaga é o SQL Server, com as cascatas do esquema.
        db.Sessions.Remove(new Session { Id = seed.SessionId });
        await db.SaveChangesAsync();

        // A classe partilha a base de dados, por isso conta-se só o que este teste semeou.
        Assert.Empty(await db.Participants.Where(p => p.SessionId == seed.SessionId).ToListAsync());
        Assert.Empty(await db.Questions.Where(q => q.SessionId == seed.SessionId).ToListAsync());
        Assert.Empty(await db.Votes.Where(v => v.QuestionId == seed.QuestionId).ToListAsync());
        Assert.NotNull(await db.Rooms.FindAsync(seed.RoomId));
    }

    [SqlServerFact]
    public async Task DonoComSala_NaoPodeSerEliminado()
    {
        await using var db = _factory.CreateDbContext();
        var seed = await SeedAsync(db);

        db.Users.Remove(new User { Id = seed.OwnerId });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // Códigos de 6 dígitos únicos dentro da base de dados da classe.
    private static string NewRoomCode() => Interlocked.Increment(ref _nextCode).ToString();

    private static User NewUser() => new()
    {
        Name = "Utilizador",
        Email = $"{Guid.NewGuid():N}@hermes.pt",
        PasswordHash = "hash"
    };

    private static Room NewRoom(User owner, string? code = null) => new()
    {
        Code = code ?? NewRoomCode(),
        Name = "Turma A",
        Owner = owner,
        CreatedAt = DateTime.UtcNow
    };

    private sealed record Seed(int OwnerId, int RoomId, int SessionId, int ParticipantId, int ParticipantUserId, int QuestionId);

    // Sala ativa com um participante e uma dúvida que já conta com o voto do autor.
    // No fim o tracker fica limpo: os testes seguintes descrevem só os dados que querem gravar,
    // e são as constraints do SQL Server (e não o change tracker) a recusar.
    private static async Task<Seed> SeedAsync(HermesDbContext db, string? roomCode = null)
    {
        var room = NewRoom(NewUser(), roomCode);
        var session = new Session { Room = room, StartedAt = DateTime.UtcNow };
        var participant = new Participant
        {
            Session = session,
            User = NewUser(),
            IsAnonymous = false,
            JoinedAt = DateTime.UtcNow
        };
        var question = new Question
        {
            Session = session,
            Author = participant,
            Text = "Dúvida de teste",
            IsAnonymous = false,
            CreatedAt = DateTime.UtcNow,
            Votes = { new Vote { Participant = participant, CreatedAt = DateTime.UtcNow } }
        };

        db.AddRange(room, session, participant, question);
        await db.SaveChangesAsync();

        var seed = new Seed(room.OwnerId, room.Id, session.Id, participant.Id, participant.UserId, question.Id);
        db.ChangeTracker.Clear();
        return seed;
    }
}
