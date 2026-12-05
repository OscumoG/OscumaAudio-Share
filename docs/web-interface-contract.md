# Local interface contract (alpha.13)

The same `ui/index.html`, stylesheet and JavaScript are packaged inside Windows
and Android. They are served only from `https://oscuma.local/`; the interface has
no CDN, remote fonts, telemetry or network dependency.

## Bridge

Requests are `{ id: string, action: string, payload: object }`.
Windows uses `chrome.webview.postMessage(request)` and Android uses
`OscumaNative.postMessage(JSON.stringify(request))`.
The shared UI receives native replies in `window.OscumaHost.receive(message)`;
it also forwards Windows `chrome.webview` message events to this function.

Replies are `{ type: "result", id, ok, error?, data? }`.
State updates are `{ type: "state", state: { ... } }`.
Messages must be validated on the native side; imported settings never grant
capture permission, enable a direction, retain a pairing secret or execute a command.

Actions: `getState`, `connect`, `disconnect`, `setFlags`, `updateSettings`,
`applyProfile`, `importSettings`, `exportSettings`, `refreshDevices`,
`discoverDirect`, `connectDirect`, `disconnectDirect`, `openWifiSettings`,
`openLocationSettings`, `showLicenses`.
Windows-specific connection actions are reported by the native host.
`setFlags` payload is `{ flags: 0..3 }`. `updateSettings` payload is
`{ patch: { ...settings } }`; native hosts validate all keys and ranges.
`applyProfile` payload is `{ name: "balanced"|"voice"|"gaming"|"music" }`.
`importSettings` payload is `{ json: "..." }`; `exportSettings` returns
`data: { json: "..." }`. `connect` on Android accepts `{host,port,code,mode}`.
Permissions and foreground authorization always remain native operations.

## State

State contains `platform` (`windows` or `android`), `version`, `status`,
`running`, `connected`, `localFlags`, `activeFlags`, `settings`, `devices`,
`stats`, `capabilities`, and an optional platform-specific `connection` object.
`pairCode` is session-only. An absent measurement is `null`, never a fabricated zero.

Settings use these flat keys where supported:

| Group | Keys |
| --- | --- |
| Appearance | `theme` (`dark`, `light`, `system`), `accent` (`purple`, `blue`, `teal`, `rose`), `density` (`comfortable`, `compact`), `fontScale` (85–125), `reduceMotion` (boolean) |
| Profile | `profile` (`balanced`, `voice`, `gaming`, `music`, `custom`) |
| Windows levels | `desktopPercent` (0–100), `monitorPercent` (0–100) |
| Android levels | `microphonePercent` (0–200), `playbackPercent` (0–100), `bufferScale` (1–10), `loudnessGainMb` (0–3000), `adaptiveBuffer` |
| Android hardware | `inputDeviceId`, `outputDeviceId`, `microphoneSource`, `echoCancellation`, `noiseSuppression`, `hardwareAgc` |
| Windows routes | `captureDeviceId`, `monitorDeviceId`, `microphoneMode` (`integrated`, `existing`), `existingMicrophoneId` (capture selection), `existingDeviceId` (internal/legacy render ID), `excludeOwnAudio`, `monitorEnabled` (session-only) |
| Connection | `port`, `host`, `connectionMode` (`lan`, `wifiDirect`, `usb`) |
| Convenience | `minimizeToTray`, `startWithWindows`, `shortcutsEnabled`, `pushToTalk`, `idleTimeoutMinutes` (0 disables) |

`mic` and `desktop` contain DSP snapshots: `enabled`, `gainDb` (-24..24), `eq` (10 bands, -12..12 dB),
`highPassHz` (0..300), `gateEnabled`, `gateDb` (-90..0), `compressorEnabled`,
`compressorThresholdDb` (-60..0), `compressorRatio` (1..12), `limiterEnabled`,
`agcEnabled`, `agcTargetDb` (-30..-3), `balance` (-100..100), `width` (0..200).
Only the sending platform processes its source: Android microphone, Windows desktop.

`micQuality` / `desktopQuality` are source settings: `codec` (`pcm`, `opus`),
`bitrateKbps` (voice 16–300, desktop 16–510), `complexity` (0–10),
`bandwidthHz` (4000, 6000, 8000, 12000, 20000), `frameMs` (10, 20).
Opus parameters, including frame duration, are hidden for PCM. The internal
PCM format remains 48 kHz/16 bits. Actual quality is reported separately in
`activeMicQuality` (Android), `activeQuality` (Windows), and `opusNegotiated`.

Windows additionally exposes `captureScope` (`system`, `endpoint`, `application`),
session-only `captureProcessId` and `devices.applications`. These use
`refreshApplications`. System/application scopes are disabled when unsupported.
File operations use `saveSettingsFile`, `chooseSettingsFile` and recording
actions `startRecording`, `stopRecording`, `exportRecording` with native pickers.
Modal actions do not use the short message timeout.

Changes to audio flags are serialized in the UI while a native response is
pending; the unconditional reduction to zero remains available. Android also
revalidates permissions, foreground state and negotiated codec natively.

QR uses `oscumaaudio://pair?v=1&host=...&port=...&code=...&mode=...`.
`scanPairing` opens the native scanner. It returns an ephemeral `pairingDraft`
with a new `id` per scan, and a `pairing` message. Applying a draft fills the
form once; subsequent state polling does not replace user edits. Scanning never
connects or grants audio consent.

Device lists contain `{id,name}`. Common keys: `capture`, `monitor`, `microphone`,
`input`, `output`. Native host capabilities indicate which controls are available.
On Windows, `devices.capture` contains render endpoints for desktop loopback and
`devices.monitor` contains render endpoints for optional local playback.
**`devices.microphone` contains only active capture endpoints**, with their actual
Windows recording names. The microphone selector writes `existingMicrophoneId`;
it never offers a render endpoint or sends a guessed render ID.

The native host resolves the selected capture to its internal render destination
for supported Steam Streaming Microphone and VB-CABLE base/A/B/C/D pairs.
`existingDeviceId` remains a separate internal/legacy value for playback and for
migrating older preferences. A legacy render selection migrates only when one
unambiguous supported capture is present. A saved capture selection takes
priority; a missing endpoint never causes a default-speaker fallback. Profile
and appearance edits must not reinterpret an absent capture as a new selection.

Physical microphones, capture-only drivers, Voicemeeter buses without a supported
routing integration, and ambiguous pairs remain visible as recording inputs;
the host reports their unavailable route through `microphoneStatus` and disables
microphone start. Visibility is not an injection capability claim. Windows
`canChangeMicRoute` and `canChangeCaptureRoute` independently lock selectors for
each active direction. A paused microphone can change destination while desktop
audio continues; clearing the selection also clears the displayed value.

Statistics use explicit units and measured semantics. Preferred names:
`micPeakDbfs`, `micRmsDbfs`, `desktopPeakDbfs`, `desktopRmsDbfs`, `txBytes`,
`rxBytes`, `txBytesPerSecond`, `rxBytesPerSecond`, `queuedFrames`, `droppedFrames`,
`rttMs`, `jitterMs`, `uptimeSeconds`, `underruns`.
TCP local queue drops are not network packet loss. Round-trip time is not audible latency.

## Preview

Without a native bridge the page is explicitly a preview. Simulated values, if
provided by a test harness, are labelled as a demonstration and never represented
as a connected physical device. The production app does not start capture from
profile changes, import, navigation or settings changes.
