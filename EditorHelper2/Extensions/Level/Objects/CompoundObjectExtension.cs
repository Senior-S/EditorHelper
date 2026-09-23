using DanielWillett.UITools.API.Extensions;
using DanielWillett.UITools.API.Extensions.Members;
using EditorHelper2.common.API.Attributes;
using EditorHelper2.common.API.Interfaces;
using EditorHelper2.common.Helpers.Level.Objects;
using EditorHelper2.Extensions.Editor.Dashboard;
using EditorHelper2.Features.CompoundObjects;
using EditorHelper2.Loader;
using EditorHelper2.Patches.Editor;
using EditorHelper2.Patches.Editor.UI;
using EditorHelper2.UI.Builders;
using SDG.Framework.Utilities;
using SDG.Unturned;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace EditorHelper2.Extensions.Level.Objects;

[UIExtension(typeof(EditorLevelObjectsUI))]
[EHExtension("Compound Object Extension", "Senior S")]
public sealed class CompoundObjectExtension : UIExtension, IExtension
{
    [ExistingMember("container")]
    private readonly SleekFullscreenBox? _container;

    private readonly ISleekButton _toggleButton;
    private readonly ISleekBox _panel;
    private readonly ISleekField _nameField;
    private readonly SleekButtonState _typeButton;
    private readonly SleekButtonState _optimizationButton;
    private readonly SleekButtonState _colliderButton;
    private readonly SleekButtonState _physicsMaterialButton;
    private readonly SleekButtonState _lodCountButton;
    private readonly ISleekToggle _walkableRampToggle;
    private readonly ISleekButton _protectDetailsButton;
    private readonly ISleekToggle _exportUnityPackageToggle;
    private readonly ISleekButton _combineButton;
    private readonly ISleekButton _removeButton;
    private readonly ISleekLabel _statusLabel;
    private readonly PhysicMaterial[] _physicsMaterials;
    private readonly HashSet<Transform> _detailProtectedObjects = [];
    private Guid? _selectedCompoundAssetGuid;
    private bool _isBuilding;
    
