namespace
{
    namespace cloth
    {
        struct source_mesh
        {
            uint64_t mesh, skin, destination;
            int32_t group, visible, affected;
        };

        struct pending
        {
            uint64_t mesh;
            int surface, stride;
            std::vector<mesh_vertex> vertices;
            std::vector<AABB> bounds;
        };

        struct draw_group
        {
            pattern_mesh mesh;
            JPH::Ref<surface_settings> prepared;
            std::vector<int> bones;
            std::vector<pending> streams;
            std::vector<surface_draw> draws;
            std::vector<source_mesh*> sources;
        };

        struct panel
        {
            handle sheet = 0;
            std::vector<int> bones;

            static point3 capture(point3 target, const simulation_sheet& sheet, float units)
            {
                const auto& rest = sheet.simulation.topology().mVertices;
                size_t nearest = 0;
                float distance = squared(target - point(rest[0].mPosition));
                for (size_t i = 1; i < rest.size(); ++i)
                {
                    float candidate = squared(target - point(rest[i].mPosition));
                    if (candidate < distance)
                    {
                        distance = candidate;
                        nearest = i;
                    }
                }

                return (point(sheet.positions[nearest]) - point(rest[nearest].mPosition)) / units;
            }

            Vector3 relative(size_t index, int parent, const joint_offset* offsets) const
            {
                auto end = bones.begin() + index;
                auto joint = std::lower_bound(bones.begin(), end, parent);

                return joint == end || *joint != parent ? offsets[index].offset : offsets[index].offset - offsets[joint - bones.begin()].offset;
            }
        };
    }

    struct garment_state
    {
        uint64_t rig = 0;
        uint64_t advanced = UINT64_MAX;
        uint64_t stage_owner = 0;
        std::vector<stage_face> stage;
        std::vector<stage_capsule> capsules;
        int hip = -1;
        float units = 0;
        cloth::point3 rest_hip {};
        cloth::point3 origin {};
        Basis orientation;
        std::array<cloth::collider_fit, collider_count> fit {};
        std::vector<cloth::panel> panels;
        bool reset = false, has_pose = false, submitted = false, dirty = false;
        surface_drape drape = surface_drape::normal;
        std::optional<surface_drape> redrape;

        bool advances(double elapsed, bool moved) const
        {
            return !has_pose || reset || moved || redrape || !(elapsed <= 0);
        }

        bool displaced(cloth::point3 position) const
        {
            constexpr auto teleport = .5f;

            return !reset && cloth::squared(position - origin) > teleport * teleport;
        }
    };
}
