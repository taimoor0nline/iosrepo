#nullable enable
using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Robotics.Application.Email;
using Robotics.Application.Identity;
using Robotics.Application.Lists;
using Robotics.Infrastructure.Email;
using Robotics.Infrastructure.Identity;
using Robotics.Infrastructure.Persistence;
using Xunit;

namespace Robotics.Tests;

public sealed class EmailTests
{
    private static SmtpSettings Settings => new()
    {
        Enabled=true,Host="127.0.0.1",Sender="sender@example.invalid",
        EncryptionKey=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
    };
    private sealed class Capture : IEmailTransport
    {
        public List<EmailContent> Messages { get; } = [];
        public bool Fail { get; set; }
        public Task SendAsync(string recipient, EmailContent message, CancellationToken ct)
        {
            if (Fail) throw new SmtpException("Fixture failure");
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }
    private static async Task<AccountFixture> CreateUser(IdentityHarness h)
    {
        var response=await h.Client.PostAsJsonAsync("/api/v1/identity/users",new CreateUser("mail.user","Mail User",
            IdentityHarness.AdminPassword,h.AdminRoleId));
        var user=(await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedIdentity>())!;
        return new AccountFixture(user.Id,user.Version);
    }
    private sealed record AccountFixture(Guid Id,Guid Version);
    private static async Task Verify(IdentityHarness h,Guid id,Guid version,string? address)
    {
        var response=await h.Client.PutAsJsonAsync("/api/v1/email/recipients/"+id,new SetRecipient(address,true,version));
        response.EnsureSuccessStatusCode();
    }
    private static async Task<SessionPrincipal> Admin(IdentityHarness h) =>
        (await new PostgresLocalIdentity(h.Source,TimeProvider.System).AuthenticateAsync(h.Client.DefaultRequestHeaders.Authorization!.Parameter))!;

