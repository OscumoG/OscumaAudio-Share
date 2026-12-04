using System.Security.Cryptography;

namespace OscumaAudioShare;

internal sealed partial class MainWindow
{
    private readonly WindowsSessionStore rememberedStore = new();
    private WindowsSessionMemory? rememberedSession;
    private bool rememberedStored, rememberedDirty, resumeServerPending;
    private long resumeServerAfter, connectionPreparationGeneration;

    private void LoadRememberedSession()
    {
        rememberedSession = rememberedStore.Load(out string? problem);
        rememberedStored = problem == null && File.Exists(WindowsSessionStore.DefaultPath);
        resumeServerPending = rememberedSession.ResumeOnOpen;
        if (problem != null) studioProblem = problem;
    }

    private void SaveRememberedSession(int? flags = null, bool? resume = null)
    {
        if (rememberedSession == null) return;
        int savedFlags = flags ?? rememberedSession.SavedFlags;
        if (studio.PushToTalk) savedFlags &= ~Protocol.MicFlag;
        var next = rememberedSession with
        {
            SavedFlags = savedFlags,
            ResumeOnOpen = resume ?? rememberedSession.ResumeOnOpen
        };
        if (next == rememberedSession && rememberedStored && !rememberedDirty) return;
        rememberedSession = next;
        rememberedDirty = true;
        try
        {
            rememberedStore.Save(next);
            rememberedStored = true; rememberedDirty = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            studioProblem = "La sesión funciona, pero no se pudo guardar el emparejamiento: " + error.Message;
        }
    }

    private void RememberChannelChoice() => SaveRememberedSession(Flags);

    private void FlushRememberedSession()
    {
        if (rememberedDirty) SaveRememberedSession();
    }

    private void StopRememberedSession()
    {
        // A disconnect/forget command can arrive while USB validation awaits
        // ADB. Its late completion must not create another listener.
        connectionPreparationGeneration++;
        resumeServerPending = false;
        SaveRememberedSession(0, resume: false);
    }

    private void PrepareRememberedChannels()
    {
        int requested = Flags != 0 ? Flags : rememberedSession?.SavedFlags ?? 0;
        int allowed = SessionResumePolicy.AllowedFlags(requested, Routing, studio.PushToTalk);
        SetFlags(allowed, remember: false);
        if (allowed != requested)
            studioProblem = "Se recuperaron los canales disponibles. Revisa el destino del micrófono o la salida del PC antes de activar el canal pendiente.";
    }

    private void ResumeRememberedServerIfReady()
    {
        if (!resumeServerPending || closing || starting || probing || installing || session != null ||
            Environment.TickCount64 < resumeServerAfter || connection.ModeId != studio.ConnectionMode || !connection.CanStart) return;
        resumeServerPending = false;
        _ = ToggleSession();
    }

    private void ListenAgainIfRemembered(ServerSession previous)
    {
        if (closing || rememberedSession?.ResumeOnOpen != true || previous.ListeningPort == 0) return;
        // Re-open the listener after a phone disconnects. Network loss must not
        // discard the remembered identity, channel choices, or require a new QR.
        resumeServerAfter = Environment.TickCount64 + 1500;
        resumeServerPending = true;
    }

    private void ForgetRememberedPairing()
    {
        StopRememberedSession();
        SetFlags(0, remember: false);
        stopping = session != null; session?.Stop();
        rememberedSession = rememberedStore.Reset();
        rememberedStored = true; rememberedDirty = false;
        pairing.Clear(); copy.Enabled = false;
        studioProblem = "Emparejamiento restablecido. Inicia el servidor y escanea el nuevo código en el teléfono.";
    }
}
