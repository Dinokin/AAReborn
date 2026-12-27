namespace
{
    struct Mosaic
    {
        double fraction = 0;
        uint32_t elapsed = 0;
        int32_t phase = 0;
    };

    int32_t mosaic(Mosaic& state, double seconds, int32_t count)
    {
        constexpr uint32_t period_ms = 200;
        state.fraction += seconds * milliseconds_per_second;
        auto elapsed = static_cast<uint32_t>(state.fraction);
        state.fraction -= elapsed;
        state.elapsed += elapsed;

        if (state.elapsed < period_ms)
            return 0;

        // AA2Play 0x50D880 advances once even when a long frame crosses multiple periods.
        state.elapsed %= period_ms;
        state.phase = (state.phase + 1) % count;

        return 1;
    }

    class AAMosaicPlayback : public Node
    {
            GDCLASS(AAMosaicPlayback, Node);

            static constexpr auto frame_count = 4;
            Ref<Image> frames[frame_count];
            Ref<ImageTexture> texture;
            Mosaic clock;

        protected:
            static void _bind_methods() {}

            void _notification(int what)
            {
                if (what == NOTIFICATION_INTERNAL_PROCESS && mosaic(clock, get_process_delta_time(), frame_count))
                    texture->update(frames[clock.phase]);
            }

        public:
            static uint64_t bind(uint64_t owner_id, uint64_t playback_id, uint64_t texture_id, const uint64_t* images)
            {
                auto* owner = ObjectDB::get_instance<Node>(ObjectID(owner_id));
                ERR_FAIL_NULL_V(owner, 0);
                auto* playback = playback_id ? ObjectDB::get_instance<AAMosaicPlayback>(ObjectID(playback_id)) : memnew(AAMosaicPlayback);
                ERR_FAIL_NULL_V(playback, 0);
                playback->texture = ObjectDB::get_instance<ImageTexture>(ObjectID(texture_id));
                for (auto i = 0; i < frame_count; ++i)
                    playback->frames[i] = ObjectDB::get_instance<Image>(ObjectID(images[i]));

                if (playback_id)
                {
                    playback->texture->set_image(playback->frames[playback->clock.phase]);
                }
                else
                {
                    playback->set_process_internal(true);
                    owner->add_child(playback, false, INTERNAL_MODE_BACK);
                }

                return playback->get_instance_id();
            }
    };
}

void aa::register_mosaic()
{
    GDREGISTER_INTERNAL_CLASS(AAMosaicPlayback);
}
