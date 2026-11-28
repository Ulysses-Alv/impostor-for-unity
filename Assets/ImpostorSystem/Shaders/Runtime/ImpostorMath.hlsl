#ifndef IMPOSTOR_MATH_INCLUDED
#define IMPOSTOR_MATH_INCLUDED

float2 SignNotZero(float2 value)
{
    return float2(value.x < 0.0 ? -1.0 : 1.0, value.y < 0.0 ? -1.0 : 1.0);
}

float3 GridToVector(float2 coord)
{
    #if defined(IMPOSTOR_USE_HEMI)
        coord = float2(coord.x + coord.y, coord.x - coord.y) * 0.5;
    #endif
    float3 direction = float3(coord.x, 1.0 - abs(coord.x) - abs(coord.y), coord.y);
    #if !defined(IMPOSTOR_USE_HEMI)
        direction.xz -= SignNotZero(direction.xz) * saturate(-direction.y);
    #endif
    return normalize(direction);
}

float2 VectorToGrid(float3 direction)
{
    #if defined(IMPOSTOR_USE_HEMI)
        direction.y = max(0.0, direction.y);
        direction.xz /= max(0.000001, dot(abs(direction), float3(1, 1, 1)));
        return float2(direction.x + direction.z, direction.x - direction.z);
    #else
        direction.xz /= max(0.000001, dot(abs(direction), float3(1, 1, 1)));
        return direction.y < 0.0
            ? (1.0 - abs(direction.zx)) * SignNotZero(direction.xz)
            : direction.xz;
    #endif
}

void FrameBasis(float3 direction, out float3 right, out float3 up)
{
    // Match the bake camera's up vector, including the exact poles.
    float3 reference = abs(direction.y) > 0.999 ? float3(0, 0, 1) : float3(0, 1, 0);
    right = normalize(cross(direction, reference));
    up = cross(right, direction);
}

void FrameTriangle(float2 grid, float frames, out float2 tile0, out float2 tile1, out float2 tile2, out float3 weights)
{
    // Keep all three tile coordinates valid, including grid coordinates at the upper edge.
    tile0 = min(floor(grid), frames - 2.0);
    float2 f = saturate(grid - tile0);
    tile1 = tile0 + (f.x > f.y ? float2(1, 0) : float2(0, 1));
    tile2 = tile0 + 1.0;
    weights = float3(1.0 - max(f.x, f.y), abs(f.x - f.y), min(f.x, f.y));
}

#endif
