#include "register_types.h"
#include "jobs.h"
#include "native_api.h"
#include "physics/character.h"
#include "playback/playback.h"
#include "rig/rig.h"
#include "rendering/rendering.h"
#include "sequence/sequence.h"
#include "core/config/engine.h"
#include "core/object/callable_mp.h"
#include "core/object/class_db.h"
#include "servers/rendering/rendering_device.h"
#include "servers/rendering/rendering_server.h"

class AARemakeAnimation : public Object
{
        GDCLASS(AARemakeAnimation, Object);

    protected:
        static void _bind_methods()
        {
            ClassDB::bind_method(D_METHOD("get_api", "version"), &AARemakeAnimation::get_api);
        }

    public:
        void flush_garments()
        {
            aa::flush_garments();
        }

        int64_t get_api(int64_t version) const
        {
            return aa::native_api(version);
        }
};

static AARemakeAnimation* runtime;

void aa::order_garment_uploads()
{
    // Draw ordering reads published poses. Garment workers can keep running until their separate dynamic meshes are uploaded.
    auto* server = RenderingServer::get_singleton();
    const auto flush = callable_mp(runtime, &AARemakeAnimation::flush_garments);
    server->disconnect(SNAME("frame_pre_draw"), flush);
    server->connect(SNAME("frame_pre_draw"), flush);
}

void initialize_aareborn_module(ModuleInitializationLevel level)
{
    if (level != MODULE_INITIALIZATION_LEVEL_SCENE)
        return;

    GDREGISTER_INTERNAL_CLASS(AACharacterRig);
    aa::register_prop_collision();
    aa::register_mosaic();
    aa::register_skinning();
    GDREGISTER_INTERNAL_CLASS(AARemakeAnimation);
    aa::jobs = new aa::job_queue;
    runtime = memnew(AARemakeAnimation);
    RenderingServer::get_singleton()->connect(SNAME("frame_pre_draw"), callable_mp(runtime, &AARemakeAnimation::flush_garments));
    Engine::get_singleton()->add_singleton(Engine::Singleton("AARemakeAnimation", runtime));
}

void uninitialize_aareborn_module(ModuleInitializationLevel level)
{
    if (level != MODULE_INITIALIZATION_LEVEL_SCENE)
        return;

    Engine::get_singleton()->remove_singleton("AARemakeAnimation");
    memdelete(runtime);
    delete aa::jobs;
    aa::jobs = nullptr;
    aa::shutdown_simulation();
    aa::shutdown_skinning();

    auto* server = RenderingServer::get_singleton();
    auto* device = RenderingDevice::get_singleton();
    if (device && !server->is_on_render_thread())
    {
        // Godot joins the render thread before destroying the server, then finalizes the device on main.
        static const GDExtensionInstanceBindingCallbacks handoff = {
            [](void* token, void*)
            {
                return token;
            },
            [](void*, void*, void* binding)
            {
                static_cast<RenderingDevice*>(binding)->make_current();
            },
            nullptr
        };
        server->get_instance_binding(device, &handoff);
    }
}
