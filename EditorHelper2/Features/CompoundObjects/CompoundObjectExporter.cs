using SDG.Unturned;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace EditorHelper2.Features.CompoundObjects;

internal static class CompoundObjectExporter
{
    private const string BuilderResourceName = "EditorHelper2.CompoundBuilder.EditorHelper2CompoundBuilder.cs";

    public static CompoundObjectBuild CreateBuild(
        IReadOnlyList<Transform> selectedObjects,
        string objectName,
        EObjectType objectType,
        CompoundObjectOptimization optimization,
        CompoundObjectCollider collider,
        bool walkableRamp,
        PhysicMaterial? physicsMaterial,
        int distanceLodCount,
        IReadOnlyCollection<Transform> detailProtectedObjects,
        bool exportUnityPackage)
    {
        string unityEditorPath = FindUnityEditor(out string unityVersion, out int bundleVersion);
        Guid assetGuid = Guid.NewGuid();
        string safeObjectName = objectName.Trim();
        string objectTag = ToDatType(objectType);
        int objectLayer = objectType switch
        {
            EObjectType.LARGE => 15,
            EObjectType.MEDIUM => 16,
            EObjectType.SMALL => 17,
            _ => throw new ArgumentOutOfRangeException(nameof(objectType), objectType, "Unsupported compound object type")
        };
        float vertexWeldPrecision = optimization switch
        {
            CompoundObjectOptimization.Conservative => 1000000f,
            CompoundObjectOptimization.Default => 100000f,
            CompoundObjectOptimization.Aggressive => 1000f,
            _ => throw new ArgumentOutOfRangeException(nameof(optimization), optimization, "Unsupported compound optimization level")
        };
        float seamSnapDistance = optimization switch
        {
            CompoundObjectOptimization.Conservative => 0.001f,
            CompoundObjectOptimization.Default => 0.005f,
            CompoundObjectOptimization.Aggressive => 0.01f,
            _ => throw new ArgumentOutOfRangeException(nameof(optimization), optimization, "Unsupported compound optimization level")
        };
        string inputPath = Path.Combine(Path.GetTempPath(), "EditorHelper2", "CompoundObjects", assetGuid.ToString("N"));
        string outputPath = Path.Combine(Level.info.path, "Bundles", "EditorHelper2", "CompoundObjects");
        string masterBundlePath = Path.Combine(outputPath, "MasterBundle.dat");
        string bundleName;
        if (File.Exists(masterBundlePath))
        {
            const string bundleNamePrefix = "Asset_Bundle_Name ";
            string bundleNameLine = File.ReadLines(masterBundlePath)
                .FirstOrDefault(line => line.StartsWith(bundleNamePrefix, StringComparison.Ordinal))
                ?? throw new InvalidDataException($"{masterBundlePath} does not specify Asset_Bundle_Name.");
            bundleName = bundleNameLine[bundleNamePrefix.Length..].Trim();
        }
        else
        {
            bundleName = $"editorhelper2_compounds_{Guid.NewGuid():N}.masterbundle";
        }
        Directory.CreateDirectory(inputPath);

        Bounds bounds = default;
        MeshExportData meshData = null!;
        MeshExportData[] lodMeshes = new MeshExportData[distanceLodCount + 1];
        List<Material?> sharedMaterials = [];
        Dictionary<int, int> sharedMaterialIndices = [];
        Dictionary<int, string> textureFiles = [];
        for (int lodIndex = 0; lodIndex <= distanceLodCount; lodIndex++)
        {
            List<RenderSource> sources = CollectRenderSources(
                selectedObjects,
                detailProtectedObjects,
                optimization == CompoundObjectOptimization.Conservative,
                lodIndex);
            if (sources.Count == 0)
            {
                throw new InvalidOperationException($"LOD {lodIndex} does not contain active mesh renderers.");
            }

            try
            {
                if (lodIndex == 0)
                {
                    bounds = sources[0].Renderer.bounds;
                    for (int sourceIndex = 1; sourceIndex < sources.Count; sourceIndex++)
                    {
                        bounds.Encapsulate(sources[sourceIndex].Renderer.bounds);
                    }
                }

                MeshExportData lodMeshData = BuildMesh(
                    sources,
                    bounds.center,
                    lodIndex == 0 ? vertexWeldPrecision : 1000f,
                    seamSnapDistance,
                    sharedMaterials,
                    sharedMaterialIndices);
                lodMeshes[lodIndex] = lodMeshData;
                if (lodIndex == 0) meshData = lodMeshData;
            }
            finally
            {
                foreach (RenderSource source in sources)
                {
                    if (source.DestroyMeshAfterExport) Object.Destroy(source.Mesh);
                }
            }
        }
        for (int lodIndex = 0; lodIndex < lodMeshes.Length; lodIndex++)
        {
            WriteBuildInput(inputPath, lodMeshes[lodIndex], sharedMaterials, lodIndex, textureFiles);
        }
        using (FileStream stream = File.Create(Path.Combine(inputPath, "physics_material.bin")))
        using (BinaryWriter writer = new(stream, Encoding.UTF8))
        {
            writer.Write(physicsMaterial != null);
            if (physicsMaterial != null)
            {
                writer.Write(physicsMaterial.name);
                writer.Write(physicsMaterial.dynamicFriction);
                writer.Write(physicsMaterial.staticFriction);
                writer.Write(physicsMaterial.bounciness);
                writer.Write((int)physicsMaterial.frictionCombine);
                writer.Write((int)physicsMaterial.bounceCombine);
            }
        }

        Vector3 pivot = bounds.center;
        WriteLights(inputPath, selectedObjects, pivot);
        File.WriteAllLines(Path.Combine(inputPath, "shaders.txt"), sharedMaterials
            .Where(material => material != null && material.shader != null)
            .Select(material => material!.shader.name)
            .Distinct());
        string projectPath = PrepareBuilderProject(unityVersion, Level.info.path);
        string logPath = Path.Combine(inputPath, "Unity.log");
        ProcessStartInfo processStartInfo = new()
        {
            FileName = unityEditorPath,
            Arguments = string.Join(" ", new[]
            {
                "-batchmode",
                "-nographics",
                "-quit",
                "-buildTarget", "StandaloneWindows64",
                "-projectPath", Quote(projectPath),
                "-executeMethod", "EditorHelper2CompoundBuilder.Build",
                "-logFile", Quote(logPath),
                "-compoundInput", Quote(inputPath),
                "-compoundOutput", Quote(outputPath),
                "-compoundBundleName", Quote(bundleName),
                "-compoundAssetGuid", assetGuid.ToString("N"),
                "-compoundRemove", "false",
                "-compoundColorSpace", QualitySettings.activeColorSpace.ToString(),
                "-compoundGamePath", Quote(Path.GetDirectoryName(Application.dataPath)!),
                "-compoundObjectName", Quote(safeObjectName),
                "-compoundObjectTag", objectTag,
                "-compoundObjectLayer", objectLayer.ToString(),
                "-compoundCollider", collider.ToString(),
                "-compoundWalkableRamp", walkableRamp ? "true" : "false",
                "-compoundLodCount", distanceLodCount.ToString(),
                "-compoundExportUnityPackage", exportUnityPackage ? "true" : "false"
            }),
            UseShellExecute = false,
            CreateNoWindow = true
        };

        return new CompoundObjectBuild(
            assetGuid,
            safeObjectName,
            objectType,
            bundleName,
            bundleVersion,
            pivot,
            inputPath,
            outputPath,
            logPath,
            processStartInfo,
            meshData.SourceVertexCount,
            meshData.Vertices.Count,
            meshData.TriangleCount,
            exportUnityPackage,
            selectedObjects.ToList());
    }

