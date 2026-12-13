using System;
using System.Collections.Generic;
using System.Linq;
using SDG.Unturned;

namespace EditorHelper2.Features.Spawns;

internal static class SpawnAssetCatalog
{
    public static List<Asset> Load(EAssetType type, int? clothingSlot) =>
        SDG.Unturned.Assets.currentAssetMapping.legacyAssetsTable[type].Values
            .Where(asset => Accepts(asset, clothingSlot))
            .OrderBy(Title, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static bool Accepts(Asset? asset, int? clothingSlot) =>
        asset != null && asset.id != 0 && asset switch
        {
            ItemAsset item when clothingSlot.HasValue => clothingSlot switch
            {
                0 => item.type == EItemType.SHIRT,
                1 => item.type == EItemType.PANTS,
                _ => item.type is EItemType.HAT or EItemType.BACKPACK or EItemType.VEST or EItemType.MASK or EItemType.GLASSES
            },
            ItemAsset item => !item.isPro,
            VehicleRedirectorAsset redirect => redirect.TargetVehicle.Find() != null,
            AnimalAsset or VehicleAsset => true,
            _ => false
        };

    public static List<Asset> Filter(List<Asset> assets, string category, string query) =>
        assets.Where(asset =>
            (category == "" || asset is ItemAsset item && item.type.ToString() == category) &&
            (EntryTitle(asset).Contains(query, StringComparison.OrdinalIgnoreCase) ||
             asset.name.Contains(query, StringComparison.OrdinalIgnoreCase) || asset.id.ToString().Contains(query))).ToList();

    public static Guid VehicleModel(Asset asset) =>
        asset is VehicleRedirectorAsset redirect ? redirect.TargetVehicle.GUID : asset.GUID;

    public static string EntryTitle(Asset asset)
    {
        if (asset is not VehicleRedirectorAsset redirect || redirect.TargetVehicle.Find() is not VehicleAsset model)
            return Title(asset);

        string prefix = model.name + "_";
        string variant = asset.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? asset.name.Substring(prefix.Length)
            : asset.name;
        return $"{Title(model)} ({variant.Replace('_', ' ')})";
    }

    public static string Title(Asset asset)
    {
        if (asset is VehicleRedirectorAsset redirect && redirect.TargetVehicle.Find() is VehicleAsset vehicle)
            asset = vehicle;

        return string.IsNullOrWhiteSpace(asset.FriendlyName) ? asset.name : asset.FriendlyName;
    }
}
