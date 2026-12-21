using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using Robotics.Application.Email;

namespace Robotics.Infrastructure.Email;

// Operational configuration is supplied by the deployment secret store, never through a user-facing URL or API.
public sealed class SmtpSettings
{
    public bool Enabled { get; init; }
    public bool SelfServiceRecoveryEnabled { get; init; }
    public string Host { get; init; } = "";
    public int Port { get; init; } = 587;
    public string Sender { get; init; } = "";
    public string? Username { get; init; }
    public string? Password { get; init; }
    public string EncryptionKey { get; init; } = "";

    public void Validate()
    {
        if (!Enabled) return;
        if (string.IsNullOrWhiteSpace(Host) || Port is < 1 or > 65535 ||
            !MailAddress.TryCreate(Sender, out var address) || address.Address != Sender ||
            (Username is null) != (Password is null) || Convert.FromBase64String(EncryptionKey).Length != 32)
            throw new InvalidOperationException("Invalid email deployment configuration.");
    }
}
public sealed class SmtpTransport(SmtpSettings settings) : IEmailTransport
{
    public async Task SendAsync(string recipient, EmailContent message, CancellationToken ct)
    {
        if (!settings.Enabled) throw new EmailUnavailableException();
        using var mail = new MailMessage(settings.Sender, recipient, message.Subject, message.Body);
        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            EnableSsl = true, UseDefaultCredentials = false,
            Credentials = settings.Username is null ? null : new NetworkCredential(settings.Username, settings.Password)
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await client.SendMailAsync(mail, timeout.Token);
    }
}

public sealed class EmailPayloadProtection(SmtpSettings settings)
{
    public byte[] Encrypt(Guid id, EmailContent content)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(content);
        try
        {
            var result = new byte[28 + plain.Length];
            RandomNumberGenerator.Fill(result.AsSpan(0, 12));
            using var aes = new AesGcm(Convert.FromBase64String(settings.EncryptionKey), 16);
            aes.Encrypt(result.AsSpan(0, 12), plain, result.AsSpan(28), result.AsSpan(12, 16), id.ToByteArray());
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public EmailContent Decrypt(Guid id, byte[] payload)
    {
        if (payload.Length <= 28) throw new InvalidDataException("Incomplete email envelope.");
        var plain = new byte[payload.Length - 28];
        try
        {
            using var aes = new AesGcm(Convert.FromBase64String(settings.EncryptionKey), 16);
            aes.Decrypt(payload.AsSpan(0, 12), payload.AsSpan(28), payload.AsSpan(12, 16), plain, id.ToByteArray());
            var message = JsonSerializer.Deserialize<EmailContent>(plain);
            if (message is null || string.IsNullOrWhiteSpace(message.Subject) ||
                message.Subject.Any(char.IsControl) || string.IsNullOrWhiteSpace(message.Body))
                throw new InvalidDataException("Invalid email content.");
            return message;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
}
