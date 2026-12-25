#include "VirgoJolt.h"

#include <Jolt/Jolt.h>
#include <Jolt/RegisterTypes.h>
#include <Jolt/Core/Factory.h>
#include <Jolt/Core/TempAllocator.h>
#include <Jolt/Core/JobSystemThreadPool.h>
#include <Jolt/Physics/PhysicsSettings.h>
#include <Jolt/Physics/PhysicsSystem.h>
#include <Jolt/Physics/Collision/Shape/BoxShape.h>
#include <Jolt/Physics/Collision/Shape/SphereShape.h>
#include <Jolt/Physics/Collision/Shape/CapsuleShape.h>
#include <Jolt/Physics/Collision/RayCast.h>
#include <Jolt/Physics/Collision/CastResult.h>
#include <Jolt/Physics/Body/BodyCreationSettings.h>

#include <algorithm>
#include <atomic>
#include <memory>
#include <mutex>
#include <thread>

JPH_SUPPRESS_WARNINGS

using namespace JPH;

namespace
{
    namespace Layers
    {
        static constexpr ObjectLayer NON_MOVING = 0;
        static constexpr ObjectLayer MOVING = 1;
        static constexpr ObjectLayer NUM_LAYERS = 2;
    }

    namespace BroadPhaseLayers
    {
        static constexpr BroadPhaseLayer NON_MOVING(0);
        static constexpr BroadPhaseLayer MOVING(1);
        static constexpr uint NUM_LAYERS(2);
    }

    class ObjectLayerPairFilterImpl final : public ObjectLayerPairFilter
    {
    public:
        bool ShouldCollide(ObjectLayer inObject1, ObjectLayer inObject2) const override
        {
            switch (inObject1)
            {
            case Layers::NON_MOVING:
                return inObject2 == Layers::MOVING;
            case Layers::MOVING:
                return true;
            default:
                return false;
            }
        }
    };

    class BPLayerInterfaceImpl final : public BroadPhaseLayerInterface
    {
    public:
        BPLayerInterfaceImpl()
        {
            mObjectToBroadPhase[Layers::NON_MOVING] = BroadPhaseLayers::NON_MOVING;
            mObjectToBroadPhase[Layers::MOVING] = BroadPhaseLayers::MOVING;
        }

        uint GetNumBroadPhaseLayers() const override { return BroadPhaseLayers::NUM_LAYERS; }

        BroadPhaseLayer GetBroadPhaseLayer(ObjectLayer inLayer) const override
        {
            return mObjectToBroadPhase[inLayer];
        }

#if defined(JPH_EXTERNAL_PROFILE) || defined(JPH_PROFILE_ENABLED)
        const char* GetBroadPhaseLayerName(BroadPhaseLayer inLayer) const override
        {
            switch ((BroadPhaseLayer::Type)inLayer)
            {
            case (BroadPhaseLayer::Type)BroadPhaseLayers::NON_MOVING: return "NON_MOVING";
            case (BroadPhaseLayer::Type)BroadPhaseLayers::MOVING: return "MOVING";
            default: return "INVALID";
            }
        }
#endif

    private:
        BroadPhaseLayer mObjectToBroadPhase[Layers::NUM_LAYERS];
    };

    class ObjectVsBroadPhaseLayerFilterImpl final : public ObjectVsBroadPhaseLayerFilter
    {
    public:
        bool ShouldCollide(ObjectLayer inLayer1, BroadPhaseLayer inLayer2) const override
        {
            switch (inLayer1)
            {
            case Layers::NON_MOVING:
                return inLayer2 == BroadPhaseLayers::MOVING;
            case Layers::MOVING:
                return true;
            default:
                return false;
            }
        }
    };

    std::mutex g_joltInitMutex;
    std::atomic<int> g_joltRefCount{0};

    void EnsureJoltInitialized()
    {
        std::lock_guard<std::mutex> lock(g_joltInitMutex);
        if (g_joltRefCount.fetch_add(1) == 0)
        {
            RegisterDefaultAllocator();
            Factory::sInstance = new Factory();
            RegisterTypes();
        }
    }

    void ReleaseJoltIfUnused()
    {
        std::lock_guard<std::mutex> lock(g_joltInitMutex);
        if (g_joltRefCount.fetch_sub(1) == 1)
        {
            UnregisterTypes();
            delete Factory::sInstance;
            Factory::sInstance = nullptr;
        }
    }

    EMotionType ToMotionType(int32_t value)
    {
        switch (value)
        {
        case 0: return EMotionType::Static;
        case 1: return EMotionType::Kinematic;
        default: return EMotionType::Dynamic;
        }
    }

    ObjectLayer LayerForMotion(EMotionType motion)
    {
        return motion == EMotionType::Static ? Layers::NON_MOVING : Layers::MOVING;
    }
}

