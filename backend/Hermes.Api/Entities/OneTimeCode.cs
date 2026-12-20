namespace Hermes.Api.Entities;

public enum OtpPurpose
{
    EmailConfirmation,
    PasswordReset
}

// Código OTP de 6 dígitos (issue #80). Guarda apenas o HMAC-SHA256: o código em claro nunca chega à BD.
public class OneTimeCode
{
    public int Id { get; set; }

    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public OtpPurpose Purpose { get; set; }

    // HMAC-SHA256 em hex (64 caracteres ASCII), vinculado ao utilizador e à finalidade.
    public string CodeHash { get; set; } = string.Empty;

    public DateTime ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }

    // Nulo enquanto o código está ativo. Preenchido no consumo válido ou ao invalidar num reenvio.
    public DateTime? ConsumedAt { get; set; }
}
