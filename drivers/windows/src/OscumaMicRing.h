// Copyright (c) OscumaAudio Share contributors. Licensed under MS-PL.
#pragma once
#include "OscumaMicProtocol.h"

// Kernel-independent, allocation-free broadcast PCM ring. The caller serializes
// all operations with a nonpaged spin lock. Every capture stream has its own
// cursor: Discord and another capture client must never steal each other's PCM.
struct OamReadCursor {
    uint64_t generation = 0;
    uint64_t position = 0;
};

class OamPcmRing {
public:
    void Initialize() {
        generation_ = 0;
        underrun_ = dropped_ = 0;
        Reset();
    }
    void Reset() {
        // Validity/generation invalidation makes all old audio inaccessible.
        ++generation_;
        if (generation_ == 0) generation_ = 1;
        written_ = 0;
        valid_ = 0;
    }
    bool Write(const uint8_t* pcm, uint32_t count) {
        if (!pcm || count < 2 || count > OAM_MAX_PCM_BYTES || count % 2 != 0) return false;
        // More than six million years at 48 kHz would be needed to wrap this.
        if (written_ > UINT64_MAX - count) Reset();
        for (uint32_t i = 0; i < count; ++i) data_[(written_ + i) % OAM_RING_BYTES] = pcm[i];
        written_ += count;
        valid_ = valid_ + count > OAM_RING_BYTES ? OAM_RING_BYTES : valid_ + count;
        return true;
    }
    void Read(OamReadCursor& cursor, uint8_t* output, uint32_t count) {
        if (!output) return;
        const uint64_t oldest = written_ - valid_;
        if (cursor.generation != generation_) {
            cursor.generation = generation_;
            // A newly opened stream starts with at most the most recent 20 ms.
            cursor.position = written_ - (valid_ > OAM_MAX_PCM_BYTES ? OAM_MAX_PCM_BYTES : valid_);
        }
        if (cursor.position < oldest) {
            dropped_ += oldest - cursor.position;
            cursor.position = oldest;
        }
        if (cursor.position > written_) cursor.position = written_;
        uint64_t available = written_ - cursor.position;
        uint32_t copied = available < count ? static_cast<uint32_t>(available) : count;
        // A capture DMA request must preserve 16-bit sample boundaries.
        copied -= copied % 2;
        for (uint32_t i = 0; i < copied; ++i) output[i] = data_[(cursor.position + i) % OAM_RING_BYTES];
        for (uint32_t i = copied; i < count; ++i) output[i] = 0;
        cursor.position += copied;
        underrun_ += count - copied;
    }
    uint64_t UnderrunBytes() const { return underrun_; }
    uint64_t DroppedBytes() const { return dropped_; }

private:
    uint8_t data_[OAM_RING_BYTES];
    uint64_t generation_;
    uint64_t written_;
    uint32_t valid_;
    uint64_t underrun_;
    uint64_t dropped_;
};
