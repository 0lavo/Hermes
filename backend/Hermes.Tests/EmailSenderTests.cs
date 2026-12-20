using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Hermes.Api.Auth;
using Hermes.Api.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.Tests;

// Envio de e-mail: Resend com IHttpClientFactory/timeout, consola só em Development e
// registo seguro de falhas sem expor código, e-mail completo ou segredos (issue #80).
public class EmailSenderTests
{
    private const string ApiKey = "re_chave-secreta-de-teste";
    private const string Code = "654321";
    private const string Email = "alice.silva@hermes.pt";

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return _respond(request);
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler, TimeSpan? timeout = null) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { Timeout = timeout ?? TimeSpan.FromSeconds(10) };
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        private readonly List<string> _messages = new();

        public IReadOnlyList<string> Messages => _messages;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            _messages.Add(formatter(state, exception));
        }
    }

    private static EmailOptions Options() => new()
    {
        Provider = "Resend",
        From = "Hermes <no-reply@hermes.pt>",
        Resend = new ResendOptions
        {
            ApiKey = ApiKey,
            BaseUrl = "https://api.resend.com",
            TimeoutSeconds = 10
        }
    };

    [Fact]
    public void Resend_RecusaUrlSemHttps()
    {
        var options = Options();
        options.Resend.BaseUrl = "http://resend.example.test";
        Assert.Contains("HTTPS", Assert.Throws<InvalidOperationException>(
            () => EmailConfiguration.EnsureValidResend(options)).Message);
    }

    [Fact]
    public async Task Resend_EnviaPedidoCorretoComAutenticacaoETexto()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"id\":\"abc\"}", Encoding.UTF8, "application/json")
        });
        var logger = new CapturingLogger<ResendEmailSender>();
        var sender = new ResendEmailSender(
            new StubHttpClientFactory(handler), Microsoft.Extensions.Options.Options.Create(Options()), logger);

        await sender.SendOtpAsync(Email, OtpPurpose.EmailConfirmation, Code);

        Assert.NotNull(handler.LastRequest);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("https://api.resend.com/emails", handler.LastRequest.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal(ApiKey, handler.LastRequest.Headers.Authorization.Parameter);

        using var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("Hermes <no-reply@hermes.pt>", body.RootElement.GetProperty("from").GetString());
        Assert.Equal(Email, body.RootElement.GetProperty("to")[0].GetString());
        Assert.Contains(Code, body.RootElement.GetProperty("text").GetString());
        Assert.Empty(logger.Messages);
    }

    [Fact]
    public async Task Resend_RespostaNao2xx_LancaErroERegistaSemCodigoEmailOuSegredo()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var logger = new CapturingLogger<ResendEmailSender>();
        var sender = new ResendEmailSender(
            new StubHttpClientFactory(handler), Microsoft.Extensions.Options.Options.Create(Options()), logger);

        await Assert.ThrowsAsync<EmailDeliveryException>(
            () => sender.SendOtpAsync(Email, OtpPurpose.PasswordReset, Code));

        var logs = string.Join("\n", logger.Messages);
        Assert.Contains("HTTP 500", logs);
        Assert.Contains("a***@hermes.pt", logs);
        Assert.DoesNotContain(Code, logs);
        Assert.DoesNotContain(Email, logs);
        Assert.DoesNotContain(ApiKey, logs);
    }

    [Fact]
    public async Task Resend_FalhaDeRede_LancaErroERegistaSemSegredos()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("falha simulada"));
        var logger = new CapturingLogger<ResendEmailSender>();
        var sender = new ResendEmailSender(
            new StubHttpClientFactory(handler), Microsoft.Extensions.Options.Options.Create(Options()), logger);

        await Assert.ThrowsAsync<EmailDeliveryException>(
            () => sender.SendOtpAsync(Email, OtpPurpose.EmailConfirmation, Code));

        var logs = string.Join("\n", logger.Messages);
        Assert.Contains("HttpRequestException", logs);
        Assert.Contains("a***@hermes.pt", logs);
        Assert.DoesNotContain(Code, logs);
        Assert.DoesNotContain(Email, logs);
        Assert.DoesNotContain(ApiKey, logs);
    }

    [Fact]
    public async Task Resend_TimeoutExplicitamenteConfiguradoNoClienteNomeado()
    {
        using var factory = new HermesApiFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("Email:Resend:TimeoutSeconds", "3"));
        var httpClientFactory = factory.Services.GetRequiredService<IHttpClientFactory>();

        var client = httpClientFactory.CreateClient(ResendEmailSender.HttpClientName);

        Assert.Equal(TimeSpan.FromSeconds(3), client.Timeout);
    }

    [Fact]
    public async Task Console_SoFuncionaEmDevelopment()
    {
        var logger = new CapturingLogger<ConsoleEmailSender>();
        var dev = new ConsoleEmailSender(new StubHostEnvironment("Development"), logger);

        await dev.SendOtpAsync(Email, OtpPurpose.EmailConfirmation, Code);
        Assert.Contains(logger.Messages, m => m.Contains(Code));

        Assert.Throws<InvalidOperationException>(
            () => new ConsoleEmailSender(new StubHostEnvironment("Production"), logger));
    }

    [Fact]
    public void ConfiguracaoResend_Invalida_FalhaSemFallback()
    {
        var noKey = Options();
        noKey.Resend.ApiKey = "";
        var errorKey = Assert.Throws<InvalidOperationException>(() => EmailConfiguration.EnsureValidResend(noKey));
        Assert.Contains("Email:Resend:ApiKey", errorKey.Message);

        var noFrom = Options();
        noFrom.From = "";
        var errorFrom = Assert.Throws<InvalidOperationException>(() => EmailConfiguration.EnsureValidResend(noFrom));
        Assert.Contains("Email:From", errorFrom.Message);

        var badTimeout = Options();
        badTimeout.Resend.TimeoutSeconds = 0;
        Assert.Throws<InvalidOperationException>(() => EmailConfiguration.EnsureValidResend(badTimeout));
    }

    [Fact]
    public async Task FalhaNoEnvioNoRegisto_FalhaNoLogSeguroEMantemRespostaGenerica()
    {
        using var factory = new LogCapturingFactory();
        factory.Email.FailSends = true;
        var client = factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@hermes.pt";

        var register = await client.PostAsJsonAsync("/api/auth/register",
            new { name = "Teste", email, password = HermesApiFactory.DefaultPassword });

        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        Assert.Contains("Confirma o teu e-mail", await register.Content.ReadAsStringAsync());

        var sent = factory.Email.LastFor(email, OtpPurpose.EmailConfirmation);
        Assert.NotNull(sent);

        var logs = factory.Logs.Messages;
        Assert.Contains(logs, m => m.Contains("Falha ao emitir/enviar código OTP"));
        Assert.Contains(logs, m => m.Contains(EmailMasking.Mask(email)));
        Assert.DoesNotContain(logs, m => m.Contains(sent!.Code));
        Assert.DoesNotContain(logs, m => m.Contains(email));
    }

    [Fact]
    public async Task FalhaNoEnvioNoPedidoDeReset_Mantem202GenericoELogSemCodigo()
    {
        using var factory = new LogCapturingFactory();
        var (_, _, email, _) = await factory.CreateConfirmedUserAsync();
        factory.Email.FailSends = true;
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/password/request", new { email });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(
            "Se o e-mail existir, receberás um código para redefinires a palavra-passe.",
            (await response.Content.ReadFromJsonAsync<MessageResponse>())!.Message);

        var sent = await factory.Email.WaitForSendAsync(email, OtpPurpose.PasswordReset);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!factory.Logs.Messages.Any(m => m.Contains("Falha ao emitir/enviar código OTP")))
        {
            await Task.Delay(10, timeout.Token);
        }

        var logs = factory.Logs.Messages;
        Assert.Contains(logs, m => m.Contains("Falha ao emitir/enviar código OTP"));
        Assert.Contains(logs, m => m.Contains(EmailMasking.Mask(email)));
        Assert.DoesNotContain(logs, m => m.Contains(sent!.Code));
        Assert.DoesNotContain(logs, m => m.Contains(email));
    }

    private sealed class LogCapturingFactory : HermesApiFactory
    {
        public CapturingLoggerProvider Logs { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly object _gate = new();
        private readonly List<string> _messages = new();

        public IReadOnlyList<string> Messages
        {
            get
            {
                lock (_gate)
                {
                    return _messages.ToArray();
                }
            }
        }

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this);

        public void Dispose()
        {
        }

        private void Add(string message)
        {
            lock (_gate)
            {
                _messages.Add(message);
            }
        }

        private sealed class CapturingLogger(CapturingLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                owner.Add(formatter(state, exception));
            }
        }
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Hermes.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