struct VirgoJoltWorld
{
    std::unique_ptr<TempAllocatorImpl> temp_allocator;
    std::unique_ptr<JobSystemThreadPool> job_system;
    BPLayerInterfaceImpl bp_layer_interface;
    ObjectVsBroadPhaseLayerFilterImpl object_vs_bp_filter;
    ObjectLayerPairFilterImpl object_vs_object_filter;
    PhysicsSystem physics_system;
};

VirgoJoltWorld* virgo_jolt_create_world(uint32_t max_bodies)
{
    EnsureJoltInitialized();

    auto* world = new VirgoJoltWorld();
    world->temp_allocator = std::make_unique<TempAllocatorImpl>(10 * 1024 * 1024);
    int workers = std::max(1, static_cast<int>(std::thread::hardware_concurrency()) - 1);
    world->job_system = std::make_unique<JobSystemThreadPool>(cMaxPhysicsJobs, cMaxPhysicsBarriers, workers);

    uint32_t bodies = std::max<uint32_t>(128, max_bodies);
    uint32_t body_mutexes = 0;
    uint32_t max_body_pairs = bodies * 2;
    uint32_t max_contact_constraints = bodies * 2;

    world->physics_system.Init(
        bodies,
        body_mutexes,
        max_body_pairs,
        max_contact_constraints,
        world->bp_layer_interface,
        world->object_vs_bp_filter,
        world->object_vs_object_filter);

    world->physics_system.SetGravity(Vec3(0.0f, -9.81f, 0.0f));
    return world;
}

void virgo_jolt_destroy_world(VirgoJoltWorld* world)
{
    if (!world) return;
    delete world;
    ReleaseJoltIfUnused();
}

void virgo_jolt_set_gravity(VirgoJoltWorld* world, float x, float y, float z)
{
    if (!world) return;
    world->physics_system.SetGravity(Vec3(x, y, z));
}

static uint32_t AddShapeBody(
    VirgoJoltWorld* world,
    const ShapeSettings& shape_settings,
    float pos_x, float pos_y, float pos_z,
    int32_t motion_type,
    float friction,
    float restitution)
{
    if (!world) return BodyID::cInvalidBodyID;
    ShapeSettings::ShapeResult shape_result = shape_settings.Create();
    if (shape_result.HasError())
        return BodyID::cInvalidBodyID;

    EMotionType motion = ToMotionType(motion_type);
    EActivation activation = motion == EMotionType::Static ? EActivation::DontActivate : EActivation::Activate;
    BodyCreationSettings settings(
        shape_result.Get(),
        RVec3(pos_x, pos_y, pos_z),
        Quat::sIdentity(),
        motion,
        LayerForMotion(motion));
    settings.mFriction = std::clamp(friction, 0.0f, 1.0f);
    settings.mRestitution = std::clamp(restitution, 0.0f, 1.0f);

    BodyInterface& bi = world->physics_system.GetBodyInterface();
    BodyID id = bi.CreateAndAddBody(settings, activation);
    return id.GetIndexAndSequenceNumber();
}

uint32_t virgo_jolt_add_box(
    VirgoJoltWorld* world,
    float half_x, float half_y, float half_z,
    float pos_x, float pos_y, float pos_z,
    int32_t motion_type,
    float friction,
    float restitution)
{
    BoxShapeSettings shape(Vec3(std::max(0.01f, half_x), std::max(0.01f, half_y), std::max(0.01f, half_z)));
    return AddShapeBody(world, shape, pos_x, pos_y, pos_z, motion_type, friction, restitution);
}

uint32_t virgo_jolt_add_sphere(
    VirgoJoltWorld* world,
    float radius,
    float pos_x, float pos_y, float pos_z,
    int32_t motion_type,
    float friction,
    float restitution)
{
    SphereShapeSettings shape(std::max(0.01f, radius));
    return AddShapeBody(world, shape, pos_x, pos_y, pos_z, motion_type, friction, restitution);
}

uint32_t virgo_jolt_add_capsule(
    VirgoJoltWorld* world,
    float half_height,
    float radius,
    float pos_x, float pos_y, float pos_z,
    int32_t motion_type,
    float friction,
    float restitution)
{
    CapsuleShapeSettings shape(std::max(0.01f, half_height), std::max(0.01f, radius));
    return AddShapeBody(world, shape, pos_x, pos_y, pos_z, motion_type, friction, restitution);
}

void virgo_jolt_remove_body(VirgoJoltWorld* world, uint32_t body_id)
{
    if (!world || body_id == BodyID::cInvalidBodyID) return;
    BodyInterface& bi = world->physics_system.GetBodyInterface();
    BodyID id(body_id);
    if (bi.IsAdded(id))
    {
        bi.RemoveBody(id);
        bi.DestroyBody(id);
    }
}

void virgo_jolt_step(VirgoJoltWorld* world, float delta_seconds, int32_t collision_steps)
{
    if (!world || delta_seconds <= 0.0f) return;
    int steps = std::max<int32_t>(1, collision_steps);
    world->physics_system.Update(delta_seconds, steps, world->temp_allocator.get(), world->job_system.get());
}

