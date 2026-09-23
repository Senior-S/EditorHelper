using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using SDG.Unturned;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityMeshSimplifier;

public static class EditorHelper2CompoundBuilder
{
    private const string GeneratedRoot = "Assets/EditorHelper2Generated";
    private static readonly Vector3[] HiddenFaceSampleWeights =
    {
        new Vector3(1f / 3f, 1f / 3f, 1f / 3f),
        new Vector3(0.8f, 0.1f, 0.1f),
        new Vector3(0.1f, 0.8f, 0.1f),
        new Vector3(0.1f, 0.1f, 0.8f),
        new Vector3(0.98f, 0.01f, 0.01f),
        new Vector3(0.01f, 0.98f, 0.01f),
        new Vector3(0.01f, 0.01f, 0.98f),
        new Vector3(0.495f, 0.495f, 0.01f),
        new Vector3(0.495f, 0.01f, 0.495f),
        new Vector3(0.01f, 0.495f, 0.495f)
    };
    public static void Build()
    {
        try
        {
            string outputPath = GetArgument("-compoundOutput");
            string bundleName = GetArgument("-compoundBundleName");
            string assetGuid = GetArgument("-compoundAssetGuid");
            bool remove = bool.Parse(GetArgument("-compoundRemove"));
            PlayerSettings.colorSpace = (ColorSpace)Enum.Parse(typeof(ColorSpace), GetArgument("-compoundColorSpace"));
            string inputPath = remove ? null : GetArgument("-compoundInput");
            if (!remove) ImportGameShaders(GetArgument("-compoundGamePath"), File.ReadAllLines(Path.Combine(inputPath, "shaders.txt")));
            string objectName = remove ? null : GetArgument("-compoundObjectName");
            string objectTag = remove ? null : GetArgument("-compoundObjectTag");
            int objectLayer = remove ? 0 : int.Parse(GetArgument("-compoundObjectLayer"));
            string colliderType = remove ? null : GetArgument("-compoundCollider");
            bool walkableRamp = !remove && bool.Parse(GetArgument("-compoundWalkableRamp"));
            int distanceLodCount = remove ? 0 : int.Parse(GetArgument("-compoundLodCount"));
            bool exportUnityPackage = !remove && bool.Parse(GetArgument("-compoundExportUnityPackage"));

            PhysicMaterial physicsMaterial = null;
            string physicsMaterialName = null;
            if (!remove)
            {
                using (FileStream stream = File.OpenRead(Path.Combine(inputPath, "physics_material.bin")))
                using (BinaryReader reader = new BinaryReader(stream))
                {
                    if (reader.ReadBoolean())
                    {
                        physicsMaterialName = reader.ReadString();
                        physicsMaterial = new PhysicMaterial(physicsMaterialName)
                        {
                            dynamicFriction = reader.ReadSingle(),
                            staticFriction = reader.ReadSingle(),
                            bounciness = reader.ReadSingle(),
                            frictionCombine = (PhysicMaterialCombine)reader.ReadInt32(),
                            bounceCombine = (PhysicMaterialCombine)reader.ReadInt32()
                        };
                    }
                }
            }

            string mapRootName = Path.GetFileNameWithoutExtension(bundleName);
            string bundleRoot = GeneratedRoot + "/" + mapRootName + "/Bundles";
            string objectsRoot = bundleRoot + "/Objects";
            string outputObjectsPath = Path.Combine(outputPath, "Objects");
            HashSet<string> outputObjectIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(outputObjectsPath))
            {
                foreach (string outputObjectFolder in Directory.GetDirectories(outputObjectsPath))
                {
                    outputObjectIds.Add(Path.GetFileName(outputObjectFolder));
                }
            }
            if (remove) outputObjectIds.Remove(assetGuid);

            if (Directory.Exists(objectsRoot))
            {
                foreach (string cachedObjectFolder in Directory.GetDirectories(objectsRoot))
                {
                    string cachedObjectId = Path.GetFileName(cachedObjectFolder);
                    if (!outputObjectIds.Contains(cachedObjectId) && (!remove || !cachedObjectId.Equals(assetGuid, StringComparison.OrdinalIgnoreCase)))
                    {
                        AssetDatabase.DeleteAsset(cachedObjectFolder.Replace('\\', '/'));
                    }
                }
            }
            foreach (string outputObjectId in outputObjectIds)
            {
                string cachedObjectFolder = objectsRoot + "/" + outputObjectId;
                if (!File.Exists(cachedObjectFolder + "/Object.prefab") ||
                    !File.Exists(cachedObjectFolder + "/Nav.prefab"))
                {
                    throw new InvalidOperationException(
                        $"The local compound object build cache is missing object {outputObjectId}. The existing map masterbundle was left unchanged.");
                }
            }

            string objectFolder = objectsRoot + "/" + assetGuid;
            string prefabPath = objectFolder + "/Object.prefab";
            string navPrefabPath = objectFolder + "/Nav.prefab";
            Mesh mesh = null;
            int hiddenTriangleCount = 0;
            int finalTriangleCount = 0;
            int expectedLodCount = 0;
            int expectedLightCount = 0;
            int expectedLightLodCount = 0;
            if (!remove)
            {
                if (AssetDatabase.IsValidFolder(objectFolder)) AssetDatabase.DeleteAsset(objectFolder);
                Directory.CreateDirectory(objectFolder);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                if (physicsMaterial != null)
                {
                    AssetDatabase.CreateAsset(physicsMaterial, objectFolder + "/Physics Material.physicMaterial");
                    physicsMaterial.name = physicsMaterialName;
                    EditorUtility.SetDirty(physicsMaterial);
                }

                LodAssets[] lodAssets = new LodAssets[distanceLodCount + 1];
                Material[] sharedMaterialAssets = null;
                for (int lodIndex = 0; lodIndex < lodAssets.Length; lodIndex++)
                {
                    string inputFileName = lodIndex == 0 ? "compound.bin" : "compound_lod" + lodIndex + ".bin";
                    lodAssets[lodIndex] = BuildLodAssets(
                        Path.Combine(inputPath, inputFileName),
                        inputPath,
                        objectFolder,
                        objectName,
                        lodIndex,
                        lodIndex == 0 ? int.MaxValue : Math.Max(4, lodAssets[0].triangleCount * (lodIndex == 1 ? 50 : 20) / 100),
                        ref sharedMaterialAssets);
                }
                mesh = lodAssets[0].mesh;
                hiddenTriangleCount = lodAssets[0].hiddenTriangleCount;
                finalTriangleCount = lodAssets[0].triangleCount;
                expectedLodCount = lodAssets.Length;

                UnityEngine.Object tagManagerAsset = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0];
                SerializedObject tagManager = new SerializedObject(tagManagerAsset);
                SerializedProperty tags = tagManager.FindProperty("tags");
                string[] requiredTags = { objectTag, "Navmesh" };
                foreach (string requiredTag in requiredTags)
                {
                    bool hasTag = false;
                    for (int index = 0; index < tags.arraySize; index++)
                    {
                        if (tags.GetArrayElementAtIndex(index).stringValue == requiredTag)
                        {
                            hasTag = true;
                            break;
                        }
                    }
                    if (!hasTag)
                    {
                        tags.InsertArrayElementAtIndex(tags.arraySize);
                        tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = requiredTag;
                    }
                }
                tagManager.FindProperty("layers").GetArrayElementAtIndex(objectLayer).stringValue = objectTag;
                tagManager.FindProperty("layers").GetArrayElementAtIndex(22).stringValue = "Navmesh";
                tagManager.ApplyModifiedPropertiesWithoutUndo();

                GameObject root = new GameObject("Object");
                root.transform.localRotation = Quaternion.identity;
                Renderer[] lodRenderers = new Renderer[lodAssets.Length];
                for (int lodIndex = 0; lodIndex < lodAssets.Length; lodIndex++)
                {
                    GameObject model = new GameObject("Model_" + lodIndex);
                    model.transform.SetParent(root.transform, false);
                    model.AddComponent<MeshFilter>().sharedMesh = lodAssets[lodIndex].mesh;
                    MeshRenderer renderer = model.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials = lodAssets[lodIndex].materials;
                    model.tag = objectTag;
                    model.layer = objectLayer;
                    model.isStatic = true;
                    lodRenderers[lodIndex] = renderer;
                }
                float[] transitionHeights = distanceLodCount switch
                {
                    0 => new[] { 0.03f },
                    1 => new[] { 0.3f, 0.03f },
                    2 => new[] { 0.3f, 0.1f, 0.03f },
                    _ => throw new InvalidOperationException("Unsupported distance LOD count: " + distanceLodCount)
                };
                LOD[] lods = new LOD[lodAssets.Length];
                for (int lodIndex = 0; lodIndex < lods.Length; lodIndex++)
                {
                    lods[lodIndex] = new LOD(transitionHeights[lodIndex], new[] { lodRenderers[lodIndex] });
                }
                LODGroup lodGroup = root.AddComponent<LODGroup>();
                lodGroup.fadeMode = LODFadeMode.None;
                lodGroup.SetLODs(lods);
                lodGroup.RecalculateBounds();
                if (colliderType == "Mesh")
                {
                    MeshCollider meshCollider = root.AddComponent<MeshCollider>();
                    meshCollider.sharedMesh = mesh;
                    meshCollider.sharedMaterial = physicsMaterial;
                }
                else if (colliderType == "Box")
                {
                    BoxCollider boxCollider = root.AddComponent<BoxCollider>();
                    boxCollider.center = mesh.bounds.center;
                    boxCollider.size = mesh.bounds.size;
                    boxCollider.sharedMaterial = physicsMaterial;
                }
                else
                {
                    throw new InvalidOperationException("Unsupported compound collider type: " + colliderType);
                }
                root.tag = objectTag;
                root.layer = objectLayer;
                root.isStatic = true;
                expectedLightCount = BuildLights(inputPath, objectFolder, root, objectTag, objectLayer, out expectedLightLodCount);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                UnityEngine.Object.DestroyImmediate(root);

                GameObject nav = new GameObject("Nav");
                Collider navCollider;
                if (walkableRamp)
                {
                    Mesh navRampMesh = BuildWalkableRampMesh(mesh.bounds);
                    AssetDatabase.CreateAsset(navRampMesh, objectFolder + "/Nav_Ramp.asset");
                    MeshCollider navMeshCollider = nav.AddComponent<MeshCollider>();
                    navMeshCollider.sharedMesh = navRampMesh;
                    navCollider = navMeshCollider;
                }
                else if (colliderType == "Mesh")
                {
                    MeshCollider navMeshCollider = nav.AddComponent<MeshCollider>();
                    navMeshCollider.sharedMesh = mesh;
                    navCollider = navMeshCollider;
                }
                else
                {
                    BoxCollider navBoxCollider = nav.AddComponent<BoxCollider>();
                    navBoxCollider.center = mesh.bounds.center;
                    navBoxCollider.size = mesh.bounds.size;
                    navCollider = navBoxCollider;
                }
                navCollider.sharedMaterial = physicsMaterial;
                nav.tag = "Navmesh";
                nav.layer = 22;
                nav.isStatic = true;
                PrefabUtility.SaveAsPrefabAsset(nav, navPrefabPath);
                UnityEngine.Object.DestroyImmediate(nav);
                AssetDatabase.SaveAssets();
                outputObjectIds.Add(assetGuid);
            }

