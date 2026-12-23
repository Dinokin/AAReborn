#pragma once
#include <cstdint>
#include <memory>
#include <utility>
#include <vector>

namespace aa
{
    using handle = uint64_t;

    // Slots are changed on the main thread. Workers only receive stable pointees.
    template <class T>
    class slots
    {
        struct storage_slot
        {
            std::unique_ptr<T> item;
            uint32_t generation = 1;
            uint32_t next = UINT32_MAX;
        };

        std::vector<storage_slot> slots_;
        uint32_t first_free_ = UINT32_MAX;

        public:
            template <class... Args>
            handle create(Args&&... args)
            {
                auto item = std::make_unique<T>(std::forward<Args>(args)...);
                uint32_t index = first_free_;
                if (index == UINT32_MAX)
                {
                    index = static_cast<uint32_t>(slots_.size());
                    slots_.emplace_back();
                }
                else
                {
                    first_free_ = slots_[index].next;
                }

                storage_slot& slot = slots_[index];
                slot.item = std::move(item);

                return (static_cast<uint64_t>(slot.generation) << 32) | index;
            }

            T* find(handle handle) const
            {
                auto index = static_cast<uint32_t>(handle);
                if (index >= slots_.size() || slots_[index].generation != static_cast<uint32_t>(handle >> 32))
                    return nullptr;

                return slots_[index].item.get();
            }

            template <class Visit>
            void for_each(Visit visit)
            {
                for (auto& slot : slots_)
                {
                    if (slot.item)
                        visit(*slot.item);
                }
            }

            bool erase(handle handle)
            {
                if (!find(handle))
                    return false;

                storage_slot& slot = slots_[static_cast<uint32_t>(handle)];
                slot.item.reset();
                if (++slot.generation != 0)
                {
                    slot.next = first_free_;
                    first_free_ = static_cast<uint32_t>(handle);
                }

                return true;
            }
    };
}