    [Fact]
    public async Task DisabledServiceAndVerifiedRecipientEndpointsAreProtectedAndVersioned()
    {
        await using var h=await IdentityHarness.CreateAsync();
        Assert.Equal(HttpStatusCode.Unauthorized,(await h.Anonymous.GetAsync("/api/v1/email/settings")).StatusCode);
        var options=await h.Client.GetFromJsonAsync<EmailSettings>("/api/v1/email/settings");
        Assert.False(options!.Enabled);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await h.Client.PostAsync("/api/v1/email/test",null)).StatusCode);
        var user=await CreateUser(h);
        Assert.Equal(HttpStatusCode.BadRequest,(await h.Client.PutAsJsonAsync("/api/v1/email/recipients/"+user.Id,
            new SetRecipient("mail@example.invalid",false,user.Version))).StatusCode);
        await Verify(h,user.Id,user.Version,"mail@example.invalid");
        Assert.Equal(HttpStatusCode.Conflict,(await h.Client.PutAsJsonAsync("/api/v1/email/recipients/"+user.Id,
            new SetRecipient("other@example.invalid",true,user.Version))).StatusCode);
        var item=await h.Client.GetFromJsonAsync<VerifiedRecipient>("/api/v1/email/recipients/"+user.Id);
        Assert.Equal("mail@example.invalid",item!.Address);
        Assert.NotEqual(user.Version,item.Version);
        var role=(await (await h.Client.PostAsJsonAsync("/api/v1/identity/roles",new CreateRole("Reader",[Permissions.RegistryRead])))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedIdentity>())!;
        await (await h.Client.PostAsJsonAsync("/api/v1/identity/users",new CreateUser("reader","Reader",
            IdentityHarness.AdminPassword,role.Id))).EnsureSuccessStatusCode().Content.ReadAsStringAsync();
        var login=(await (await h.Anonymous.PostAsJsonAsync("/api/v1/identity/login",new {username="reader",password=IdentityHarness.AdminPassword}))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<IssuedSession>())!;
        using var request=new HttpRequestMessage(HttpMethod.Get,"/api/v1/email/deliveries");
        request.Headers.Authorization=new("Bearer",login.Token);
        Assert.Equal(HttpStatusCode.Forbidden,(await h.Anonymous.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task RecoveryIsQueuedAtomicallyEncryptedRedactedAndSingleUse()
    {
        await using var h=await IdentityHarness.CreateAsync();
        var user=await CreateUser(h);
        var config=Settings;
        var protection=new EmailPayloadProtection(config);
        var writer=new EmailOutboxWriter(config,protection);
        var service=new PostgresPasswordRecovery(h.Source,TimeProvider.System,writer);
        var admin=await Admin(h);
        await Assert.ThrowsAsync<ArgumentException>(()=>service.QueueRecoveryAsync(admin,user.Id,default));
        await Verify(h,user.Id,user.Version,"mail@example.invalid");
        var queued=await service.QueueRecoveryAsync(admin,user.Id,default);
        await using var cmd=h.Source.CreateCommand("SELECT payload FROM email_outbox WHERE id=@id");
        cmd.Parameters.AddWithValue("id",queued.Id);
        var encrypted=(byte[])(await cmd.ExecuteScalarAsync())!;
        Assert.DoesNotContain("single-use",System.Text.Encoding.UTF8.GetString(encrypted));
        var capture=new Capture();
        var worker=new EmailDispatcher(h.Source,protection,capture,TimeProvider.System);
        Assert.True(await worker.DispatchOneAsync(default));
        Assert.False(await worker.DispatchOneAsync(default));
        var message=Assert.Single(capture.Messages);
        var token=message.Body.Split("token on the AxonForge password reset screen: ")[1].Split('\n')[0];
        var history=await h.Client.GetStringAsync("/api/v1/email/deliveries?search=mail&sortBy=createdAt");
        Assert.Contains("sent",history);
        Assert.DoesNotContain(token,history);
        Assert.DoesNotContain("payload",history);
        Assert.Equal(DBNull.Value,await cmd.ExecuteScalarAsync());
        var reset=new ResetPasswordRequest(token,"Replacement fixture password 123");
        await service.ResetAsync(reset);
        await Assert.ThrowsAsync<ArgumentException>(()=>service.ResetAsync(reset));
    }

    [Fact]
    public async Task Corrupt_delivery_fails_without_stalling_the_next_recipient()
    {
        await using var h=await IdentityHarness.CreateAsync();
        var user=await CreateUser(h);
        await Verify(h,user.Id,user.Version,"user@example.invalid");
        var own=await h.Client.GetFromJsonAsync<VerifiedRecipient>("/api/v1/email/recipients/"+h.AdminId);
        await Verify(h,h.AdminId,own!.Version,"admin@example.invalid");
        var settings=Settings;
        var protection=new EmailPayloadProtection(settings);
        var writer=new EmailOutboxWriter(settings,protection);
        var admin=await Admin(h);
        var recovery=new PostgresPasswordRecovery(h.Source,TimeProvider.System,writer);
        var broken=await recovery.QueueRecoveryAsync(admin,user.Id,default);
        await using var db=new RegistryDbContext(new DbContextOptionsBuilder<RegistryDbContext>().UseNpgsql(h.ConnectionString).Options);
        var emails=new PostgresEmailAdministration(h.Source,db,writer,TimeProvider.System);
        var healthy=await emails.QueueTestAsync(admin,default);
        await using var damage=h.Source.CreateCommand("""
            UPDATE email_outbox SET payload=substring(payload FROM 1 FOR 3),next_attempt_at=now()-interval '1 minute' WHERE id=@id
            """);
        damage.Parameters.AddWithValue("id",broken.Id);
        Assert.Equal(1,await damage.ExecuteNonQueryAsync());
        var capture=new Capture();
        var dispatcher=new EmailDispatcher(h.Source,protection,capture,TimeProvider.System);
        Assert.True(await dispatcher.DispatchOneAsync(default));
        Assert.Empty(capture.Messages);
        var failed=await h.Client.GetFromJsonAsync<EmailDelivery>("/api/v1/email/deliveries/"+broken.Id);
        Assert.Equal("failed",failed!.Status);
        Assert.True(await dispatcher.DispatchOneAsync(default));
        Assert.Single(capture.Messages);
        var sent=await h.Client.GetFromJsonAsync<EmailDelivery>("/api/v1/email/deliveries/"+healthy.Id);
        Assert.Equal("sent",sent!.Status);
        await using var retained=h.Source.CreateCommand("SELECT count(*) FROM email_outbox WHERE payload IS NOT NULL");
        Assert.Equal(0L,(long)(await retained.ExecuteScalarAsync())!);
        Assert.False(await dispatcher.DispatchOneAsync(default));
    }

    [Fact]
    public async Task SupersededRecoveryExpiresWithoutSendingAndRetryIsBounded()
    {
        await using var h=await IdentityHarness.CreateAsync();
        var user=await CreateUser(h);
        await Verify(h,user.Id,user.Version,"mail@example.invalid");
        var config=Settings;var protection=new EmailPayloadProtection(config);
        var writer=new EmailOutboxWriter(config,protection);
        var recovery=new PostgresPasswordRecovery(h.Source,TimeProvider.System,writer);
        var admin=await Admin(h);
        var queued=await recovery.QueueRecoveryAsync(admin,user.Id,default);
        await recovery.IssueAsync(admin,user.Id);
        var capture=new Capture();
        var dispatcher=new EmailDispatcher(h.Source,protection,capture,TimeProvider.System);
        Assert.True(await dispatcher.DispatchOneAsync(default));
        Assert.Empty(capture.Messages);
        var expired=await h.Client.GetFromJsonAsync<EmailDelivery>("/api/v1/email/deliveries/"+queued.Id);
        Assert.Equal("expired",expired!.Status);
        var own=await h.Client.GetFromJsonAsync<VerifiedRecipient>("/api/v1/email/recipients/"+h.AdminId);
        await Verify(h,h.AdminId,own!.Version,"admin@example.invalid");
        await using var db=new RegistryDbContext(new DbContextOptionsBuilder<RegistryDbContext>().UseNpgsql(h.ConnectionString).Options);
        var emails=new PostgresEmailAdministration(h.Source,db,writer,TimeProvider.System);
        var test=await emails.QueueTestAsync(admin,default);
        await Assert.ThrowsAsync<IdentityConflictException>(()=>emails.QueueTestAsync(admin,default));
        capture.Fail=true;
        for(var i=0;i<5;i++)
        {
            Assert.True(await dispatcher.DispatchOneAsync(default));
            var row=await emails.FindAsync(admin,test.Id,default);
            Assert.Equal(i+1,row!.Attempts);
            Assert.Equal(i==4?"failed":"queued",row.Status);
            await using var due=h.Source.CreateCommand("UPDATE email_outbox SET next_attempt_at=now() WHERE id=@id");
            due.Parameters.AddWithValue("id",test.Id);
            await due.ExecuteNonQueryAsync();
        }
        Assert.False(await dispatcher.DispatchOneAsync(default));
        var page=await emails.ListAsync(admin,new DirectoryFilters(new ListQuery(search:"admin",descending:true),"attempts","failed"),default);
        Assert.Single(page.Items);
        Assert.Equal(2,page.UnfilteredCount);
        Assert.Empty(capture.Messages);
    }

    [Fact]
    public async Task EmailHistoryAndRecipientsExcludeOtherWorkspaces()
    {
        await using var h = await IdentityHarness.CreateAsync();
        foreach (var (org, workspace) in new[] { (h.Scope.OrganizationId, Guid.NewGuid()), (Guid.NewGuid(), h.Scope.WorkspaceId) })
        {
            var user = Guid.NewGuid();
            var role = Guid.NewGuid();
            var delivery = Guid.NewGuid();
            await using var seed = h.Source.CreateCommand("""
                INSERT INTO workspace_scopes(organization_id,workspace_id) VALUES(@org,@work);
                INSERT INTO actors(organization_id,workspace_id,id,kind,display_name) VALUES(@org,@work,@user,0,'Foreign mail actor');
                INSERT INTO identity_roles(organization_id,workspace_id,id,name,permissions,created_by,created_at,updated_by,updated_at,version)
                  VALUES(@org,@work,@role,'Foreign role',ARRAY['identity.manage'],@user,now(),@user,now(),@role);
                INSERT INTO identity_accounts(organization_id,workspace_id,id,username,password_hash,password_salt,role_id,enabled,
                  created_by,created_at,updated_by,updated_at,version,verified_email)
                  SELECT @org,@work,@user,@username,password_hash,password_salt,@role,true,@user,now(),@user,now(),@user,'foreign@example.invalid'
                  FROM identity_accounts WHERE id=@admin;
                INSERT INTO email_outbox(organization_id,workspace_id,id,target_id,recipient,template,expires_at,status,next_attempt_at,
                  created_by,created_at,updated_at,version)
                  VALUES(@org,@work,@delivery,@user,'foreign@example.invalid','test',now(),'sent',now(),@user,now(),now(),@delivery);
                """);
            seed.Parameters.AddWithValue("org",org);
            seed.Parameters.AddWithValue("work",workspace);
            seed.Parameters.AddWithValue("user",user);
            seed.Parameters.AddWithValue("role",role);
            seed.Parameters.AddWithValue("delivery",delivery);
            seed.Parameters.AddWithValue("username",user.ToString("N"));
            seed.Parameters.AddWithValue("admin",h.AdminId);
            await seed.ExecuteNonQueryAsync();
            Assert.Equal(HttpStatusCode.NotFound,(await h.Client.GetAsync("/api/v1/email/recipients/"+user)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await h.Client.GetAsync("/api/v1/email/deliveries/"+delivery)).StatusCode);
        }
        var page = await h.Client.GetFromJsonAsync<PageResult<EmailDelivery>>("/api/v1/email/deliveries?search=foreign");
        Assert.Empty(page!.Items);
        Assert.Equal(0,page.UnfilteredCount);
        var actors = await h.Client.GetFromJsonAsync<PageResult<ActorDirectoryEntry>>("/api/v1/identity/actors?search=foreign");
        Assert.Empty(actors!.Items);
    }

    [Fact]
    public async Task SmtpTransportRefusesServerWithoutStartTls()
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var server=Task.Run(async()=>{
            using var socket=await listener.AcceptTcpClientAsync(timeout.Token);
            await using var stream=socket.GetStream();
            using var reader=new StreamReader(stream);
            await using var writer=new StreamWriter(stream){NewLine="\r\n",AutoFlush=true};
            await writer.WriteLineAsync("220 localhost test");
            var line=await reader.ReadLineAsync(timeout.Token);
            Assert.StartsWith("EHLO",line);
            await writer.WriteLineAsync("250 localhost");
            var next=await reader.ReadLineAsync(timeout.Token);
            Assert.True(next is null || next.StartsWith("QUIT"));
        },timeout.Token);
        var config=new SmtpSettings{Enabled=true,Host="127.0.0.1",Port=((IPEndPoint)listener.LocalEndpoint).Port,Sender="sender@example.invalid"};
        await Assert.ThrowsAsync<SmtpException>(()=>new SmtpTransport(config).SendAsync("test@example.invalid",EmailTemplates.Test(),timeout.Token));
        await server;
    }
}
