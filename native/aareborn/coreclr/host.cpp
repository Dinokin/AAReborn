#include <android/asset_manager_jni.h>
#include <dlfcn.h>
#include <sys/mman.h>
#include <unistd.h>

#include <cstdio>
#include <mutex>
#include <string>
#include <unordered_map>

namespace
{
    struct Assembly
    {
        void* bytes;
        int64_t length;
    };

    AAssetManager* assets;

    Assembly map_assembly(const std::string& path)
    {
        AAsset* asset = AAssetManager_open(assets, path.c_str(), AASSET_MODE_RANDOM);
        if (!asset)
            return {};

        off64_t offset;
        off64_t length;
        int descriptor = AAsset_openFileDescriptor64(asset, &offset, &length);
        AAsset_close(asset);
        if (descriptor < 0)
            return {};

        // APK entries can start partway through a 4 KiB or 16 KiB page.
        static const long page_size = sysconf(_SC_PAGESIZE);
        off64_t prefix = offset % page_size;
        void* mapping = mmap(nullptr, length + prefix, PROT_READ, MAP_PRIVATE, descriptor, offset - prefix);
        close(descriptor);
        if (mapping == MAP_FAILED)
            return {};

        return {static_cast<char*>(mapping) + prefix, length};
    }

    bool probe(const char* name, void** bytes, int64_t* length)
    {
        // CoreCLR borrows these bytes for the lifetime of the process.
        static std::unordered_map<std::string, Assembly> assemblies;
        static std::mutex mutex;
        std::lock_guard lock(mutex);
        auto [entry, inserted] = assemblies.try_emplace(name);
        if (inserted)
        {
            entry->second = map_assembly(std::string(".godot/mono/publish/arm64/") + name);
            if (!entry->second.bytes)
            {
                assemblies.erase(entry);
                return false;
            }
        }

        *bytes = entry->second.bytes;
        *length = entry->second.length;

        return true;
    }

    // ABI from .NET 10 src/native/corehost/host_runtime_contract.h.
    struct HostRuntimeContract
    {
        size_t size;
        void* context;
        size_t (*property)(const char*, char*, size_t, void*);
        bool (*bundle)(const char*, int64_t*, int64_t*, int64_t*);
        const void* (*pinvoke)(const char*, const char*);
        decltype(&probe) external_assembly;
    };

    using Initialize = int (*)(const char*, const char*, int, const char**, const char**, void**, unsigned*);
    using CreateDelegate = int (*)(void*, unsigned, const char*, const char*, const char*, void**);
    using GameMain = bool (*)(void*, void*, const void**, int32_t);
}

extern "C" JNIEXPORT void JNICALL Java_com_godot_game_app_AARebornApplication_setAssets(JNIEnv* env, jobject, jobject manager)
{
    // AAssetManager_fromJava borrows the Java manager for all later probes.
    assets = AAssetManager_fromJava(env, env->NewGlobalRef(manager));
}

extern "C" JNIEXPORT bool godotsharp_game_main_init(void* godot, void* managed, const void** interop, int32_t size)
{
    void* runtime = dlopen("libcoreclr.so", RTLD_NOW | RTLD_GLOBAL);
    if (!runtime || !assets)
        return false;

    auto initialize = reinterpret_cast<Initialize>(dlsym(runtime, "coreclr_initialize"));
    auto create_delegate = reinterpret_cast<CreateDelegate>(dlsym(runtime, "coreclr_create_delegate"));
    if (!initialize || !create_delegate)
        return false;

    static const HostRuntimeContract contract{sizeof(HostRuntimeContract), nullptr, nullptr, nullptr, nullptr, probe};
    char address[sizeof(void*) * 2 + 3];
    snprintf(address, sizeof(address), "%p", &contract);
    const char* keys[] = {"HOST_RUNTIME_CONTRACT", "TRUSTED_PLATFORM_ASSEMBLIES", "ENTRY_ASSEMBLY_NAME", "System.GC.ConserveMemory"};
    const char* properties[] = {address, "", "AAReborn", "5"};
    void* host;
    unsigned domain;
    if (initialize("/proc/self/exe", "AAReborn", std::size(keys), keys, properties, &host, &domain) != 0)
        return false;

    void* entry;
    if (create_delegate(host, domain, "AAReborn", "GodotPlugins.Game.Main", "InitializeFromGameProject", &entry) != 0)
        return false;

    return reinterpret_cast<GameMain>(entry)(godot, managed, interop, size);
}
