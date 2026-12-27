struct Voice
{
    uint64_t player;
    int32_t length, rate, channels, eight_bit;
    float previous;
};

template <class Sample>
int amplitude(const uint8_t* samples)
{
    constexpr auto window = 220;
    constexpr bool narrow = sizeof(Sample) == 1;
    auto i = 0;
    #if defined(__aarch64__) || defined(_M_ARM64)
    auto total = vdupq_n_u32(0); for (; i + 8 <= window; i += 8)
    {
        int16x8_t pcm;
        if constexpr (narrow)
            pcm = vmovl_s8(vreinterpret_s8_u8(vld1_u8(samples + i)));
        else
            pcm = vreinterpretq_s16_u8(vld1q_u8(samples + i * 2));

        total = vpadalq_u16(total, vreinterpretq_u16_s16(vabsq_s16(pcm)));
    } int sum = vaddvq_u32(total);
    #else
    auto total = _mm256_setzero_si256();
    for (; i + 16 <= window; i += 16)
    {
        __m256i pcm;
        if constexpr (narrow)
            pcm = _mm256_cvtepi8_epi16(_mm_loadu_si128(reinterpret_cast<const __m128i*>(samples + i)));
        else
            pcm = _mm256_loadu_si256(reinterpret_cast<const __m256i*>(samples + i * 2));

        // Multiply by the sign while widening so -32768 contributes +32768.
        auto signs = _mm256_sign_epi16(_mm256_set1_epi16(1), pcm);
        total = _mm256_add_epi32(total, _mm256_madd_epi16(pcm, signs));
    }
    auto halves = _mm_add_epi32(_mm256_castsi256_si128(total), _mm256_extracti128_si256(total, 1));
    auto pairs = _mm_add_epi32(halves, _mm_srli_si128(halves, 8));
    int sum = _mm_cvtsi128_si32(_mm_add_epi32(pairs, _mm_srli_si128(pairs, 4)));
    #endif

    for (; i < window; ++i)
    {
        Sample sample;
        std::memcpy(&sample, samples + i * sizeof(Sample), sizeof(sample));
        sum += std::abs(static_cast<int>(sample));
    }

    return narrow ? sum * 256 : sum;
}

float mouth(const Voice& voice, const uint8_t* pcm)
{
    constexpr auto tail_bytes = 443, amplitude_divisor = 110, step = 512;
    constexpr float scale = 0.5f, response = 0.35f, maximum = 9;
    auto* player = ObjectDB::get_instance<AudioStreamPlayer>(ObjectID(voice.player));
    if (!player || !player->is_playing())
        return -1;

    double cursor = static_cast<double>(std::max(0.f, player->get_playback_position())) * voice.rate * voice.channels;
    int64_t length = voice.eight_bit ? static_cast<int64_t>(voice.length) * 2 : voice.length;
    auto sum = 0;

    if (cursor < voice.length && static_cast<int64_t>(cursor) * 2 < length - tail_bytes)
        sum = voice.eight_bit ? amplitude<int8_t>(pcm + static_cast<int>(cursor)) : amplitude<int16_t>(pcm + static_cast<int>(cursor) * 2);

    float target = sum / amplitude_divisor / step * scale;

    return std::min(maximum, target + (voice.previous - target) * response);
}
