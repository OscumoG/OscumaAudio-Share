/*
   Copyright 2022-2024 mkckr0 <https://github.com/mkckr0>

   Licensed under the Apache License, Version 2.0 (the "License");
   you may not use this file except in compliance with the License.
   You may obtain a copy of the License at

       http://www.apache.org/licenses/LICENSE-2.0

   Unless required by applicable law or agreed to in writing, software
   distributed under the License is distributed on an "AS IS" BASIS,
   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
   See the License for the specific language governing permissions and
   limitations under the License.
*/

// Modified for OscumaAudio Share: C# adaptation of the capture packet loop in
// mkckr0/audio-share, server-core/src/win32/audio_manager_impl.cpp,
// commit 342751fe675367483170b002ec6054e243966dc0 (v0.3.4).
// Added full draining, silent-buffer handling, bounded copies, discontinuity
// resets, cancellation and guaranteed release when conversion/callbacks fail.
using System.Runtime.InteropServices;

namespace OscumaAudioShare;

internal readonly record struct AudioShareCaptureBuffer(IntPtr Data, int Frames, bool Silent, bool Discontinuity = false);

internal interface IAudioShareCaptureSource
{
    int GetNextPacketSize();
    AudioShareCaptureBuffer GetBuffer();
    void ReleaseBuffer(int frames);
}

internal sealed class AudioShareCapturePump(AudioSharePcmConverter converter, int maximumPacketFrames)
{
    private readonly byte[] copy = new byte[checked(converter.ChunkFrames * converter.BlockAlign)];

    public void Drain(IAudioShareCaptureSource source, CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested && source.GetNextPacketSize() > 0)
        {
            AudioShareCaptureBuffer packet = source.GetBuffer();
            try
            {
                if (packet.Frames < 0 || packet.Frames > maximumPacketFrames)
                    throw new InvalidDataException("El dispositivo devolvió un tamaño de captura inválido.");
                if (packet.Frames == 0) break;
                if (packet.Discontinuity) converter.Reset();
                if (packet.Silent)
                {
                    // WASAPI may return a null or unusable pointer for SILENT.
                    // No native memory is read in this branch.
                    converter.ConvertSilence(packet.Frames, cancellation);
                    continue;
                }
                if (packet.Data == IntPtr.Zero)
                    throw new InvalidDataException("El dispositivo devolvió audio sin un búfer válido.");
                for (int offset = 0; offset < packet.Frames && !cancellation.IsCancellationRequested;)
                {
                    int frames = Math.Min(converter.ChunkFrames, packet.Frames - offset);
                    int bytes = checked(frames * converter.BlockAlign);
                    Marshal.Copy(IntPtr.Add(packet.Data, checked(offset * converter.BlockAlign)), copy, 0, bytes);
                    converter.Convert(copy.AsSpan(0, bytes), cancellation);
                    offset += frames;
                }
            }
            finally { source.ReleaseBuffer(packet.Frames); }
        }
    }
}
