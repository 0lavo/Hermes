using System.ComponentModel.DataAnnotations;

namespace Hermes.Api.Auth;

public class RegisterRequest
{
    [Required(ErrorMessage = "O nome é obrigatório.")]
    [StringLength(100, ErrorMessage = "O nome pode ter no máximo 100 caracteres.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "O e-mail é obrigatório.")]
    [EmailAddress(ErrorMessage = "O e-mail não é válido.")]
    [StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "A password é obrigatória.")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "A password deve ter entre 8 e 100 caracteres.")]
    public string Password { get; set; } = string.Empty;
}

public class LoginRequest
{
    [Required(ErrorMessage = "O e-mail é obrigatório.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "A password é obrigatória.")]
    public string Password { get; set; } = string.Empty;
}

public record UserDto(int Id, string Name, string Email);

public record AuthResponse(UserDto User, string Token);

public class GoogleLoginRequest
{
    [Required(ErrorMessage = "O idToken é obrigatório.")]
    public string IdToken { get; set; } = string.Empty;
}

// Corpo das respostas de erro 401/403/409/429: { "message": "..." }.
public record ErrorResponse(string Message);

// Respostas genéricas (registo sem sessão, pedidos de OTP, confirmação/reset): { "message": "..." }.
public record MessageResponse(string Message);

// ---------- Confirmação de e-mail e recuperação de palavra-passe (issue #80) ----------

public class EmailRequest
{
    [Required(ErrorMessage = "O e-mail é obrigatório.")]
    [EmailAddress(ErrorMessage = "O e-mail não é válido.")]
    [StringLength(256)]
    public string Email { get; set; } = string.Empty;
}

public class EmailConfirmRequest
{
    [Required(ErrorMessage = "O e-mail é obrigatório.")]
    [EmailAddress(ErrorMessage = "O e-mail não é válido.")]
    [StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "O código é obrigatório.")]
    [StringLength(20)]
    public string Code { get; set; } = string.Empty;
}

public class PasswordRequest
{
    [Required(ErrorMessage = "O e-mail é obrigatório.")]
    [EmailAddress(ErrorMessage = "O e-mail não é válido.")]
    [StringLength(256)]
    public string Email { get; set; } = string.Empty;
}

public class PasswordResetRequest
{
    [Required(ErrorMessage = "O e-mail é obrigatório.")]
    [EmailAddress(ErrorMessage = "O e-mail não é válido.")]
    [StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "O código é obrigatório.")]
    [StringLength(20)]
    public string Code { get; set; } = string.Empty;

    // Reutiliza a política de password existente no registo.
    [Required(ErrorMessage = "A password é obrigatória.")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "A password deve ter entre 8 e 100 caracteres.")]
    public string NewPassword { get; set; } = string.Empty;
}
