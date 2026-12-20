using Robotics.Application.Identity;
using Robotics.Application.Email;

namespace Robotics.Api.Identity;

public static class PasswordEndpoints
{
    public sealed record RecoveryRequest(string? Username);
    public static void MapPasswordEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/password/change", async (ChangePasswordRequest request, HttpContext context,
            IPasswordRecovery passwords, CancellationToken ct) =>
        {
            await passwords.ChangeAsync(SessionAuthenticationHandler.VerifiedSession(context), request, ct);
            return Results.NoContent();
        }).RequireAuthorization().RequireRateLimiting("login");

        group.MapPost("/users/{id:guid}/recovery", async (Guid id, HttpContext context,
            IPasswordRecovery passwords, CancellationToken ct) =>
        {
            var principal = SessionAuthenticationHandler.VerifiedSession(context);
            return Results.Ok(await passwords.IssueAsync(principal, id, ct));
        }).RequireAuthorization(Permissions.IdentityManage);

        group.MapPost("/password/recovery-request", async (RecoveryRequest request, ISelfServiceRecovery recovery, CancellationToken ct) =>
        {
            await recovery.RequestAsync(request.Username, ct);
            return Results.Accepted(value:new { accepted=true });
        }).AllowAnonymous().RequireRateLimiting("public-recovery");

        group.MapPost("/password/reset", async (ResetPasswordRequest request,
            IPasswordRecovery passwords, CancellationToken ct) =>
        {
            await passwords.ResetAsync(request, ct);
            return Results.NoContent();
        }).AllowAnonymous().RequireRateLimiting("login");
    }
}
