using Robotics.Application.Identity;
using Robotics.Domain.Records;

namespace Robotics.Application.Integrations;

public sealed class FederatedIdentitySettings
{
    public bool Enabled {get;init;}
    public bool AllowLoopbackFixture {get;init;}
    public string? IntrospectionUrl {get;init;}
    public string? Issuer {get;init;}
    public string? Audience {get;init;}
    public string? LoginClientId {get;init;}
    public string? RequiredScope {get;init;}
    public string? IntrospectionClientId {get;init;}
    public string? SecretFile {get;init;}
    public FederatedAccountMapping[] Mappings {get;init;}=[];
    public Uri? Validate(bool development)
    {
        if(!Enabled)return null;
        bool Trusted(string? url,out Uri? uri)
        {
            return Uri.TryCreate(url,UriKind.Absolute,out uri) && (uri.Scheme==Uri.UriSchemeHttps||
                development&&AllowLoopbackFixture&&uri.IsLoopback&&uri.Scheme==Uri.UriSchemeHttp)
                && uri.UserInfo.Length==0&&uri.Query.Length==0&&uri.Fragment.Length==0;
        }
        if(!Trusted(IntrospectionUrl,out var endpoint)||!Trusted(Issuer,out _)||
            !Bounded(Audience)||!Bounded(LoginClientId)||!Bounded(IntrospectionClientId)||
            !Bounded(RequiredScope)||RequiredScope!.Any(char.IsWhiteSpace)||
            string.IsNullOrWhiteSpace(SecretFile)||!Path.IsPathFullyQualified(SecretFile)||
            Mappings.Length is <1 or >1000||Mappings.Any(x=>!Bounded(x.Subject)||x.OrganizationId==Guid.Empty||
                x.WorkspaceId==Guid.Empty||x.AccountId==Guid.Empty)||
            Mappings.Select(x=>x.Subject).Distinct(StringComparer.Ordinal).Count()!=Mappings.Length||
            Mappings.Select(x=>(x.OrganizationId,x.WorkspaceId,x.AccountId)).Distinct().Count()!=Mappings.Length)
            throw new InvalidOperationException("Configure a trusted federated identity provider and explicit account mappings.");
        return endpoint;
    }
    private static bool Bounded(string? s)=>s is {Length:>0 and <=256}&&!s.Any(char.IsControl);
    public FederatedAccountMapping? Find(string subject)=>Enabled?Mappings.SingleOrDefault(x=>x.Subject==subject):null;
}
public sealed class FederatedAccountMapping
{
    public string Subject {get;init;}="";
    public Guid OrganizationId {get;init;}
    public Guid WorkspaceId {get;init;}
    public Guid AccountId {get;init;}
    public RecordScope Scope=>new(OrganizationId,WorkspaceId);
}
public sealed record FederatedExchangeRequest(string? AccessToken)
{
    public override string ToString()=>nameof(FederatedExchangeRequest);
}
public interface IFederatedIdentity
{
    Task<IssuedSession?> ExchangeAsync(string? accessToken,CancellationToken ct);
}
