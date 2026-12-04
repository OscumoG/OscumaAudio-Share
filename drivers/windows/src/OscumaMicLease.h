// Copyright (c) OscumaAudio Share contributors. Licensed under MS-PL.
#pragma once
#include "OscumaMicProtocol.h"

// Caller holds the same lock as the PCM ring. A token is a session nonce, not
// a permission grant: the kernel also derives and checks the requestor PID.
class OamProducerLease {
public:
    void Clear() { token_ = lastWrite_ = 0; processId_ = 0; }
    bool Active(uint64_t now) const {
        return token_ != 0 && now >= lastWrite_ && now - lastWrite_ < OAM_LEASE_100NS;
    }
    bool Owns(uint64_t token, uint32_t pid) const {
        return token != 0 && pid != 0 && token == token_ && pid == processId_;
    }
    bool Begin(uint64_t token, uint32_t pid, uint64_t now) {
        if (!token || !pid || (!Owns(token, pid) && Active(now))) return false;
        token_ = token; processId_ = pid; lastWrite_ = now;
        return true;
    }
    bool Renew(uint64_t token, uint32_t pid, uint64_t now) {
        if (!Owns(token, pid)) return false;
        lastWrite_ = now;
        return true;
    }
private:
    uint64_t token_ = 0;
    uint64_t lastWrite_ = 0;
    uint32_t processId_ = 0;
};
