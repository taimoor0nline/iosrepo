using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Api.Integrations;

// Only deployment-configured workspaces are eligible. One workspace per cycle
// bounds network/database work; the existing transactional receipt claims allow
// manual delivery and multiple service instances without duplicate billing.
public sealed class ScheduledCommercialUsageWorker(
    IServiceScopeFactory scopes,CommercialSettings settings,ILogger<ScheduledCommercialUsageWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(!settings.ScheduledUsageDeliveryEnabled||settings.Mappings.Length==0)return;
        var cursor=0;
        while(!stoppingToken.IsCancellationRequested)
        {
            var mapping=settings.Mappings[cursor];
            cursor=(cursor+1)%settings.Mappings.Length;
            try
            {
                await using var serviceScope=scopes.CreateAsyncScope();
                await serviceScope.ServiceProvider.GetRequiredService<ICommercialUsageDelivery>()
                    .SubmitScheduledAsync(new RecordScope(mapping.OrganizationId,mapping.WorkspaceId),stoppingToken);
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception){logger.LogError("Scheduled usage delivery failed; pending receipts remain retryable.");}
            try { await Task.Delay(TimeSpan.FromSeconds(30),stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
        }
    }
}
