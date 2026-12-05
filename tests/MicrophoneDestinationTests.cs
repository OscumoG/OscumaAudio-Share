using OscumaAudioShare;

internal static class MicrophoneDestinationTests
{
    public static void Run()
    {
        SteamAndInputOnlyList();
        KnownCableIdentities();
        UnsupportedAndAmbiguousRoutes();
        PersistedSelectionAndMigration();
        Console.WriteLine("PASS microphone input names, virtual cable pairing, ambiguity rejection and exact selection migration");
    }

    private static void SteamAndInputOnlyList()
    {
        AudioEndpointInfo[] captures = [
            new("realtek-mic", "Micrófono (Realtek High Definition Audio)", "Realtek High Definition Audio"),
            new("steam-mic", "Mi teléfono", "Steam Streaming Microphone"),
            new("camera-mic", "Micrófono de la webcam")
        ];
        AudioEndpointInfo[] renders = [
            new("realtek-speakers", "Altavoces (Realtek High Definition Audio)", "Realtek High Definition Audio"),
            new("steam-speakers", "Altavoces (Steam Streaming Speakers)", "Steam Streaming Speakers"),
            new("steam-feed", "Enlace del móvil", "Steam Streaming Microphone")
        ];
        var destinations = MicrophoneDestinations.Build(captures, renders);
        Check.That(destinations.Select(item => item.Id).SequenceEqual(captures.Select(item => item.Id)) &&
            destinations.Select(item => item.Name).SequenceEqual(captures.Select(item => item.Name)),
            "The microphone list omitted a capture endpoint or exposed a render endpoint");
        Check.That(destinations[1].RenderDeviceId == "steam-feed" && destinations[1].ToString() == "Mi teléfono" &&
            destinations[1].Hint.Contains("Mi teléfono"),
            "Renaming Steam endpoints lost the route or exposed the internal playback name");
        Check.That(destinations[0].RenderDeviceId == null && destinations[2].RenderDeviceId == null,
            "A physical microphone was paired to speakers on its audio adapter");

        var localized = MicrophoneDestinations.Build(
            [new("capture", "Micrófono (Steam Streaming Microphone)")],
            [new("wrong", "Altavoces (Steam Streaming Speakers)"),
             new("correct", "Haut-parleurs (Steam Streaming Microphone)")]);
        Check.That(localized.Single().RenderDeviceId == "correct",
            "Localized endpoint labels required English microphone/speaker prefixes");
        var renamedRealtek = MicrophoneDestinations.Build(
            [new("physical", "Micrófono (Steam Streaming Microphone)", "Realtek Audio")], renders);
        Check.That(renamedRealtek.Single().RenderDeviceId == null,
            "A user-editable endpoint name overrode the actual adapter identity");
        Check.That(MicrophoneDestinations.Build([], renders).Count == 0,
            "Playback devices were shown when Windows had no recording inputs");
    }

    private static void KnownCableIdentities()
    {
        AudioEndpointInfo[] captures = [
            new("capture-main", "CABLE Output (VB-Audio Virtual Cable)"),
            new("capture-a", "CABLE-A Output (VB-Audio Cable A)"),
            new("capture-b", "Voz del móvil", "VB-Audio Cable B"),
            new("capture-c", "CABLE-C Output (VB-Audio Cable C)"),
            new("capture-d", "CABLE-D Output (VB-Audio Cable D)"),
            new("capture-second", "Cable reinstalado", "2- VB-Audio Virtual Cable")
        ];
        AudioEndpointInfo[] renders = [
            new("render-b", "CABLE-B Input (VB-Audio Cable B)"),
            new("render-main", "CABLE Input (VB-Audio Virtual Cable)"),
            new("render-a", "Renamed A", "VB-Audio Cable A"),
            new("render-second", "Cable 2", "2- VB-Audio Virtual Cable"),
            new("render-d", "CABLE-D Input (VB-Audio Cable D)")
        ];
        var destinations = MicrophoneDestinations.Build(captures, renders);
        Check.That(destinations.Select(item => item.RenderDeviceId).SequenceEqual(
            new string?[] { "render-main", "render-a", "render-b", null, "render-d", "render-second" }),
            "An independent cable, missing cable or numbered adapter was paired to the wrong feed");
        Check.That(destinations[3].Hint.Length > 0 && destinations[2].Name == "Voz del móvil",
            "A missing cable lacked guidance or a renamed microphone lost its visible name");
        var wrongLetter = MicrophoneDestinations.Build([captures[1]], [renders[0]]);
        Check.That(wrongLetter.Single().RenderDeviceId == null, "Cable A was silently redirected into Cable B");
    }

