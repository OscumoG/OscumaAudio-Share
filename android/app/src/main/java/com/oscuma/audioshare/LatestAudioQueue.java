package com.oscuma.audioshare;

import java.util.ArrayDeque;

/** Bounded audio queue. Producers transfer ownership of their byte arrays. */
final class LatestAudioQueue {
    private static final class Chunk {
        final byte[] data;
        final long epoch;
        Chunk(byte[] data, long epoch) { this.data = data; this.epoch = epoch; }
    }
    private final int capacity;
    private final ArrayDeque<Chunk> chunks = new ArrayDeque<>();
    private long dropped;

    LatestAudioQueue(int capacity) {
        if (capacity < 1) throw new IllegalArgumentException("capacity");
        this.capacity = capacity;
    }

    synchronized void offer(byte[] data, long epoch) {
        if (chunks.size() == capacity) { chunks.removeFirst(); dropped++; }
        chunks.addLast(new Chunk(data, epoch));
    }

    synchronized byte[] poll(long epoch) {
        while (!chunks.isEmpty()) {
            Chunk chunk = chunks.removeFirst();
            if (chunk.epoch == epoch) return chunk.data;
        }
        return null;
    }

    synchronized void clear() { chunks.clear(); }
    synchronized int size() { return chunks.size(); }
    synchronized long droppedFrames() { return dropped; }
}
