using Robotics.Application.Integrations;
using Robotics.Domain.Records;

namespace Robotics.Api.Integrations;

// A cycle visits distinct configured workspaces, allowing slow tenants to
// share the budget fairly. Each invocation claims at most five receipts.
// Waiting between completed cycles caps scheduled traffic per service instance.
public sealed class ScheduledCommercialUsageWorker(
    IServiceScopeFactory scopes,CommercialSettings settings,TimeProvider clock,ILogger<ScheduledCommercialUsageWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(!settings.ScheduledUsageDeliveryEnabled||settings.Mappings.Length==0)return;
        var cursor=0;
        var count=Math.Min(settings.ScheduledUsageWorkspacesPerCycle,settings.Mappings.Length);
        try
        {
            while(!stoppingToken.IsCancellationRequested)
            {
                var batch=new CommercialMapping[count];
                for(var i=0;i<count;i++)
                {
                    batch[i]=settings.Mappings[cursor];
                    cursor=(cursor+1)%settings.Mappings.Length;
                }
                await Parallel.ForEachAsync(batch,new ParallelOptions
                {
                    MaxDegreeOfParallelism=settings.ScheduledUsageParallelism,
                    CancellationToken=stoppingToken
                },async(mapping,ct)=>
                {
                    try
                    {
                        await using var serviceScope=scopes.CreateAsyncScope();
                        await serviceScope.ServiceProvider.GetRequiredService<ICommercialUsageDelivery>()
                            .SubmitScheduledAsync(new RecordScope(mapping.OrganizationId,mapping.WorkspaceId),ct);
                    }
                    catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
                    catch(Exception){logger.LogError("Scheduled usage delivery failed; pending receipts remain retryable.");}
                });
                await Task.Delay(TimeSpan.FromSeconds(30),clock,stoppingToken);
            }
        }
        catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){}
    }
}
