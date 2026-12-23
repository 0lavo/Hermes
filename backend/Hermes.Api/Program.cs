using System.Net;
using System.Text;
using Hermes.Api.Auth;
using Hermes.Api.Data;
using Hermes.Api.Hubs;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecurityTransformer>());

// Nos testes de integração (ambiente "Testing") a base de dados é substituída por uma em memória.
if (!builder.Environment.IsEnvironment("Testing"))
{
    var connectionString = builder.Configuration.GetConnectionString("Default");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException(
            "ConnectionStrings:Default em falta. Em desenvolvimento definir com `dotnet user-secrets set`; em produção com a variável de ambiente ConnectionStrings__Default.");
    }

    builder.Services.AddDbContext<HermesDbContext>(options => options.UseSqlServer(connectionString));
}

// --- Autenticação (JWT) ---
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
builder.Services.AddScoped<IRoomAccessService, RoomAccessService>();
builder.Services.AddScoped<IRoomNotifier, RoomNotifier>();
builder.Services.Configure<GoogleOptions>(builder.Configuration.GetSection(GoogleOptions.SectionName));
builder.Services.AddSingleton<IGoogleTokenValidator, GoogleTokenValidator>();

// --- OTP para confirmação de e-mail e recuperação de palavra-passe (issue #80) ---
builder.Services.Configure<OtpOptions>(builder.Configuration.GetSection(OtpOptions.SectionName));
var otpOptions = builder.Configuration.GetSection(OtpOptions.SectionName).Get<OtpOptions>() ?? new OtpOptions();
if (!builder.Environment.IsEnvironment("Testing")
    && (string.IsNullOrWhiteSpace(otpOptions.HmacKey) || otpOptions.HmacKey.Length < 32))
{
    throw new InvalidOperationException(
        "Otp:HmacKey em falta ou com menos de 32 caracteres. Em desenvolvimento definir com `dotnet user-secrets set \"Otp:HmacKey\" ...`; em produção com a variável de ambiente Otp__HmacKey.");
}

builder.Services.AddScoped<IOtpService, OtpService>();
builder.Services.AddScoped<IOtpDelivery, OtpDeliveryService>();
builder.Services.AddSingleton<OtpRequestQueue>();
builder.Services.AddHostedService(services => services.GetRequiredService<OtpRequestQueue>());
builder.Services.AddSingleton<RevokedTokenNotifier>();
builder.Services.AddScoped<ITokenRevocationService, TokenRevocationService>();

var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwt.Key) || jwt.Key.Length < 32)
{
    throw new InvalidOperationException(
        "Jwt:Key em falta ou com menos de 32 caracteres. Em produção definir a variável de ambiente Jwt__Key.");
}
if (string.Equals(jwt.Key, otpOptions.HmacKey, StringComparison.Ordinal))
{
    throw new InvalidOperationException("Otp:HmacKey tem de ser diferente de Jwt:Key.");
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };

        // O WebSocket do browser não envia cabeçalhos, por isso o cliente SignalR manda o token no URL.
        // Só se aceita assim nos pedidos ao hub; o resto da API continua a exigir o cabeçalho Authorization.
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var token = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                {
                    context.Token = token;
                }
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var userId = context.Principal?.GetUserId();
                if (userId is null)
                {
                    context.Fail("Token sem utilizador.");
                    return;
                }

                var revocation = context.HttpContext.RequestServices
                    .GetRequiredService<ITokenRevocationService>();
                var version = JwtTokenClaims.GetPasswordVersion(context.Principal);
                if (await revocation.IsTokenRevokedAsync(
                        userId.Value, version, context.HttpContext.RequestAborted))
                {
                    context.Fail("Token revogado.");
                }
            }
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton<JoinRoomRateLimitFilter>();
builder.Services.AddSignalR(options =>
{
    options.AddFilter<JoinRoomRateLimitFilter>();
    // Valida a revogação do JWT no handshake e em cada invocação do hub (issue #80).
    options.AddFilter<RevokedTokenHubFilter>();
});

// --- Rate limiting dos endpoints de login, registo e Google (issue #28) ---
builder.Services.AddAuthRateLimiting(builder.Configuration);

