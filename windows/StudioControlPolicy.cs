namespace OscumaAudioShare;

// Shared by the native fallback and the web host. These decisions must not
// depend on which interface happens to be visible.
internal static class StudioControlPolicy
{
    // Closing a window can preserve the running session, but explicit exit,
    // Windows shutdown and an unavailable tray must always remain exit paths.
    public static bool ShouldHideOnClose(bool userClosing, bool closeToTray, bool explicitExit, bool trayAvailable)
        => userClosing && closeToTray && !explicitExit && trayAvailable;

    public static void ValidateFlags(int flags, bool pushToTalk, bool talkHeld)
    {
        if (flags is < 0 or > 3) throw new ArgumentException("Máscara de audio inválida.", nameof(flags));
        if ((flags & Protocol.MicFlag) != 0 && pushToTalk && !talkHeld)
            throw new InvalidOperationException("Mantén Ctrl + Alt + Espacio para hablar, o desactiva Pulsar para hablar.");
    }

    // A missing saved endpoint must clear the selection, rather than retain
    // whichever device the legacy preferences happened to select first.
    public static int EndpointIndex(IEnumerable<string> identifiers, string? requestedId)
    {
        int empty = -1, index = 0;
        foreach (string id in identifiers)
        {
            if (id.Length == 0 && empty < 0) empty = index;
            if (!string.IsNullOrEmpty(requestedId) && string.Equals(id, requestedId, StringComparison.OrdinalIgnoreCase))
                return index;
            index++;
        }
        return empty;
    }
}
