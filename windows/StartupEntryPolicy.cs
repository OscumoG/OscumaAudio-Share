namespace OscumaAudioShare;

internal static class StartupEntryPolicy
{
    public static string Command(string executable)
    {
        if (string.IsNullOrWhiteSpace(executable) || executable.Contains('"') || executable.Any(char.IsControl))
            throw new ArgumentException("Ruta de inicio inválida.", nameof(executable));
        return "\"" + executable + "\"";
    }
    public static bool IsOwned(string? value, string executable) =>
        string.Equals(value, Command(executable), StringComparison.OrdinalIgnoreCase);
}
