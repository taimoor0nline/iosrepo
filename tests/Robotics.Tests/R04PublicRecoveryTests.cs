using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Robotics.Application.Email;
using Robotics.Application.Identity;
using Robotics.Infrastructure.Email;
using Robotics.Infrastructure.Identity;
using Xunit;

namespace Robotics.Tests;

public sealed class R04PublicRecoveryTests
{
    [Fact]
    public async Task Public_recovery_does_not_disclose_account_and_only_issues_once_to_verified_non_admin()
    {
        await using var h=await IdentityHarness.CreateAsync();
        var role=(await (await h.Client.PostAsJsonAsync("/api/v1/identity/roles",new CreateRole("Reader",[Permissions.RegistryRead])))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedIdentity>())!;
        var user=(await (await h.Client.PostAsJsonAsync("/api/v1/identity/users",new CreateUser("recover.user","User",
            IdentityHarness.AdminPassword,role.Id))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedIdentity>())!;
        var config=new SmtpSettings {Enabled=true,SelfServiceRecoveryEnabled=true,Host="127.0.0.1",
            Sender="sender@example.invalid",EncryptionKey=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))};
        var protection=new EmailPayloadProtection(config);
        var recovery=new PostgresSelfServiceRecovery(h.Source,new EmailOutboxWriter(config,protection),TimeProvider.System);
        await recovery.RequestAsync("recover.user",default);
        await recovery.RequestAsync("nobody",default);
        await using var count=h.Source.CreateCommand("SELECT count(*) FROM email_outbox");
        Assert.Equal(0L,await count.ExecuteScalarAsync());
        (await h.Client.PutAsJsonAsync("/api/v1/email/recipients/"+user.Id,new SetRecipient("person@example.invalid",true,user.Version))).EnsureSuccessStatusCode();
        var own=await h.Client.GetFromJsonAsync<VerifiedRecipient>("/api/v1/email/recipients/"+h.AdminId);
        (await h.Client.PutAsJsonAsync("/api/v1/email/recipients/"+h.AdminId,new SetRecipient("admin@example.invalid",true,own!.Version))).EnsureSuccessStatusCode();
        await recovery.RequestAsync("admin",default);
        await Task.WhenAll(recovery.RequestAsync("recover.user",default),recovery.RequestAsync("RECOVER.USER",default));
        Assert.Equal(1L,await count.ExecuteScalarAsync());
        await using var query=h.Source.CreateCommand("SELECT id,recipient,payload,created_by FROM email_outbox");
        string token;
        await using(var row=await query.ExecuteReaderAsync())
        {
            Assert.True(await row.ReadAsync());
            Assert.Equal("person@example.invalid",row.GetString(1));
            Assert.True(row.IsDBNull(3));
            token=protection.Decrypt(row.GetGuid(0),row.GetFieldValue<byte[]>(2)).Body.Split("token on the AxonForge password reset screen: ")[1].Split('\n')[0];
        }
        var publicRequest="/api/v1/identity/password/recovery-request";
        foreach(var username in new[]{"recover.user","nobody","admin"})
        {
            using var response=await h.Anonymous.PostAsJsonAsync(publicRequest,new{username});
            Assert.Equal(HttpStatusCode.Accepted,response.StatusCode);
            Assert.Equal("{\"accepted\":true}",await response.Content.ReadAsStringAsync());
        }
        (await h.Anonymous.PostAsJsonAsync("/api/v1/identity/password/reset",new ResetPasswordRequest(token,"Replacement fixture password 987"))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest,(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/password/reset",new ResetPasswordRequest(token,"Replacement fixture password 987"))).StatusCode);
        // Exhausting anonymous recovery has its own rate limit; it cannot consume the sign-in budget.
        for(var i=0;i<17;i++)
            Assert.Equal(HttpStatusCode.Accepted,(await h.Anonymous.PostAsJsonAsync(publicRequest,new{username="nobody"})).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests,(await h.Anonymous.PostAsJsonAsync(publicRequest,new{username="nobody"})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",
            new{username="recover.user",password="Replacement fixture password 987"})).StatusCode);

    }
}
