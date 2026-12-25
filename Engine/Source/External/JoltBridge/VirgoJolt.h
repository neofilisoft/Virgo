#pragma once

#include <stdint.h>

#ifdef _WIN32
#define VIRGO_JOLT_API __declspec(dllexport)
#else
#define VIRGO_JOLT_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct VirgoJoltWorld VirgoJoltWorld;

typedef struct VirgoJoltRaycastHit
{
    int32_t hit;
    uint32_t body_id;
    float distance;
    float point_x;
    float point_y;
    float point_z;
    float normal_x;
    float normal_y;
    float normal_z;
} VirgoJoltRaycastHit;

VIRGO_JOLT_API VirgoJoltWorld* virgo_jolt_create_world(uint32_t max_bodies);
VIRGO_JOLT_API void virgo_jolt_destroy_world(VirgoJoltWorld* world);
VIRGO_JOLT_API void virgo_jolt_set_gravity(VirgoJoltWorld* world, float x, float y, float z);

VIRGO_JOLT_API uint32_t virgo_jolt_add_box(
    VirgoJoltWorld* world,
    float half_x, float half_y, float half_z,
    float pos_x, float pos_y, float pos_z,
    int32_t motion_type,
    float friction,
    float restitution);

VIRGO_JOLT_API uint32_t virgo_jolt_add_sphere(
    VirgoJoltWorld* world,
    float radius,
    float pos_x, float pos_y, float pos_z,
    int32_t motion_type,
    float friction,
    float restitution);

VIRGO_JOLT_API uint32_t virgo_jolt_add_capsule(
    VirgoJoltWorld* world,
    float half_height,
    float radius,
    float pos_x, float pos_y, float pos_z,
    int32_t motion_type,
    float friction,
    float restitution);

VIRGO_JOLT_API void virgo_jolt_remove_body(VirgoJoltWorld* world, uint32_t body_id);
VIRGO_JOLT_API void virgo_jolt_step(VirgoJoltWorld* world, float delta_seconds, int32_t collision_steps);

VIRGO_JOLT_API int32_t virgo_jolt_get_body_transform(
    VirgoJoltWorld* world,
    uint32_t body_id,
    float* out_pos_x, float* out_pos_y, float* out_pos_z,
    float* out_rot_x, float* out_rot_y, float* out_rot_z, float* out_rot_w);

VIRGO_JOLT_API void virgo_jolt_set_body_transform(
    VirgoJoltWorld* world,
    uint32_t body_id,
    float pos_x, float pos_y, float pos_z,
    float rot_x, float rot_y, float rot_z, float rot_w);

VIRGO_JOLT_API void virgo_jolt_set_body_velocity(VirgoJoltWorld* world, uint32_t body_id, float vx, float vy, float vz);
VIRGO_JOLT_API int32_t virgo_jolt_get_body_velocity(VirgoJoltWorld* world, uint32_t body_id, float* out_vx, float* out_vy, float* out_vz);
VIRGO_JOLT_API void virgo_jolt_add_impulse(VirgoJoltWorld* world, uint32_t body_id, float ix, float iy, float iz);

VIRGO_JOLT_API VirgoJoltRaycastHit virgo_jolt_raycast(
    VirgoJoltWorld* world,
    float origin_x, float origin_y, float origin_z,
    float dir_x, float dir_y, float dir_z,
    float max_distance);

#ifdef __cplusplus
}
#endif
