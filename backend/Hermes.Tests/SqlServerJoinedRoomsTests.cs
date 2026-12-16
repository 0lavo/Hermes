using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Hermes.Tests;

// T14 no SQL Server real: as consultas do joined e do lastActivityAt traduzem-se para SQL
// e as datas lidas do datetime2 saem em UTC ("Z").
[Trait("Category", "SqlServer")]
public class SqlServerJoinedRoomsTests : IClassFixture<SqlServerHermesApiFactory>
{
    private readonly SqlServerHermesApiFactory _factory;

    public SqlServerJoinedRoomsTests(SqlServerHermesApiFactory factory)
    {
        _factory = factory;
    }

    [SqlServerFact]
    public async Task JoinedELastActivity_FuncionamNoSqlServer_ComDatasEmUtc()
    {
        var owner = await _factory.NewUserClientAsync("Professor Rui");
        var student = await _factory.NewUserClientAsync();
        var room = await owner.CreateActiveRoomAsync();
        await student.JoinAsync(room.Code, anonymous: true);
        (await owner.PostAsync($"/api/sessions/{room.Code}/end", null)).EnsureSuccessStatusCode();

        using (var joined = JsonDocument.Parse(await student.GetStringAsync("/api/sessions/joined")))
        {
            var item = Assert.Single(joined.RootElement.EnumerateArray());
            Assert.Equal(room.Code, item.GetProperty("code").GetString());
            Assert.Equal("ended", item.GetProperty("status").GetString());
            Assert.Equal("Professor Rui", item.GetProperty("ownerName").GetString());
            Assert.True(item.GetProperty("anonymous").GetBoolean());
            Assert.EndsWith("Z", item.GetProperty("lastJoinedAt").GetString());
        }

        using (var mine = JsonDocument.Parse(await owner.GetStringAsync("/api/sessions")))
        {
            var item = Assert.Single(mine.RootElement.EnumerateArray(), r => r.GetProperty("code").GetString() == room.Code);
            Assert.EndsWith("Z", item.GetProperty("lastActivityAt").GetString());
            Assert.True(item.GetProperty("lastActivityAt").GetDateTime() > item.GetProperty("createdAt").GetDateTime());
        }

        (await owner.PostAsync($"/api/sessions/{room.Code}/start", null)).EnsureSuccessStatusCode();
        using var reopened = JsonDocument.Parse(await student.GetStringAsync("/api/sessions/joined"));
        var oldMembership = Assert.Single(reopened.RootElement.EnumerateArray());
        Assert.Equal("active", oldMembership.GetProperty("status").GetString());
        Assert.True(oldMembership.GetProperty("anonymous").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await student.GetAsync($"/api/sessions/{room.Code}")).StatusCode);

        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Participants.AnyAsync(p => p.Session.Room.Code == room.Code && p.Session.EndedAt == null));
    }
}
