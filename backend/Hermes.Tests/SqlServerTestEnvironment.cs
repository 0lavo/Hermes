using Microsoft.Data.SqlClient;

namespace Hermes.Tests;

// Os testes de integração com SQL Server real só correm quando existe uma connection string
// de teste. Sem ela são ignorados (skip), para que `dotnet test` continue a funcionar sem
// Docker, como os restantes testes.
//
//   HERMES_TESTS_SQLSERVER="Server=127.0.0.1,1433;Database=HermesTests;User Id=sa;Password=...;TrustServerCertificate=True"
//
// A base de dados indicada na connection string nunca é usada tal como está: cada classe de
// testes recebe uma base de dados própria e descartável (ver SqlServerHermesApiFactory).
public static class SqlServerTestEnvironment
{
    public const string VariableName = "HERMES_TESTS_SQLSERVER";

    public const string SkipReason =
        $"Testes de integração com SQL Server: definir a variável de ambiente {VariableName} com uma connection string " +
        "(ex.: Server=127.0.0.1,1433;Database=HermesTests;User Id=sa;Password=...;TrustServerCertificate=True).";

    public static bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(VariableName));

    // Troca o catálogo da connection string pela base de dados descartável da classe de testes.
    public static string BuildConnectionString(string databaseName)
    {
        var configured = Environment.GetEnvironmentVariable(VariableName);
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException($"{VariableName} não está definida. {SkipReason}");
        }

        var builder = new SqlConnectionStringBuilder(configured) { InitialCatalog = databaseName };
        return builder.ConnectionString;
    }

    public static string NewDatabaseName() => $"HermesTests_{Guid.NewGuid():N}";
}

// [SqlServerFact] é um [Fact] que fica em skip enquanto HERMES_TESTS_SQLSERVER não existir.
public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (!SqlServerTestEnvironment.IsConfigured)
        {
            Skip = SqlServerTestEnvironment.SkipReason;
        }
    }
}
