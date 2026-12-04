namespace OscumaAudioShare;

// El audio nunca espera a la red. Las pruebas usan dispositivos sintéticos.
internal interface IAudioBackend
{
    bool SupportsDuplex => true;
    void ValidateFlags(int flags)
    {
        if (flags == 3 && !SupportsDuplex)
            throw new InvalidOperationException("La ruta de audio seleccionada no admite ambas direcciones.");
    }
    IAudioCapture CreateCapture(Action<byte[]> onData, Action<Exception> onError);
    IAudioPlayback CreatePlayback(Action<Exception> onError);
}
internal interface IAudioCapture : IDisposable { void Start(); }
internal interface IAudioPlayback : IDisposable { void Write(byte[] pcm); }
