using Microsoft.Extensions.Configuration;

namespace BuildingBlocks;

public static class ConfigurationExtensions
{
    /// <summary>Fails at startup with a clear message, not later on the first request.</summary>
    public static string Required(this IConfiguration configuration, string key) =>
        configuration[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Missing configuration value '{key}'.");
}
