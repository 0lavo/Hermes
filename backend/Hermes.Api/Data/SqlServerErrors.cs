using Microsoft.Data.SqlClient;

namespace Hermes.Api.Data;

// Classifica erros do SQL Server percorrendo toda a cadeia de exceções: o EF embrulha alguns
// erros (por exemplo, o deadlock) num InvalidOperationException, por isso olhar só o
// InnerException direto não chega.
public static class SqlServerErrors
{
    // 1205 = deadlock: o SQL Server escolheu este pedido como vítima e desfez a transação.
    public static bool IsDeadlock(Exception exception) => HasNumber(exception, 1205);

    // 2627 = chave primária/unique violada, 2601 = índice único duplicado (duplo clique no voto).
    public static bool IsUniqueViolation(Exception exception) => HasNumber(exception, 2627, 2601);

    private static bool HasNumber(Exception exception, params int[] numbers)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql && numbers.Contains(sql.Number))
            {
                return true;
            }
        }

        return false;
    }
}
