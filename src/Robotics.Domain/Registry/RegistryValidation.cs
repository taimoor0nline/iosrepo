namespace Robotics.Domain.Registry;

internal static class RegistryValidation
{
    public static Guid Id(Guid value, string name) =>
        value == Guid.Empty ? throw new ArgumentException("An identifier is required.", name) : value;

    public static string Text(string value, int limit, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        var cleaned = value.Trim();
        if (cleaned.Length > limit)
            throw new ArgumentException($"Maximum length is {limit}.", name);
        return cleaned;
    }
}
