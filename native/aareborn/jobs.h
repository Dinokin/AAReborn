#pragma once
#include <algorithm>
#include <condition_variable>
#include <cstdint>
#include <mutex>
#include <thread>
#include <vector>

namespace aa
{
    struct worker_job
    {
        void (*run)(worker_job*);
        worker_job* next = nullptr;
        worker_job* previous = nullptr;
        std::condition_variable* completion = nullptr;
        unsigned particles = 0;
        bool in_flight = false;
        bool warming = false;
        uint64_t submission_frame = 0;
    };

    class job_queue
    {
        static constexpr unsigned primary_workers = 7;
        static constexpr unsigned maximum_workers = 15;
        static constexpr unsigned large_backlog = 16;
        const unsigned concurrency_ = std::thread::hardware_concurrency();
        std::mutex mutex_;
        std::condition_variable work_;
        std::condition_variable overflow_;
        std::condition_variable done_;
        std::vector<std::thread> pool_;
        worker_job* first_ = nullptr;
        worker_job* last_ = nullptr;
        unsigned outstanding_ = 0;
        unsigned garments_ = 0;
        bool expanded_ = false;
        bool draining_ = false;
        bool closing_ = false;

        void insert_after(worker_job& job, worker_job* previous)
        {
            job.previous = previous;
            job.next = previous ? previous->next : first_;
            if (previous)
                previous->next = &job;
            else
                first_ = &job;

            if (job.next)
                job.next->previous = &job;
            else
                last_ = &job;

            job.in_flight = true;
            ++outstanding_;
            if (job.particles)
                ++garments_;
        }

        void execute(worker_job& job, std::unique_lock<std::mutex>& lock)
        {
            if (job.previous)
                job.previous->next = job.next;
            else
                first_ = job.next;

            if (job.next)
                job.next->previous = job.previous;
            else
                last_ = job.previous;

            job.next = nullptr;
            job.previous = nullptr;
            lock.unlock();
            job.run(&job);
            lock.lock();
            job.in_flight = false;
            if (job.particles && --garments_ <= primary_workers)
                expanded_ = false;
            if (job.completion)
                job.completion->notify_one();
            if (!--outstanding_ && draining_)
                done_.notify_one();
        }

        void worker(bool extra)
        {
            std::unique_lock lock(mutex_);
            auto& ready = extra ? overflow_ : work_;
            for (;;)
            {
                while (!closing_ && (!first_ || (extra && !expanded_)))
                    ready.wait(lock);
                if (closing_)
                    return;

                execute(*first_, lock);
            }
        }

        void grow(unsigned limit)
        {
            unsigned count = std::min(limit, concurrency_ - 1);
            pool_.reserve(std::min(maximum_workers, concurrency_ - 1));
            while (pool_.size() < count)
                pool_.emplace_back(&job_queue::worker, this, pool_.size() >= primary_workers);
        }

        void finish_locked(worker_job& job, std::unique_lock<std::mutex>& lock)
        {
            if (!job.in_flight)
                return;

            if (job.previous || first_ == &job)
            {
                execute(job, lock);
                return;
            }

            // A sheet can wait for its own contact queries while the renderer waits for that sheet.
            thread_local std::condition_variable completion;
            job.completion = &completion;
            while (job.in_flight)
                completion.wait(lock);
            job.completion = nullptr;
        }

        public:
            static constexpr unsigned parallel_threshold = 4;
            static constexpr unsigned parallel_particles = 1500;

            void submit(worker_job& job)
            {
                if (concurrency_ < 2)
                {
                    job.run(&job);
                    return;
                }

                unsigned workers;
                bool expand;
                {
                    std::lock_guard lock(mutex_);
                    auto* previous = last_;
                    // Favor visible sheets, but never push an older frame's settling jobs farther back.
                    while (previous && previous->particles && previous->submission_frame == job.submission_frame && (previous->warming == job.warming ? job.particles > previous->particles : previous->warming))
                        previous = previous->previous;

                    insert_after(job, previous);
                    expand = !expanded_ && garments_ >= large_backlog && concurrency_ > primary_workers + 1;
                    if (expand)
                        expanded_ = true;

                    workers = expanded_ ? maximum_workers : std::min(outstanding_, primary_workers);
                    if (job.particles >= parallel_particles)
                        workers = std::max(workers, parallel_threshold);
                }
                if (pool_.size() < workers)
                    grow(workers);

                work_.notify_one();
                if (expand)
                    overflow_.notify_all();
            }

            bool busy(const worker_job& job)
            {
                std::lock_guard lock(mutex_);
                return job.in_flight;
            }

            void finish(worker_job& job)
            {
                std::unique_lock lock(mutex_);
                finish_locked(job, lock);
            }

            template <bool nested = false, class Batch>
            void run_batch(const Batch& actors, void (*run)(worker_job*))
            {
                if (actors.size() < parallel_threshold || concurrency_ < 2)
                {
                    for (auto* actor : actors)
                        run(actor);

                    return;
                }

                unsigned workers = std::min(static_cast<unsigned>(actors.size() - 1), primary_workers);
                // Only the submitter can grow the pool. A sheet uses the workers already available.
                if constexpr (!nested)
                    if (pool_.size() < workers)
                        grow(workers);

                std::unique_lock lock(mutex_);
                worker_job* previous = nullptr;
                for (auto it = actors.begin(); it != actors.end() - 1; ++it)
                {
                    (*it)->run = run;
                    insert_after(**it, previous);
                    previous = *it;
                }

                lock.unlock();
                if (workers >= primary_workers)
                    work_.notify_all();
                else
                    for (unsigned i = 0; i < workers; ++i)
                        work_.notify_one();

                run(actors.back());
                lock.lock();

                for (auto it = actors.rbegin() + 1; it != actors.rend(); ++it)
                    finish_locked(**it, lock);
            }

            ~job_queue()
            {
                {
                    std::unique_lock lock(mutex_);
                    while (first_)
                        execute(*first_, lock);

                    draining_ = true;
                    while (outstanding_)
                        done_.wait(lock);

                    closing_ = true;
                }
                work_.notify_all();
                overflow_.notify_all();
                for (auto& thread : pool_)
                    thread.join();
            }
    };

    inline job_queue* jobs = nullptr;
}
