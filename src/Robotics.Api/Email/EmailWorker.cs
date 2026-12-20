using Robotics.Infrastructure.Email;

namespace Robotics.Api.Email;

public sealed class EmailWorker(EmailDispatcher dispatcher, ILogger<EmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await dispatcher.DispatchOneAsync(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception)
            {
                // Never include SMTP responses, recipient addresses, secrets, or message content in logs.
                logger.LogError("Email dispatch failed; queued messages will be retried.");
            }
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }
}
