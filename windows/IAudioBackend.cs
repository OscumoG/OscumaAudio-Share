namespace OscumaAudioShare;

// El audio nunca espera a la red. Las pruebas usan dispositivos sintéticos.
internal interface IAudioBackend
{
    bool SupportsDuplex => true;
    IAudioCapture CreateCapture(Action<byte[]> onData, Action<Exception> onError);
    IAudioPlayback CreatePlayback(Action<Exception> onError);
}
internal interface IAudioCapture : IDisposable { void Start(); }
internal interface IAudioPlayback : IDisposable { void Write(byte[] pcm); }
