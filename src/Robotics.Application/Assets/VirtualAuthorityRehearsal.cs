namespace Robotics.Application.Assets;

// Fixed synthetic protocol exercises only. These are not operating limits,
// control leases or commands for any device; no physical adapter exists here.
public sealed record VirtualRehearsalStep(int Tick,string Event,string Actor,string Expected,string Actual);
public sealed record VirtualRehearsalResult(string Scenario,bool Passed,VirtualRehearsalStep[] Steps);
public sealed record RunVirtualRehearsal(Guid Version,string Scenario,string Code,string Name);
public sealed record VirtualRehearsalEvidence(int SchemaVersion,string ReportKind,string EvidenceSource,
    Guid ProjectId,Guid ProfileRevision,DateTimeOffset GeneratedAt,VirtualRehearsalResult Result);
public sealed record VirtualRehearsalReceipt(Guid Id,Guid Version,VirtualRehearsalResult Result);

public static class VirtualAuthorityRehearsal
{
    private enum Event { Grant, Input, Release, LinkLoss, WithdrawLocalAuthority }
    private sealed record Step(int Tick,Event Event,string Actor,string Expected,int Sequence=0,int IssuedAt=0);
    private sealed class Sandbox
    {
        private string? holder;
        private int expiresAt;
        private int lastSequence;
        private bool faulted;

        public string Apply(Step s)
        {
            if(holder is not null&&s.Tick>=expiresAt)holder=null;
            if(s.Event is Event.LinkLoss or Event.WithdrawLocalAuthority)
            {
                faulted=true;holder=null;return "fault-latched";
            }
            if(faulted)return "rejected-fault";
            switch(s.Event)
            {
                case Event.Grant:
                    if(holder is not null)return "rejected-occupied";
                    holder=s.Actor;expiresAt=s.Tick+10;lastSequence=0;return "granted";
                case Event.Release:
                    if(holder!=s.Actor)return "rejected-not-holder";
                    holder=null;return "released";
                case Event.Input:
                    if(holder is null)return "rejected-no-lease";
                    if(holder!=s.Actor)return "rejected-not-holder";
                    if(s.IssuedAt>s.Tick||s.Tick-s.IssuedAt>2)return "rejected-stale";
                    if(s.Sequence<=lastSequence)return "rejected-duplicate-or-out-of-order";
                    lastSequence=s.Sequence;return "accepted-virtual-input";
                default:throw new InvalidOperationException();
            }
        }
    }
    public static VirtualRehearsalResult Run(string scenario)
    {
        const string A="virtual-operator-a",B="virtual-operator-b",Supervisor="virtual-supervisor";
        var steps=scenario switch
        {
            "handover"=>new[]{
                new Step(0,Event.Grant,A,"granted"),new Step(1,Event.Input,A,"accepted-virtual-input",1,1),
                new Step(2,Event.Grant,B,"rejected-occupied"),new Step(3,Event.Input,B,"rejected-not-holder",1,3),
                new Step(4,Event.Release,B,"rejected-not-holder"),new Step(5,Event.Release,A,"released"),
                new Step(6,Event.Grant,B,"granted"),new Step(7,Event.Input,A,"rejected-not-holder",2,7),
                new Step(8,Event.Input,B,"accepted-virtual-input",1,8)},
            "duplicate-and-stale"=>new[]{
                new Step(0,Event.Grant,A,"granted"),new Step(1,Event.Input,A,"accepted-virtual-input",1,1),
                new Step(2,Event.Input,A,"rejected-duplicate-or-out-of-order",1,2),
                new Step(3,Event.Input,A,"accepted-virtual-input",3,3),
                new Step(4,Event.Input,A,"rejected-duplicate-or-out-of-order",2,4),
                new Step(5,Event.Input,A,"rejected-stale",4,1),new Step(6,Event.Input,A,"rejected-stale",4,7)},
            "lease-expiry"=>new[]{
                new Step(0,Event.Grant,A,"granted"),new Step(9,Event.Input,A,"accepted-virtual-input",1,9),
                new Step(10,Event.Input,A,"rejected-no-lease",2,10),new Step(11,Event.Release,A,"rejected-not-holder"),
                new Step(12,Event.Grant,B,"granted"),new Step(13,Event.Input,B,"accepted-virtual-input",1,13)},
            "link-loss"=>new[]{
                new Step(0,Event.Grant,A,"granted"),new Step(1,Event.Input,A,"accepted-virtual-input",1,1),
                new Step(2,Event.LinkLoss,Supervisor,"fault-latched"),new Step(3,Event.Input,A,"rejected-fault",2,3),
                new Step(4,Event.Grant,B,"rejected-fault")},
            "local-authority-withdrawal"=>new[]{
                new Step(0,Event.Grant,A,"granted"),new Step(1,Event.WithdrawLocalAuthority,Supervisor,"fault-latched"),
                new Step(2,Event.Input,A,"rejected-fault",1,2),new Step(3,Event.Release,A,"rejected-fault"),
                new Step(4,Event.Grant,B,"rejected-fault")},
            _=>throw new ArgumentException("Unknown virtual rehearsal scenario.")
        };
        var sandbox=new Sandbox();
        var results=steps.Select(s=>new VirtualRehearsalStep(s.Tick,s.Event.ToString(),s.Actor,s.Expected,sandbox.Apply(s))).ToArray();
        return new(scenario,results.All(s=>s.Expected==s.Actual),results);
    }
}
