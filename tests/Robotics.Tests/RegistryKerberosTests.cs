using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Robotics.Api;
using Robotics.Infrastructure.Persistence;
using Xunit;

namespace Robotics.Tests;

public sealed class RegistryKerberosTests
{
    const string Connection = "Host=db;Database=axonforge;Username=axonforge_runtime";
    const string Mode = "--AXONFORGE_REGISTRY_AUTH=kerberos";

    [Theory]
    [InlineData("")]
    [InlineData("Host=db;Database=axonforge")]
    [InlineData("Host=/tmp;Username=service;Database=axonforge")]
    [InlineData("Host=db;Username=service")]
    [InlineData(Connection + ";Password=must-not-leak")]
    [InlineData(Connection + ";Passfile=/must-not-leak")]
    [InlineData(Connection + ";Require Auth=GSS,Password")]
    [InlineData(Connection + ";GSS Encryption Mode=Disable")]
    [InlineData(Connection + ";GSS Encryption Mode=Prefer")]
    [InlineData(Connection + ";SSL Mode=VerifyFull")]
    [InlineData(Connection + ";Unknown=must-not-leak")]
    public void Strict_mode_rejects_conflicting_or_incomplete_settings_without_leaking_credentials(string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            RoboticsWebApp.Build([Mode, "--ConnectionStrings:Registry=" + value]));
        Assert.DoesNotContain("must-not-leak", error.ToString());
    }

    [Fact]
    public void Unknown_mode_cannot_silently_fall_back_to_password_authentication()
    {
        Assert.Throws<InvalidOperationException>(() => RoboticsWebApp.Build([
            "--AXONFORGE_REGISTRY_AUTH=kerbroes", "--ConnectionStrings:Registry=" + Connection]));
    }

    [Fact]
    public async Task Ef_and_direct_sql_require_the_same_encrypted_service_and_role()
    {
        await using var app = RoboticsWebApp.Build([Mode, "--ConnectionStrings:Registry=" + Connection +
            ";Kerberos Service Name=registry;Application Name=fixture"]);
        await using var scope = app.Services.CreateAsyncScope();
        var source = scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
        var db = scope.ServiceProvider.GetRequiredService<RegistryDbContext>();
        foreach (var text in new[] { source.ConnectionString, db.Database.GetDbConnection().ConnectionString })
        {
            var options = new NpgsqlConnectionStringBuilder(text);
            Assert.Equal(GssEncryptionMode.Require, options.GssEncryptionMode);
            Assert.Equal("GSS", options.RequireAuth);
            Assert.Equal("registry", options.KerberosServiceName);
            Assert.Equal("axonforge_runtime", options.Username);
            Assert.Equal("fixture", options.ApplicationName);
        }
    }

    [Fact]
    public async Task Existing_installations_keep_their_connection_policy()
    {
        await using var app = RoboticsWebApp.Build(["--ConnectionStrings:Registry=" + Connection +
            ";Password=fixture;SSL Mode=VerifyFull;GSS Encryption Mode=Disable"]);
        var source = app.Services.GetRequiredService<NpgsqlDataSource>();
        var settings = new NpgsqlConnectionStringBuilder(source.ConnectionString);
        Assert.Equal(SslMode.VerifyFull, settings.SslMode);
        Assert.Equal(GssEncryptionMode.Disable, settings.GssEncryptionMode);
        Assert.Null(settings.RequireAuth);
    }
}
