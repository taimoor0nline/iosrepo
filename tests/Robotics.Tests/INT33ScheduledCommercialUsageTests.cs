#nullable enable
using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Robotics.Api.Integrations;
using Robotics.Application.Identity;
using Robotics.Application.Integrations;
using Robotics.Domain.Records;
using Xunit;

namespace Robotics.Tests;

public sealed class INT33ScheduledCommercialUsageTests
{
    [Theory]
    [InlineData(0,1)]
    [InlineData(7,1)]
    [InlineData(6,0)]
    [InlineData(6,4)]
    [InlineData(1,2)]
    public void Scheduler_capacity_is_validated_even_on_a_standalone_host(int batch,int parallel)
    {
        Assert.Throws<InvalidOperationException>(()=>new CommercialSettings
        {
            ScheduledUsageWorkspacesPerCycle=batch,ScheduledUsageParallelism=parallel
        }.Validate(false));
    }

    [Theory]
    [InlineData(1,1)]
    [InlineData(6,3)]
    public void Conservative_defaults_and_explicit_capacity_are_supported(int batch,int parallel)
    {
        var defaults=new CommercialSettings();
        Assert.Equal(1,defaults.ScheduledUsageWorkspacesPerCycle);
        Assert.Equal(1,defaults.ScheduledUsageParallelism);
        Assert.Null(new CommercialSettings
        {
            ScheduledUsageWorkspacesPerCycle=batch,ScheduledUsageParallelism=parallel
        }.Validate(false));
    }

    [Theory]
    [InlineData(5,3,2)]
    [InlineData(2,6,3)]
    public async Task Worker_rotates_distinct_mapped_scopes_with_bounded_parallelism_and_no_overlapping_cycles(
        int mappingCount,int batchSize,int parallelism)
    {
        var mappings=Enumerable.Range(0,mappingCount).Select(_=>new CommercialMapping
        {
            OrganizationId=Guid.NewGuid(),WorkspaceId=Guid.NewGuid(),TenantId=Guid.NewGuid()
        }).ToArray();
        var all=mappings.OrderBy(m=>m.OrganizationId).ThenBy(m=>m.WorkspaceId)
            .Select(m=>new RecordScope(m.OrganizationId,m.WorkspaceId)).ToArray();
        var options=new CommercialSettings
        {
            ScheduledUsageDeliveryEnabled=true,Mappings=mappings,
            ScheduledUsageWorkspacesPerCycle=batchSize,ScheduledUsageParallelism=parallelism
        };
        var probe=new Probe(Math.Min(mappingCount,parallelism),all[1]);
        var clock=new CycleClock();
        await using var services=new ServiceCollection().AddSingleton(probe)
            .AddScoped<ICommercialUsageDelivery,Delivery>().BuildServiceProvider();
        using var worker=new ScheduledCommercialUsageWorker(services.GetRequiredService<IServiceScopeFactory>(),
            options,new CycleCoordinator(),clock,NullLogger<ScheduledCommercialUsageWorker>.Instance);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await worker.StartAsync(timeout.Token);
        try
        {
            await probe.InitialParallelismReached.Task.WaitAsync(timeout.Token);
            Assert.Equal(Math.Min(mappingCount,parallelism),probe.Scopes.Count);
            Assert.False(clock.Timers.Reader.TryPeek(out _)); // no new cycle while calls are in flight
            probe.Release.TrySetResult();
            var count=Math.Min(mappingCount,batchSize);
            var first=await clock.Timers.Reader.ReadAsync(timeout.Token);
            Assert.Equal(TimeSpan.FromSeconds(30),first.Duration);
            Assert.Equal(count,probe.Scopes.Count);
            Assert.True(all.Take(count).ToHashSet().SetEquals(probe.Scopes.Take(count)));
            Assert.Equal(0,probe.Active);
            first.Fire();

            var second=await clock.Timers.Reader.ReadAsync(timeout.Token);
            Assert.Equal(TimeSpan.FromSeconds(30),second.Duration);
            Assert.Equal(count*2,probe.Scopes.Count);
            var expected=Enumerable.Range(count,count).Select(i=>all[i%all.Length]).ToHashSet();
            Assert.True(expected.SetEquals(probe.Scopes.Skip(count)));
            Assert.Equal(count*2,probe.Instances.Distinct().Count()); // per-workspace DI scopes
            Assert.Equal(0,probe.Active);
            Assert.Equal(Math.Min(mappingCount,parallelism),probe.Peak);
        }
        finally
        {
            probe.Release.TrySetResult();
            await worker.StopAsync(timeout.Token);
        }
        Assert.Equal(Math.Min(mappingCount,batchSize)*2,probe.Scopes.Count);
    }

