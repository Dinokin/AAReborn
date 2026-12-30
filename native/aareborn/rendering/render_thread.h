#pragma once

#include "core/object/callable_mp.h"
#include "servers/rendering/rendering_server.h"
#include <utility>

namespace aa
{
    template <class Work>
    class render_command final : public CallableCustomMethodPointerBase
    {
        const render_command* const identity = this;
        mutable Work work;

    public:
        explicit render_command(Work&& task) : work(std::move(task))
        {
            _setup(reinterpret_cast<const char*>(&identity), sizeof(identity));
        }

        bool is_valid() const override
        {
            return true;
        }

        ObjectID get_object() const override
        {
            return {};
        }

        void call(const Variant**, int, Variant&, Callable::CallError& error) const override
        {
            work();
            error.error = Callable::CallError::CALL_OK;
        }
    };

    template <class Work>
    void render_async(Work work)
    {
        auto* server = RenderingServer::get_singleton();
        if (server->is_on_render_thread())
            work();
        else
            server->call_on_render_thread(Callable(memnew(render_command<Work>(std::move(work)))));
    }

    // Only setup and teardown may wait. The frame path queues its own copies before the draw.
    template <class Work>
    void render_sync(Work work)
    {
        auto* server = RenderingServer::get_singleton();
        if (server->is_on_render_thread())
        {
            work();
            return;
        }

        server->call_on_render_thread(Callable(memnew(render_command<Work>(std::move(work)))));
        server->sync();
    }
}
