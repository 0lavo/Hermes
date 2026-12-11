using Hermes.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.Tests;

// Igual à HermesApiFactory, mas ligada a um SQL Server real: cada instância cria uma base de
// dados própria, aplica as migrações e elimina-a no fim. Assim cada classe de testes tem o seu
// esquema e os seus dados, não toca na base de dados de desenvolvimento e pode correr em paralelo.
public sealed class SqlServerHermesApiFactory : HermesApiFactory
{
    private readonly string _connectionString;

    public SqlServerHermesApiFactory()
    {
        // Sem a variável de ambiente não há ligação: as classes ficam em skip e o construtor
        // não pode falhar, porque a fábrica pode ser criada antes de o xUnit avaliar o skip.
        if (!SqlServerTestEnvironment.IsConfigured)
        {
            _connectionString = string.Empty;
            return;
        }

        _connectionString = SqlServerTestEnvironment.BuildConnectionString(SqlServerTestEnvironment.NewDatabaseName());
        using var db = CreateDbContext();
        db.Database.Migrate();
    }

    // Contexto independente do servidor de testes, para consultar os dados depois do commit.
    public HermesDbContext CreateDbContext()
    {
        if (string.IsNullOrEmpty(_connectionString))
        {
            throw new InvalidOperationException(SqlServerTestEnvironment.SkipReason);
        }

        return new HermesDbContext(
            new DbContextOptionsBuilder<HermesDbContext>().UseSqlServer(_connectionString).Options);
    }

    protected override void ConfigureDatabase(IServiceCollection services)
        => services.AddDbContext<HermesDbContext>(options => options.UseSqlServer(_connectionString));

    public override async ValueTask DisposeAsync()
    {
        if (!string.IsNullOrEmpty(_connectionString))
        {
            // As ligações em pool impedem o DROP DATABASE: fecham-se antes de eliminar a base de dados.
            SqlConnection.ClearAllPools();
            await using (var db = CreateDbContext())
            {
                await db.Database.EnsureDeletedAsync();
            }
        }

        await base.DisposeAsync();
    }
}
