#include "audio.h"
#include "scene/resources/audio/audio_stream_wav.h"

#include <ogg/ogg.h>
#include <opus.h>

#include <algorithm>
#include <cstring>
#include <memory>

namespace
{
    constexpr auto sample_rate = 48000;
    constexpr auto max_channels = 2;
    constexpr auto max_packet_frames = 5760;
    constexpr auto max_packet_parts = 48;
    constexpr auto page_header = 27;
    constexpr auto flags_offset = 5;
    constexpr auto full_segment = 255;
    constexpr auto head_size = 19;
    constexpr auto signature_size = 8;
    constexpr auto version_offset = 8;
    constexpr auto channels_offset = 9;
    constexpr auto preskip_offset = 10;
    constexpr auto gain_offset = 16;
    constexpr auto mapping_offset = 18;
    constexpr int vendor_offset = signature_size + sizeof(uint32_t);
    constexpr char mini_vendor[] = "PPeX ";
    constexpr int vendor_prefix_size = sizeof(mini_vendor) - 1;
    constexpr auto begin_page = 2;
    constexpr auto end_page = 4;

    struct Stream
    {
        ogg_stream_state ogg {};

        ~Stream()
        {
            ogg_stream_clear(&ogg);
        }
    };

    int little_word(const uint8_t* bytes)
    {
        return bytes[0] | (bytes[1] << 8);
    }

    ogg_page read_page(const uint8_t* cursor, const uint8_t* end)
    {
        if (end - cursor < page_header || std::memcmp(cursor, "OggS\0", 5) != 0)
            return {};

        int segments = cursor[page_header - 1];
        int header = page_header + segments;

        if (end - cursor < header)
            return {};

        auto length = 0;

        for (int index = page_header; index < header; ++index)
            length += cursor[index];

        if (end - cursor < header + length)
            return {};

        auto* bytes = const_cast<uint8_t*>(cursor);

        return {bytes, header, bytes + header, length};
    }

    bool single_packet(ogg_page& page)
    {
        return page.body_len > 0 && page.header[page.header_len - 1] < full_segment && ogg_page_packets(&page) == 1;
    }

    int packet_frames(const ogg_packet& packet)
    {
        opus_int16 sizes[max_packet_parts];

        const int parts = opus_packet_parse(packet.packet, packet.bytes, nullptr, nullptr, sizes, nullptr);
        if (parts < 0)
            return -1;

        return parts * opus_packet_get_samples_per_frame(packet.packet, sample_rate);
    }
}

