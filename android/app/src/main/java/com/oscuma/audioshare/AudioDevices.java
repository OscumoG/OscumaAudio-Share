package com.oscuma.audioshare;

import java.io.IOException;
import java.util.function.Consumer;

/** Native audio is isolated from the transport so duplex behavior can be tested on a JVM. */
interface AudioDevices {
    Microphone openMicrophone(boolean echoRequested, Consumer<String> echoStatus) throws IOException;
    Speaker openSpeaker() throws IOException;

    interface Microphone extends AutoCloseable {
        /** Nonblocking signed 16-bit mono samples at 48 kHz. */
        int read(short[] samples) throws IOException;
        @Override void close();
    }

    interface Speaker extends AutoCloseable {
        /** Nonblocking stereo PCM16 LE at 48 kHz; returns accepted bytes. */
        int write(byte[] pcm, int offset, int count) throws IOException;
        @Override void close();
    }
}
