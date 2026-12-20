using Robotics.Domain.Records;

namespace Robotics.Application.Identity;

public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword)
{
    public override string ToString() => nameof(ChangePasswordRequest);
}

public sealed record ResetPasswordRequest(string? Token, string? NewPassword)
{
    public override string ToString() => nameof(ResetPasswordRequest);
}

public sealed record IssuedRecovery(string Token, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(IssuedRecovery);
}

public interface IPasswordRecovery
{
    Task ChangeAsync(SessionPrincipal principal, ChangePasswordRequest request, CancellationToken ct = default);
    Task<IssuedRecovery> IssueAsync(SessionPrincipal administrator, Guid userId, CancellationToken ct = default);
    Task ResetAsync(ResetPasswordRequest request, CancellationToken ct = default);
}

// Reserved for an operator running the deployment command, never an HTTP route.
public interface IOfflinePasswordRecovery
{
    Task<IssuedRecovery> IssueOfflineAsync(RecordScope scope, string username, CancellationToken ct = default);
}