    private static void UnsupportedAndAmbiguousRoutes()
    {
        AudioEndpointInfo[] captures = [
            new("steam", "Micrófono (Steam Streaming Microphone)"),
            new("virtual", "My virtual microphone", "Vendor Virtual Audio"),
            new("voicemeeter", "Voicemeeter Out B2", "VB-Audio Voicemeeter AUX VAIO"),
            new("lookalike", "Micrófono (Not Steam Streaming Microphone)"),
            new("lookalike-cable", "CABLE Output (Other VB-Audio Virtual Cable)")
        ];
        AudioEndpointInfo[] renders = [
            new("steam-one", "Altavoces (Steam Streaming Microphone)"),
            new("steam-two", "Enlace duplicado", "Steam Streaming Microphone"),
            new("virtual-out", "My virtual output", "Vendor Virtual Audio"),
            new("voicemeeter-in", "Voicemeeter Aux Input", "VB-Audio Voicemeeter AUX VAIO"),
            new("lookalike-out", "Altavoces (Not Steam Streaming Microphone)"),
            new("lookalike-cable-out", "CABLE Input (Other VB-Audio Virtual Cable)")
        ];
        var destinations = MicrophoneDestinations.Build(captures, renders);
        Check.That(destinations.All(destination => destination.RenderDeviceId == null && destination.Hint.Length > 0),
            "Ambiguous, unrecognized or mixer inputs were presented as automatically connected microphones");
        Check.That(destinations[2].Hint.Contains("Voicemeeter") && destinations[2].Hint.Contains("bus"),
            "Voicemeeter guidance implied a fixed render-to-capture cable");

        var duplicateCaptures = MicrophoneDestinations.Build(
            [captures[0], new("steam-other", "Otra entrada", "Steam Streaming Microphone")], [renders[0]]);
        Check.That(duplicateCaptures.All(destination => destination.RenderDeviceId == null),
            "Two capture endpoints shared a feed without a uniquely identified virtual cable");
        var disappearedRender = MicrophoneDestinations.Build([captures[0]], []);
        Check.That(disappearedRender.Single().Id == "steam" && disappearedRender.Single().RenderDeviceId == null,
            "A disappearing cable feed removed the input or selected a fallback output");
    }

    private static void PersistedSelectionAndMigration()
    {
        var destinations = MicrophoneDestinations.Build(
            [new("steam-capture", "Micrófono (Steam Streaming Microphone)"),
             new("usb-capture", "Micrófono USB"),
             new("cable-capture", "CABLE Output (VB-Audio Virtual Cable)")],
            [new("steam-render", "Altavoces (Steam Streaming Microphone)"),
             new("cable-render", "CABLE Input (VB-Audio Virtual Cable)")]);
        Check.That(MicrophoneDestinations.ResolveSelection(destinations, null, "STEAM-RENDER")?.Id == "steam-capture",
            "A saved render selection was not migrated to its uniquely paired recording endpoint");
        Check.That(MicrophoneDestinations.ResolveSelection(destinations, "CABLE-CAPTURE", "steam-render")?.Id == "cable-capture",
            "A stale legacy route replaced an explicit microphone selection");
        Check.That(MicrophoneDestinations.ResolveSelection(destinations, "usb-capture", "steam-render")?.Id == "usb-capture",
            "An unsupported explicit microphone was silently replaced with another input");
        Check.That(MicrophoneDestinations.ResolveSelection(destinations, "removed-microphone", "steam-render") == null &&
            MicrophoneDestinations.ResolveSelection(destinations, null, "removed-render") == null &&
            MicrophoneDestinations.ResolveSelection(destinations, null, null) == null &&
            MicrophoneDestinations.ResolveSelection(destinations, " ", " ") == null,
            "A missing or absent selection fell back to an unselected microphone");

        MicrophoneDestination[] ambiguous = [
            new("first", "First input", "shared-render", ""),
            new("second", "Second input", "shared-render", "")
        ];
        Check.That(MicrophoneDestinations.ResolveSelection(ambiguous, null, "shared-render") == null,
            "Legacy migration arbitrarily chose one of multiple microphone inputs");
        Check.That(MicrophoneDestinations.ResolveSelection([destinations[0], destinations[0]], "steam-capture", null) == null,
            "A duplicate capture ID was silently resolved to the first item");
    }
}
