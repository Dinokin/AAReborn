#pragma once
#include "../simd/transform_simd.h"
#include <algorithm>
#include <cstdint>
#include <vector>

namespace aa
{
    struct pose_components
    {
        Quaternion rotation;
        Vector3 scale, origin;

        bool operator==(const pose_components& other) const
        {
            return rotation == other.rotation && scale == other.scale && origin == other.origin;
        }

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

    struct joint_history
    {
        int index;
        pose_components input, previous, current;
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
            bool tracked = false;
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
        std::vector<joint_history> history_;
        int tracked_bones_ = -1;
        bool modifying_ = false;
        int first_root_ = -1;
        uint64_t revision_ = 0;

        void track(int index, const Local& pose)
        {
            if (history_.size() == history_.capacity() && !history_.empty())
            {
                // Dense conversation rigs would otherwise reserve the entire skeleton on the last growth.
                const size_t count = history_.size();
                const size_t growth = count > joints_.size() / 2 ? std::max<size_t>(1, count / 4) : count;
                history_.reserve(std::min(joints_.size(), count + growth));
            }

            const pose_components input {pose.rotation, pose.scale, pose.local.origin};
            history_.push_back({index, input, input, input});
            joints_[index].tracked = true;
        }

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

            int get_bone_count() const
            {
                return static_cast<int>(joints_.size());
            }

            int get_bone_parent(int index) const
            {
                return joints_[index].parent;
            }

            int get_first_root()
            {
                if (first_root_ >= 0)
                    return first_root_;

                // Roots can reuse their sibling links. Build in reverse to keep binding order.
                for (int index = get_bone_count() - 1; index >= 0; --index)
                {
                    auto& joint = joints_[index];
                    if (joint.parent >= 0)
                        continue;

                    joint.sibling = first_root_;
                    first_root_ = index;
                }

                return first_root_;
            }

            int get_bone_sibling(int index) const
            {
                return joints_[index].sibling;
            }

            uint64_t pose_revision() const
            {
                return revision_;
            }

            void clear_joints()
            {
                // Live skins can outlast a rig rebuild, so keep the revision monotonic.
                revisions_.clear();
                joints_.clear();
                first_root_ = -1;
                rest_.clear();
                global_rest_.clear();
                poses.clear();
                touched_.clear();
                history_.clear();
                tracked_bones_ = -1;
                modifying_ = false;
            }

            bool pose_changed(int index, uint64_t published) const
            {
                return revisions_[index] > published;
            }

            int add()
            {
                int index = get_bone_count();
                revisions_.push_back(++revision_);
                joints_.emplace_back();
                first_root_ = -1;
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
                first_root_ = -1;
                rest_.resize(count);
                poses.resize(count);
            }

            bool link(int index, int parent)
            {
                if (parent < -1 || parent >= get_bone_count() || parent == index)
                    return false;

                bone_joint& joint = joints_[index];
                if (joint.parent == parent)
                    return true;
                // Newly appended leaves cannot contain the proposed parent.
                if (joint.child >= 0)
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
                if (joint.parent < 0 || parent < 0)
                    first_root_ = -1;

                joint.parent = parent;
                joint.sibling = parent < 0 ? -1 : joints_[parent].child;
                if (parent >= 0)
                    joints_[parent].child = index;

                invalidate<true>(index);
                invalidate<false>(index);
                return true;
            }

            bool tracking() const
            {
                return tracked_bones_ == get_bone_count();
            }

            std::vector<joint_history>& history()
            {
                return history_;
            }

            void reset_history(bool enabled)
            {
                for (const auto& entry : history_)
                    joints_[entry.index].tracked = false;

                history_.clear();
                tracked_bones_ = enabled ? get_bone_count() : -1;
            }

            bool restore_tracking()
            {
                for (const auto& entry : history_)
                {
                    if (static_cast<unsigned>(entry.index) >= joints_.size() || joints_[entry.index].tracked)
                        return false;

                    joints_[entry.index].tracked = true;
                }

                return true;
            }

            void retire_history(size_t slot)
            {
                joints_[history_[slot].index].tracked = false;
                if (slot != history_.size() - 1)
                    history_[slot] = history_.back();

                history_.pop_back();
            }

            Local& modify(int index)
            {
                Local& pose = poses[index];
                if (modifying_)
                {
                    if (!pose.saved)
                    {
                        touched_.push_back({index, pose});
                        pose.saved = true;
                    }
                }
                else if (tracking() && !joints_[index].tracked)
                {
                    // Capture the resting input only on the first live write. Display and spring overrides are temporary.
                    track(index, pose);
                }

                invalidate<false>(index);
                return pose;
            }

            void begin()
            {
                modifying_ = true;
            }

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

            const Matrix& rest(int index) const
            {
                return rest_[index];
            }

            void set_rest(int index, const Matrix& rest)
            {
                rest_[index] = rest;
                invalidate<true>(index);
            }

            const Matrix& get_bone_pose(int index)
            {
                return poses[index].matrix();
            }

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
                    if (global_rest_.size() < joints_.size())
                        global_rest_.resize(joints_.size());

                Matrix& result = Rest ? global_rest_[index] : joint.global;
                if (dirty)
                {
                    const Matrix& local = Rest ? rest_[index] : get_bone_pose(index);
                    result = joint.parent < 0 ? local : compose(world<Rest>(joint.parent), local);
                    dirty = false;
                }

                return result;
            }

            const Matrix& get_bone_global_pose(int index)
            {
                return world<false>(index);
            }
    };
}
