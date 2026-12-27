enum class simulation_part : int32_t
{
    body = 0,
    garment = 1,
    hair = 2,
    liquid = 4
};

enum class change_action : int32_t
{
    run = 0,
    suspend = 1,
    reset = 2,
    release = 3,
    invalidate = 4
};

struct binding_input
{
    uint64_t rig;
    void* payload;
    int32_t size;
    int32_t operation;
    simulation_part part;
};

struct simulation_change
{
    simulation_part part;
    change_action action;
};

struct simulation_modes
{
    bool running[3] = {true, true, true};

    void apply(const simulation_change& change)
    {
        switch (change.action)
        {
            case change_action::run:
            case change_action::suspend:
                running[static_cast<int>(change.part)] = change.action == change_action::run;
                break;
            case change_action::release:
            case change_action::reset:
            case change_action::invalidate:
                break;
        }
    }
};

static_assert(sizeof(binding_input) == 32 && offsetof(binding_input, part) == 24);
static_assert(sizeof(simulation_change) == 8);

struct simulation_frame
{
    handle actor;
    uint64_t rig;
    Transform3D world;
    double seconds;
    uint64_t frame;
    Vector3 wind;
};

struct joint_offset
{
    int32_t index;
    Vector3 offset;
};

struct pose_output
{
    uint64_t rig;
    joint_offset* joints;
    int32_t capacity;
};

static_assert(sizeof(simulation_frame) == 96 && offsetof(simulation_frame, seconds) == 64);
static_assert(sizeof(joint_offset) == 16 && sizeof(pose_output) == 24 && offsetof(pose_output, capacity) == 16);

struct FrameInput
{
    handle actor;
    uint64_t rig, body;
    double seconds;
    uint64_t wardrobe_frame;
    int32_t preparing, piece_count;
    const HeadBinding* head;
    const HeadPiece* pieces;
};

static_assert(sizeof(FrameInput) == 64 && offsetof(FrameInput, head) == 48);

struct WindTarget
{
    handle actor;
    int hair;
};

static_assert(sizeof(WindTarget) == 16);
