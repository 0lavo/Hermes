using System.Net;
using System.Net.Http.Json;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Entities;
using Hermes.Api.Rooms;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.Tests;

[Trait("Category", "SqlServer")]
public class SqlServerUniqueCollisionTests(SqlServerHermesApiFactory factory)
    : IClassFixture<SqlServerHermesApiFactory>
{
    [SqlServerFact]
    public async Task RegistoComEmailGravadoEmParalelo_Devolve409()
    {
        const string email = "registo-concorrente@hermes.pt";
        using var api = WithConcurrentInsert((_, other) =>
            other.Users.Add(new User { Name = "Primeiro registo", Email = email }));
        using var client = api.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/register",
            new { name = "Segundo registo", email, password = "Hermes2026" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await using var db = factory.CreateDbContext();
        Assert.Equal("Primeiro registo", (await db.Users.SingleAsync(u => u.Email == email)).Name);
    }

    [SqlServerFact]
    public async Task GoogleComSubjectGravadoEmParalelo_EntraNaContaExistente()
    {
        const string subject = "google-subject-concorrente";
        factory.Google.Add(subject, new GoogleUserInfo(subject, "novo@hermes.pt", "Aluno", true));
        using var api = WithConcurrentInsert((_, other) =>
            other.Users.Add(new User { Name = "Aluno", Email = "original@hermes.pt", GoogleSubject = subject }));
        using var client = api.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/google", new { idToken = subject });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        await using var db = factory.CreateDbContext();
        Assert.Equal((await db.Users.SingleAsync(u => u.GoogleSubject == subject)).Id, auth!.User.Id);
    }

    [SqlServerFact]
    public async Task GoogleComEmailGravadoEmParalelo_Devolve409SemAssociarAConta()
    {
        const string subject = "google-email-concorrente";
        const string email = "google-concorrente@hermes.pt";
        factory.Google.Add(subject, new GoogleUserInfo(subject, email, "Aluno", true));
        using var api = WithConcurrentInsert((_, other) =>
            other.Users.Add(new User { Name = "Conta existente", Email = email, PasswordHash = "hash" }));
        using var client = api.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/google", new { idToken = subject });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await using var db = factory.CreateDbContext();
        Assert.Null((await db.Users.SingleAsync(u => u.Email == email)).GoogleSubject);
    }

    [SqlServerFact]
    public async Task CriarSalaComCodigoGravadoEmParalelo_TentaOutroCodigo()
    {
        using var owner = await factory.NewUserClientAsync();
        string? occupiedCode = null;
        using var api = WithConcurrentInsert((current, other) =>
        {
            var pending = Assert.Single(current.ChangeTracker.Entries<Room>()).Entity;
            occupiedCode = pending.Code;
            other.Rooms.Add(new Room { Code = pending.Code, Name = "Sala existente", OwnerId = pending.OwnerId });
        });
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = owner.DefaultRequestHeaders.Authorization;

        using var response = await client.PostAsync("/api/sessions", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var room = await response.Content.ReadFromJsonAsync<RoomDto>();
        Assert.NotNull(occupiedCode);
        Assert.NotEqual(occupiedCode, room!.Code);
        Assert.Equal($"Sala {room.Code}", room.Name);
        await using var db = factory.CreateDbContext();
        Assert.Equal("Sala existente", (await db.Rooms.SingleAsync(r => r.Code == occupiedCode)).Name);
        Assert.True(await db.Rooms.AnyAsync(r => r.Code == room.Code && r.Name == room.Name));
    }

    private WebApplicationFactory<Program> WithConcurrentInsert(
        Action<DbContext, HermesDbContext> insert) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<HermesDbContext>(options =>
                options.AddInterceptors(new ConcurrentInsert(factory, insert)))));

    // Grava a linha concorrente depois das verificações do controller, antes do primeiro INSERT.
    private sealed class ConcurrentInsert(SqlServerHermesApiFactory factory, Action<DbContext, HermesDbContext> insert)
        : SaveChangesInterceptor
    {
        private bool _inserted;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_inserted)
            {
                _inserted = true;
                await using var other = factory.CreateDbContext();
                insert(eventData.Context!, other);
                await other.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }
}
