#pragma once

namespace
{
    struct dynamic_draw
    {
        uint64_t mesh = 0;
        int surface = 0;
        PackedByteArray bytes;

        dynamic_draw() = default;
        dynamic_draw(uint64_t target, int index, size_t size) : mesh(target), surface(index) { bytes.resize(size); }

        Float3* output() { return reinterpret_cast<Float3*>(bytes.ptrw()); }

        void update_split(ArrayMesh& source, ArrayMesh& split) const
        {
            // Shadows and editing still read the source. Reuse its upload for the ordered color and outline draws.
            auto* device = RenderingDevice::get_singleton();
            auto* server = RenderingServer::get_singleton();
            if (device && server->is_on_render_thread())
            {
                RID original = server->mesh_surface_get_vertex_buffer_rd_rid(source.get_rid(), surface);
                RID ordered = server->mesh_surface_get_vertex_buffer_rd_rid(split.get_rid(), 0);
                if (original.is_valid() && ordered.is_valid() && device->buffer_copy(original, ordered, 0, 0, uint32_t(bytes.size())) == OK)
                {
                    split.emit_changed();
                    return;
                }
            }

            split.surface_update_vertex_region(0, 0, bytes);
        }

        bool upload() const
        {
            auto source = ObjectDB::get_instance<ArrayMesh>(ObjectID(mesh));
            if (!source || surface < 0 || surface >= source->get_surface_count())
                return false;

            source->surface_update_vertex_region(surface, 0, bytes);
            if (source->get_surface_count() > 1 && source->has_meta(SNAME("_aa_split_draws")))
            {
                PackedInt64Array copies = source->get_meta(SNAME("_aa_split_draws"));
                if (surface >= copies.size())
                    return false;

                auto split = ObjectDB::get_instance<ArrayMesh>(ObjectID(static_cast<uint64_t>(copies[surface])));
                if (split)
                    update_split(*source, *split);
            }

            return true;
        }
    };

    struct strand_joint
    {
        int bone, start, end;
        Vector3 direction;
        Basis rest, parent_inverse;
        int root;
    };

    struct deformation
    {
        uint64_t sheet;
        uint64_t rig;
        const strand_joint* joints;
        int count;
    };

    static_assert(sizeof(draw_stream) == 32 && sizeof(strand_joint) == 100 && sizeof(deformation) == 32);
}
