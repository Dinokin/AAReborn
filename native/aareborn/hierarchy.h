#pragma once
#include "transform_simd.h"
#include <cstdint>
#include <vector>

namespace aa
{
    struct pose_components
    {
        Quaternion rotation;
        Vector3 scale, origin;

        void assign(const Transform3D& pose)
        {
            origin = pose.origin;
            if (pose.basis == Basis())
            {
                rotation = Quaternion();
                scale = Vector3(1, 1, 1);
            }
            else
            {
                rotation = pose.basis.get_rotation_quaternion();
                scale = pose.basis.get_scale();
            }
        }
    };

    // Reparenting a catalog slot can put its new parent after it in storage.
    template <class Local, class Matrix>
    class bone_hierarchy
    {
        struct bone_joint
        {
            int parent = -1;
            int child = -1;
            int sibling = -1;
            bool pose_dirty = true;
            bool rest_dirty = true;
            Matrix global;
        };

        struct saved_pose
        {
            int index;
            Local pose;
        };

        // Skin publication scans revisions without reading the transforms of unchanged joints.
        std::vector<uint64_t> revisions_;
        std::vector<bone_joint> joints_;
        std::vector<Matrix> rest_;
        std::vector<Matrix> global_rest_;
        std::vector<saved_pose> touched_;
        bool modifying_ = false;
        uint64_t revision_ = 0;

        template <bool Rest>
        void invalidate(int index)
        {
            bone_joint& joint = joints_[index];
            bool& dirty = Rest ? joint.rest_dirty : joint.pose_dirty;
            if (dirty)
                return;

            dirty = true;
            if constexpr (!Rest)
                revisions_[index] = ++revision_;
            for (int child = joint.child; child >= 0; child = joints_[child].sibling)
                invalidate<Rest>(child);
        }

        public:
            std::vector<Local> poses;

            int get_bone_count() const { return static_cast<int>(joints_.size()); }

            int get_bone_parent(int index) const { return joints_[index].parent; }

            uint64_t pose_revision() const { return revision_; }

            void clear_joints()
            {
                // Live skins can outlast a rig rebuild, so keep the revision monotonic.
                revisions_.clear();
                joints_.clear();
                rest_.clear();
                global_rest_.clear();
                poses.clear();
                touched_.clear();
                modifying_ = false;
            }

            bool pose_changed(int index, uint64_t published) const { return revisions_[index] > published; }

            int add()
            {
                int index = get_bone_count();
                revisions_.push_back(++revision_);
                joints_.emplace_back();
                rest_.emplace_back();
                poses.emplace_back();

                return index;
            }

            bool matches(const bone_hierarchy& source, int count, bool compare_rest) const
            {
                if (count < 0 || count > get_bone_count() || count > source.get_bone_count())
                    return false;

                for (auto i = 0; i < count; ++i)
                {
                    if (joints_[i].parent != source.joints_[i].parent || (compare_rest && rest_[i] != source.rest_[i]))
                        return false;
                }

                return true;
            }

            bool append(const bone_hierarchy& source)
            {
                int first = get_bone_count();
                if (first > source.get_bone_count())
                    return false;

                grow(source.get_bone_count());
                for (int i = first; i < get_bone_count(); ++i)
                {
                    link(i, source.get_bone_parent(i));
                    set_rest(i, source.rest(i));
                    set_bone_pose(i, source.rest(i));
                }

                return true;
            }

            void grow(int count)
            {
                if (count <= get_bone_count())
                    return;

                revisions_.resize(count, ++revision_);
                joints_.resize(count);
                rest_.resize(count);
                poses.resize(count);
            }

            bool link(int index, int parent)
            {
                if (parent < -1 || parent >= get_bone_count())
                    return false;

                bone_joint& joint = joints_[index];
                if (joint.parent == parent)
                    return true;
                for (int ancestor = parent; ancestor >= 0; ancestor = joints_[ancestor].parent)
                {
                    if (ancestor == index)
                        return false;
                }

                if (joint.parent >= 0)
                {
                    int* previous = &joints_[joint.parent].child;
                    while (*previous != index)
                        previous = &joints_[*previous].sibling;
                    *previous = joint.sibling;
                }
                joint.parent = parent;
                joint.sibling = parent < 0 ? -1 : joints_[parent].child;
                if (parent >= 0)
                    joints_[parent].child = index;

                invalidate<true>(index);
                invalidate<false>(index);
                return true;
            }

            Local& modify(int index)
            {
                Local& pose = poses[index];
                if (modifying_ && !pose.saved)
                {
                    touched_.push_back({index, pose});
                    pose.saved = true;
                }

                invalidate<false>(index);
                return pose;
            }

            void begin() { modifying_ = true; }

            void restore()
            {
                modifying_ = false;
                for (const auto& saved : touched_)
                {
                    poses[saved.index] = saved.pose;
                    invalidate<false>(saved.index);
                }
                touched_.clear();
            }

            const Matrix& rest(int index) const { return rest_[index]; }

            void set_rest(int index, const Matrix& rest)
            {
                rest_[index] = rest;
                invalidate<true>(index);
            }

            const Matrix& get_bone_pose(int index) { return poses[index].matrix(); }

            void set_bone_pose(int index, const Matrix& pose)
            {
                pose_components components;
                components.assign(pose);
                set_components(index, components);
            }

            void set_components(int index, const pose_components& pose)
            {
                const auto& current = poses[index];
                if (current.local.origin == pose.origin && current.rotation == pose.rotation && current.scale == pose.scale)
                    return;

                auto& updated = modify(index);
                updated.local.origin = pose.origin;
                updated.rotation = pose.rotation;
                updated.scale = pose.scale;
                updated.dirty = true;
            }

            template <bool Rest>
            const Matrix& world(int index)
            {
                bone_joint& joint = joints_[index];
                bool& dirty = Rest ? joint.rest_dirty : joint.pose_dirty;
                if constexpr (Rest)
                {
                    if (global_rest_.size() < joints_.size())
                        global_rest_.resize(joints_.size());
                }

                Matrix& result = Rest ? global_rest_[index] : joint.global;
                if (dirty)
                {
                    const Matrix& local = Rest ? rest_[index] : get_bone_pose(index);
                    result = joint.parent < 0 ? local : compose(world<Rest>(joint.parent), local);
                    dirty = false;
                }

                return result;
            }

            const Matrix& get_bone_global_pose(int index) { return world<false>(index); }
    };
}