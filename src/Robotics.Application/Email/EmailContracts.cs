using Robotics.Application.Identity;
using Robotics.Application.Lists;

namespace Robotics.Application.Email;

public sealed record EmailSettings(bool Enabled, string? Sender);
public sealed record VerifiedRecipient(string? Address, Guid Version);
public sealed record SetRecipient(string? Address, bool Verified, Guid Version);
public sealed record EmailDelivery(Guid Id, string Template, string Recipient, string Status, int Attempts,
    DateTimeOffset CreatedAt, Guid? CreatedBy, DateTimeOffset UpdatedAt, Guid? UpdatedBy, Guid Version);
public sealed record EmailReceipt(Guid Id);
public sealed record EmailContent(string Subject, string Body)
{
    public override string ToString() => nameof(EmailContent);
}
public static class EmailTemplates
{
    public static EmailContent Test() => new("AxonForge email test", "Your AxonForge email service accepted a test request.");
    public static EmailContent Recovery(string token, DateTimeOffset expiry) =>
        new("AxonForge account recovery", $"Enter this single-use token on the AxonForge password reset screen: {token}\nExpires (UTC): {expiry:O}\nIf you did not request recovery, contact your administrator.");
}
public interface IEmailTransport
{
    Task SendAsync(string recipient, EmailContent message, CancellationToken ct);
}
public interface IEmailAdministration
{
    EmailSettings Settings { get; }
    Task<VerifiedRecipient> GetRecipientAsync(SessionPrincipal actor, Guid userId, CancellationToken ct);
    Task SetRecipientAsync(SessionPrincipal actor, Guid userId, SetRecipient request, CancellationToken ct);
    Task<EmailReceipt> QueueTestAsync(SessionPrincipal actor, CancellationToken ct);
    Task<PageResult<EmailDelivery>> ListAsync(SessionPrincipal actor, DirectoryFilters filters, CancellationToken ct);
    Task<EmailDelivery?> FindAsync(SessionPrincipal actor, Guid id, CancellationToken ct);
}
public interface ISelfServiceRecovery
{
    Task RequestAsync(string? username, CancellationToken ct);
}
public interface IEmailRecovery
{
    Task<EmailReceipt> QueueRecoveryAsync(SessionPrincipal actor, Guid userId, CancellationToken ct);
}
public sealed class EmailUnavailableException : Exception;
