using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Robotics.Application.Identity;

namespace Robotics.Api.Identity;

public sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "AxonForgeSession";
    public const string PermissionClaim = "axonforge.permission";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var values))
            return AuthenticateResult.NoResult();
        if (values.Count != 1 || values[0] is not { } header || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.Fail("Invalid session.");
        var service = Context.RequestServices.GetService<ILocalIdentity>();
        if (service is null) return AuthenticateResult.Fail("Identity is unavailable.");
        var session = await service.AuthenticateAsync(header[7..], Context.RequestAborted);
        if (session is null) return AuthenticateResult.Fail("Invalid session.");
        Context.Features.Set(session);
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, session.ActorId.ToString()) };
        claims.AddRange(session.Permissions.Select(p => new Claim(PermissionClaim, p)));
        var identity = new ClaimsIdentity(claims, SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    public static SessionPrincipal VerifiedSession(HttpContext context) =>
        context.Features.Get<SessionPrincipal>() ?? throw new InvalidOperationException("Verified session unavailable.");
}
