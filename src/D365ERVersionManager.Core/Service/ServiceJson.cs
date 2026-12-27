using System.Text.Json;
using System.Text.Json.Serialization;

namespace D365ERVersionManager.Core.Service;

/// <summary>How the versions are written: a status by its name, as SOG_ER sends it, and nothing that is only computed.</summary>
internal static class ServiceJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions { WriteIndented = true, IgnoreReadOnlyProperties = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
