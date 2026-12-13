using EditorHelper2.Extensions.Spawns;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SDG.Unturned;
using Items = SDG.Unturned.EditorSpawnsItemsUI;
using Animals = SDG.Unturned.EditorSpawnsAnimalsUI;
using Vehicles = SDG.Unturned.EditorSpawnsVehiclesUI;
using Zombies = SDG.Unturned.EditorSpawnsZombiesUI;

namespace EditorHelper2.Patches.UI;

[HarmonyPatch]
internal static class SpawnTabPatches
{
    internal static readonly ConditionalWeakTable<SleekFullscreenBox, SpawnWorkspace> Views = new();

    private static IEnumerable<MethodBase> TargetMethods() =>
        new[] { typeof(Items), typeof(Animals), typeof(Vehicles), typeof(Zombies) }
            .SelectMany(type => new[] { "open", "close", "updateTables", "updateSelection" }
                .Select(method => AccessTools.Method(type, method)));

    private static void Postfix(MethodBase __originalMethod, SleekFullscreenBox ___container,
        ISleekScrollView ___tableScrollBox, ISleekScrollView ___spawnsScrollBox, ISleekField ___tableNameField,
        SleekButtonIcon ___addTableButton, SleekButtonIcon ___removeTableButton, ISleekBox ___selectedBox,
        ISleekButton[] ___tableButtons)
    {
        if (!Views.TryGetValue(___container, out SpawnWorkspace view))
        {
            if (__originalMethod.Name != "open") return;
            view = new SpawnWorkspace(SpawnTab.Bind(__originalMethod.DeclaringType!), ___container, ___tableScrollBox,
                ___spawnsScrollBox, ___tableNameField, ___addTableButton, ___removeTableButton, ___selectedBox);
            Views.Add(___container, view);
        }

        if (__originalMethod.Name == "close")
            view.Close();
        else
            view.Refresh(___tableButtons);
    }

}

[HarmonyPatch]
internal static class SpawnEntryPatches
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(Items), nameof(Items.onClickItemButton));
        yield return AccessTools.Method(typeof(Animals), nameof(Animals.onClickAnimalButton));
        yield return AccessTools.Method(typeof(Vehicles), nameof(Vehicles.onClickVehicleButton));
        yield return AccessTools.Method(typeof(Zombies), nameof(Zombies.onClickItemButton));
    }

    private static void Prefix(SleekFullscreenBox ___container, ISleekElement __0)
    {
        if (SpawnTabPatches.Views.TryGetValue(___container, out SpawnWorkspace view))
            view.ClickEntry(__0);
    }
}

[HarmonyPatch(typeof(EditorSpawns), "Update")]
internal static class SpawnPlacementPatch
{
    private static bool Prefix() => SpawnBrowser.Active == null;
}
