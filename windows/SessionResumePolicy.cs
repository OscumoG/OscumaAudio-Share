namespace OscumaAudioShare;

internal static class SessionResumePolicy
{
    // A vanished device must not prevent the other direction from resuming.
    // Push-to-talk always waits for the key to be pressed again.
    internal static int AllowedFlags(int requested, AudioRoutingOptions routing, bool pushToTalk)
    {
        if (requested is < 0 or > 3) return 0;
        int allowed = 0;
        foreach (int bit in new[] { Protocol.DesktopFlag, Protocol.MicFlag })
        {
            if ((requested & bit) == 0 || (bit == Protocol.MicFlag && pushToTalk)) continue;
            try { routing.ValidateFlags(allowed | bit); allowed |= bit; }
            catch (InvalidOperationException) { }
        }
        return allowed;
    }
}
