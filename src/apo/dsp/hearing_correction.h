/**
 * ClarityXO -- per-band hearing correction DSP
 *
 * HearingCorrection applies a fixed 10-band parametric EQ boost derived
 * from the user's clinical audiogram. Gain is constant (not level-dependent):
 * the user's volume knob sits between the APO and their ears, so dBFS is not
 * a meaningful proxy for perceived loudness.
 *
 * Signal chain:
 *   input --> pre-gain (-maxBandGain) --> [peaking EQ x10 in series] --> soft-knee limiter --> output
 *   Gain per band = audiogram_dB_HL * kAudiogramGainRatio * strength
 *   Pre-gain ensures boosted peaks cannot exceed original signal level (headroom compensation).
 *   Gain is smoothed across blocks (~200ms) to avoid zipper noise.
 *
 * RT-safe: no heap allocations, no syscalls, no locks.
 * Must call Init() before Process(). Init() may be called again
 * if sample rate changes.
 */

#pragma once

#include <cstdint>
#include "../shared_structs.h"

struct BiquadCoeffs {
    float b0, b1, b2, a1, a2;  // normalized (a0 == 1)
};

struct BiquadState {
    float s1 = 0.0f;
    float s2 = 0.0f;
};

class HearingCorrection {
public:
    void Init(float sampleRate);
    void Reset();

    // Process buf in-place. Assumes 32-bit float, stereo interleaved (L R L R ...).
    void Process(float* buf, uint32_t frames, const ClarityXOParams& params);

private:
    static constexpr int kCh = 2;
    static constexpr int kBands = CLARITYXO_NUM_BANDS;

    float m_sampleRate  = 48000.0f;

    struct BandConfig {
        float cos_w0;  // precomputed for peaking EQ
        float alpha;   // sin(w0)/(2*Q_eq)
    };
    BandConfig m_cfg[kBands];

    struct ChannelState {
        BiquadState eq[kBands];   // peaking EQ state
    };
    ChannelState m_ch[kCh];
    BiquadCoeffs m_eqCoeffs[kCh][kBands];
    float        m_smoothGain[kCh][kBands] = {};

    static BiquadCoeffs MakePeakingEQ(float cos_w0, float alpha, float gain_dB);
    static float BiquadTick(float x, const BiquadCoeffs& c, BiquadState& s);
};
