using Robotics.Infrastructure.Edge;

namespace Robotics.Api.Edge;

public sealed class RetentionWorker(ScheduledRetentionRunner runner,ILogger<RetentionWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // A deliberately bounded workload: one policy per minute per instance.
        while(!stoppingToken.IsCancellationRequested)
        {
            try { await runner.RunOneAsync(stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception){logger.LogError("Scheduled retention failed; transaction rolled back. Check database health.");}
            await Task.Delay(TimeSpan.FromMinutes(1),stoppingToken);
        }
    }
}
