using System.Text.Json;

namespace Robotics.Api;

internal static class IntegrationConfiguration
{
    public static void Load(ConfigurationManager configuration)
    {
        // Operator-mounted configuration is optional; standalone keeps its current defaults.
        if(Environment.GetEnvironmentVariable("AXONFORGE_INTEGRATION_CONFIG_FILE") is {Length:>0} path)
        {
            var bytes=ReadFile(path,131072);
            using var parsed=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=12});
            if(parsed.RootElement.ValueKind!=JsonValueKind.Object||
                parsed.RootElement.EnumerateObject().Any(p=>p.Name is not ("Commercial" or "CorePlatform" or "FederatedIdentity" or "Email" or "Edge" or "Simvora" or "AuditExport" or "OperationalAlerts")))
                throw new InvalidOperationException("Integration configuration may contain only approved integration sections.");
            configuration.AddJsonStream(new MemoryStream(bytes));
        }
        foreach(var key in new[]{"Password","EncryptionKey"})
        {
            if(configuration["Email:"+key+"File"] is not {Length:>0} secretFile)continue;
            if(!string.IsNullOrEmpty(configuration["Email:"+key]))
                throw new InvalidOperationException("Use either direct email configuration or a mounted secret file, not both.");
            var secret=System.Text.Encoding.UTF8.GetString(ReadFile(secretFile,4096)).TrimEnd('\r','\n');
            if(secret.Length==0||secret.Any(char.IsControl))throw new InvalidOperationException("Invalid email secret file.");
            configuration["Email:"+key]=secret;
        }
    }
    private static byte[] ReadFile(string path,int limit)
    {
        if(!Path.IsPathFullyQualified(path))throw new InvalidOperationException("Integration configuration requires an absolute mounted file path.");
        using var file=File.OpenRead(path);
        if(file.Length<1||file.Length>limit)throw new InvalidOperationException("Invalid integration configuration or secret file size.");
        var data=new byte[limit+1];
        int n=0;
        while(n<data.Length){var r=file.Read(data,n,data.Length-n);if(r==0)break;n+=r;}
        if(n<1||n>limit)throw new InvalidOperationException("Integration configuration or secret file exceeds size limit.");
        return data.AsSpan(0,n).ToArray();
    }
}
