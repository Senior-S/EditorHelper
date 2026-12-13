using EditorHelper2.common.Types;
using EditorHelper2.Extensions.Editor.Pause;
using EditorHelper2.Loader;
using HarmonyLib;
using JetBrains.Annotations;
using SDG.Framework.Water;
using SDG.Unturned;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;
using GraphicsSettings = SDG.Unturned.GraphicsSettings;
using Object = UnityEngine.Object;

namespace EditorHelper2.Patches.Level;

[HarmonyPatch(typeof(SDG.Unturned.Level))]
public class LevelPatches
{
    [HarmonyPatch(typeof(SDG.Unturned.Level), "CaptureSatelliteImage")]
    [HarmonyPrefix]
    [UsedImplicitly]
    private static bool CaptureSatelliteImage()
    {
        CartographyVolume mainVolume = VolumeManager<CartographyVolume, CartographyVolumeManager>.Get().GetMainVolume();
        int width;
        int height;
        if (mainVolume != null)
        {
            mainVolume.GetSatelliteCaptureTransform(out Vector3 position, out Quaternion rotation);
            SDG.Unturned.Level.satelliteCaptureTransform.SetPositionAndRotation(position, rotation);
            Vector3 vector = mainVolume.CalculateLocalBounds().size;
            width = Mathf.CeilToInt(vector.x);
            height = Mathf.CeilToInt(vector.z);
            #region Satellite Dimensions Patch
            if (ExtensionManager.TryGetInstance(out MapResolutionExtension? mapResolutionExtension) && mapResolutionExtension != null &&
                mapResolutionExtension.ShouldModifyResolution)
            {
                int? multiplier = mapResolutionExtension.Multiplier;
                MapResolution defaultResolution = new((uint)width, (uint)height);
                MapResolution customResolution = mapResolutionExtension.CustomResolution;

                width = (int)(
                    customResolution.Width > 0 ? customResolution.Width :
                    customResolution.Height > 0 ? customResolution.GetAspectWidth(defaultResolution) :
                    defaultResolution.Width);
                height = (int)(
                    customResolution.Height > 0 ? customResolution.Height :
                    customResolution.Width > 0 ? customResolution.GetAspectHeight(defaultResolution) :
                    defaultResolution.Height);

                if (multiplier != null)
                {
                    width *= multiplier.Value;
                    height *= multiplier.Value;
                }

                mapResolutionExtension.ResetCustomResolution();
            }
            #endregion

            SDG.Unturned.Level.satelliteCaptureCamera.aspect = vector.x / vector.z;
            SDG.Unturned.Level.satelliteCaptureCamera.orthographicSize = vector.z * 0.5f;
        }
        else
        {
            width = SDG.Unturned.Level.size;
            height = SDG.Unturned.Level.size;
            #region Satellite Dimensions Patch
            if (ExtensionManager.TryGetInstance(out MapResolutionExtension? mapResolutionExtension) && mapResolutionExtension != null &&
                mapResolutionExtension.ShouldModifyResolution)
            {
                int? multiplier = mapResolutionExtension.Multiplier;
                MapResolution defaultResolution = new((uint)width, (uint)height);
                MapResolution customResolution = mapResolutionExtension.CustomResolution;

                width = (int)(
                    customResolution.Width > 0 ? customResolution.Width :
                    customResolution.Height > 0 ? customResolution.GetAspectWidth(defaultResolution) :
                    defaultResolution.Width);
                height = (int)(
                    customResolution.Height > 0 ? customResolution.Height :
                    customResolution.Width > 0 ? customResolution.GetAspectHeight(defaultResolution) :
                    defaultResolution.Height);

                if (multiplier != null)
                {
                    width *= multiplier.Value;
                    height *= multiplier.Value;
                }

                mapResolutionExtension.ResetCustomResolution();
            }
            #endregion

            SDG.Unturned.Level.satelliteCaptureTransform.position = new Vector3(0f, 1028f, 0f);
            SDG.Unturned.Level.satelliteCaptureTransform.rotation = Quaternion.Euler(90f, 0f, 0f);
            SDG.Unturned.Level.satelliteCaptureCamera.orthographicSize = SDG.Unturned.Level.size / 2 - SDG.Unturned.Level.border;
            SDG.Unturned.Level.satelliteCaptureCamera.aspect = 1f;
        }

        RenderTexture temporary = RenderTexture.GetTemporary(width * 2, height * 2, 32);
        temporary.name = "Satellite";
        temporary.filterMode = FilterMode.Bilinear;
        SDG.Unturned.Level.satelliteCaptureCamera.targetTexture = temporary;
        bool fog = RenderSettings.fog;
        AmbientMode ambientMode = RenderSettings.ambientMode;
        Color ambientSkyColor = RenderSettings.ambientSkyColor;
        Color ambientEquatorColor = RenderSettings.ambientEquatorColor;
        Color ambientGroundColor = RenderSettings.ambientGroundColor;
        float lodBias = QualitySettings.lodBias;
        float seaFloat = LevelLighting.getSeaFloat("_Shininess");
        Color seaColor = LevelLighting.getSeaColor("_SpecularColor");
        ERenderMode renderMode = GraphicsSettings.renderMode;
        GraphicsSettings.renderMode = ERenderMode.FORWARD;
        GraphicsSettings.apply("capturing satellite");
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = Palette.AMBIENT;
        RenderSettings.ambientEquatorColor = Palette.AMBIENT;
        RenderSettings.ambientGroundColor = Palette.AMBIENT;
        LevelLighting.setSeaFloat("_Shininess", 500f);
        LevelLighting.setSeaColor("_SpecularColor", Color.black);
        QualitySettings.lodBias = float.MaxValue;
        SDG.Unturned.Level.SetAllObjectsAndTreesActiveForSatelliteCapture();
        //Level.onSatellitePreCapture?.Invoke();
        InvokeStaticEvent(typeof(SDG.Unturned.Level), "onSatellitePreCapture");
        SDG.Unturned.Level.satelliteCaptureCamera.Render();
        //Level.onSatellitePostCapture?.Invoke();
        InvokeStaticEvent(typeof(SDG.Unturned.Level), "onSatellitePostCapture");
        SDG.Unturned.Level.RestorePreCaptureState();
        GraphicsSettings.renderMode = renderMode;
        GraphicsSettings.apply("finished capturing satellite");
        RenderSettings.fog = fog;
        RenderSettings.ambientMode = ambientMode;
        RenderSettings.ambientSkyColor = ambientSkyColor;
        RenderSettings.ambientEquatorColor = ambientEquatorColor;
        RenderSettings.ambientGroundColor = ambientGroundColor;
        LevelLighting.setSeaFloat("_Shininess", seaFloat);
        LevelLighting.setSeaColor("_SpecularColor", seaColor);
        QualitySettings.lodBias = lodBias;
        RenderTexture temporary2 = RenderTexture.GetTemporary(width, height);
        #region Shader Performance Patch
        bool shouldCPUWriteAlpha = true;
        if (ExtensionManager.TryGetInstance(out MapPerformanceExtension? mapPerformanceExtension) &&
            mapPerformanceExtension.SatelliteImageShader != null)
        {
            Graphics.Blit(temporary, temporary2, mapPerformanceExtension.SatelliteImageShader);
            shouldCPUWriteAlpha = false; // SatelliteImageShader has already applied this
        }
        else
        {
            Graphics.Blit(temporary, temporary2);
        }
        #endregion
        RenderTexture.ReleaseTemporary(temporary);
        RenderTexture.active = temporary2;
        Texture2D texture2D = new Texture2D(width, height);
        texture2D.name = "Satellite";
        texture2D.hideFlags = HideFlags.HideAndDontSave;
        texture2D.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
        RenderTexture.ReleaseTemporary(temporary2);
        if (shouldCPUWriteAlpha)
        {
            for (int i = 0; i < texture2D.width; i++)
            {
                for (int j = 0; j < texture2D.height; j++)
                {
                    Color pixel = texture2D.GetPixel(i, j);
                    if (pixel.a < 1f)
                    {
                        pixel.a = 1f;
                        texture2D.SetPixel(i, j, pixel);
                    }
                }
            }
        }

        texture2D.Apply();
        byte[] bytes = texture2D.EncodeToPNG();
        ReadWrite.writeBytes(SDG.Unturned.Level.info.path + "/Map.png", useCloud: false, usePath: false, bytes);
        Object.DestroyImmediate(texture2D);

        return false;
    }

