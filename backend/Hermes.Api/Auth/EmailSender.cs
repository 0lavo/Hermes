using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using Hermes.Api.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hermes.Api.Auth;

public interface IEmailSender
{
    Task SendOtpAsync(string email, OtpPurpose purpose, string code, CancellationToken cancellationToken = default);
}

public sealed class EmailDeliveryException : Exception
{
    public EmailDeliveryException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

// Mascara o e-mail para registos de erro: nunca escrever o e-mail completo em logs de produção.
public static class EmailMasking
{
    public static string Mask(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "***";
        }

        var at = email.IndexOf('@');
        return at <= 0 ? "***" : $"{email[0]}***{email[at..]}";
    }
}

public static class EmailConfiguration
{
    // Falha segura em produção/demo com Resend: sem credenciais e remetente válidos a API não arranca.
    public static void EnsureValidResend(EmailOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Resend.ApiKey))
        {
            throw new InvalidOperationException(
                "Email:Resend:ApiKey em falta. Em produção definir a variável de ambiente Email__Resend__ApiKey.");
        }

        if (string.IsNullOrWhiteSpace(options.From) || !MailAddress.TryCreate(options.From, out _))
        {
            throw new InvalidOperationException(
                "Email:From em falta ou inválido. Definir a variável de ambiente Email__From com um remetente verificado no Resend.");
        }

        if (!Uri.TryCreate(options.Resend.BaseUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("Email:Resend:BaseUrl tem de ser um URL http(s) absoluto.");
        }

        if (options.Resend.TimeoutSeconds <= 0)
        {
            throw new InvalidOperationException("Email:Resend:TimeoutSeconds tem de ser positivo.");
        }
    }
}

// Remetente de consola para desenvolvimento local/demo isolada, com ativação explícita
// (Email__Provider=Console). Nunca é registado em produção e recusa-se a arrancar fora de Development.
public sealed class ConsoleEmailSender : IEmailSender
{
    private readonly ILogger<ConsoleEmailSender> _logger;

    public ConsoleEmailSender(IHostEnvironment environment, ILogger<ConsoleEmailSender> logger)
    {
        if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                "O remetente de consola só pode ser usado em Development (demo local isolada).");
        }

        _logger = logger;
    }

    public Task SendOtpAsync(string email, OtpPurpose purpose, string code, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "[DEV] Código OTP ({Purpose}) para {MaskedEmail}: {Code}",
            purpose, EmailMasking.Mask(email), code);
        return Task.CompletedTask;
    }
}

// Envio real por HTTP Resend (issue #80).
// Usa IHttpClientFactory com timeout explícito; em falhas regista apenas estado/tipo de erro e
// e-mail mascarado — nunca o código OTP, o e-mail completo ou chaves.
public sealed class ResendEmailSender : IEmailSender
{
    public const string HttpClientName = "resend";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<EmailOptions> _options;
    private readonly ILogger<ResendEmailSender> _logger;

    public ResendEmailSender(
        IHttpClientFactory httpClientFactory,
        IOptions<EmailOptions> options,
        ILogger<ResendEmailSender> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options;
        _logger = logger;
    }

    public async Task SendOtpAsync(string email, OtpPurpose purpose, string code, CancellationToken cancellationToken = default)
    {
        var options = _options.Value;
        var client = _httpClientFactory.CreateClient(HttpClientName);

        var subject = purpose == OtpPurpose.EmailConfirmation
            ? "Hermes — confirma o teu e-mail"
            : "Hermes — redefinir palavra-passe";
        var text = $"O teu código é {code}. Expira em 10 minutos.";

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{options.Resend.BaseUrl.TrimEnd('/')}/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Resend.ApiKey);
        request.Content = JsonContent.Create(new { from = options.From, to = new[] { email }, subject, text });

        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Falha no envio de e-mail OTP ({Purpose}) para {MaskedEmail}: HTTP {StatusCode}.",
                    purpose, EmailMasking.Mask(email), (int)response.StatusCode);
                throw new EmailDeliveryException($"O serviço de e-mail respondeu com HTTP {(int)response.StatusCode}.");
            }
        }
        catch (EmailDeliveryException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Falha de rede no envio de e-mail OTP ({Purpose}) para {MaskedEmail}: {ErrorType}.",
                purpose, EmailMasking.Mask(email), ex.GetType().Name);
            throw new EmailDeliveryException("Falha de comunicação com o serviço de e-mail.", ex);
        }
    }
}
