using SDG.Unturned;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace EditorHelper2.common.Types;

[BurstCompile]
public struct CreateRaycastsJob : IJobParallelFor
{
    [ReadOnly]
    public NativeArray<int> PixelIndices;

    [WriteOnly]
    public NativeArray<RaycastCommand> Commands;

    public int StartIndex;
    public int ImageWidth;

    public float InvImageWidth;
    public float InvImageHeight;

    public float CaptureWidth;
    public float CaptureHeight;

    public float4x4 LocalToWorldMatrix;
    public QueryParameters Query;

    public float OffsetX;
    public float OffsetY;

    public void Execute(int index)
    {
        int pixelIndex = PixelIndices[StartIndex + index];
        int y = pixelIndex / ImageWidth;
        int x = pixelIndex - y * ImageWidth;

        float3 localPos = new float3(
            ((x + OffsetX) * InvImageWidth - 0.5f) * CaptureWidth,
            ((y + OffsetY) * InvImageHeight - 0.5f) * CaptureHeight,
            0f);
        float3 origin = math.transform(LocalToWorldMatrix, localPos);

        Commands[index] = new RaycastCommand(origin, math.down(), Query, Level.HEIGHT);
    }
}