    [HarmonyPatch(typeof(SDG.Unturned.Level), "CaptureChartImage")]
    [HarmonyPrefix]
    [UsedImplicitly]
    private static bool CaptureChartImage()
    {
        Bundle bundle = Bundles.getBundle(SDG.Unturned.Level.info.path + "/Charts.unity3d", prependRoot: false);
        if (bundle == null)
        {
            UnturnedLog.error("Unable to load chart colors");
            return true;
        }

        Stopwatch stopwatch = new();
        stopwatch.Start();

        Texture2D heightStrip = bundle.load<Texture2D>("Height_Strip");
        Texture2D layerStrip = bundle.load<Texture2D>("Layer_Strip");
        bundle.unload();
        if (heightStrip == null || layerStrip == null)
        {
            UnturnedLog.error("Unable to find height and layer strip textures");
            return true;
        }

        CartographyVolume mainVolume = VolumeManager<CartographyVolume, CartographyVolumeManager>.Get().GetMainVolume();
        float terrainMinHeight;
        float terrainMaxHeight;
        int imageWidth;
        int imageHeight;
        float captureWidth;
        float captureHeight;
        if (mainVolume != null)
        {
            mainVolume.GetSatelliteCaptureTransform(out Vector3 position, out Quaternion rotation);
            SDG.Unturned.Level.satelliteCaptureTransform.SetPositionAndRotation(position, rotation);
            Bounds bounds = mainVolume.CalculateWorldBounds();
            terrainMinHeight = bounds.min.y;
            terrainMaxHeight = bounds.max.y;
            Vector3 vector = mainVolume.CalculateLocalBounds().size;
            imageWidth = Mathf.CeilToInt(vector.x);
            imageHeight = Mathf.CeilToInt(vector.z);
            #region Chart Dimensions Patch
            if (ExtensionManager.TryGetInstance(out MapResolutionExtension? mapResolutionExtension) && mapResolutionExtension != null &&
                mapResolutionExtension.ShouldModifyResolution)
            {
                int? multiplier = mapResolutionExtension.Multiplier;
                MapResolution defaultResolution = new((uint)imageWidth, (uint)imageHeight);
                MapResolution customResolution = mapResolutionExtension.CustomResolution;

                imageWidth = (int)(
                    customResolution.Width > 0 ? customResolution.Width :
                    customResolution.Height > 0 ? customResolution.GetAspectWidth(defaultResolution) :
                    defaultResolution.Width);
                imageHeight = (int)(
                    customResolution.Height > 0 ? customResolution.Height :
                    customResolution.Width > 0 ? customResolution.GetAspectHeight(defaultResolution) :
                    defaultResolution.Height);

                if (multiplier != null)
                {
                    imageWidth *= multiplier.Value;
                    imageHeight *= multiplier.Value;
                }

                mapResolutionExtension.ResetCustomResolution();
            }
            #endregion

            captureWidth = vector.x;
            captureHeight = vector.z;
        }
        else
        {
            imageWidth = SDG.Unturned.Level.size;
            imageHeight = SDG.Unturned.Level.size;
            #region Chart Dimensions Patch
            if (ExtensionManager.TryGetInstance(out MapResolutionExtension? mapResolutionExtension) && mapResolutionExtension != null &&
                mapResolutionExtension.ShouldModifyResolution)
            {
                int? multiplier = mapResolutionExtension.Multiplier;
                MapResolution defaultResolution = new((uint)imageWidth, (uint)imageHeight);
                MapResolution customResolution = mapResolutionExtension.CustomResolution;

                imageWidth = (int)(
                    customResolution.Width > 0 ? customResolution.Width :
                    customResolution.Height > 0 ? customResolution.GetAspectWidth(defaultResolution) :
                    defaultResolution.Width);
                imageHeight = (int)(
                    customResolution.Height > 0 ? customResolution.Height :
                    customResolution.Width > 0 ? customResolution.GetAspectHeight(defaultResolution) :
                    defaultResolution.Height);

                if (multiplier != null)
                {
                    imageWidth *= multiplier.Value;
                    imageHeight *= multiplier.Value;
                }

                mapResolutionExtension.ResetCustomResolution();
            }
            #endregion

            captureWidth = SDG.Unturned.Level.size - SDG.Unturned.Level.border * 2f;
            captureHeight = SDG.Unturned.Level.size - SDG.Unturned.Level.border * 2f;
            SDG.Unturned.Level.satelliteCaptureTransform.position = new Vector3(0f, 1028f, 0f);
            SDG.Unturned.Level.satelliteCaptureTransform.rotation = Quaternion.Euler(90f, 0f, 0f);
            terrainMinHeight = WaterVolumeManager.worldSeaLevel;
            terrainMaxHeight = SDG.Unturned.Level.TERRAIN;
        }

        Texture2D texture2D = new Texture2D(imageWidth, imageHeight);
        texture2D.name = "Chart";
        texture2D.hideFlags = HideFlags.HideAndDontSave;
        GameObject terrainGO = new GameObject();
        terrainGO.layer = 20;
        #region Chart Performance Patch
        if (ExtensionManager.TryGetInstance<MapPerformanceExtension>(out _))
        {
            // Only toggle chart relevant objects/trees, skip SMALL/DECAL/NPC/skybox/renderers as they aren't capture by the chart
            List<(GameObject GameObject, bool OriginalActive)> toggledGameObjects = new(4096);
            for (byte rx = 0; rx < Regions.WORLD_SIZE; rx++)
            {
                for (byte ry = 0; ry < Regions.WORLD_SIZE; ry++)
                {
                    List<LevelObject> regionObjects = LevelObjects.objects[rx, ry];
                    for (int i = 0; i < regionObjects.Count; i++)
                    {
                        LevelObject levelObject = regionObjects[i];
                        Transform? objTransform = levelObject.transform;
                        if (objTransform == null)
                        {
                            continue;
                        }

                        ObjectAsset? asset = levelObject.asset;
                        if (asset != null && (asset.type == EObjectType.SMALL || asset.type == EObjectType.DECAL || asset.type == EObjectType.NPC))
                        {
                            continue;
                        }

                        bool shouldBeActive = asset != null && !asset.ShouldExcludeFromSatelliteCapture && asset.chart != EObjectChart.IGNORE;
                        GameObject objGo = objTransform.gameObject;
                        if (objGo.activeSelf != shouldBeActive)
                        {
                            toggledGameObjects.Add((objGo, !shouldBeActive));
                            objGo.SetActive(shouldBeActive);
                        }
                    }
                }
            }

            List<ResourceSpawnpoint> allTrees = new(4096);
            LevelGround.GatherAllTrees(allTrees);
            for (int i = 0; i < allTrees.Count; i++)
            {
                ResourceSpawnpoint tree = allTrees[i];
                Transform? model = tree.model;
                if (model == null)
                {
                    continue;
                }

                ResourceAsset? asset = tree.asset;
                bool shouldBeActive = asset != null && asset.holidayRestriction == ENPCHoliday.NONE && asset.chart != EObjectChart.IGNORE;
                GameObject treeGo = model.gameObject;
                if (treeGo.activeSelf != shouldBeActive)
                {
                    toggledGameObjects.Add((treeGo, !shouldBeActive));
                    treeGo.SetActive(shouldBeActive);
                }
            }
            // Could be GetPixelData<Color32>() to be even faster but I am not sure if all textures will support that
            Color[] heightPixels = heightStrip.GetPixels();
            Color[] layerPixels = layerStrip.GetPixels();

            int totalPixels = imageWidth * imageHeight;
            Color[] pixels = new Color[totalPixels];

            // Snapshot water volumes into thread safe structs to avoid native transform calls per pixel
            List<WaterVolumeData> waterVolumeList = new();
            foreach (VolumeBase volumeBase in WaterVolumeManager.Get().EnumerateAllVolumes())
            {
                if (volumeBase is WaterVolume volume)
                {
                    waterVolumeList.Add(new WaterVolumeData(volume));
                }
            }
            WaterVolumeData[] waterVolumes = waterVolumeList.ToArray();

            // Yes, this is faster because Unturned does has to loop through every object in a region when finding the ObjectAsset so caching is really helpful for Big Objects
            Dictionary<Transform, ObjectAsset?> transformObjectAsset = new(4096);
            Dictionary<Transform, ResourceAsset?> transformResourceAsset = new(4096); // Seems to also be faster
            Dictionary<Transform, Road?> transformRoad = new(256);

            const int RayBatchSize = 262144;
            NativeArray<int> pixelIndices = new(totalPixels, Allocator.TempJob);
            for (int i = 0; i < totalPixels; i++)
            {
                pixelIndices[i] = i;
            }

            NativeArray<RaycastCommand> commands = new(RayBatchSize, Allocator.TempJob);
            NativeArray<RaycastHit> results = new(RayBatchSize, Allocator.TempJob);
            try
            {
                Matrix4x4 matrix = SDG.Unturned.Level.satelliteCaptureTransform.localToWorldMatrix;
                float invImageWidth = 1f / imageWidth;
                float invImageHeight = 1f / imageHeight;
                QueryParameters chartQuery = new(RayMasks.CHART);
                (float OffsetX, float OffsetY)[] sampleOffsets =
                [
                    (0.25f, 0.25f),
                    (0.25f, 0.75f),
                    (0.75f, 0.25f),
                    (0.75f, 0.75f)
                ];

                for (int s = 0; s < sampleOffsets.Length; s++)
                {
                    (float offsetX, float offsetY) = sampleOffsets[s];
                    for (int startIndex = 0; startIndex < totalPixels; startIndex += RayBatchSize)
                    {
                        int batchCount = Math.Min(RayBatchSize, totalPixels - startIndex);
                        NativeArray<RaycastCommand> commandsSub = commands.GetSubArray(0, batchCount);
                        NativeArray<RaycastHit> resultsSub = results.GetSubArray(0, batchCount);

                        CreateRaycastsJob createCommandsJob = new()
                        {
                            PixelIndices = pixelIndices,
                            Commands = commandsSub,
                            StartIndex = startIndex,
                            ImageWidth = imageWidth,
                            InvImageWidth = invImageWidth,
                            InvImageHeight = invImageHeight,
                            CaptureWidth = captureWidth,
                            CaptureHeight = captureHeight,
                            LocalToWorldMatrix = matrix,
                            Query = chartQuery,
                            OffsetX = offsetX,
                            OffsetY = offsetY
                        };

                        JobHandle createHandle = createCommandsJob.Schedule(batchCount, 256);
                        RaycastCommand.ScheduleBatch(commandsSub, resultsSub, 256, createHandle).Complete();

                        for (int i = 0; i < batchCount; i++)
                        {
                            RaycastHit hit = resultsSub[i];
                            int pixelIndex = startIndex + i;
                            pixels[pixelIndex] += GetColorFromHit(ref hit) * 0.25f;
                        }
                    }
                }

                for (int i = 0; i < totalPixels; i++)
                {
                    pixels[i].a = 1f;
                }
                texture2D.SetPixels(pixels);
            }
            finally
            {
                pixelIndices.Dispose();
                commands.Dispose();
                results.Dispose();
                for (int i = 0; i < toggledGameObjects.Count; i++)
                {
                    (GameObject go, bool originalActive) = toggledGameObjects[i];
                    go.SetActive(originalActive);
                }
            }

            Color GetColorFromHit(ref RaycastHit hit)
            {
                EObjectChart objectChart = GetObjectChartFromHit(ref hit);

                Transform? transform = hit.transform;
                Vector3 point = hit.point;
                int layerIndex = LayerMasks.GROUND;
                if (transform != null) layerIndex = transform.gameObject.layer;
                else point.y = LevelGround.getHeight(point);

                switch (objectChart)
                {
                    case EObjectChart.GROUND:
                        layerIndex = LayerMasks.GROUND;
                        break;
                    case EObjectChart.HIGHWAY:
                        layerIndex = 0;
                        break;
                    case EObjectChart.ROAD:
                        layerIndex = 1;
                        break;
                    case EObjectChart.STREET:
                        layerIndex = 2;
                        break;
                    case EObjectChart.PATH:
                        layerIndex = 3;
                        break;
                    case EObjectChart.LARGE:
                        layerIndex = 15;
                        break;
                    case EObjectChart.MEDIUM:
                        layerIndex = 16;
                        break;
                    case EObjectChart.CLIFF:
                        layerIndex = 4;
                        break;
                    case EObjectChart.WATER:
                        return heightPixels[0];
                }

                if (layerIndex == LayerMasks.GROUND)
                {
                    for (int v = 0; v < waterVolumes.Length; v++)
                    {
                        WaterVolumeData volume = waterVolumes[v];
                        if (point.x < volume.BoundsMin.x || point.x > volume.BoundsMax.x ||
                            point.y < volume.BoundsMin.y || point.y > volume.BoundsMax.y ||
                            point.z < volume.BoundsMin.z || point.z > volume.BoundsMax.z)
                        {
                            continue;
                        }

                        if (volume.IsSphere)
                        {
                            float dx = point.x - volume.Center.x;
                            float dy = point.y - volume.Center.y;
                            float dz = point.z - volume.Center.z;
                            if (dx * dx + dy * dy + dz * dz < volume.SqrRadius)
                            {
                                return heightPixels[0];
                            }
                        }
                        else
                        {
                            Vector3 localPos = volume.WorldToLocal.MultiplyPoint3x4(point);
                            if (Math.Abs(localPos.x) < 0.5f && Math.Abs(localPos.y) < 0.5f && Math.Abs(localPos.z) < 0.5f)
                            {
                                return heightPixels[0];
                            }
                        }
                    }

                    float num4 = Mathf.InverseLerp(terrainMinHeight, terrainMaxHeight, point.y);
                    return heightPixels[(int)(num4 * (float)(heightStrip.width - 1)) + 1];
                }

                return layerPixels[layerIndex];
            }

            EObjectChart GetObjectChartFromHit(ref RaycastHit hit)
            {
                EObjectChart objectChart = EObjectChart.NONE;
                Transform? transform = hit.transform;
                if (transform == null) return objectChart;
                
                Transform root = transform.root;
                if (!transformObjectAsset.TryGetValue(root, out ObjectAsset? objectAsset))
                {
                    objectAsset = LevelObjects.getAsset(transform);
                    transformObjectAsset.Add(root, objectAsset);
                }
                if (objectAsset != null) objectChart = objectAsset.chart;
                else
                {
                    if (!transformResourceAsset.TryGetValue(root, out ResourceAsset? resourceAsset))
                    {
                        resourceAsset = LevelGround.FindResourceSpawnpointByTransform(transform)?.asset;
                        transformResourceAsset.Add(root, resourceAsset);
                    }
                    if (resourceAsset != null) objectChart = resourceAsset.chart;
                    else if (transform.gameObject.layer == LayerMasks.ENVIRONMENT)
                    {
                        if (!transformRoad.TryGetValue(root, out Road? road))
                        {
                            road = LevelRoads.FindRoadByRootTransform(root);
                            transformRoad.Add(root, road);
                        }
                        if (road != null) objectChart = road.GetChartMode();
                    }
                }

                if (objectChart == EObjectChart.IGNORE)
                {
                    SDG.Unturned.Level.FindChartHit(hit.point + new Vector3(0f, -0.01f, 0f), out objectChart, out hit);
                }

                return objectChart;
            }
        }
        else
        {
            SDG.Unturned.Level.SetAllObjectsAndTreesActiveForSatelliteCapture();
            for (int i = 0; i < imageWidth; i++)
            {
                for (int j = 0; j < imageHeight; j++)
                {
                    Color color = GetColor((float)i + 0.25f, (float)j + 0.25f) * 0.25f + GetColor((float)i + 0.25f, (float)j + 0.75f) * 0.25f +
                                  GetColor((float)i + 0.75f, (float)j + 0.25f) * 0.25f + GetColor((float)i + 0.75f, (float)j + 0.75f) * 0.25f;
                    color.a = 1f;
                    texture2D.SetPixel(i, j, color);
                }
            }
            SDG.Unturned.Level.RestorePreCaptureState();
        }
        #endregion

        texture2D.Apply();
        byte[] bytes = texture2D.EncodeToPNG();
        ReadWrite.writeBytes(SDG.Unturned.Level.info.path + "/Chart.png", useCloud: false, usePath: false, bytes);
        Object.DestroyImmediate(texture2D);
        
        stopwatch.Stop();
        UnturnedLog.info($"[Chart] Unity.mathematics use: {stopwatch.ElapsedMilliseconds} ms");

        Color GetColor(float x, float y)
        {
            float normalizedX = x / (float)imageWidth;
            float normalizedY = y / (float)imageHeight;
            Vector3 localPosition = new Vector3((normalizedX - 0.5f) * captureWidth, (normalizedY - 0.5f) * captureHeight, 0f);
            Vector3 worldPosition = SDG.Unturned.Level.satelliteCaptureTransform.TransformPoint(localPosition);
            SDG.Unturned.Level.FindChartHit(worldPosition, out EObjectChart chart, out RaycastHit hit);
            Transform transform = hit.transform;
            Vector3 point = hit.point;
            if (transform == null)
            {
                transform = terrainGO.transform;
                point = worldPosition;
                point.y = LevelGround.getHeight(worldPosition);
            }

            int layer = transform.gameObject.layer;
            switch (chart)
            {
                case EObjectChart.GROUND:
                    layer = LayerMasks.GROUND;
                    break;
                case EObjectChart.HIGHWAY:
                    layer = 0;
                    break;
                case EObjectChart.ROAD:
                    layer = 1;
                    break;
                case EObjectChart.STREET:
                    layer = 2;
                    break;
                case EObjectChart.PATH:
                    layer = 3;
                    break;
                case EObjectChart.LARGE:
                    layer = LayerMasks.LARGE;
                    break;
                case EObjectChart.MEDIUM:
                    layer = LayerMasks.MEDIUM;
                    break;
                case EObjectChart.CLIFF:
                    layer = 4;
                    break;
            }

            if (chart == EObjectChart.WATER)
            {
                return heightStrip.GetPixel(0, 0);
            }

            if (layer == LayerMasks.GROUND)
            {
                if (WaterUtility.isPointUnderwater(point))
                {
                    return heightStrip.GetPixel(0, 0);
                }

                float sample = Mathf.InverseLerp(terrainMinHeight, terrainMaxHeight, point.y);
                return heightStrip.GetPixel((int)(sample * (float)(heightStrip.width - 1)) + 1, 0);
            }

            return layerStrip.GetPixel(layer, 0);
        }

        return false;
    }

    private static void InvokeStaticEvent(Type classType, string eventName)
    {
        try
        {
            if (classType == null) return;
            FieldInfo? eventField = classType.GetField(eventName, BindingFlags.Static | BindingFlags.NonPublic);
            if (eventField == null) return;
            Delegate eventDelegate = (Delegate)eventField.GetValue(null);

            eventDelegate?.DynamicInvoke();
        }
        catch (Exception ex)
        {
            UnturnedLog.error($"Error invoking event '{eventName}': {ex.Message}");
        }
    }
}