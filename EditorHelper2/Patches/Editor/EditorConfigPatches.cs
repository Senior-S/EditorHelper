using EditorHelper2.Extensions.Editor.Pause;
using EditorHelper2.Helpers;
using HarmonyLib;
using JetBrains.Annotations;

namespace EditorHelper2.Patches.Editor;

[HarmonyPatch(typeof(SDG.Unturned.Level), nameof(SDG.Unturned.Level.save))]
internal static class EditorConfigPatches
{
    [HarmonyPrefix]
    [UsedImplicitly]
    private static void SwapCinematicLightingBeforeSave()
    {
        CinematicModeExtension.SwapLightingForMapSave();
    }

    [HarmonyPostfix]
    [UsedImplicitly]
    private static void SaveMapEditorConfig()
    {
        MapEditorConfigHelper.Save();
    }

    [HarmonyFinalizer]
    [UsedImplicitly]
    private static void SwapCinematicLightingAfterSave()
    {
        CinematicModeExtension.SwapLightingForMapSave();
    }
}
