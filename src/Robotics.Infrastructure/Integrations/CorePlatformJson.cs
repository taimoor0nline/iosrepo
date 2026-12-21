using System.Text.Json;

namespace Robotics.Infrastructure.Integrations;

internal static class CorePlatformJson
{
    // A single unambiguous value is required for each authorization or receipt field.
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 8,
        AllowDuplicateProperties = false
    };
}
