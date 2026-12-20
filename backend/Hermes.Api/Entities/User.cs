namespace Hermes.Api.Entities;

public class User
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    // Nulo quando a conta foi criada só com Google.
    public string? PasswordHash { get; set; }

    // Identificador da conta Google ("sub"); nulo se não usar Google.
    public string? GoogleSubject { get; set; }

    // Nulo enquanto uma conta local não confirma o e-mail. Contas Google ficam confirmadas
    // apenas quando o token validado traz EmailVerified = true.
    public DateTime? EmailConfirmedAt { get; set; }

    // Instante (UTC) a partir do qual os JWT emitidos antes deixam de ser aceites (após reset).
    // A comparação com o claim iat é feita ao segundo (ver TokenRevocationService).
    public DateTime? TokensValidAfterUtc { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<Room> OwnedRooms { get; set; } = new();
    public List<Participant> Participations { get; set; } = new();
    public List<OneTimeCode> OneTimeCodes { get; set; } = new();
}
