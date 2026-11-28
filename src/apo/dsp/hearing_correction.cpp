#include "hearing_correction.h"

#include <cmath>

// Soft-knee limiter. Linear (unity gain) below kSoftKnee, then a tanh-based
// curve that asymptotically approaches ±1.0 above it. Completely transparent
// at normal listening levels; only activates when EQ boost pushes peaks high.
// kSoftKnee = 0.707 ≈ -3 dBFS — identical ceiling to the old brick-wall but
// with a smooth approach instead of an abrupt flat-top that caused crackling.
static constexpr float kSoftKnee  = 0.707f;   // -3 dBFS: start of soft zone
static constexpr float kSoftRange = 1.0f - kSoftKnee;  // = 0.293

static inline float SoftLimit(float x)
{
    float ax = fabsf(x);
    if (ax <= kSoftKnee) return x;
    float sat = kSoftKnee + kSoftRange * tanhf((ax - kSoftKnee) / kSoftRange);
    return x > 0.0f ? sat : -sat;
}

static constexpr float kPi         = 3.14159265358979323846f;
static constexpr float kEqQ        = 1.0f;    // peaking EQ Q (~1 octave)

// Audiogram-to-gain ratio. Empirically calibrated: 60 dB HL on a clinical
// audiogram should produce ~6 dB of max correction gain — i.e. a tenth of
// the audiogram value. (1/6 was still too aggressive in practice; dropped
// to 1/10 after listening tests. Textbook hearing-aid half-gain rule is far
// too strong when applied to system audio at typical listening levels.)
static constexpr float kAudiogramGainRatio = 1.0f / 10.0f;

static const float kCenterHz[CLARITYXO_NUM_BANDS] =
    { 250.f, 500.f, 750.f, 1000.f, 1500.f, 2000.f, 3000.f, 4000.f, 6000.f, 8000.f };

// ------------------------------------------------------------------ //

void HearingCorrection::Init(float sampleRate)
{
    m_sampleRate = sampleRate;

    for (int b = 0; b < kBands; ++b)
    {
        float w0     = 2.0f * kPi * kCenterHz[b] / sampleRate;
        float sin_w0 = sinf(w0);
        m_cfg[b].cos_w0 = cosf(w0);
        m_cfg[b].alpha  = sin_w0 / (2.0f * kEqQ);
    }

    Reset();
}

void HearingCorrection::Reset()
{
    for (int ch = 0; ch < kCh; ++ch)
    {
        for (int b = 0; b < kBands; ++b)
        {
            m_ch[ch].eq[b]      = {};
            m_smoothGain[ch][b] = 0.0f;
            m_eqCoeffs[ch][b]   = MakePeakingEQ(m_cfg[b].cos_w0, m_cfg[b].alpha, 0.0f);
        }
    }
}

// ------------------------------------------------------------------ //

BiquadCoeffs HearingCorrection::MakePeakingEQ(float cos_w0, float alpha, float gain_dB)
{
    float A  = powf(10.0f, gain_dB / 40.0f);  // amplitude (half dB-space)
    float a0 = 1.0f + alpha / A;
    BiquadCoeffs c;
    c.b0 = (1.0f + alpha * A) / a0;
    c.b1 = (-2.0f * cos_w0)   / a0;
    c.b2 = (1.0f - alpha * A) / a0;
    c.a1 = (-2.0f * cos_w0)   / a0;
    c.a2 = (1.0f - alpha / A) / a0;
    return c;
}

float HearingCorrection::BiquadTick(float x, const BiquadCoeffs& c, BiquadState& s)
{
    float y = c.b0 * x + s.s1;
    s.s1    = c.b1 * x - c.a1 * y + s.s2;
    s.s2    = c.b2 * x - c.a2 * y;
    return y;
}

// ------------------------------------------------------------------ //

void HearingCorrection::Process(float* buf, uint32_t frames, const ClarityXOParams& params)
{
    // Balance: attenuation-only model applied after EQ, computed once per block.
    // balance_db > 0 = right louder (left attenuated); < 0 = left louder (right attenuated).
    float balanceFactor[kCh];
    {
        float bd = params.balance_db;
        balanceFactor[0] = powf(10.0f, fminf(0.0f, -bd) / 20.0f); // left
        balanceFactor[1] = powf(10.0f, fminf(0.0f,  bd) / 20.0f); // right
    }

    // Step 1: Derive per-band EQ gain from audiogram values + strength.
    //         Fixed gain (no WDRC level-dependency): the user's volume knob sits
    //         between us and their ears, so dBFS is not a reliable proxy for
    //         perceived loudness. Soft-knee limiter handles peak safety.
    for (int ch = 0; ch < kCh; ++ch)
    {
        bool        en    = (ch == 0) ? (params.left_enabled  != 0)
                                      : (params.right_enabled != 0);
        const float* loss = (ch == 0) ?  params.left_bands : params.right_bands;

        for (int b = 0; b < kBands; ++b)
        {
            float gain_dB = 0.0f;
            if (en)
            {
                // Audiogram-to-gain conversion scaled by user strength (0.0–2.0).
                // loss[b] is in clinical dB HL (0–110); gain is in dB (0–15 cap).
                gain_dB = loss[b] * kAudiogramGainRatio * params.strength;
                if (gain_dB < 0.0f) gain_dB = 0.0f;
                if (gain_dB > CLARITYXO_MAX_GAIN_DB) gain_dB = CLARITYXO_MAX_GAIN_DB;
            }
            // Smooth gain changes across blocks (~200ms time constant at 10ms block size)
            // to prevent transient bursts when EQ coefficients update abruptly.
            m_smoothGain[ch][b] += 0.05f * (gain_dB - m_smoothGain[ch][b]);
            m_eqCoeffs[ch][b] = MakePeakingEQ(m_cfg[b].cos_w0, m_cfg[b].alpha, m_smoothGain[ch][b]);
        }
    }

    // Pre-gain compensation: attenuate input by the max band gain being applied
    // so that boosted peaks cannot exceed the original signal level. The limiter
    // is then a true safety net rather than the primary peak controller.
    float preGain[kCh];
    for (int ch = 0; ch < kCh; ++ch)
    {
        float maxGainDb = 0.0f;
        for (int b = 0; b < kBands; ++b)
            if (m_smoothGain[ch][b] > maxGainDb) maxGainDb = m_smoothGain[ch][b];
        preGain[ch] = powf(10.0f, -maxGainDb / 20.0f);
    }

    // Step 2: Per-sample loop — apply pre-gain + EQ + balance + soft limiter.
    for (uint32_t f = 0; f < frames; ++f)
    {
        float* frame = buf + f * static_cast<uint32_t>(kCh);

        for (int ch = 0; ch < kCh; ++ch)
        {
            float x = frame[ch] * preGain[ch];

            // Apply peaking EQ bands in series
            float y = x;
            for (int b = 0; b < kBands; ++b)
                y = BiquadTick(y, m_eqCoeffs[ch][b], m_ch[ch].eq[b]);

            // Balance (post-EQ, attenuation-only, independent of correction)
            y *= balanceFactor[ch];

            // Soft-knee limiter: transparent below -3 dBFS, smooth tanh saturation
            // above. Replaces brick-wall hard clip which caused audible crackling.
            frame[ch] = SoftLimit(y);
        }
    }
}