    public static CompoundObjectRemovalBuild CreateRemovalBuild(Guid assetGuid)
    {
        string outputPath = Path.Combine(Level.info.path, "Bundles", "EditorHelper2", "CompoundObjects");
        string assetDirectory = Path.Combine(outputPath, "Objects", assetGuid.ToString("N"));
        if (!Directory.Exists(assetDirectory))
        {
            throw new DirectoryNotFoundException($"Compound object {assetGuid:N} is missing from {outputPath}.");
        }

        string masterBundlePath = Path.Combine(outputPath, "MasterBundle.dat");
        const string bundleNamePrefix = "Asset_Bundle_Name ";
        string bundleNameLine = File.ReadLines(masterBundlePath)
            .FirstOrDefault(line => line.StartsWith(bundleNamePrefix, StringComparison.Ordinal))
            ?? throw new InvalidDataException($"{masterBundlePath} does not specify Asset_Bundle_Name.");
        string bundleName = bundleNameLine[bundleNamePrefix.Length..].Trim();
        string unityEditorPath = FindUnityEditor(out string unityVersion, out _);
        string operationPath = Path.Combine(
            Path.GetTempPath(),
            "EditorHelper2",
            "CompoundObjects",
            "Remove",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(operationPath);
        string logPath = Path.Combine(operationPath, "Unity.log");
        string projectPath = PrepareBuilderProject(unityVersion, Level.info.path);
        ProcessStartInfo processStartInfo = new()
        {
            FileName = unityEditorPath,
            Arguments = string.Join(" ", new[]
            {
                "-batchmode",
                "-nographics",
                "-quit",
                "-buildTarget", "StandaloneWindows64",
                "-projectPath", Quote(projectPath),
                "-executeMethod", "EditorHelper2CompoundBuilder.Build",
                "-logFile", Quote(logPath),
                "-compoundOutput", Quote(outputPath),
                "-compoundBundleName", Quote(bundleName),
                "-compoundAssetGuid", assetGuid.ToString("N"),
                "-compoundRemove", "true",
                "-compoundColorSpace", QualitySettings.activeColorSpace.ToString(),
                "-compoundGamePath", Quote(Path.GetDirectoryName(Application.dataPath)!)
            }),
            UseShellExecute = false,
            CreateNoWindow = true
        };
        return new CompoundObjectRemovalBuild(
            assetGuid,
            operationPath,
            outputPath,
            assetDirectory,
            logPath,
            processStartInfo);
    }

    public static void WriteAssetFiles(CompoundObjectBuild build)
    {
        string assetDirectory = Path.Combine(build.OutputPath, "Objects", build.AssetGuid.ToString("N"));
        Directory.CreateDirectory(assetDirectory);

        StringBuilder masterBundle = new();
        masterBundle.AppendLine($"Asset_Bundle_Name {build.BundleName}");
        masterBundle.AppendLine();
        masterBundle.AppendLine($"Asset_Prefix Assets/EditorHelper2Generated/{Path.GetFileNameWithoutExtension(build.BundleName)}/Bundles");
        masterBundle.AppendLine();
        masterBundle.AppendLine($"Master_Bundle_Version {build.BundleVersion}");
        masterBundle.AppendLine();
        masterBundle.AppendLine("Has_Clip_Prefab false");
        File.WriteAllText(Path.Combine(build.OutputPath, "MasterBundle.dat"), masterBundle.ToString());

        StringBuilder asset = new();
        asset.AppendLine($"GUID {build.AssetGuid:N}");
        asset.AppendLine($"Type {ToDatType(build.ObjectType)}");
        asset.AppendLine("Has_Clip_Prefab false");
        asset.AppendLine("Load_Nav_On_Server true");
        asset.AppendLine("Load_Nav_In_Editor true");
        asset.AppendLine("Ignore_TexRW");
        File.WriteAllText(Path.Combine(assetDirectory, "Asset.dat"), asset.ToString());
        File.WriteAllText(Path.Combine(assetDirectory, "English.dat"), "Name " + build.ObjectName + Environment.NewLine);
    }

    private static List<RenderSource> CollectRenderSources(
        IReadOnlyList<Transform> selectedObjects,
        IReadOnlyCollection<Transform> detailProtectedObjects,
        bool useConservativeWeldingForAll,
        int sourceLodIndex)
    {
        List<RenderSource> sources = [];
        foreach (Transform selectedObject in selectedObjects)
        {
            bool protectFromCulling = detailProtectedObjects.Contains(selectedObject);
            bool useConservativeWelding = sourceLodIndex == 0 &&
                                          (useConservativeWeldingForAll || protectFromCulling);
            HashSet<Renderer> selectedLodRenderers = [];
            HashSet<Renderer> groupedRenderers = [];
            LODGroup[] lodGroups = selectedObject.GetComponentsInChildren<LODGroup>(true);
            foreach (LODGroup lodGroup in lodGroups)
            {
                LOD[] lods = lodGroup.GetLODs();
                if (lods.Length == 0) continue;

                for (int lodIndex = 0; lodIndex < lods.Length; lodIndex++)
                {
                    groupedRenderers.UnionWith(lods[lodIndex].renderers);
                }
                int selectedLodIndex = Math.Min(sourceLodIndex, lods.Length - 1);
                while (selectedLodIndex > 0 && lods[selectedLodIndex].renderers.All(renderer => renderer == null))
                {
                    selectedLodIndex--;
                }
                selectedLodRenderers.UnionWith(lods[selectedLodIndex].renderers);
            }

            MeshRenderer[] meshRenderers = selectedObject.GetComponentsInChildren<MeshRenderer>(true);
            foreach (MeshRenderer renderer in meshRenderers)
            {
                MeshFilter? filter = renderer.GetComponent<MeshFilter>();
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                    (groupedRenderers.Contains(renderer) && !selectedLodRenderers.Contains(renderer)) ||
                    filter?.sharedMesh == null)
                {
                    continue;
                }

                if (!filter.sharedMesh.isReadable)
                {
                    throw new InvalidOperationException($"Mesh '{filter.sharedMesh.name}' is not readable and cannot be combined.");
                }

                sources.Add(new RenderSource(renderer, filter.sharedMesh, false, useConservativeWelding, protectFromCulling));
            }

            SkinnedMeshRenderer[] skinnedRenderers = selectedObject.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (SkinnedMeshRenderer renderer in skinnedRenderers)
            {
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.sharedMesh == null)
                {
                    continue;
                }
                if (groupedRenderers.Contains(renderer) && !selectedLodRenderers.Contains(renderer)) continue;

                Mesh bakedMesh = new() { name = renderer.sharedMesh.name + " (baked)" };
                renderer.BakeMesh(bakedMesh);
                sources.Add(new RenderSource(renderer, bakedMesh, true, useConservativeWelding, protectFromCulling));
            }
        }
        return sources;
    }

    private static MeshExportData BuildMesh(
        IReadOnlyList<RenderSource> sources,
        Vector3 pivot,
        float vertexWeldPrecision,
        float seamSnapDistance,
        IList<Material?> sharedMaterials,
        IDictionary<int, int> sharedMaterialIndices)
    {
        MeshExportData result = new();
        Dictionary<VertexKey, int> weldedVertices = [];
        Dictionary<(int MaterialIndex, bool ProtectFromCulling), int> submeshIndices = [];
        Dictionary<PositionCell, List<Vector3>> positionAnchors = [];
        Matrix4x4 worldToPivot = Matrix4x4.Translate(-pivot);

        foreach (RenderSource source in sources)
        {
            Mesh mesh = source.Mesh;
            Vector3[] positions = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            Vector2[] uvs = mesh.uv;
            Color[] colors = mesh.colors;
            result.SourceVertexCount += positions.Length;
            result.HasNormals &= normals.Length == positions.Length;
            result.HasTangents &= tangents.Length == positions.Length;

            Matrix4x4 localToPivot = worldToPivot * source.Renderer.transform.localToWorldMatrix;
            Matrix4x4 normalMatrix = localToPivot.inverse.transpose;
            bool reversesWinding = localToPivot.determinant < 0f;
            Material[] materials = source.Renderer.sharedMaterials;
            float sourceVertexWeldPrecision = source.UseConservativeWelding ? 1000000f : vertexWeldPrecision;
            Vector3[] transformedPositions = new Vector3[positions.Length];
            for (int positionIndex = 0; positionIndex < positions.Length; positionIndex++)
            {
                Vector3 transformedPosition = localToPivot.MultiplyPoint3x4(positions[positionIndex]);
                transformedPositions[positionIndex] = SnapPosition(transformedPosition, seamSnapDistance, positionAnchors);
            }

            for (int submeshIndex = 0; submeshIndex < mesh.subMeshCount; submeshIndex++)
            {
                if (mesh.GetTopology(submeshIndex) != MeshTopology.Triangles)
                {
                    continue;
                }

                Material? material = materials.Length == 0 ? null : materials[Math.Min(submeshIndex, materials.Length - 1)];
                int materialId = material == null ? 0 : material.GetInstanceID();
                if (!sharedMaterialIndices.TryGetValue(materialId, out int sharedMaterialIndex))
                {
                    sharedMaterialIndex = sharedMaterials.Count;
                    sharedMaterialIndices.Add(materialId, sharedMaterialIndex);
                    sharedMaterials.Add(material);
                }
                (int MaterialIndex, bool ProtectFromCulling) submeshKey = (sharedMaterialIndex, source.ProtectFromCulling);
                if (!submeshIndices.TryGetValue(submeshKey, out int targetSubmesh))
                {
                    targetSubmesh = result.Submeshes.Count;
                    submeshIndices.Add(submeshKey, targetSubmesh);
                    result.Submeshes.Add([]);
                    result.SubmeshMaterialIndices.Add(sharedMaterialIndex);
                    result.SubmeshProtectFromCulling.Add(source.ProtectFromCulling);
                }

                int[] indices = mesh.GetIndices(submeshIndex);
                float tangentSign = reversesWinding ? -1f : 1f;
                for (int index = 0; index < indices.Length; index += 3)
                {
                    int first = GetOrAddVertex(indices[index], transformedPositions, normals, tangents, uvs, colors, localToPivot, normalMatrix, tangentSign, sourceVertexWeldPrecision, weldedVertices, result.Vertices);
                    int second = GetOrAddVertex(indices[index + 1], transformedPositions, normals, tangents, uvs, colors, localToPivot, normalMatrix, tangentSign, sourceVertexWeldPrecision, weldedVertices, result.Vertices);
                    int third = GetOrAddVertex(indices[index + 2], transformedPositions, normals, tangents, uvs, colors, localToPivot, normalMatrix, tangentSign, sourceVertexWeldPrecision, weldedVertices, result.Vertices);
                    result.Submeshes[targetSubmesh].Add(first);
                    result.Submeshes[targetSubmesh].Add(reversesWinding ? third : second);
                    result.Submeshes[targetSubmesh].Add(reversesWinding ? second : third);
                    result.TriangleCount++;
                }
            }
            foreach (Vector3 transformedPosition in transformedPositions.Distinct())
            {
                PositionCell cell = new(transformedPosition, seamSnapDistance);
                if (!positionAnchors.TryGetValue(cell, out List<Vector3>? cellAnchors))
                {
                    cellAnchors = [];
                    positionAnchors.Add(cell, cellAnchors);
                }
                cellAnchors.Add(transformedPosition);
            }
        }

        if (result.Vertices.Count == 0)
        {
            throw new InvalidOperationException("The selected renderers do not contain triangle meshes.");
        }
        return result;
    }

    private static Vector3 SnapPosition(
        Vector3 position,
        float snapDistance,
        IReadOnlyDictionary<PositionCell, List<Vector3>> positionAnchors)
    {
        PositionCell cell = new(position, snapDistance);
        float closestSqrDistance = snapDistance * snapDistance;
        Vector3 closestPosition = position;
        for (int x = -1; x <= 1; x++)
        {
            for (int y = -1; y <= 1; y++)
            {
                for (int z = -1; z <= 1; z++)
                {
                    PositionCell neighbor = new(cell.X + x, cell.Y + y, cell.Z + z);
                    if (!positionAnchors.TryGetValue(neighbor, out List<Vector3>? anchors)) continue;
                    foreach (Vector3 anchor in anchors)
                    {
                        float sqrDistance = (position - anchor).sqrMagnitude;
                        if (sqrDistance <= closestSqrDistance)
                        {
                            closestSqrDistance = sqrDistance;
                            closestPosition = anchor;
                        }
                    }
                }
            }
        }
        return closestPosition;
    }

    private static int GetOrAddVertex(
        int sourceIndex,
        IReadOnlyList<Vector3> positions,
        IReadOnlyList<Vector3> normals,
        IReadOnlyList<Vector4> tangents,
        IReadOnlyList<Vector2> uvs,
        IReadOnlyList<Color> colors,
        Matrix4x4 localToPivot,
        Matrix4x4 normalMatrix,
        float tangentSign,
        float vertexWeldPrecision,
        IDictionary<VertexKey, int> weldedVertices,
        IList<ExportVertex> targetVertices)
    {
        Vector3 position = positions[sourceIndex];
        Vector3 normal = normals.Count == positions.Count
            ? normalMatrix.MultiplyVector(normals[sourceIndex]).normalized
            : Vector3.zero;
        Vector4 tangent = Vector4.zero;
        if (tangents.Count == positions.Count)
        {
            Vector3 tangentDirection = localToPivot.MultiplyVector(tangents[sourceIndex]).normalized;
            tangent = new Vector4(tangentDirection.x, tangentDirection.y, tangentDirection.z, tangents[sourceIndex].w * tangentSign);
        }
        Vector2 uv = uvs.Count == positions.Count ? uvs[sourceIndex] : Vector2.zero;
        Color color = colors.Count == positions.Count ? colors[sourceIndex] : Color.white;
        ExportVertex vertex = new(position, normal, tangent, uv, color);
        VertexKey key = new(vertex, vertexWeldPrecision);
        if (weldedVertices.TryGetValue(key, out int existingIndex))
        {
            return existingIndex;
        }

        int targetIndex = targetVertices.Count;
        targetVertices.Add(vertex);
        weldedVertices.Add(key, targetIndex);
        return targetIndex;
    }

    private static void WriteBuildInput(
        string inputPath,
        MeshExportData data,
        IReadOnlyList<Material?> sharedMaterials,
        int lodIndex,
        IDictionary<int, string> textureFiles)
    {
        string inputFileName = lodIndex == 0 ? "compound.bin" : $"compound_lod{lodIndex}.bin";
        using BinaryWriter writer = new(File.Create(Path.Combine(inputPath, inputFileName)));
        writer.Write("EH2_COMPOUND");
        writer.Write(3);
        writer.Write(data.Vertices.Count);
        writer.Write(data.HasNormals);
        writer.Write(data.HasTangents);
        foreach (ExportVertex vertex in data.Vertices)
        {
            Write(writer, vertex.Position);
            Write(writer, vertex.Normal);
            Write(writer, vertex.Tangent);
            Write(writer, vertex.Uv);
            Write(writer, vertex.Color);
        }

        writer.Write(data.Submeshes.Count);
        for (int submeshIndex = 0; submeshIndex < data.Submeshes.Count; submeshIndex++)
        {
            List<int> submesh = data.Submeshes[submeshIndex];
            writer.Write(data.SubmeshMaterialIndices[submeshIndex]);
            writer.Write(data.SubmeshProtectFromCulling[submeshIndex]);
            writer.Write(submesh.Count);
            foreach (int index in submesh) writer.Write(index);
        }

        writer.Write(sharedMaterials.Count);
        for (int materialIndex = 0; materialIndex < sharedMaterials.Count; materialIndex++)
        {
            WriteMaterial(writer, sharedMaterials[materialIndex], materialIndex, lodIndex, inputPath, textureFiles);
        }
    }

    private static void WriteMaterial(BinaryWriter writer, Material? material, int materialIndex, int lodIndex, string inputPath, IDictionary<int, string> textureFiles)
    {
        if (material == null || material.shader == null)
        {
            writer.Write("Default");
            writer.Write("Standard");
            writer.Write(-1);
            writer.Write(string.Empty);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
            return;
        }

        writer.Write(string.IsNullOrWhiteSpace(material.name) ? $"Material {materialIndex + 1}" : material.name);
        writer.Write(material.shader.name);
        writer.Write(material.renderQueue);
        writer.Write(material.GetTag("RenderType", false, string.Empty));
        string[] keywords = material.shaderKeywords ?? Array.Empty<string>();
        writer.Write(keywords.Length);
        foreach (string keyword in keywords) writer.Write(keyword);

        List<string> floatProperties = [];
        List<string> colorProperties = [];
        List<string> vectorProperties = [];
        List<string> textureProperties = [];
        Shader shader = material.shader;
        for (int propertyIndex = 0; propertyIndex < shader.GetPropertyCount(); propertyIndex++)
        {
            string propertyName = shader.GetPropertyName(propertyIndex);
            switch (shader.GetPropertyType(propertyIndex))
            {
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    floatProperties.Add(propertyName);
                    break;
                case ShaderPropertyType.Color:
                    colorProperties.Add(propertyName);
                    break;
                case ShaderPropertyType.Vector:
                    vectorProperties.Add(propertyName);
                    break;
                case ShaderPropertyType.Texture:
                    Texture? texture = material.GetTexture(propertyName);
                    if (texture != null && texture.dimension == TextureDimension.Tex2D) textureProperties.Add(propertyName);
                    break;
            }
        }

        writer.Write(floatProperties.Count);
        foreach (string propertyName in floatProperties)
        {
            writer.Write(propertyName);
            writer.Write(material.GetFloat(propertyName));
        }
        writer.Write(colorProperties.Count);
        foreach (string propertyName in colorProperties)
        {
            writer.Write(propertyName);
            Write(writer, material.GetColor(propertyName));
        }
        writer.Write(vectorProperties.Count);
        foreach (string propertyName in vectorProperties)
        {
            writer.Write(propertyName);
            Write(writer, material.GetVector(propertyName));
        }
        writer.Write(textureProperties.Count);
        foreach (string propertyName in textureProperties)
        {
            Texture texture = material.GetTexture(propertyName)!;
            int textureId = texture.GetInstanceID();
            if (!textureFiles.TryGetValue(textureId, out string? fileName))
            {
                fileName = $"LOD_{lodIndex}_Texture_{textureFiles.Count}.png";
                textureFiles.Add(textureId, fileName);
                WriteTexturePng(texture, Path.Combine(inputPath, fileName));
            }

            writer.Write(propertyName);
            writer.Write(fileName);
            Write(writer, material.GetTextureScale(propertyName));
            Write(writer, material.GetTextureOffset(propertyName));
            writer.Write((int)texture.wrapMode);
            writer.Write((int)texture.filterMode);
            writer.Write(texture.anisoLevel);
            bool isNormalMap = propertyName.IndexOf("bump", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               propertyName.IndexOf("normal", StringComparison.OrdinalIgnoreCase) >= 0;
            writer.Write(GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat));
            writer.Write(isNormalMap);
            writer.Write(texture.mipmapCount > 1);
            writer.Write(GraphicsFormatUtility.IsCompressedFormat(texture.graphicsFormat));
        }
    }

    private static void WriteTexturePng(Texture texture, string outputPath)
    {
        bool isSrgb = GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat);
        RenderTexture temporary = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32,
            isSrgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
        RenderTexture? previous = RenderTexture.active;
        bool previousSrgbWrite = GL.sRGBWrite;
        Texture2D? readable = null;
        try
        {
            GL.sRGBWrite = isSrgb && QualitySettings.activeColorSpace == ColorSpace.Linear;
            Graphics.Blit(texture, temporary);
            RenderTexture.active = temporary;
            readable = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false, !isSrgb);
            readable.ReadPixels(new Rect(0f, 0f, texture.width, texture.height), 0, 0);
            readable.Apply(false, false);
            File.WriteAllBytes(outputPath, readable.EncodeToPNG());
        }
        finally
        {
            if (readable != null) Object.Destroy(readable);
            RenderTexture.active = previous;
            GL.sRGBWrite = previousSrgbWrite;
            RenderTexture.ReleaseTemporary(temporary);
        }
    }

    private static void WriteLights(string inputPath, IReadOnlyList<Transform> selectedObjects, Vector3 pivot)
    {
        List<Light> lights = selectedObjects
            .SelectMany(selectedObject => selectedObject.GetComponentsInChildren<Light>(true))
            .Where(light => light != null)
            .Distinct()
            .ToList();
        using FileStream stream = File.Create(Path.Combine(inputPath, "lights.bin"));
        using BinaryWriter writer = new(stream, Encoding.UTF8);
        writer.Write(lights.Count);
        for (int lightIndex = 0; lightIndex < lights.Count; lightIndex++)
        {
            Light light = lights[lightIndex];
            if (light.flare != null)
            {
                throw new NotSupportedException($"Light '{light.name}' uses a Flare asset, which cannot be copied into the generated bundle.");
            }
            if (light.cookie != null && light.cookie is not Texture2D)
            {
                throw new NotSupportedException($"Light '{light.name}' uses a non-2D cookie, which cannot be copied into the generated bundle.");
            }

            string cookieFileName = string.Empty;
            if (light.cookie is Texture2D cookie)
            {
                cookieFileName = $"Light_Cookie_{lightIndex}.png";
                WriteTexturePng(cookie, Path.Combine(inputPath, cookieFileName));
            }

            writer.Write(light.gameObject.name);
            writer.Write(light.gameObject.activeInHierarchy);
            writer.Write(light.enabled);
            Write(writer, light.transform.position - pivot);
            Quaternion rotation = light.transform.rotation;
            Write(writer, new Vector4(rotation.x, rotation.y, rotation.z, rotation.w));
            Write(writer, light.transform.lossyScale);
            writer.Write((int)light.type);
            writer.Write((int)light.shape);
            Write(writer, light.color);
            writer.Write(light.intensity);
            writer.Write(light.bounceIntensity);
            writer.Write(light.range);
            writer.Write(light.spotAngle);
            writer.Write(light.innerSpotAngle);
            writer.Write(light.cookieSize);
            writer.Write(cookieFileName);
            writer.Write((int)light.shadows);
            writer.Write(light.shadowStrength);
            writer.Write((int)light.shadowResolution);
            writer.Write(light.shadowCustomResolution);
            writer.Write(light.shadowBias);
            writer.Write(light.shadowNormalBias);
            writer.Write(light.shadowNearPlane);
            writer.Write((int)light.renderMode);
            writer.Write(light.cullingMask);
            writer.Write(light.renderingLayerMask);
            writer.Write((int)light.lightShadowCasterMode);
            writer.Write(light.colorTemperature);
            writer.Write(light.useColorTemperature);
            writer.Write(light.useBoundingSphereOverride);
            Write(writer, light.boundingSphereOverride);
            writer.Write(light.useViewFrustumForShadowCasterCull);
            writer.Write(light.useShadowMatrixOverride);
            Matrix4x4 shadowMatrix = light.shadowMatrixOverride;
            for (int matrixIndex = 0; matrixIndex < 16; matrixIndex++) writer.Write(shadowMatrix[matrixIndex]);
            float[] layerShadowCullDistances = light.layerShadowCullDistances ?? Array.Empty<float>();
            writer.Write(layerShadowCullDistances.Length);
            foreach (float distance in layerShadowCullDistances) writer.Write(distance);
            LightBakingOutput bakingOutput = light.bakingOutput;
            writer.Write(bakingOutput.probeOcclusionLightIndex);
            writer.Write(bakingOutput.occlusionMaskChannel);
            writer.Write((int)bakingOutput.lightmapBakeType);
            writer.Write((int)bakingOutput.mixedLightingMode);
            writer.Write(bakingOutput.isBaked);
        }
    }

    private static string PrepareBuilderProject(string unityVersion, string mapPath)
    {
        string normalizedMapPath = Path.GetFullPath(mapPath).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
        string mapKey;
        using (SHA1 sha1 = SHA1.Create())
        {
            mapKey = BitConverter.ToString(sha1.ComputeHash(Encoding.UTF8.GetBytes(normalizedMapPath)))
                .Replace("-", string.Empty)
                .ToLowerInvariant();
        }
        string projectPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EditorHelper2",
            "CompoundBuilder",
            unityVersion,
            mapKey);
        string editorDirectory = Path.Combine(projectPath, "Assets", "Editor");
        string runtimeDirectory = Path.Combine(projectPath, "Assets", "Runtime");
        string projectSettingsDirectory = Path.Combine(projectPath, "ProjectSettings");
        string packagesDirectory = Path.Combine(projectPath, "Packages");
        Directory.CreateDirectory(editorDirectory);
        Directory.CreateDirectory(runtimeDirectory);
        Directory.CreateDirectory(projectSettingsDirectory);
        Directory.CreateDirectory(packagesDirectory);

        Assembly assembly = typeof(CompoundObjectExporter).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(BuilderResourceName)
                              ?? throw new InvalidOperationException("The compound object Unity builder is missing from EditorHelper2.");
        using StreamReader reader = new(stream);
        File.WriteAllText(Path.Combine(editorDirectory, "EditorHelper2CompoundBuilder.cs"), reader.ReadToEnd());
        File.WriteAllText(
            Path.Combine(runtimeDirectory, "LightLOD.cs"),
            "using UnityEngine; namespace SDG.Unturned { public class LightLOD : MonoBehaviour { public Light targetLight; } }");
        File.WriteAllText(Path.Combine(projectSettingsDirectory, "ProjectVersion.txt"), "m_EditorVersion: " + unityVersion + Environment.NewLine);
        File.WriteAllText(
            Path.Combine(packagesDirectory, "manifest.json"),
            "{\"dependencies\":{" +
            "\"com.whinarn.unitymeshsimplifier\":\"https://github.com/Whinarn/UnityMeshSimplifier.git#53fdb3122645bcd3ad2c258235200dff3dfbaa9b\"," +
            "\"com.unity.modules.assetbundle\":\"1.0.0\"," +
            "\"com.unity.modules.imageconversion\":\"1.0.0\"," +
            "\"com.unity.modules.physics\":\"1.0.0\"}}");
        return projectPath;
    }

    private static string FindUnityEditor(out string version, out int bundleVersion)
    {
        string requiredVersion = Application.unityVersion;
        string? configuredPath = Environment.GetEnvironmentVariable("UNITY_EDITOR_PATH");
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            version = new DirectoryInfo(Path.GetDirectoryName(Path.GetDirectoryName(configuredPath))!).Name;
            if (!string.Equals(version, requiredVersion, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"UNITY_EDITOR_PATH points to Unity {version}, but Unturned requires {requiredVersion}.");
            }
            bundleVersion = GetBundleVersion(version);
            return configuredPath;
        }

        List<string> hubPaths =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor")
        ];
        string secondaryInstallPathFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "UnityHub",
            "secondaryInstallPath.json");
        if (File.Exists(secondaryInstallPathFile))
        {
            string secondaryInstallPath = File.ReadAllText(secondaryInstallPathFile)
                .Trim()
                .Trim('"')
                .Replace("\\\\", "\\");
            hubPaths.Add(secondaryInstallPath);
        }

        string? editorPath = hubPaths
            .Select(hubPath => Path.Combine(hubPath, requiredVersion, "Editor", "Unity.exe"))
            .Where(File.Exists)
            .FirstOrDefault();
        if (editorPath == null)
        {
            throw new FileNotFoundException($"Unity {requiredVersion} was not found. Install the matching editor with Windows, Linux, and macOS build support, or set UNITY_EDITOR_PATH.");
        }

        version = requiredVersion;
        bundleVersion = GetBundleVersion(version);
        return editorPath;
    }

    private static int GetBundleVersion(string unityVersion)
    {
        if (unityVersion.StartsWith("2022.3", StringComparison.Ordinal)) return 6;
        if (unityVersion.StartsWith("2021.3", StringComparison.Ordinal)) return 5;
        throw new NotSupportedException($"Unity {unityVersion} is not supported for Unturned masterbundles.");
    }

    private static string ToDatType(EObjectType objectType) => objectType switch
    {
        EObjectType.SMALL => "Small",
        EObjectType.MEDIUM => "Medium",
        EObjectType.LARGE => "Large",
        _ => throw new ArgumentOutOfRangeException(nameof(objectType), objectType, "Unsupported compound object type")
    };

    private static string Quote(string value) => '"' + value.Replace("\"", "\\\"") + '"';

    private static void Write(BinaryWriter writer, Vector2 value)
    {
        writer.Write(value.x);
        writer.Write(value.y);
    }

    private static void Write(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.x);
        writer.Write(value.y);
        writer.Write(value.z);
    }

    private static void Write(BinaryWriter writer, Vector4 value)
    {
        writer.Write(value.x);
        writer.Write(value.y);
        writer.Write(value.z);
        writer.Write(value.w);
    }

    private static void Write(BinaryWriter writer, Color value)
    {
        writer.Write(value.r);
        writer.Write(value.g);
        writer.Write(value.b);
        writer.Write(value.a);
    }

    private sealed class RenderSource(
        Renderer renderer,
        Mesh mesh,
        bool destroyMeshAfterExport,
        bool useConservativeWelding,
        bool protectFromCulling)
    {
        public Renderer Renderer { get; } = renderer;
        public Mesh Mesh { get; } = mesh;
        public bool DestroyMeshAfterExport { get; } = destroyMeshAfterExport;
        public bool UseConservativeWelding { get; } = useConservativeWelding;
        public bool ProtectFromCulling { get; } = protectFromCulling;
    }

    private sealed class MeshExportData
    {
        public int SourceVertexCount { get; set; }
        public int TriangleCount { get; set; }
        public bool HasNormals { get; set; } = true;
        public bool HasTangents { get; set; } = true;
        public List<ExportVertex> Vertices { get; } = [];
        public List<List<int>> Submeshes { get; } = [];
        public List<int> SubmeshMaterialIndices { get; } = [];
        public List<bool> SubmeshProtectFromCulling { get; } = [];
    }

    private readonly record struct ExportVertex(Vector3 Position, Vector3 Normal, Vector4 Tangent, Vector2 Uv, Color Color);

    private readonly record struct PositionCell(int X, int Y, int Z)
    {
        public PositionCell(Vector3 position, float cellSize) : this(
            Mathf.FloorToInt(position.x / cellSize),
            Mathf.FloorToInt(position.y / cellSize),
            Mathf.FloorToInt(position.z / cellSize))
        {
        }
    }

    private readonly record struct VertexKey(
        long Px, long Py, long Pz,
        long Nx, long Ny, long Nz,
        long Tx, long Ty, long Tz, long Tw,
        long U, long V,
        long R, long G, long B, long A)
    {
        public VertexKey(ExportVertex vertex, float precision) : this(
            Quantize(vertex.Position.x, precision), Quantize(vertex.Position.y, precision), Quantize(vertex.Position.z, precision),
            Quantize(vertex.Normal.x, precision), Quantize(vertex.Normal.y, precision), Quantize(vertex.Normal.z, precision),
            Quantize(vertex.Tangent.x, precision), Quantize(vertex.Tangent.y, precision), Quantize(vertex.Tangent.z, precision), Quantize(vertex.Tangent.w, precision),
            Quantize(vertex.Uv.x, precision), Quantize(vertex.Uv.y, precision),
            Quantize(vertex.Color.r, precision), Quantize(vertex.Color.g, precision), Quantize(vertex.Color.b, precision), Quantize(vertex.Color.a, precision))
        {
        }

        private static long Quantize(float value, float precision) => (long)Math.Round(value * precision, MidpointRounding.AwayFromZero);
    }
}

