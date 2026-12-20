using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Hermes.Api.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Hermes.Api.Auth;

public interface IJwtTokenService
{
    string CreateToken(User user);
}

public class JwtTokenService : IJwtTokenService
{
    private readonly JwtOptions _options;
    private readonly TimeProvider _time;

    public JwtTokenService(IOptions<JwtOptions> options, TimeProvider time)
    {
        _options = options.Value;
        _time = time;
    }

    public string CreateToken(User user)
    {
        var now = _time.GetUtcNow();
        // iat em segundos Unix: a revogação compara o iat com User.TokensValidAfterUtc ao
        // segundo (truncado). Se o login acontecer no mesmo segundo do reset, o iat é adiantado
        // um segundo (cutoff + 1) para o token novo ser aceite de imediato; os tokens antigos
        // continuam com iat <= cutoff e são recusados.
        var issuedAtSeconds = now.ToUnixTimeSeconds();
        if (user.TokensValidAfterUtc is { } validAfter)
        {
            var cutoffSeconds = new DateTimeOffset(
                    DateTime.SpecifyKind(validAfter, DateTimeKind.Utc).AddTicks(
                        -(validAfter.Ticks % TimeSpan.TicksPerSecond)))
                .ToUnixTimeSeconds();
            if (issuedAtSeconds <= cutoffSeconds)
            {
                issuedAtSeconds = cutoffSeconds + 1;
            }
        }
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString(CultureInfo.InvariantCulture)),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim(JwtRegisteredClaimNames.Name, user.Name),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim(JwtRegisteredClaimNames.Iat, issuedAtSeconds.ToString(CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64)
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            expires: DateTimeOffset.FromUnixTimeSeconds(issuedAtSeconds).UtcDateTime
                .AddMinutes(_options.ExpiresMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