int32_t virgo_jolt_get_body_transform(
    VirgoJoltWorld* world,
    uint32_t body_id,
    float* out_pos_x, float* out_pos_y, float* out_pos_z,
    float* out_rot_x, float* out_rot_y, float* out_rot_z, float* out_rot_w)
{
    if (!world || body_id == BodyID::cInvalidBodyID) return 0;
    BodyInterface& bi = world->physics_system.GetBodyInterface();
    BodyID id(body_id);
    if (!bi.IsAdded(id)) return 0;

    RVec3 pos;
    Quat rot;
    bi.GetPositionAndRotation(id, pos, rot);

    if (out_pos_x) *out_pos_x = static_cast<float>(pos.GetX());
    if (out_pos_y) *out_pos_y = static_cast<float>(pos.GetY());
    if (out_pos_z) *out_pos_z = static_cast<float>(pos.GetZ());
    if (out_rot_x) *out_rot_x = rot.GetX();
    if (out_rot_y) *out_rot_y = rot.GetY();
    if (out_rot_z) *out_rot_z = rot.GetZ();
    if (out_rot_w) *out_rot_w = rot.GetW();
    return 1;
}

void virgo_jolt_set_body_transform(
    VirgoJoltWorld* world,
    uint32_t body_id,
    float pos_x, float pos_y, float pos_z,
    float rot_x, float rot_y, float rot_z, float rot_w)
{
    if (!world || body_id == BodyID::cInvalidBodyID) return;
    BodyInterface& bi = world->physics_system.GetBodyInterface();
    BodyID id(body_id);
    if (bi.IsAdded(id))
    {
        Quat q(rot_x, rot_y, rot_z, rot_w);
        if (q.LengthSq() < 1e-6f) q = Quat::sIdentity();
        else q = q.Normalized();
        bi.SetPositionAndRotation(id, RVec3(pos_x, pos_y, pos_z), q, EActivation::Activate);
    }
}

void virgo_jolt_set_body_velocity(VirgoJoltWorld* world, uint32_t body_id, float vx, float vy, float vz)
{
    if (!world || body_id == BodyID::cInvalidBodyID) return;
    BodyInterface& bi = world->physics_system.GetBodyInterface();
    BodyID id(body_id);
    if (bi.IsAdded(id))
        bi.SetLinearVelocity(id, Vec3(vx, vy, vz));
}

int32_t virgo_jolt_get_body_velocity(VirgoJoltWorld* world, uint32_t body_id, float* out_vx, float* out_vy, float* out_vz)
{
    if (!world || body_id == BodyID::cInvalidBodyID) return 0;
    BodyInterface& bi = world->physics_system.GetBodyInterface();
    BodyID id(body_id);
    if (!bi.IsAdded(id)) return 0;
    Vec3 v = bi.GetLinearVelocity(id);
    if (out_vx) *out_vx = v.GetX();
    if (out_vy) *out_vy = v.GetY();
    if (out_vz) *out_vz = v.GetZ();
    return 1;
}

void virgo_jolt_add_impulse(VirgoJoltWorld* world, uint32_t body_id, float ix, float iy, float iz)
{
    if (!world || body_id == BodyID::cInvalidBodyID) return;
    BodyInterface& bi = world->physics_system.GetBodyInterface();
    BodyID id(body_id);
    if (bi.IsAdded(id))
        bi.AddImpulse(id, Vec3(ix, iy, iz));
}

VirgoJoltRaycastHit virgo_jolt_raycast(
    VirgoJoltWorld* world,
    float origin_x, float origin_y, float origin_z,
    float dir_x, float dir_y, float dir_z,
    float max_distance)
{
    VirgoJoltRaycastHit result{};
    if (!world || max_distance <= 0.0f) return result;

    Vec3 dir(dir_x, dir_y, dir_z);
    float len = dir.Length();
    if (len < 1e-6f) return result;
    dir = (dir / len) * max_distance;

    RRayCast ray(RVec3(origin_x, origin_y, origin_z), dir);
    RayCastResult hit;
    if (!world->physics_system.GetNarrowPhaseQuery().CastRay(ray, hit))
        return result;

    RVec3 hit_point = ray.GetPointOnRay(hit.mFraction);
    Vec3 normal = Vec3::sAxisY();
    {
        BodyLockRead lock(world->physics_system.GetBodyLockInterface(), hit.mBodyID);
        if (lock.Succeeded())
        {
            normal = lock.GetBody().GetWorldSpaceSurfaceNormal(hit.mSubShapeID2, hit_point);
        }
    }

    result.hit = 1;
    result.body_id = hit.mBodyID.GetIndexAndSequenceNumber();
    result.distance = hit.mFraction * max_distance;
    result.point_x = static_cast<float>(hit_point.GetX());
    result.point_y = static_cast<float>(hit_point.GetY());
    result.point_z = static_cast<float>(hit_point.GetZ());
    result.normal_x = normal.GetX();
    result.normal_y = normal.GetY();
    result.normal_z = normal.GetZ();
    return result;
}