internal enum CompoundObjectOptimization
{
    Conservative,
    Default,
    Aggressive
}

internal enum CompoundObjectCollider
{
    Mesh,
    Box
}

internal sealed class CompoundObjectBuild(
    Guid assetGuid,
    string objectName,
    EObjectType objectType,
    string bundleName,
    int bundleVersion,
    Vector3 pivot,
    string inputPath,
    string outputPath,
    string logPath,
    ProcessStartInfo processStartInfo,
    int sourceVertexCount,
    int weldedVertexCount,
    int triangleCount,
    bool exportUnityPackage,
    List<Transform> selectedObjects)
{
    public Guid AssetGuid { get; } = assetGuid;
    public string ObjectName { get; } = objectName;
    public EObjectType ObjectType { get; } = objectType;
    public string BundleName { get; } = bundleName;
    public int BundleVersion { get; } = bundleVersion;
    public Vector3 Pivot { get; } = pivot;
    public string InputPath { get; } = inputPath;
    public string OutputPath { get; } = outputPath;
    public string LogPath { get; } = logPath;
    public ProcessStartInfo ProcessStartInfo { get; } = processStartInfo;
    public int SourceVertexCount { get; } = sourceVertexCount;
    public int WeldedVertexCount { get; } = weldedVertexCount;
    public int TriangleCount { get; } = triangleCount;
    public bool ExportUnityPackage { get; } = exportUnityPackage;
    public List<Transform> SelectedObjects { get; } = selectedObjects;
}

internal sealed class CompoundObjectRemovalBuild(
    Guid assetGuid,
    string operationPath,
    string outputPath,
    string assetDirectory,
    string logPath,
    ProcessStartInfo processStartInfo)
{
    public Guid AssetGuid { get; } = assetGuid;
    public string OperationPath { get; } = operationPath;
    public string OutputPath { get; } = outputPath;
    public string AssetDirectory { get; } = assetDirectory;
    public string LogPath { get; } = logPath;
    public ProcessStartInfo ProcessStartInfo { get; } = processStartInfo;
}
