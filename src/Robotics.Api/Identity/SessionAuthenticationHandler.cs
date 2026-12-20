using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;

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
        if (values.Count != 1 || values[0] is not { } header)
            return AuthenticateResult.Fail("Invalid session.");
        SessionPrincipal? session;
        if (header.StartsWith("CorePlatform ",StringComparison.OrdinalIgnoreCase))
        {
            // External credentials never become browser sessions or authorize management/command routes.
            if (!HttpMethods.IsGet(Request.Method)||!Request.Path.StartsWithSegments("/api/v1/assets",out var remainder)||
                !(remainder.Value is "" or "/" || Guid.TryParse(remainder.Value?.Trim('/'),out _)))
                return AuthenticateResult.Fail("Invalid service route.");
            var adapter=Context.RequestServices.GetService<ICorePlatformIdentity>();
            session=adapter is null?null:await adapter.AuthenticateAsync(header[13..],Context.RequestAborted);
        }
        else if(header.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase))
        {
            var service = Context.RequestServices.GetService<ILocalIdentity>();
            if (service is null) return AuthenticateResult.Fail("Identity is unavailable.");
            session = await service.AuthenticateAsync(header[7..], Context.RequestAborted);
        }
        else return AuthenticateResult.Fail("Invalid session.");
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
