using SDG.Framework.Water;
using SDG.Unturned;
using UnityEngine;

namespace EditorHelper2.common.Types;

public readonly struct WaterVolumeData
{
    public readonly Vector3 BoundsMin;
    public readonly Vector3 BoundsMax;
    public readonly Matrix4x4 WorldToLocal;
    public readonly Vector3 Center;
    public readonly float SqrRadius;
    public readonly bool IsSphere;

    public WaterVolumeData(WaterVolume volume)
    {
        Transform volumeTransform = volume.transform;
        if (volume.Shape == ELevelVolumeShape.Sphere)
        {
            IsSphere = true;
            Center = volumeTransform.position;
            float radius = volume.GetSphereRadius();
            SqrRadius = radius * radius;
            Vector3 extent = new Vector3(radius, radius, radius);
            BoundsMin = Center - extent;
            BoundsMax = Center + extent;
            WorldToLocal = Matrix4x4.identity;
        }
        else
        {
            IsSphere = false;
            Bounds bounds = volume.CalculateWorldBounds();
            BoundsMin = bounds.min;
            BoundsMax = bounds.max;
            WorldToLocal = volumeTransform.worldToLocalMatrix;
            Center = Vector3.zero;
            SqrRadius = 0f;
        }
    }
}
