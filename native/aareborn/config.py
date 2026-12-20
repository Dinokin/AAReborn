def can_build(env, platform):
    env.module_add_dependencies("aareborn", ["mono", "jolt_physics", "meshoptimizer", "ogg"])
    return env["precision"] == "single" and not env["disable_3d"]


def configure(env):
    pass