static aa::OpusLength read_opus_packets(const aa::OpusSource& source, int16_t* pcm, int32_t capacity)
{
    const uint8_t* cursor = source.bytes;
    const uint8_t* end = cursor + source.length;
    ogg_page page = read_page(cursor, end);

    if (!page.header || page.header[flags_offset] != begin_page || ogg_page_pageno(&page) != 0 || !single_packet(page) || page.body_len < head_size || std::memcmp(page.body, "OpusHead", signature_size) || page.body[version_offset] != 1 || page.body[mapping_offset] != 0)
        return {};

    cursor = page.body + page.body_len;
    const int channels = page.body[channels_offset];

    if (channels < 1 || channels > max_channels)
        return {};

    const int serial = ogg_page_serialno(&page);
    const int skip = little_word(page.body + preskip_offset);
    const int gain = static_cast<int16_t>(little_word(page.body + gain_offset));
    const bool exact_header = page.body_len == head_size;
    bool mini = !source.soundtrack;
    auto tags = false;
    auto ended = false;
    Stream stream;

    if (ogg_stream_init(&stream.ogg, serial) != 0)
        return {};

    ogg_stream_reset(&stream.ogg);

    std::unique_ptr<OpusDecoder, decltype(&opus_decoder_destroy)> decoder(nullptr, opus_decoder_destroy);

    if (pcm)
    {
        decoder.reset(opus_decoder_create(sample_rate, channels, nullptr));

        if (!decoder || opus_decoder_ctl(decoder.get(), OPUS_SET_GAIN(gain)) != OPUS_OK)
            return {};
    }

    int16_t samples[max_packet_frames * max_channels];
    int64_t encoded = 0;
    int64_t origin = -1;
    int64_t granule = -1;
    auto written = 0;
    int preskip = skip;

    for (long sequence = 1; cursor < end; ++sequence)
    {
        page = read_page(cursor, end);

        if (!page.header || ogg_page_serialno(&page) != serial || ogg_page_pageno(&page) != sequence)
            return {};

        cursor = page.body + page.body_len;
        ended = ogg_page_eos(&page) != 0;

        if (ended != (cursor == end) || ogg_page_bos(&page) || ogg_stream_pagein(&stream.ogg, &page) != 0)
            return {};

        if (mini && (page.header[flags_offset] != (ended ? end_page : 0) || !single_packet(page)))
            return {};

        ogg_packet packet {};
        int status;
        const int64_t before = encoded;

        while ((status = ogg_stream_packetout(&stream.ogg, &packet)) > 0)
        {
            if (!tags)
            {
                if (packet.bytes < signature_size || std::memcmp(packet.packet, "OpusTags", signature_size))
                    return {};

                tags = true;
                mini = mini || (packet.bytes >= vendor_offset + vendor_prefix_size && std::memcmp(packet.packet + vendor_offset, mini_vendor, vendor_prefix_size) == 0);

                if (mini && (!exact_header || gain || sequence != 1 || page.header[flags_offset] != 0 || !single_packet(page) || skip % channels != 0))
                    return {};

                if (mini)
                    preskip /= channels;

                continue;
            }

            if (packet.bytes <= 0)
                return {};

            const bool direct = pcm && !preskip && capacity - written >= max_packet_frames * channels;
            int frames = pcm ? opus_decode(decoder.get(), packet.packet, packet.bytes, direct ? pcm + written : samples, max_packet_frames, 0) : packet_frames(packet);

            if (frames <= 0 || frames > max_packet_frames || (mini && encoded == 0 && frames <= preskip))
                return {};

            encoded += frames;

            if (direct)
            {
                written += frames * channels;
            }
            else if (pcm)
            {
                int skipped = std::min(preskip, frames);
                preskip -= skipped;
                int count = std::min((frames - skipped) * channels, capacity - written);
                std::memcpy(pcm + written, samples + skipped * channels, count * sizeof(int16_t));
                written += count;
            }
        }

        if (status < 0)
            return {};

        granule = ogg_page_granulepos(&page);

        if (!mini && origin < 0 && encoded > before && granule >= 0)
            origin = std::max<int64_t>(0, granule - encoded);
    }

    if (!ended || !tags || !encoded || (!mini && (origin < 0 || granule < origin)))
        return {};

    const int64_t finish = mini ? encoded : granule - origin;
    const int64_t frames = finish - (mini ? skip / channels : skip);

    if (finish > encoded || frames <= 0 || frames > INT32_MAX / channels / static_cast<int>(sizeof(int16_t)) || (pcm && (written != capacity || frames * channels != capacity)))
        return {};

    return {static_cast<int32_t>(frames), channels};
}

static aa::OpusLength read_opus(const aa::OpusSource& source, int16_t* pcm, int32_t capacity, uint64_t stream_id)
{
    if (!stream_id)
        return read_opus_packets(source, pcm, capacity);

    const aa::OpusLength audio = read_opus_packets(source, nullptr, 0);
    if (!audio.frames)
        return {};

    const int sample_count = audio.frames * audio.channels;
    Vector<uint8_t> samples;
    if (samples.resize(sample_count * sizeof(int16_t)) != OK)
        return {};

    const aa::OpusLength decoded = read_opus_packets(source, reinterpret_cast<int16_t*>(samples.ptrw()), sample_count);
    if (decoded.frames != audio.frames || decoded.channels != audio.channels)
        return {};

    auto* stream = ObjectDB::get_instance<AudioStreamWAV>(ObjectID(stream_id));
    if (!stream)
        return {};

    stream->set_format(AudioStreamWAV::FORMAT_16_BITS);
    stream->set_mix_rate(sample_rate);
    stream->set_stereo(audio.channels == max_channels);
    stream->set_data(samples);

    return audio;
}

const void* aa::audio_api()
{
    static constexpr struct
    {
        decltype(&read_opus) opus = read_opus;
    } api {};

    return &api;
}