    public CompoundObjectExtension()
    {
        UIBuilder builder = new(200f, 30f);
        builder.SetAnchorHorizontal(1f)
            .SetAnchorVertical(1f)
            .SetOffsetHorizontal(-230f)
            .SetOffsetVertical(EditorLevelObjectsUI.assetsScrollBox.SizeOffset_Y + 200f)
            .SetText("Combine");
        _toggleButton = builder.BuildButton("Combine selected level objects into a map-local object");

        builder.ResetProperties()
            .SetAnchorHorizontal(0.5f)
            .SetAnchorVertical(0.5f)
            .SetOffsetHorizontal(-180f)
            .SetOffsetVertical(-290f)
            .SetSizeHorizontal(360f)
            .SetSizeVertical(580f);
        _panel = builder.BuildBox();
        _panel.IsVisible = false;

        builder.ResetProperties()
            .SetOffsetHorizontal(30f)
            .SetOffsetVertical(10f)
            .SetSizeHorizontal(300f)
            .SetSizeVertical(30f)
            .SetText("Compound object");
        ISleekLabel titleLabel = builder.BuildLabel();

        builder.ResetProperties()
            .SetOffsetHorizontal(120f)
            .SetOffsetVertical(50f)
            .SetSizeHorizontal(210f)
            .SetSizeVertical(30f)
            .SetText("Object name");
        _nameField = builder.BuildStringField();
        _nameField.AddLabel("Name", ESleekSide.LEFT);

        builder.SetOffsetVertical(90f);
        _typeButton = builder.BuildButtonState(
            new GUIContent("Small", "Classify the generated asset as a small object"),
            new GUIContent("Medium", "Classify the generated asset as a medium object"),
            new GUIContent("Large", "Classify the generated asset as a large object"));
        _typeButton.AddLabel("Type", ESleekSide.LEFT);

        builder.SetOffsetVertical(130f);
        _optimizationButton = builder.BuildButtonState(
            new GUIContent("Conservative", "Preserve fine geometry and align seams up to 0.001 units"),
            new GUIContent("Default", "Weld matching vertices and align seams up to 0.005 units"),
            new GUIContent("Aggressive", "Use coarse welding and align seams up to 0.01 units"));
        _optimizationButton.state = 1;
        _optimizationButton.AddLabel("Optimization", ESleekSide.LEFT);

        builder.SetOffsetVertical(170f);
        _colliderButton = builder.BuildButtonState(
            new GUIContent("Mesh", "Use the combined mesh for collision"),
            new GUIContent("Box", "Use one box fitted to the combined mesh bounds"));
        _colliderButton.state = 0;
        _colliderButton.AddLabel("Collider", ESleekSide.LEFT);

        _physicsMaterials = Resources.LoadAll<PhysicMaterial>("Physics")
            .Where(material => material != null)
            .GroupBy(material => material.name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(material => material.name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        GUIContent[] physicsMaterialStates = new GUIContent[_physicsMaterials.Length + 1];
        physicsMaterialStates[0] = new GUIContent("Largest object", "Copy the physics material from the largest selected collider");
        for (int index = 0; index < _physicsMaterials.Length; index++)
        {
            physicsMaterialStates[index + 1] = new GUIContent(_physicsMaterials[index].name, "Use this built-in Unturned physics material");
        }
        builder.SetOffsetVertical(210f);
        _physicsMaterialButton = builder.BuildButtonState(physicsMaterialStates);
        _physicsMaterialButton.AddLabel("Material", ESleekSide.LEFT);

        builder.SetOffsetVertical(250f);
        _lodCountButton = builder.BuildButtonState(
            new GUIContent("None", "Use the original mesh until the object is culled"),
            new GUIContent("1", "Add one distance LOD before culling"),
            new GUIContent("2", "Add two distance LODs before culling"));
        _lodCountButton.state = 1;
        _lodCountButton.AddLabel("Distance LODs", ESleekSide.LEFT);

        builder.ResetProperties()
            .SetOffsetHorizontal(30f)
            .SetOffsetVertical(290f)
            .SetSizeHorizontal(30f)
            .SetSizeVertical(30f)
            .SetText("Walkable ramp");
        _walkableRampToggle = builder.BuildToggle("Create a sloped Nav mesh so zombies and animals can reach the top", ESleekSide.RIGHT);
        _walkableRampToggle.Value = false;

        builder.ResetProperties()
            .SetOffsetHorizontal(30f)
            .SetOffsetVertical(330f)
            .SetSizeHorizontal(300f)
            .SetSizeVertical(30f)
            .SetText("Protect selected details");
        _protectDetailsButton = builder.BuildButton("Toggle Conservative optimization for the currently selected objects before selecting the full compound");

        builder.ResetProperties()
            .SetOffsetHorizontal(30f)
            .SetOffsetVertical(370f)
            .SetSizeHorizontal(30f)
            .SetSizeVertical(30f)
            .SetText("Export Unity package");
        _exportUnityPackageToggle = builder.BuildToggle("Save an importable .unitypackage beside the generated bundles", ESleekSide.RIGHT);
        _exportUnityPackageToggle.Value = false;

        builder.ResetProperties()
            .SetOffsetHorizontal(30f)
            .SetOffsetVertical(415f)
            .SetSizeHorizontal(300f)
            .SetSizeVertical(30f)
            .SetText("Combine selected objects");
        _combineButton = builder.BuildButton("Build one static mesh and add it to this map's Bundles folder");

        builder.SetOffsetVertical(455f)
            .SetText("Remove selected compound object");
        _removeButton = builder.BuildButton("Rebuild the shared masterbundle without the selected generated object");
        _removeButton.IsVisible = false;

        builder.SetOffsetVertical(495f)
            .SetSizeVertical(70f)
            .SetText("Select at least two level objects.");
        _statusLabel = builder.BuildLabel();

        _panel.AddChild(titleLabel);
        _panel.AddChild(_nameField);
        _panel.AddChild(_typeButton);
        _panel.AddChild(_optimizationButton);
        _panel.AddChild(_colliderButton);
        _panel.AddChild(_physicsMaterialButton);
        _panel.AddChild(_lodCountButton);
        _panel.AddChild(_walkableRampToggle);
        _panel.AddChild(_protectDetailsButton);
        _panel.AddChild(_exportUnityPackageToggle);
        _panel.AddChild(_combineButton);
        _panel.AddChild(_removeButton);
        _panel.AddChild(_statusLabel);
        Initialize();
    }
    
    public void Initialize()
    {
        if (_container == null) return;

        EditorLevelObjectsUI.assetsScrollBox.SizeOffset_Y -= 40f;
        _container.AddChild(_toggleButton);
        _container.AddChild(_panel);
        _toggleButton.OnClicked += OnToggleClicked;
        _protectDetailsButton.OnClicked += OnProtectDetailsClicked;
        _combineButton.OnClicked += OnCombineClicked;
        _removeButton.OnClicked += OnRemoveClicked;
        EditorObjectsPatches.OnObjectTransformSelected += OnObjectTransformSelected;
        EditorObjectsPatches.OnClearSelection += OnClearSelection;
    }

    private void OnToggleClicked(ISleekElement button)
    {
        _panel.IsVisible = !_panel.IsVisible;
        if (_panel.IsVisible) UpdateRemoveButtonVisibility();
    }

    private void OnObjectTransformSelected(Transform selectedObject) => UpdateRemoveButtonVisibility();

    private void OnClearSelection(EditorObjects editorObjects) => UpdateRemoveButtonVisibility();

    private void UpdateRemoveButtonVisibility()
    {
        _selectedCompoundAssetGuid = null;
        if (EditorObjects.selection != null && EditorObjects.selection.Count == 1)
        {
            Transform selectedTransform = EditorObjects.selection[0].transform;
            LevelObject? levelObject = selectedTransform == null
                ? null
                : LevelObjects.FindLevelObject(selectedTransform.gameObject);
            if (levelObject?.asset != null)
            {
                string outputPath = Path.Combine(SDG.Unturned.Level.info.path, "Bundles", "EditorHelper2", "CompoundObjects");
                string assetDirectory = Path.Combine(outputPath, "Objects", levelObject.asset.GUID.ToString("N"));
                if (File.Exists(Path.Combine(outputPath, "MasterBundle.dat")) && Directory.Exists(assetDirectory))
                {
                    _selectedCompoundAssetGuid = levelObject.asset.GUID;
                }
            }
        }
        _removeButton.IsVisible = _selectedCompoundAssetGuid.HasValue;
    }

    private void OnProtectDetailsClicked(ISleekElement button)
    {
        if (EditorObjects.selection == null || EditorObjects.selection.Count == 0)
        {
            SetStatus("Select the detail-heavy level objects first.");
            return;
        }

        List<Transform> selectedObjects = EditorObjects.selection
            .Select(selection => selection.transform)
            .Where(transform => transform != null && LevelObjects.FindLevelObject(transform.gameObject) != null)
            .Distinct()
            .ToList();
        if (selectedObjects.Count == 0)
        {
            SetStatus("The selection does not contain level objects.");
            return;
        }

        bool removeProtection = selectedObjects.All(_detailProtectedObjects.Contains);
        foreach (Transform selectedObject in selectedObjects)
        {
            if (removeProtection) _detailProtectedObjects.Remove(selectedObject);
            else _detailProtectedObjects.Add(selectedObject);
        }
        _protectDetailsButton.Text = _detailProtectedObjects.Count == 0
            ? "Protect selected details"
            : $"Protected details: {_detailProtectedObjects.Count:N0}";
        SetStatus(removeProtection
            ? $"Removed detail protection from {selectedObjects.Count:N0} objects."
            : $"Protected {selectedObjects.Count:N0} objects. Select the full compound when ready.");
    }

    private void OnCombineClicked(ISleekElement button)
    {
        if (_isBuilding) return;

        string objectName = _nameField.Text?.Trim() ?? string.Empty;
        if (objectName.Length < 2)
        {
            SetStatus("Enter an object name with at least two characters.");
            return;
        }
        if (objectName is "." or ".." || objectName.EndsWith(".", StringComparison.Ordinal) ||
            objectName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            SetStatus("The object name contains a character that cannot be used in a file name.");
            return;
        }
        if (EditorObjects.selection == null || EditorObjects.selection.Count < 2)
        {
            SetStatus("Select at least two level objects.");
            return;
        }

        List<Transform> selectedObjects = EditorObjects.selection.Select(selection => selection.transform).Distinct().ToList();
        if (selectedObjects.Any(transform => transform == null || LevelObjects.FindLevelObject(transform.gameObject) == null))
        {
            SetStatus("The selection can only contain level objects.");
            return;
        }

        EObjectType objectType = _typeButton.state switch
        {
            0 => EObjectType.SMALL,
            1 => EObjectType.MEDIUM,
            2 => EObjectType.LARGE,
            _ => throw new ArgumentOutOfRangeException()
        };
        CompoundObjectOptimization optimization = _optimizationButton.state switch
        {
            0 => CompoundObjectOptimization.Conservative,
            1 => CompoundObjectOptimization.Default,
            2 => CompoundObjectOptimization.Aggressive,
            _ => throw new ArgumentOutOfRangeException()
        };
        CompoundObjectCollider collider = _colliderButton.state switch
        {
            0 => CompoundObjectCollider.Mesh,
            1 => CompoundObjectCollider.Box,
            _ => throw new ArgumentOutOfRangeException()
        };
        PhysicMaterial? physicsMaterial;
        if (_physicsMaterialButton.state == 0)
        {
            Collider? largestCollider = selectedObjects
                .SelectMany(selectedObject => selectedObject.GetComponentsInChildren<Collider>(true))
                .Where(sourceCollider => sourceCollider.sharedMaterial != null)
                .OrderByDescending(sourceCollider =>
                {
                    Vector3 size = sourceCollider.bounds.size;
                    return size.x * size.y * size.z;
                })
                .FirstOrDefault();
            physicsMaterial = largestCollider?.sharedMaterial;
        }
        else
        {
            physicsMaterial = _physicsMaterials[_physicsMaterialButton.state - 1];
        }

        try
        {
            SetStatus("Reading meshes and textures...");
            CompoundObjectBuild build = CompoundObjectExporter.CreateBuild(
                selectedObjects,
                objectName,
                objectType,
                optimization,
                collider,
                _walkableRampToggle.Value,
                physicsMaterial,
                _lodCountButton.state,
                _detailProtectedObjects,
                _exportUnityPackageToggle.Value);
            _isBuilding = true;
            _combineButton.IsClickable = false;
            TimeUtility.singleton.StartCoroutine(RunBuild(build));
        }
        catch (Exception exception)
        {
            Fail(exception);
        }
    }

    private void OnRemoveClicked(ISleekElement button)
    {
        if (_isBuilding || !_selectedCompoundAssetGuid.HasValue) return;

        try
        {
            CompoundObjectRemovalBuild build = CompoundObjectExporter.CreateRemovalBuild(_selectedCompoundAssetGuid.Value);
            _isBuilding = true;
            _combineButton.IsClickable = false;
            _removeButton.IsClickable = false;
            SetStatus("Rebuilding the shared masterbundle without the selected object...");
            TimeUtility.singleton.StartCoroutine(RunRemoval(build));
        }
        catch (Exception exception)
        {
            Fail(exception);
        }
    }

    private IEnumerator RunBuild(CompoundObjectBuild build)
    {
        SetStatus($"Removing hidden opaque faces and building masterbundles. {build.WeldedVertexCount:N0}/{build.SourceVertexCount:N0} vertices after welding...");
        Process? process = null;
        try
        {
            process = Process.Start(build.ProcessStartInfo)
                      ?? throw new InvalidOperationException("Unity did not start.");
        }
        catch (Exception exception)
        {
            Fail(exception);
            yield break;
        }

        while (!process.HasExited)
        {
            yield return new WaitForSeconds(0.25f);
        }

        int exitCode = process.ExitCode;
        process.Dispose();
        string completionPath = Path.Combine(build.OutputPath, "build.complete");
        if (exitCode != 0 || !File.Exists(completionPath))
        {
            Fail(new InvalidOperationException($"Unity bundle build failed. See {build.LogPath}"));
            yield break;
        }

        int finalVertexCount;
        int finalTriangleCount;
        int hiddenTriangleCount;
        try
        {
            string[] buildResult = File.ReadAllLines(completionPath);
            finalVertexCount = int.Parse(buildResult[1]);
            finalTriangleCount = int.Parse(buildResult[2]);
            hiddenTriangleCount = int.Parse(buildResult[3]);
            File.Delete(completionPath);
            CompoundObjectExporter.WriteAssetFiles(build);
            Directory.Delete(build.InputPath, true);
            MasterBundleConfig? loadedMasterBundle = SDG.Unturned.Assets.findMasterBundleByPath(build.OutputPath);
            if (loadedMasterBundle != null &&
                string.Equals(Path.GetFullPath(loadedMasterBundle.directoryPath), Path.GetFullPath(build.OutputPath), StringComparison.OrdinalIgnoreCase))
            {
                loadedMasterBundle.unload();
                SDG.Unturned.Assets.allMasterBundles.Remove(loadedMasterBundle);
            }
            SDG.Unturned.Assets.reload(build.OutputPath);
        }
        catch (Exception exception)
        {
            Fail(exception);
            yield break;
        }

        float loadDeadline = Time.realtimeSinceStartup + 30f;
        ObjectAsset? objectAsset = null;
        while (Time.realtimeSinceStartup < loadDeadline)
        {
            objectAsset = SDG.Unturned.Assets.find<ObjectAsset>(build.AssetGuid);
            if (objectAsset != null) break;
            yield return new WaitForSeconds(0.1f);
        }

        string savedContent = build.ExportUnityPackage ? "Unity package and bundles" : "Bundles";
        if (objectAsset == null)
        {
            Complete($"{savedContent} created at {build.OutputPath}. Restart the editor to load the new object.");
            yield break;
        }
        if (objectAsset.GetOrLoadModel(true) == null)
        {
            Fail(new InvalidOperationException($"Unturned could not load the generated Object prefab. The selected objects were kept. See {build.LogPath}"));
            yield break;
        }

        EditorObjects.clearSelection();
        LevelObjects.step++;
        foreach (Transform selectedObject in build.SelectedObjects)
        {
            if (selectedObject != null && LevelObjects.FindLevelObject(selectedObject.gameObject) != null)
            {
                LevelObjects.registerRemoveObject(selectedObject);
            }
        }

        Transform combinedTransform = LevelObjects.registerAddObject(build.Pivot, Quaternion.identity, Vector3.one, objectAsset, null);
        if (combinedTransform != null)
        {
            EditorObjects.selection.Add(new EditorSelection(combinedTransform, combinedTransform.position, combinedTransform.rotation, combinedTransform.localScale));
            EditorLevelObjectsUIPatches.SetSelectedObjectAsset(objectAsset);
        }

        _detailProtectedObjects.Clear();
        _protectDetailsButton.Text = "Protect selected details";
        Complete($"Created {build.ObjectName}: {finalVertexCount:N0} vertices, {finalTriangleCount:N0} triangles. Removed {hiddenTriangleCount:N0} hidden triangles. {savedContent} saved to {build.OutputPath}");
    }

    private IEnumerator RunRemoval(CompoundObjectRemovalBuild build)
    {
        Process? process = null;
        try
        {
            process = Process.Start(build.ProcessStartInfo)
                      ?? throw new InvalidOperationException("Unity did not start.");
        }
        catch (Exception exception)
        {
            Fail(exception);
            yield break;
        }

        while (!process.HasExited)
        {
            yield return new WaitForSeconds(0.25f);
        }

        int exitCode = process.ExitCode;
        process.Dispose();
        string completionPath = Path.Combine(build.OutputPath, "build.complete");
        if (exitCode != 0 || !File.Exists(completionPath))
        {
            Fail(new InvalidOperationException($"Unity bundle rebuild failed. See {build.LogPath}"));
            yield break;
        }

        int placedObjectCount;
        bool hasRemainingObjects;
        AsyncOperation unloadUnusedAssets;
        try
        {
            File.Delete(completionPath);
            List<LevelObject> placedObjects = ObjectsHelper.GetObjectsByGuid(build.AssetGuid);
            placedObjectCount = placedObjects.Count;
            EditorObjects.clearSelection();
            if (placedObjects.Count > 0)
            {
                LevelObjects.step++;
                foreach (LevelObject placedObject in placedObjects)
                {
                    if (placedObject.transform != null) LevelObjects.registerRemoveObject(placedObject.transform);
                }
            }

            UnregisterObjectAsset(build.AssetGuid);

            MasterBundleConfig? loadedMasterBundle = SDG.Unturned.Assets.findMasterBundleByPath(build.OutputPath);
            if (loadedMasterBundle != null &&
                string.Equals(Path.GetFullPath(loadedMasterBundle.directoryPath), Path.GetFullPath(build.OutputPath), StringComparison.OrdinalIgnoreCase))
            {
                loadedMasterBundle.unload();
                SDG.Unturned.Assets.allMasterBundles.Remove(loadedMasterBundle);
            }

            Directory.Delete(build.AssetDirectory, true);
            string objectsPath = Path.Combine(build.OutputPath, "Objects");
            hasRemainingObjects = Directory.Exists(objectsPath) && Directory.GetDirectories(objectsPath).Length > 0;
            if (!hasRemainingObjects)
            {
                string masterBundlePath = Path.Combine(build.OutputPath, "MasterBundle.dat");
                if (File.Exists(masterBundlePath)) File.Delete(masterBundlePath);
            }
            unloadUnusedAssets = Resources.UnloadUnusedAssets();
        }
        catch (Exception exception)
        {
            Fail(exception);
            yield break;
        }

        while (!unloadUnusedAssets.isDone) yield return null;

        MasterBundleConfig? reloadedMasterBundle = null;
        if (hasRemainingObjects)
        {
            try
            {
                SDG.Unturned.Assets.reload(build.OutputPath);
            }
            catch (Exception exception)
            {
                Fail(exception);
                yield break;
            }

            yield return null;
            float reloadDeadline = Time.realtimeSinceStartup + 30f;
            while (Time.realtimeSinceStartup < reloadDeadline)
            {
                reloadedMasterBundle = SDG.Unturned.Assets.findMasterBundleByPath(build.OutputPath);
                if (!SDG.Unturned.Assets.isLoading && reloadedMasterBundle?.assetBundle != null) break;
                yield return new WaitForSeconds(0.1f);
            }
            if (reloadedMasterBundle?.assetBundle == null)
            {
                Fail(new InvalidOperationException("Unturned did not finish reloading the remaining compound objects."));
                yield break;
            }
        }

        try
        {
            SDG.Unturned.Assets.onAssetsRefreshed?.Invoke();
            Directory.Delete(build.OperationPath, true);
            _selectedCompoundAssetGuid = null;
            _removeButton.IsVisible = false;
            Complete($"Removed compound object {build.AssetGuid:N}, unloaded it from memory, and removed {placedObjectCount:N0} placed instance(s).");
        }
        catch (Exception exception)
        {
            Fail(exception);
        }
    }

    private static void UnregisterObjectAsset(Guid assetGuid)
    {
        ObjectAsset? removedAsset = SDG.Unturned.Assets.find<ObjectAsset>(assetGuid);
        if (removedAsset == null) return;

        SDG.Unturned.Assets.AssetMapping mapping = SDG.Unturned.Assets.defaultAssetMapping;
        bool removedFromMapping = false;
        if (mapping.assetDictionary.TryGetValue(assetGuid, out Asset? mappedAsset) && ReferenceEquals(mappedAsset, removedAsset))
        {
            mapping.assetDictionary.Remove(assetGuid);
            mapping.assetList.Remove(removedAsset);
            removedFromMapping = true;
        }
        Dictionary<ushort, Asset> legacyObjects = mapping.legacyAssetsTable[EAssetType.OBJECT];
        if (legacyObjects.TryGetValue(removedAsset.id, out Asset? legacyAsset) && ReferenceEquals(legacyAsset, removedAsset))
        {
            legacyObjects.Remove(removedAsset.id);
            removedFromMapping = true;
        }
        if (removedFromMapping) mapping.modificationCounter++;
        removedAsset.origin?.assets.Remove(removedAsset);
        removedAsset.origin = null;
        removedAsset.originMasterBundle = null;
        removedAsset.hasBeenReplaced = true;

        if (EditorObjects.selectedObjectAsset?.GUID == assetGuid)
        {
            EditorLevelObjectsUIPatches.SetSelectedObjectAsset(null);
        }
        string[] deferredModelFields = { "loadedModel", "clientModel", "legacyServerModel", "editorModel" };
        foreach (string fieldName in deferredModelFields)
        {
            FieldInfo field = typeof(ObjectAsset).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
                              ?? throw new MissingFieldException(typeof(ObjectAsset).FullName, fieldName);
            field.SetValue(removedAsset, null);
        }
        removedAsset.skyboxGameObject = null;
        removedAsset.navGameObject = null;
        removedAsset.slotsGameObject = null;
        removedAsset.triggersGameObject = null;
        SDG.Unturned.Assets.onAssetsRefreshed?.Invoke();
    }

    private void Complete(string message)
    {
        _isBuilding = false;
        _combineButton.IsClickable = true;
        _removeButton.IsClickable = true;
        SetStatus(message);
        if (ExtensionManager.TryGetInstance(out PromptsExtension? promptsExtension))
        {
            promptsExtension.DisplayAlert(message);
        }
    }

    private void Fail(Exception exception)
    {
        UnturnedLog.error(exception);
        _isBuilding = false;
        _combineButton.IsClickable = true;
        _removeButton.IsClickable = true;
        string message = "Compound object failed: " + exception.Message;
        SetStatus(message);
        if (ExtensionManager.TryGetInstance(out PromptsExtension? promptsExtension))
        {
            promptsExtension.DisplayAlert(message);
        }
    }

    private void SetStatus(string message)
    {
        _statusLabel.Text = message;
    }

    public void Dispose()
    {
        if (_container == null) return;

        EditorLevelObjectsUI.assetsScrollBox.SizeOffset_Y += 40f;
        _toggleButton.OnClicked -= OnToggleClicked;
        _protectDetailsButton.OnClicked -= OnProtectDetailsClicked;
        _combineButton.OnClicked -= OnCombineClicked;
        _removeButton.OnClicked -= OnRemoveClicked;
        EditorObjectsPatches.OnObjectTransformSelected -= OnObjectTransformSelected;
        EditorObjectsPatches.OnClearSelection -= OnClearSelection;
        _detailProtectedObjects.Clear();
        _container.RemoveChild(_toggleButton);
        _container.RemoveChild(_panel);
    }
}