// --- Envio de e-mail (issue #80) ---
// Produção exige Resend com credenciais/remetente válidos; consola só em Development com
// ativação explícita (Email:Provider=Console). Nunca há fallback para consola em produção.
builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.SectionName));
var emailOptions = builder.Configuration.GetSection(EmailOptions.SectionName).Get<EmailOptions>() ?? new EmailOptions();
var resendTimeout = emailOptions.Resend.TimeoutSeconds > 0 ? emailOptions.Resend.TimeoutSeconds : 10;
builder.Services.AddHttpClient(ResendEmailSender.HttpClientName,
    client => client.Timeout = TimeSpan.FromSeconds(resendTimeout));

// --- CORS: só o frontend configurado (Cors:AllowedOrigins) ---
// Em produção vem da variável de ambiente Cors__AllowedOrigins__0 (e __1, __2... se houver mais).
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
if (corsOrigins.Length == 0 && !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
{
    throw new InvalidOperationException(
        "Cors:AllowedOrigins em falta. Em produção definir a variável de ambiente Cors__AllowedOrigins__0 com o URL do frontend (ex.: https://hermes.exemplo.pt).");
}

if (builder.Environment.IsEnvironment("Testing"))
{
    // A HermesApiFactory substitui IEmailSender por um remetente simulado que guarda os códigos.
}
else if (builder.Environment.IsDevelopment())
{
    var provider = (emailOptions.Provider ?? string.Empty).Trim();
    if (provider.Equals("Console", StringComparison.OrdinalIgnoreCase))
    {
        builder.Services.AddSingleton<IEmailSender, ConsoleEmailSender>();
    }
    else if (provider.Equals("Resend", StringComparison.OrdinalIgnoreCase))
    {
        EmailConfiguration.EnsureValidResend(emailOptions);
        builder.Services.AddSingleton<IEmailSender, ResendEmailSender>();
    }
    else
    {
        throw new InvalidOperationException(
            "Email:Provider em falta ou inválido. Em Development definir `dotnet user-secrets set \"Email:Provider\" \"Console\"` (demo local) ou \"Resend\" com Email:Resend:ApiKey e Email:From.");
    }
}
else
{
    if (!string.Equals((emailOptions.Provider ?? string.Empty).Trim(), "Resend", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            "Em produção Email:Provider tem de ser \"Resend\" (definir Email__Provider=Resend). O remetente de consola não é permitido em produção.");
    }

    EmailConfiguration.EnsureValidResend(emailOptions);
    builder.Services.AddSingleton<IEmailSender, ResendEmailSender>();
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy => policy
        .WithOrigins(corsOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .WithExposedHeaders(HeaderNames.RetryAfter)
        .AllowCredentials());
});

var app = builder.Build();

if (app.Configuration["ReverseProxy:CaddyAddress"] is { } caddyAddress)
{
    if (!IPAddress.TryParse(caddyAddress, out var caddyIp) ||
        caddyIp.Equals(IPAddress.Any) || caddyIp.Equals(IPAddress.IPv6Any))
    {
        throw new InvalidOperationException("ReverseProxy:CaddyAddress tem de ser o endereço IP do Caddy.");
    }

    var forwardedHeaders = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        ForwardLimit = 1
    };
    forwardedHeaders.KnownIPNetworks.Clear();
    forwardedHeaders.KnownProxies.Clear();
    forwardedHeaders.KnownProxies.Add(caddyIp);
    app.UseForwardedHeaders(forwardedHeaders);
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "Hermes API v1"));
}
else
{
    // Diz ao browser para só usar HTTPS neste domínio nos próximos pedidos (30 dias por defeito).
    app.UseHsts();
    // Em desenvolvimento o frontend usa http://localhost; o redirecionamento partiria o CORS.
    app.UseHttpsRedirection();
}

app.UseCors("Frontend");

app.UseAuthentication();
app.UseAuthorization();

// Depois da autorização: as políticas das salas, dúvidas e votos separam os pedidos pelo utilizador do JWT.
// Um pedido sem token leva 401 antes de chegar aqui e não gasta o limite de ninguém.
app.UseRateLimiter();

app.MapControllers();
app.MapHub<RoomHub>("/hubs/rooms", options => options.CloseOnAuthenticationExpiration = true);

app.Run();

public partial class Program { }
