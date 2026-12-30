#pragma once

#include <stdint.h>

// ABI v1. Input strings are NUL-terminated UTF-8. State is copied out of the library.
struct NakState
{
    int64_t Ticket;
    int64_t Tick;
    int64_t LastEvent;
    int32_t Phase;
    int32_t Index;
    int32_t Need;
    int32_t Reserved;

    // Older ABI v1 libraries silently ignore unknown profile fields and set Reserved to zero.
    bool SupportsGoals() const { return (Reserved & 1) != 0; }
    bool SupportsPlanLimits() const { return (Reserved & 2) != 0; }
    bool SupportsCharacterSettings() const { return (Reserved & 16) != 0; }
    int32_t PlanBlock() const { return (Reserved >> 2) & 3; }
};
static_assert(sizeof(NakState) == 40, "NPC state ABI mismatch");

enum class NakCommand : int32_t
{
    Read = 0, Step = 1, Consent = 2, Finish = 3, Cancel = 4,
    Available = 5, Priority = 6, AllowRetry = 7, Observe = 8, Fact = 9,
    // Event id, trust delta, intensity, UTF-8 JSON with Partner, Kind, Emotion, DecayPerTick and MemoryKey.
    Interaction = 10
};

using NakAbi = int32_t (*)();
using NakOpen = int64_t (*)(const char* Profile, const char* Save, int64_t Board, NakState* State);
// 1 applied, 0 rejected with current state, -1 invalid handle or internal failure.
using NakApply = int32_t (*)(int64_t Actor, NakCommand Command, int64_t Number, int32_t Value,
                            int32_t Rating, const char* Key, NakState* State);
// Returns the UTF-8 byte count including the terminator. An undersized buffer is never written.
using NakSave = int32_t (*)(int64_t Actor, char* Buffer, int32_t Capacity);
using NakClose = int32_t (*)(int64_t Actor);