            Directory.CreateDirectory(outputPath);
            if (exportUnityPackage)
            {
                string packageOutputPath = Path.Combine(outputPath, "UnityPackages");
                Directory.CreateDirectory(packageOutputPath);
                AssetDatabase.ExportPackage(
                    objectFolder,
                    Path.Combine(packageOutputPath, assetGuid + "_" + objectName + ".unitypackage"),
                    ExportPackageOptions.Recurse);
            }

            BuildTarget[] targets =
            {
                BuildTarget.StandaloneWindows64,
                BuildTarget.StandaloneLinux64,
                BuildTarget.StandaloneOSX
            };

            string[] platformBundleNames =
            {
                bundleName,
                Path.GetFileNameWithoutExtension(bundleName) + "_linux" + Path.GetExtension(bundleName),
                Path.GetFileNameWithoutExtension(bundleName) + "_mac" + Path.GetExtension(bundleName)
            };

            BuildAssetBundleOptions options = BuildAssetBundleOptions.DisableLoadAssetByFileName |
                                              BuildAssetBundleOptions.DisableLoadAssetByFileNameWithExtension;
            List<string> bundleAssetNames = new List<string>(outputObjectIds.Count * 2);
            foreach (string outputObjectId in outputObjectIds)
            {
                string objectPrefabPath = objectsRoot + "/" + outputObjectId + "/Object.prefab";
                string normalizedObjectPrefabPath = objectPrefabPath.Replace('\\', '/');
                string normalizedNavPrefabPath = objectsRoot + "/" + outputObjectId + "/Nav.prefab";
                if (!File.Exists(normalizedObjectPrefabPath) || !File.Exists(normalizedNavPrefabPath))
                {
                    throw new InvalidOperationException("Missing cached Object or Nav prefab for " + outputObjectId);
                }
                bundleAssetNames.Add(normalizedObjectPrefabPath);
                bundleAssetNames.Add(normalizedNavPrefabPath);
            }
            bundleAssetNames.Sort(StringComparer.OrdinalIgnoreCase);
            if (bundleAssetNames.Count == 0)
            {
                foreach (string platformBundleName in platformBundleNames)
                {
                    string platformBundlePath = Path.Combine(outputPath, platformBundleName);
                    if (File.Exists(platformBundlePath)) File.Delete(platformBundlePath);
                    if (File.Exists(platformBundlePath + ".manifest")) File.Delete(platformBundlePath + ".manifest");
                }
                string hashPath = Path.Combine(outputPath, platformBundleNames[0] + ".hash");
                if (File.Exists(hashPath)) File.Delete(hashPath);
                DeleteBuildMetadata(outputPath, platformBundleNames);
                if (AssetDatabase.IsValidFolder(objectFolder)) AssetDatabase.DeleteAsset(objectFolder);
                File.WriteAllLines(Path.Combine(outputPath, "build.complete"), new[] { Application.unityVersion, "0", "0", "0" });
                EditorApplication.Exit(0);
                return;
            }
            int[] buildOrder = { 1, 2, 0 };
            foreach (int index in buildOrder)
            {
                AssetBundleBuild build = new AssetBundleBuild
                {
                    assetBundleName = platformBundleNames[index],
                    assetNames = bundleAssetNames.ToArray()
                };
                AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(outputPath, new[] { build }, options, targets[index]);
                if (manifest == null || !File.Exists(Path.Combine(outputPath, platformBundleNames[index])))
                {
                    throw new InvalidOperationException("Unity failed to build " + targets[index] + " asset bundle");
                }
                if (index == 0)
                {
                    AssetBundle verificationBundle = AssetBundle.LoadFromFile(Path.Combine(outputPath, platformBundleNames[index]));
                    if (verificationBundle == null)
                    {
                        throw new InvalidOperationException("Unity could not reopen the generated Windows asset bundle");
                    }
                    GameObject verificationPrefab = verificationBundle.LoadAsset<GameObject>(prefabPath);
                    if (remove)
                    {
                        if (verificationPrefab != null)
                        {
                            verificationBundle.Unload(true);
                            throw new InvalidOperationException("The rebuilt masterbundle still contains removed object " + assetGuid);
                        }
                        verificationBundle.Unload(true);
                        continue;
                    }
                    if (verificationPrefab == null)
                    {
                        verificationBundle.Unload(true);
                        throw new InvalidOperationException("The generated Windows asset bundle does not contain " + prefabPath);
                    }
                    if (verificationPrefab.tag != objectTag || verificationPrefab.layer != objectLayer)
                    {
                        verificationBundle.Unload(true);
                        throw new InvalidOperationException("The generated Object prefab has an incorrect tag or layer");
                    }
                    if (Quaternion.Angle(verificationPrefab.transform.localRotation, Quaternion.identity) > 0.01f)
                    {
                        verificationBundle.Unload(true);
                        throw new InvalidOperationException("The generated Object prefab has an incorrect rotation");
                    }
                    LODGroup verificationLodGroup = verificationPrefab.GetComponent<LODGroup>();
                    if (verificationLodGroup == null || verificationLodGroup.GetLODs().Length != expectedLodCount)
                    {
                        verificationBundle.Unload(true);
                        throw new InvalidOperationException("The generated Object prefab has an incorrect LOD Group");
                    }
                    Collider verificationCollider = verificationPrefab.GetComponent<Collider>();
                    if ((colliderType == "Mesh" && !(verificationCollider is MeshCollider)) ||
                        (colliderType == "Box" && !(verificationCollider is BoxCollider)))
                    {
                        verificationBundle.Unload(true);
                        throw new InvalidOperationException("The generated Object prefab has an incorrect collider");
                    }
                    if (physicsMaterial != null && verificationCollider != null &&
                        (verificationCollider.sharedMaterial == null || verificationCollider.sharedMaterial.name != physicsMaterial.name))
                    {
                        verificationBundle.Unload(true);
                        throw new InvalidOperationException("The generated Object collider has an incorrect physics material");
                    }
                    GameObject verificationNav = verificationBundle.LoadAsset<GameObject>(navPrefabPath);
                    Collider verificationNavCollider = verificationNav == null ? null : verificationNav.GetComponent<Collider>();
                    MeshCollider verificationNavMeshCollider = verificationNavCollider as MeshCollider;
                    if (verificationNav == null || verificationNav.tag != "Navmesh" || verificationNav.layer != 22 ||
                        ((walkableRamp || colliderType == "Mesh") && verificationNavMeshCollider == null) ||
                        (!walkableRamp && colliderType == "Box" && !(verificationNavCollider is BoxCollider)) ||
                        (walkableRamp && (verificationNavMeshCollider.sharedMesh == null || verificationNavMeshCollider.sharedMesh.triangles.Length == 0)) ||
                        verificationNav.GetComponent<MeshRenderer>() != null ||
                        Quaternion.Angle(verificationNav.transform.localRotation, Quaternion.identity) > 0.01f)
                    {
                        verificationBundle.Unload(true);
                        throw new InvalidOperationException("The generated Nav prefab is invalid");
                    }
                    if (physicsMaterial != null && verificationNavCollider.sharedMaterial?.name != physicsMaterial.name)
                    {
                        verificationBundle.Unload(true);
                        throw new InvalidOperationException("The generated Nav collider has an incorrect physics material");
                    }
                    if (verificationPrefab.GetComponentsInChildren<Light>(true).Length != expectedLightCount)
                    {
                        verificationBundle.Unload(true);
                        throw new InvalidOperationException("The generated Object prefab has an incorrect light count");
                    }
                    if (verificationPrefab.GetComponentsInChildren<LightLOD>(true).Length != expectedLightLodCount)
                    {
                        verificationBundle.Unload(true);
                        throw new InvalidOperationException("The generated Object prefab has an incorrect LightLOD count");
                    }
                    verificationBundle.Unload(true);
                }
            }

