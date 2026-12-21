#pragma once
#include <algorithm>
#include <condition_variable>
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
        unsigned particles = 0;
        bool in_flight = false;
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
        worker_job* waiting_ = nullptr;
        unsigned outstanding_ = 0;
        unsigned garments_ = 0;
        bool expanded_ = false;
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
            if (!--outstanding_ || waiting_ == &job)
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

            waiting_ = &job;
            while (job.in_flight)
                done_.wait(lock);
            waiting_ = nullptr;
        }

        public:
            static constexpr unsigned parallel_threshold = 4;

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
                    while (previous && previous->particles && (!job.particles || job.particles > previous->particles))
                        previous = previous->previous;

                    insert_after(job, previous);
                    expand = !expanded_ && garments_ >= large_backlog && concurrency_ > primary_workers + 1;
                    if (expand)
                        expanded_ = true;

                    workers = expanded_ ? maximum_workers : std::min(outstanding_, primary_workers);
                }
                if (pool_.size() < workers)
                    grow(workers);

                work_.notify_one();
                if (expand)
                    overflow_.notify_all();
            }

            void finish(worker_job& job)
            {
                std::unique_lock lock(mutex_);
                finish_locked(job, lock);
            }

            template <class Actor>
            void run_batch(const std::vector<Actor*>& actors, void (*run)(worker_job*))
            {
                if (actors.size() < parallel_threshold || concurrency_ < 2)
                {
                    for (auto* actor : actors)
                        run(actor);

                    return;
                }

                unsigned workers = std::min(static_cast<unsigned>(actors.size() - 1), primary_workers);
                if (pool_.size() < workers)
                    grow(workers);

                // Insert the whole pose batch ahead of deferred garments and keep the last pose for the caller.
                std::unique_lock lock(mutex_);
                worker_job* previous = nullptr;
                for (auto it = actors.begin(); it != actors.end() - 1; ++it)
                {
                    (*it)->run = run;
                    insert_after(**it, previous);
                    previous = *it;
                }

                lock.unlock();
                if (workers >= std::min(primary_workers, static_cast<unsigned>(pool_.size())))
                    work_.notify_all();
                else
                    for (unsigned i = 0; i < workers; ++i)
                        work_.notify_one();

                run(actors.back());
                lock.lock();

                for (auto it = actors.rbegin() + 1; it != actors.rend(); ++it)
                    finish_locked(**it, lock);
            }

            void finish()
            {
                std::unique_lock lock(mutex_);
                while (first_)
                    execute(*first_, lock);
                while (outstanding_)
                    done_.wait(lock);
            }

            ~job_queue()
            {
                finish();
                {
                    std::lock_guard lock(mutex_);
                    closing_ = true;
                }
                work_.notify_all();
                overflow_.notify_all();
                for (auto& thread : pool_)
                    thread.join();
            }
    };

    extern job_queue* jobs;
    void register_body_playback();
    const void* simulation_api();
    void flush_garments();
    void shutdown_simulation();
}