    [Fact]
    public async Task Worker_does_not_start_when_scheduling_is_disabled()
    {
        await using var services=new ServiceCollection().BuildServiceProvider();
        var clock=new CycleClock();
        using var worker=new ScheduledCommercialUsageWorker(services.GetRequiredService<IServiceScopeFactory>(),
            new CommercialSettings{Mappings=[new()]},new CycleCoordinator(),clock,NullLogger<ScheduledCommercialUsageWorker>.Instance);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await worker.StartAsync(timeout.Token);
        await worker.ExecuteTask!.WaitAsync(timeout.Token);
        Assert.False(clock.Timers.Reader.TryPeek(out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Worker_does_not_call_delivery_when_cluster_claim_is_missing_or_stale(bool acquired)
    {
        var probe = new Probe(1, new RecordScope(Guid.NewGuid(), Guid.NewGuid()));
        var clock = new CycleClock();
        var coordinator = new RefusingCoordinator(acquired);
        await using var services = new ServiceCollection().AddSingleton(probe)
            .AddScoped<ICommercialUsageDelivery, Delivery>().BuildServiceProvider();
        using var worker = new ScheduledCommercialUsageWorker(services.GetRequiredService<IServiceScopeFactory>(),
            new CommercialSettings { ScheduledUsageDeliveryEnabled = true, Mappings = [new()] },
            coordinator, clock, NullLogger<ScheduledCommercialUsageWorker>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await worker.StartAsync(timeout.Token);
        try
        {
            await clock.Timers.Reader.ReadAsync(timeout.Token);
            Assert.Empty(probe.Scopes);
            Assert.Equal(acquired ? ScheduledUsageOutcome.WorkspaceError : (ScheduledUsageOutcome?)null, coordinator.Outcome);
        }
        finally { await worker.StopAsync(timeout.Token); }
    }

    private sealed class RefusingCoordinator(bool acquired) : IScheduledUsageCoordinator
    {
        public ScheduledUsageOutcome? Outcome { get; private set; }
        public Task<ScheduledUsageCycle?> TryAcquireAsync(int mappingCount, int batchSize, CancellationToken ct) =>
            Task.FromResult<ScheduledUsageCycle?>(acquired ? new(Guid.NewGuid(), 0) : null);
        public Task<bool> IsCurrentAsync(Guid token, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> FinishAsync(Guid token, ScheduledUsageOutcome outcome, CancellationToken ct)
        {
            Outcome = outcome;
            return Task.FromResult(false);
        }
    }

    private sealed class CycleCoordinator : IScheduledUsageCoordinator
    {
        private int offset;
        private Guid active;
        public Task<ScheduledUsageCycle?> TryAcquireAsync(int mappingCount, int batchSize, CancellationToken ct)
        {
            Assert.Equal(Guid.Empty, active);
            var cycle = new ScheduledUsageCycle(active = Guid.NewGuid(), offset);
            offset = (offset + batchSize) % mappingCount;
            return Task.FromResult<ScheduledUsageCycle?>(cycle);
        }
        public Task<bool> IsCurrentAsync(Guid token, CancellationToken ct) => Task.FromResult(active == token);
        public Task<bool> FinishAsync(Guid token, ScheduledUsageOutcome outcome, CancellationToken ct)
        {
            Assert.Equal(active, token);
            active = Guid.Empty;
            return Task.FromResult(true);
        }
    }

    private sealed class Probe(int parallelism,RecordScope failure)
    {
        public readonly ConcurrentQueue<RecordScope> Scopes=new();
        public readonly ConcurrentQueue<Guid> Instances=new();
        public readonly TaskCompletionSource InitialParallelismReached=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int active,peak;
        public int Active=>Volatile.Read(ref active);
        public int Peak=>Volatile.Read(ref peak);

        public async Task Deliver(RecordScope scope,Guid instance,CancellationToken ct)
        {
            Scopes.Enqueue(scope);
            Instances.Enqueue(instance);
            var running=Interlocked.Increment(ref active);
            int previous;
            do {previous=Volatile.Read(ref peak);}
            while(running>previous&&Interlocked.CompareExchange(ref peak,running,previous)!=previous);
            if(running==parallelism)InitialParallelismReached.TrySetResult();
            try
            {
                await Release.Task.WaitAsync(ct);
                if(scope==failure)throw new InvalidOperationException("Fixture tenant failure.");
            }
            finally {Interlocked.Decrement(ref active);}
        }
    }

    private sealed class Delivery(Probe probe):ICommercialUsageDelivery
    {
        private readonly Guid id=Guid.NewGuid();
        public Task SubmitScheduledAsync(RecordScope scope,CancellationToken ct)=>probe.Deliver(scope,id,ct);
        public Task<UsageReconciliation> ReconcileAsync(RecordScope scope,DateOnly from,DateOnly to,CancellationToken ct)
            =>throw new NotSupportedException();
        public Task<UsageDeliveryStatus> ReadAsync(RecordScope scope,CancellationToken ct)=>throw new NotSupportedException();
        public Task<UsageDeliveryStatus> SubmitAsync(SessionPrincipal actor,CancellationToken ct)=>throw new NotSupportedException();
    }

    private sealed class CycleClock:TimeProvider
    {
        public readonly Channel<CycleTimer> Timers=Channel.CreateUnbounded<CycleTimer>();
        public override ITimer CreateTimer(TimerCallback callback,object? state,TimeSpan dueTime,TimeSpan period)
        {
            var timer=new CycleTimer(callback,state,dueTime);
            Timers.Writer.TryWrite(timer);
            return timer;
        }
    }

    private sealed class CycleTimer(TimerCallback callback,object? state,TimeSpan duration):ITimer
    {
        private int disposed;
        public TimeSpan Duration=>duration;
        public void Fire(){if(Volatile.Read(ref disposed)==0)callback(state);}
        public bool Change(TimeSpan dueTime,TimeSpan period)=>throw new NotSupportedException();
        public void Dispose()=>Interlocked.Exchange(ref disposed,1);
        public ValueTask DisposeAsync(){Dispose();return ValueTask.CompletedTask;}
    }
}