            if (remove && AssetDatabase.IsValidFolder(objectFolder)) AssetDatabase.DeleteAsset(objectFolder);
            DeleteBuildMetadata(outputPath, platformBundleNames);
            WriteBundleHashes(outputPath, platformBundleNames);
            File.WriteAllLines(
                Path.Combine(outputPath, "build.complete"),
                new[]
                {
                    Application.unityVersion,
                    (mesh == null ? 0 : mesh.vertexCount).ToString(),
                    finalTriangleCount.ToString(),
                    hiddenTriangleCount.ToString()
                });
            EditorApplication.Exit(0);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorApplication.Exit(1);
        }
    }

    private static void ImportGameShaders(string gamePath, string[] shaderNames)
    {
        string packagePath = Path.Combine(gamePath, "Extras", "Sources", "ExampleAssets.unitypackage");
        FileInfo package = new FileInfo(packagePath);
        if (!package.Exists)
        {
            throw new FileNotFoundException("Unturned's shader source package is missing. Verify the game installation in Steam.", packagePath);
        }

        string stampPath = Path.GetFullPath("Library/EditorHelper2ShaderSources.txt");
        string stamp = package.FullName + "\n" + package.Length + "\n" + package.LastWriteTimeUtc.Ticks;
        const string shaderRoot = "Assets/Game/Sources/Shaders/";
        bool shadersAvailable = true;
        foreach (string shaderName in shaderNames)
        {
            if (Shader.Find(shaderName) == null) shadersAvailable = false;
        }
        if (File.Exists(stampPath) && File.ReadAllText(stampPath) == stamp && shadersAvailable) return;

        string extractionPath = Path.GetFullPath("Library/EditorHelper2ShaderSources_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(extractionPath);
        try
        {
            System.Diagnostics.ProcessStartInfo startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "tar",
                Arguments = "-xzf \"" + package.FullName + "\" -C \"" + extractionPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            using (System.Diagnostics.Process process = System.Diagnostics.Process.Start(startInfo))
            {
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0) throw new InvalidOperationException("Unable to extract Unturned shader sources: " + error);
            }

            int shaderCount = 0;
            foreach (string pathname in Directory.EnumerateFiles(extractionPath, "pathname", SearchOption.AllDirectories))
            {
                string assetPath = File.ReadAllText(pathname).Trim().Replace('\\', '/');
                string extension = Path.GetExtension(assetPath);
                if (!assetPath.StartsWith(shaderRoot, StringComparison.Ordinal) ||
                    (extension != ".shader" && extension != ".cginc" && extension != ".hlsl")) continue;
                string sourcePath = Path.Combine(Path.GetDirectoryName(pathname), "asset");
                if (extension == ".shader")
                {
                    System.Text.RegularExpressions.Match declaration = System.Text.RegularExpressions.Regex.Match(
                        File.ReadAllText(sourcePath), "\\bShader\\s+\"([^\"]+)\"");
                    if (!declaration.Success || (Array.IndexOf(shaderNames, declaration.Groups[1].Value) < 0 && !File.Exists(assetPath))) continue;
                }
                string targetPath = Path.GetFullPath(assetPath);
                if (!targetPath.StartsWith(Path.GetFullPath(shaderRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Shader source path is outside the shader directory: " + assetPath);

                Directory.CreateDirectory(Path.GetDirectoryName(targetPath));
                File.Copy(sourcePath, targetPath, true);
                shaderCount++;
            }
            if (shaderCount == 0) throw new InvalidDataException("Unturned's example asset package contains no shader sources.");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            File.WriteAllText(stampPath, stamp);
            Debug.Log("Imported " + shaderCount + " shader source files from " + packagePath);
        }
        finally
        {
            Directory.Delete(extractionPath, true);
        }
    }

    private static Mesh BuildWalkableRampMesh(Bounds bounds)
    {
        float height = bounds.size.y;
        float rampRun = height / Mathf.Sqrt(3f);
        Vector3 min = bounds.min;
        Vector3 max = bounds.max;
        Vector3[] vertices =
        {
            new Vector3(min.x - rampRun, min.y, min.z - rampRun),
            new Vector3(max.x + rampRun, min.y, min.z - rampRun),
            new Vector3(max.x + rampRun, min.y, max.z + rampRun),
            new Vector3(min.x - rampRun, min.y, max.z + rampRun),
            new Vector3(min.x, max.y, min.z),
            new Vector3(max.x, max.y, min.z),
            new Vector3(max.x, max.y, max.z),
            new Vector3(min.x, max.y, max.z)
        };
        int[] triangles =
        {
            0, 1, 2, 0, 2, 3,
            4, 6, 5, 4, 7, 6,
            0, 5, 1, 0, 4, 5,
            1, 6, 2, 1, 5, 6,
            2, 7, 3, 2, 6, 7,
            3, 4, 0, 3, 7, 4
        };
        Mesh rampMesh = new Mesh { name = "Walkable Nav Ramp" };
        rampMesh.vertices = vertices;
        rampMesh.triangles = triangles;
        rampMesh.RecalculateNormals();
        rampMesh.RecalculateBounds();
        return rampMesh;
    }

    private static int BuildLights(
        string inputPath,
        string objectFolder,
        GameObject root,
        string objectTag,
        int objectLayer,
        out int lightLodCount)
    {
        using FileStream stream = File.OpenRead(Path.Combine(inputPath, "lights.bin"));
        using BinaryReader reader = new BinaryReader(stream);
        int lightCount = reader.ReadInt32();
        lightLodCount = 0;
        string lightTextureFolder = objectFolder + "/Light Cookies";
        for (int lightIndex = 0; lightIndex < lightCount; lightIndex++)
        {
            string lightName = reader.ReadString();
            bool active = reader.ReadBoolean();
            bool enabled = reader.ReadBoolean();
            Vector3 position = ReadVector3(reader);
            Vector4 rotationData = ReadVector4(reader);
            Vector3 scale = ReadVector3(reader);
            LightType type = (LightType)reader.ReadInt32();
            LightShape shape = (LightShape)reader.ReadInt32();
            Color color = ReadColor(reader);
            float intensity = reader.ReadSingle();
            float bounceIntensity = reader.ReadSingle();
            float range = reader.ReadSingle();
            float spotAngle = reader.ReadSingle();
            float innerSpotAngle = reader.ReadSingle();
            float cookieSize = reader.ReadSingle();
            string cookieFileName = reader.ReadString();
            LightShadows shadows = (LightShadows)reader.ReadInt32();
            float shadowStrength = reader.ReadSingle();
            LightShadowResolution shadowResolution = (LightShadowResolution)reader.ReadInt32();
            int shadowCustomResolution = reader.ReadInt32();
            float shadowBias = reader.ReadSingle();
            float shadowNormalBias = reader.ReadSingle();
            float shadowNearPlane = reader.ReadSingle();
            LightRenderMode renderMode = (LightRenderMode)reader.ReadInt32();
            int cullingMask = reader.ReadInt32();
            int renderingLayerMask = reader.ReadInt32();
            LightShadowCasterMode shadowCasterMode = (LightShadowCasterMode)reader.ReadInt32();
            float colorTemperature = reader.ReadSingle();
            bool useColorTemperature = reader.ReadBoolean();
            bool useBoundingSphereOverride = reader.ReadBoolean();
            Vector4 boundingSphereOverride = ReadVector4(reader);
            bool useViewFrustumForShadowCasterCull = reader.ReadBoolean();
            bool useShadowMatrixOverride = reader.ReadBoolean();
            Matrix4x4 shadowMatrixOverride = new Matrix4x4();
            for (int matrixIndex = 0; matrixIndex < 16; matrixIndex++) shadowMatrixOverride[matrixIndex] = reader.ReadSingle();
            float[] layerShadowCullDistances = new float[reader.ReadInt32()];
            for (int distanceIndex = 0; distanceIndex < layerShadowCullDistances.Length; distanceIndex++)
            {
                layerShadowCullDistances[distanceIndex] = reader.ReadSingle();
            }
            LightBakingOutput bakingOutput = new LightBakingOutput
            {
                probeOcclusionLightIndex = reader.ReadInt32(),
                occlusionMaskChannel = reader.ReadInt32(),
                lightmapBakeType = (LightmapBakeType)reader.ReadInt32(),
                mixedLightingMode = (MixedLightingMode)reader.ReadInt32(),
                isBaked = reader.ReadBoolean()
            };

            Texture2D cookie = null;
            if (!string.IsNullOrEmpty(cookieFileName))
            {
                Directory.CreateDirectory(lightTextureFolder);
                string cookiePath = lightTextureFolder + "/" + cookieFileName;
                File.Copy(Path.Combine(inputPath, cookieFileName), cookiePath, true);
                AssetDatabase.ImportAsset(cookiePath, ImportAssetOptions.ForceSynchronousImport);
                TextureImporter cookieImporter = (TextureImporter)AssetImporter.GetAtPath(cookiePath);
                cookieImporter.textureType = TextureImporterType.Cookie;
                cookieImporter.wrapMode = TextureWrapMode.Clamp;
                cookieImporter.SaveAndReimport();
                cookie = AssetDatabase.LoadAssetAtPath<Texture2D>(cookiePath);
            }

            GameObject lightObject = new GameObject(lightName);
            lightObject.transform.SetParent(root.transform, false);
            lightObject.transform.localPosition = position;
            lightObject.transform.localRotation = new Quaternion(rotationData.x, rotationData.y, rotationData.z, rotationData.w);
            lightObject.transform.localScale = scale;
            lightObject.tag = objectTag;
            lightObject.layer = objectLayer;
            Light light = lightObject.AddComponent<Light>();
            light.type = type;
            light.shape = shape;
            light.color = color;
            light.intensity = intensity;
            light.bounceIntensity = bounceIntensity;
            light.range = range;
            light.spotAngle = spotAngle;
            light.innerSpotAngle = innerSpotAngle;
            light.cookieSize = cookieSize;
            light.cookie = cookie;
            light.shadows = shadows;
            light.shadowStrength = shadowStrength;
            light.shadowResolution = shadowResolution;
            light.shadowCustomResolution = shadowCustomResolution;
            light.shadowBias = shadowBias;
            light.shadowNormalBias = shadowNormalBias;
            light.shadowNearPlane = shadowNearPlane;
            light.renderMode = renderMode;
            light.cullingMask = cullingMask;
            light.renderingLayerMask = renderingLayerMask;
            light.lightShadowCasterMode = shadowCasterMode;
            light.colorTemperature = colorTemperature;
            light.useColorTemperature = useColorTemperature;
            light.boundingSphereOverride = boundingSphereOverride;
            light.useBoundingSphereOverride = useBoundingSphereOverride;
            light.useViewFrustumForShadowCasterCull = useViewFrustumForShadowCasterCull;
            light.shadowMatrixOverride = shadowMatrixOverride;
            light.useShadowMatrixOverride = useShadowMatrixOverride;
            light.layerShadowCullDistances = layerShadowCullDistances;
            light.bakingOutput = bakingOutput;
            light.enabled = enabled;
            if (type == LightType.Point || type == LightType.Spot)
            {
                LightLOD lightLod = lightObject.AddComponent<LightLOD>();
                lightLod.targetLight = light;
                lightLodCount++;
            }
            lightObject.SetActive(active);
        }
        return lightCount;
    }

    private static LodAssets BuildLodAssets(
        string compoundPath,
        string inputPath,
        string objectFolder,
        string objectName,
        int lodIndex,
        int targetTriangleCount,
        ref Material[] sharedMaterialAssets)
    {
        CompoundData data = ReadCompoundData(compoundPath);
        if (sharedMaterialAssets == null)
        {
            string textureFolder = objectFolder + "/Textures";
            Directory.CreateDirectory(textureFolder);
            Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
            foreach (MaterialData material in data.materials)
            {
                foreach (TextureData texture in material.textures)
                {
                    if (textures.ContainsKey(texture.fileName)) continue;

                    string targetTexturePath = textureFolder + "/" + texture.fileName;
                    File.Copy(Path.Combine(inputPath, texture.fileName), targetTexturePath, true);
                    AssetDatabase.ImportAsset(targetTexturePath, ImportAssetOptions.ForceSynchronousImport);

                    TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(targetTexturePath);
                    importer.textureType = texture.isNormalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
                    importer.sRGBTexture = texture.isSrgb;
                    importer.wrapMode = (TextureWrapMode)texture.wrapMode;
                    importer.filterMode = (FilterMode)texture.filterMode;
                    importer.anisoLevel = texture.anisoLevel;
                    importer.mipmapEnabled = texture.hasMipmaps;
                    // Keep source palettes lossless, only recompress textures that were already compressed
                    importer.textureCompression = texture.isCompressed
                        ? TextureImporterCompression.CompressedHQ
                        : TextureImporterCompression.Uncompressed;
                    importer.npotScale = TextureImporterNPOTScale.None;
                    int sourceWidth;
                    int sourceHeight;
                    importer.GetSourceTextureWidthAndHeight(out sourceWidth, out sourceHeight);
                    importer.maxTextureSize = Mathf.Max(32, Mathf.NextPowerOfTwo(Mathf.Max(sourceWidth, sourceHeight)));
                    importer.SaveAndReimport();
                    textures.Add(texture.fileName, AssetDatabase.LoadAssetAtPath<Texture2D>(targetTexturePath));
                }
            }
            sharedMaterialAssets = new Material[data.materials.Length];
            for (int materialIndex = 0; materialIndex < data.materials.Length; materialIndex++)
            {
                MaterialData source = data.materials[materialIndex];
                Shader shader = Shader.Find(source.shaderName);
                if (shader == null)
                {
                    throw new InvalidOperationException("Unable to find source shader '" + source.shaderName + "' for material '" + source.name +
                        "'. Import its shader sources and dependencies into the compound builder project at " + Application.dataPath + ".");
                }

                Material material = new Material(shader);
                material.name = source.name;
                foreach (FloatProperty property in source.floats)
                {
                    if (material.HasProperty(property.name)) material.SetFloat(property.name, property.value);
                }
                foreach (ColorProperty property in source.colors)
                {
                    if (material.HasProperty(property.name)) material.SetColor(property.name, property.value);
                }
                foreach (VectorProperty property in source.vectors)
                {
                    if (material.HasProperty(property.name)) material.SetVector(property.name, property.value);
                }
                foreach (TextureData texture in source.textures)
                {
                    if (!material.HasProperty(texture.propertyName)) continue;
                    material.SetTexture(texture.propertyName, textures[texture.fileName]);
                    material.SetTextureScale(texture.propertyName, texture.scale);
                    material.SetTextureOffset(texture.propertyName, texture.offset);
                }

                material.shaderKeywords = source.keywords;
                material.renderQueue = source.renderQueue;
                material.SetOverrideTag("RenderType", source.renderType);
                string materialPath = objectFolder + "/Material_" + materialIndex + ".mat";
                AssetDatabase.CreateAsset(material, materialPath);
                sharedMaterialAssets[materialIndex] = material;
            }
        }
        else if (sharedMaterialAssets.Length != data.materials.Length)
        {
            throw new InvalidDataException("Compound LOD material catalogs do not match");
        }

        Mesh mesh = new Mesh();
        mesh.name = objectName + " LOD " + lodIndex;
        mesh.indexFormat = data.vertices.Length > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;

        Vector3[] positions = new Vector3[data.vertices.Length];
        Vector3[] normals = new Vector3[data.vertices.Length];
        Vector4[] tangents = new Vector4[data.vertices.Length];
        Vector2[] uvs = new Vector2[data.vertices.Length];
        Color[] colors = new Color[data.vertices.Length];
        for (int index = 0; index < data.vertices.Length; index++)
        {
            VertexData vertex = data.vertices[index];
            positions[index] = vertex.position;
            normals[index] = vertex.normal;
            tangents[index] = vertex.tangent;
            uvs[index] = vertex.uv;
            colors[index] = vertex.color;
        }

        mesh.vertices = positions;
        mesh.uv = uvs;
        mesh.colors = colors;
        mesh.subMeshCount = data.submeshes.Length;
        for (int submeshIndex = 0; submeshIndex < data.submeshes.Length; submeshIndex++)
        {
            mesh.SetTriangles(data.submeshes[submeshIndex], submeshIndex, false);
        }

        if (data.hasNormals) mesh.normals = normals;
        else mesh.RecalculateNormals();
        if (data.hasTangents) mesh.tangents = tangents;
        else mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        Material[] materials = new Material[data.submeshes.Length];
        for (int submeshIndex = 0; submeshIndex < data.submeshes.Length; submeshIndex++)
        {
            materials[submeshIndex] = sharedMaterialAssets[data.submeshMaterialIndices[submeshIndex]];
        }
        int hiddenTriangleCount = CullHiddenTriangles(
            mesh,
            ref materials,
            data.submeshProtectFromCulling,
            out int triangleCount);
        if (lodIndex > 0 && triangleCount > targetTriangleCount)
        {
            SimplificationOptions options = SimplificationOptions.Default;
            options.PreserveBorderEdges = true;
            options.PreserveUVSeamEdges = false;
            options.PreserveUVFoldoverEdges = false;
            options.PreserveSurfaceCurvature = true;
            options.EnableSmartLink = true;
            float targetQuality = (float)targetTriangleCount / triangleCount;
            float[] qualityAttempts = lodIndex == 1
                ? new[] { targetQuality, 0.65f, 0.8f, 0.9f }
                : new[] { targetQuality, 0.35f, 0.5f, 0.65f, 0.8f, 0.9f };
            float maximumDeviation = lodIndex == 1 ? 0.01f : 0.025f;
            Mesh simplifiedMesh = null;
            foreach (float quality in qualityAttempts)
            {
                if (quality < targetQuality) continue;
                MeshSimplifier simplifier = new MeshSimplifier(mesh)
                {
                    SimplificationOptions = options
                };
                simplifier.SimplifyMesh(quality);
                Mesh candidate = simplifier.ToMesh();
                if (GetTriangleCount(candidate) < triangleCount &&
                    HasAcceptableDeviation(mesh, candidate, maximumDeviation))
                {
                    simplifiedMesh = candidate;
                    break;
                }
                UnityEngine.Object.DestroyImmediate(candidate);
            }
            if (simplifiedMesh != null)
            {
                simplifiedMesh.name = mesh.name;
                UnityEngine.Object.DestroyImmediate(mesh);
                mesh = simplifiedMesh;
                triangleCount = GetTriangleCount(mesh);
            }
        }
        MeshUtility.Optimize(mesh);
        string meshPath = objectFolder + "/Mesh_LOD" + lodIndex + ".asset";
        AssetDatabase.CreateAsset(mesh, meshPath);
        return new LodAssets(mesh, materials, hiddenTriangleCount, triangleCount);
    }

    private static int GetTriangleCount(Mesh mesh)
    {
        int triangleCount = 0;
        for (int submeshIndex = 0; submeshIndex < mesh.subMeshCount; submeshIndex++)
        {
            triangleCount += mesh.GetTriangles(submeshIndex).Length / 3;
        }
        return triangleCount;
    }

    private static bool HasAcceptableDeviation(Mesh source, Mesh candidate, float maximumDeviation)
    {
        float maximumSqrDistance = source.bounds.size.sqrMagnitude * maximumDeviation * maximumDeviation;
        return PointsStayNearMesh(source.vertices, candidate.vertices, candidate.triangles, maximumSqrDistance) &&
               PointsStayNearMesh(candidate.vertices, source.vertices, source.triangles, maximumSqrDistance);
    }

    private static bool PointsStayNearMesh(
        Vector3[] sampledVertices,
        Vector3[] surfaceVertices,
        int[] surfaceTriangles,
        float maximumSqrDistance)
    {
        int sampleStep = Mathf.Max(1, sampledVertices.Length / 512);
        for (int sampleIndex = 0; sampleIndex < sampledVertices.Length; sampleIndex += sampleStep)
        {
            float minimumSqrDistance = float.MaxValue;
            for (int triangleIndex = 0; triangleIndex < surfaceTriangles.Length; triangleIndex += 3)
            {
                float sqrDistance = SqrDistanceToTriangle(
                    sampledVertices[sampleIndex],
                    surfaceVertices[surfaceTriangles[triangleIndex]],
                    surfaceVertices[surfaceTriangles[triangleIndex + 1]],
                    surfaceVertices[surfaceTriangles[triangleIndex + 2]]);
                if (sqrDistance < minimumSqrDistance) minimumSqrDistance = sqrDistance;
            }
            if (minimumSqrDistance > maximumSqrDistance) return false;
        }
        return true;
    }

    private static float SqrDistanceToTriangle(Vector3 point, Vector3 first, Vector3 second, Vector3 third)
    {
        Vector3 firstSecond = second - first;
        Vector3 firstThird = third - first;
        Vector3 firstPoint = point - first;
        float d1 = Vector3.Dot(firstSecond, firstPoint);
        float d2 = Vector3.Dot(firstThird, firstPoint);
        if (d1 <= 0f && d2 <= 0f) return firstPoint.sqrMagnitude;

        Vector3 secondPoint = point - second;
        float d3 = Vector3.Dot(firstSecond, secondPoint);
        float d4 = Vector3.Dot(firstThird, secondPoint);
        if (d3 >= 0f && d4 <= d3) return secondPoint.sqrMagnitude;

        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            float amount = d1 / (d1 - d3);
            return (point - (first + amount * firstSecond)).sqrMagnitude;
        }

        Vector3 thirdPoint = point - third;
        float d5 = Vector3.Dot(firstSecond, thirdPoint);
        float d6 = Vector3.Dot(firstThird, thirdPoint);
        if (d6 >= 0f && d5 <= d6) return thirdPoint.sqrMagnitude;

        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            float amount = d2 / (d2 - d6);
            return (point - (first + amount * firstThird)).sqrMagnitude;
        }

        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
        {
            float amount = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            return (point - (second + amount * (third - second))).sqrMagnitude;
        }

        float denominator = 1f / (va + vb + vc);
        float v = vb * denominator;
        float w = vc * denominator;
        return (point - (first + firstSecond * v + firstThird * w)).sqrMagnitude;
    }

    internal static int CullHiddenTriangles(
        Mesh mesh,
        ref Material[] materials,
        IReadOnlyList<bool> protectFromCulling,
        out int finalTriangleCount)
    {
        Vector3[] positions = mesh.vertices;
        Vector3[] normals = mesh.normals;
        Vector4[] tangents = mesh.tangents;
        Vector2[] uvs = mesh.uv;
        Color[] colors = mesh.colors;
        int sourceTriangleCount = 0;
        int retainedIndexCount = 0;
        List<List<int>> retainedSubmeshes = new List<List<int>>();
        List<Material> retainedMaterials = new List<Material>(materials.Length);
        Dictionary<int, int> retainedMaterialIndices = new Dictionary<int, int>();

        List<int> opaqueIndices = new List<int>();
        for (int submeshIndex = 0; submeshIndex < mesh.subMeshCount; submeshIndex++)
        {
            int[] sourceIndices = mesh.GetTriangles(submeshIndex);
            sourceTriangleCount += sourceIndices.Length / 3;
            Material material = materials.Length == 0 ? null : materials[Math.Min(submeshIndex, materials.Length - 1)];
            if (IsOpaque(material)) opaqueIndices.AddRange(sourceIndices);
        }

        if (opaqueIndices.Count == 0)
        {
            finalTriangleCount = sourceTriangleCount;
            return 0;
        }

        Mesh visibilityMesh = new Mesh();
        visibilityMesh.indexFormat = mesh.indexFormat;
        visibilityMesh.vertices = positions;
        visibilityMesh.SetTriangles(opaqueIndices, 0, false);
        visibilityMesh.RecalculateBounds();
        GameObject visibilityObject = new GameObject("EditorHelper2 Hidden Face Test");
        visibilityObject.hideFlags = HideFlags.HideAndDontSave;
        MeshCollider visibilityCollider = visibilityObject.AddComponent<MeshCollider>();
        visibilityCollider.sharedMesh = visibilityMesh;
        bool previousQueriesHitBackfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        Physics.SyncTransforms();

        float rayOffset = Mathf.Max(mesh.bounds.size.magnitude * 0.00001f, 0.0001f);
        float rayDistance = mesh.bounds.size.magnitude + 1f;
        try
        {
            for (int submeshIndex = 0; submeshIndex < mesh.subMeshCount; submeshIndex++)
            {
                int[] sourceIndices = mesh.GetTriangles(submeshIndex);
                Material material = materials.Length == 0 ? null : materials[Math.Min(submeshIndex, materials.Length - 1)];
                bool removeHiddenFaces = IsOpaque(material) &&
                                         (protectFromCulling == null ||
                                          submeshIndex >= protectFromCulling.Count ||
                                          !protectFromCulling[submeshIndex]);
                List<int> retainedIndices = new List<int>(sourceIndices.Length);
                for (int index = 0; index < sourceIndices.Length; index += 3)
                {
                    int first = sourceIndices[index];
                    int second = sourceIndices[index + 1];
                    int third = sourceIndices[index + 2];
                    if (removeHiddenFaces && IsHiddenTriangle(
                            positions[first],
                            positions[second],
                            positions[third],
                            visibilityCollider,
                            rayOffset,
                            rayDistance))
                    {
                        continue;
                    }

                    retainedIndices.Add(first);
                    retainedIndices.Add(second);
                    retainedIndices.Add(third);
                }

                if (retainedIndices.Count > 0)
                {
                    int materialId = material == null ? 0 : material.GetInstanceID();
                    int retainedSubmeshIndex;
                    if (!retainedMaterialIndices.TryGetValue(materialId, out retainedSubmeshIndex))
                    {
                        retainedSubmeshIndex = retainedSubmeshes.Count;
                        retainedMaterialIndices.Add(materialId, retainedSubmeshIndex);
                        retainedSubmeshes.Add(retainedIndices);
                        retainedMaterials.Add(material);
                    }
                    else
                    {
                        retainedSubmeshes[retainedSubmeshIndex].AddRange(retainedIndices);
                    }
                    retainedIndexCount += retainedIndices.Count;
                }
            }
        }
        finally
        {
            Physics.queriesHitBackfaces = previousQueriesHitBackfaces;
            UnityEngine.Object.DestroyImmediate(visibilityObject);
            UnityEngine.Object.DestroyImmediate(visibilityMesh);
        }

        if (retainedIndexCount == 0)
        {
            throw new InvalidOperationException("Hidden-face removal removed every triangle from the compound mesh");
        }

        Dictionary<int, int> vertexRemap = new Dictionary<int, int>();
        List<Vector3> compactPositions = new List<Vector3>();
        List<Vector3> compactNormals = new List<Vector3>();
        List<Vector4> compactTangents = new List<Vector4>();
        List<Vector2> compactUvs = new List<Vector2>();
        List<Color> compactColors = new List<Color>();
        for (int submeshIndex = 0; submeshIndex < retainedSubmeshes.Count; submeshIndex++)
        {
            List<int> indices = retainedSubmeshes[submeshIndex];
            for (int index = 0; index < indices.Count; index++)
            {
                int sourceIndex = indices[index];
                int targetIndex;
                if (!vertexRemap.TryGetValue(sourceIndex, out targetIndex))
                {
                    targetIndex = compactPositions.Count;
                    vertexRemap.Add(sourceIndex, targetIndex);
                    compactPositions.Add(positions[sourceIndex]);
                    compactNormals.Add(normals[sourceIndex]);
                    compactTangents.Add(tangents[sourceIndex]);
                    compactUvs.Add(uvs[sourceIndex]);
                    compactColors.Add(colors[sourceIndex]);
                }
                indices[index] = targetIndex;
            }
        }

        mesh.Clear();
        mesh.indexFormat = compactPositions.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(compactPositions);
        mesh.SetNormals(compactNormals);
        mesh.SetTangents(compactTangents);
        mesh.SetUVs(0, compactUvs);
        mesh.SetColors(compactColors);
        mesh.subMeshCount = retainedSubmeshes.Count;
        for (int submeshIndex = 0; submeshIndex < retainedSubmeshes.Count; submeshIndex++)
        {
            mesh.SetTriangles(retainedSubmeshes[submeshIndex], submeshIndex, false);
        }
        mesh.RecalculateBounds();
        materials = retainedMaterials.ToArray();
        finalTriangleCount = retainedIndexCount / 3;
        return sourceTriangleCount - finalTriangleCount;
    }

    private static bool IsOpaque(Material material)
    {
        if (material == null) return true;
        if (material.renderQueue >= 2450) return false;
        string renderType = material.GetTag("RenderType", false, string.Empty);
        if (renderType.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0) return false;
        if (material.IsKeywordEnabled("_ALPHATEST_ON") ||
            material.IsKeywordEnabled("_ALPHABLEND_ON") ||
            material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON"))
        {
            return false;
        }
        if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f) return false;
        if (material.HasProperty("_Mode") && material.GetFloat("_Mode") >= 0.5f) return false;
        if (material.HasProperty("_Color") && material.GetColor("_Color").a < 0.999f) return false;
        return !material.HasProperty("_BaseColor") || material.GetColor("_BaseColor").a >= 0.999f;
    }

    private static bool IsHiddenTriangle(
        Vector3 first,
        Vector3 second,
        Vector3 third,
        MeshCollider visibilityCollider,
        float rayOffset,
        float rayDistance)
    {
        Vector3 normal = Vector3.Cross(second - first, third - first);
        if (normal.sqrMagnitude < 0.0000000001f) return false;
        normal.Normalize();

        foreach (Vector3 sampleWeights in HiddenFaceSampleWeights)
        {
            Vector3 sample = first * sampleWeights.x + second * sampleWeights.y + third * sampleWeights.z;
            Ray ray = new Ray(sample + normal * rayOffset, normal);
            RaycastHit hit;
            if (!visibilityCollider.Raycast(ray, out hit, rayDistance)) return false;
        }
        return true;
    }

    private static CompoundData ReadCompoundData(string path)
    {
        using (BinaryReader reader = new BinaryReader(File.OpenRead(path)))
        {
            string signature = reader.ReadString();
            int version = reader.ReadInt32();
            if (signature != "EH2_COMPOUND" || (version < 1 || version > 3))
            {
                throw new InvalidDataException("Unsupported EditorHelper2 compound data file");
            }

            CompoundData result = new CompoundData();
            int vertexCount = reader.ReadInt32();
            result.hasNormals = reader.ReadBoolean();
            result.hasTangents = reader.ReadBoolean();
            result.vertices = new VertexData[vertexCount];
            for (int index = 0; index < vertexCount; index++)
            {
                result.vertices[index] = new VertexData
                {
                    position = ReadVector3(reader),
                    normal = ReadVector3(reader),
                    tangent = ReadVector4(reader),
                    uv = ReadVector2(reader),
                    color = ReadColor(reader)
                };
            }

            result.submeshes = new int[reader.ReadInt32()][];
            result.submeshMaterialIndices = new int[result.submeshes.Length];
            result.submeshProtectFromCulling = new bool[result.submeshes.Length];
            for (int submeshIndex = 0; submeshIndex < result.submeshes.Length; submeshIndex++)
            {
                result.submeshMaterialIndices[submeshIndex] = version >= 2 ? reader.ReadInt32() : submeshIndex;
                if (version >= 2) result.submeshProtectFromCulling[submeshIndex] = reader.ReadBoolean();
                int[] triangles = new int[reader.ReadInt32()];
                for (int triangleIndex = 0; triangleIndex < triangles.Length; triangleIndex++)
                {
                    triangles[triangleIndex] = reader.ReadInt32();
                }
                result.submeshes[submeshIndex] = triangles;
            }

            result.materials = new MaterialData[reader.ReadInt32()];
            for (int materialIndex = 0; materialIndex < result.materials.Length; materialIndex++)
            {
                MaterialData material = new MaterialData
                {
                    name = reader.ReadString(),
                    shaderName = reader.ReadString(),
                    renderQueue = reader.ReadInt32(),
                    renderType = version >= 3 ? reader.ReadString() : string.Empty,
                    keywords = ReadStrings(reader),
                    floats = new FloatProperty[reader.ReadInt32()]
                };
                for (int index = 0; index < material.floats.Length; index++)
                {
                    material.floats[index] = new FloatProperty { name = reader.ReadString(), value = reader.ReadSingle() };
                }

                material.colors = new ColorProperty[reader.ReadInt32()];
                for (int index = 0; index < material.colors.Length; index++)
                {
                    material.colors[index] = new ColorProperty { name = reader.ReadString(), value = ReadColor(reader) };
                }

                material.vectors = new VectorProperty[reader.ReadInt32()];
                for (int index = 0; index < material.vectors.Length; index++)
                {
                    material.vectors[index] = new VectorProperty { name = reader.ReadString(), value = ReadVector4(reader) };
                }

                material.textures = new TextureData[reader.ReadInt32()];
                for (int index = 0; index < material.textures.Length; index++)
                {
                    material.textures[index] = new TextureData
                    {
                        propertyName = reader.ReadString(),
                        fileName = reader.ReadString(),
                        scale = ReadVector2(reader),
                        offset = ReadVector2(reader),
                        wrapMode = reader.ReadInt32(),
                        filterMode = reader.ReadInt32(),
                        anisoLevel = reader.ReadInt32(),
                        isSrgb = reader.ReadBoolean(),
                        isNormalMap = reader.ReadBoolean(),
                        hasMipmaps = version >= 3 ? reader.ReadBoolean() : true,
                        isCompressed = version >= 3 && reader.ReadBoolean()
                    };
                }
                result.materials[materialIndex] = material;
            }

            return result;
        }
    }

    private static string[] ReadStrings(BinaryReader reader)
    {
        string[] values = new string[reader.ReadInt32()];
        for (int index = 0; index < values.Length; index++) values[index] = reader.ReadString();
        return values;
    }

    private static Vector2 ReadVector2(BinaryReader reader)
    {
        return new Vector2(reader.ReadSingle(), reader.ReadSingle());
    }

    private static Vector3 ReadVector3(BinaryReader reader)
    {
        return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    private static Vector4 ReadVector4(BinaryReader reader)
    {
        return new Vector4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    private static Color ReadColor(BinaryReader reader)
    {
        return new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    private static string GetArgument(string name)
    {
        string[] arguments = Environment.GetCommandLineArgs();
        for (int index = 0; index < arguments.Length - 1; index++)
        {
            if (string.Equals(arguments[index], name, StringComparison.OrdinalIgnoreCase)) return arguments[index + 1];
        }
        throw new ArgumentException("Missing command line argument " + name);
    }

    private static void DeleteBuildMetadata(string outputPath, string[] bundleNames)
    {
        foreach (string bundleName in bundleNames)
        {
            string manifestPath = Path.Combine(outputPath, bundleName + ".manifest");
            if (File.Exists(manifestPath)) File.Delete(manifestPath);
        }

        string directoryName = new DirectoryInfo(outputPath).Name;
        string rootManifestBundle = Path.Combine(outputPath, directoryName);
        if (File.Exists(rootManifestBundle)) File.Delete(rootManifestBundle);
        if (File.Exists(rootManifestBundle + ".manifest")) File.Delete(rootManifestBundle + ".manifest");
    }

    private static void WriteBundleHashes(string outputPath, string[] bundleNames)
    {
        using (SHA1 sha1 = SHA1.Create())
        {
            byte[] hashes = new byte[61];
            hashes[0] = 2;
            for (int index = 0; index < bundleNames.Length; index++)
            {
                byte[] hash = sha1.ComputeHash(File.ReadAllBytes(Path.Combine(outputPath, bundleNames[index])));
                Buffer.BlockCopy(hash, 0, hashes, 1 + index * 20, 20);
            }
            File.WriteAllBytes(Path.Combine(outputPath, bundleNames[0] + ".hash"), hashes);
        }
    }

    private sealed class LodAssets
    {
        public readonly Mesh mesh;
        public readonly Material[] materials;
        public readonly int hiddenTriangleCount;
        public readonly int triangleCount;

        public LodAssets(Mesh mesh, Material[] materials, int hiddenTriangleCount, int triangleCount)
        {
            this.mesh = mesh;
            this.materials = materials;
            this.hiddenTriangleCount = hiddenTriangleCount;
            this.triangleCount = triangleCount;
        }
    }

    private sealed class CompoundData
    {
        public bool hasNormals;
        public bool hasTangents;
        public VertexData[] vertices;
        public int[][] submeshes;
        public int[] submeshMaterialIndices;
        public bool[] submeshProtectFromCulling;
        public MaterialData[] materials;
    }

    private struct VertexData
    {
        public Vector3 position;
        public Vector3 normal;
        public Vector4 tangent;
        public Vector2 uv;
        public Color color;
    }

    private sealed class MaterialData
    {
        public string name;
        public string shaderName;
        public string renderType;
        public int renderQueue;
        public string[] keywords;
        public FloatProperty[] floats;
        public ColorProperty[] colors;
        public VectorProperty[] vectors;
        public TextureData[] textures;
    }

    private struct FloatProperty { public string name; public float value; }
    private struct ColorProperty { public string name; public Color value; }
    private struct VectorProperty { public string name; public Vector4 value; }

    private sealed class TextureData
    {
        public string propertyName;
        public string fileName;
        public Vector2 scale;
        public Vector2 offset;
        public int wrapMode;
        public int filterMode;
        public int anisoLevel;
        public bool isSrgb;
        public bool isNormalMap;
        public bool hasMipmaps;
        public bool isCompressed;
    }
}
