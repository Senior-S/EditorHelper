using System;
using EditorHelper2.Features.Spawns;
using SDG.Unturned;
using Items = SDG.Unturned.EditorSpawnsItemsUI;
using Animals = SDG.Unturned.EditorSpawnsAnimalsUI;
using Vehicles = SDG.Unturned.EditorSpawnsVehiclesUI;
using Zombies = SDG.Unturned.EditorSpawnsZombiesUI;

namespace EditorHelper2.Extensions.Spawns;

internal sealed class SpawnTab(
    EAssetType assetType, ISleekUInt16Field id, SleekButtonIcon addEntry, System.Action deselect,
    Func<(int Table, int Tier, ISleekButton[]? Groups, int Entry, ISleekButton[]? Entries)> selection,
    ISleekField? tierName = null, ISleekUInt16Field? externalId = null)
{
    public EAssetType AssetType { get; } = assetType;
    public ISleekUInt16Field Id { get; } = id;
    public SleekButtonIcon AddEntry { get; } = addEntry;
    public ISleekField? TierName { get; } = tierName;
    public ISleekUInt16Field? ExternalId { get; } = externalId;
    public bool IsClothing => TierName == null;
    public bool HasCategories => AssetType == EAssetType.ITEM && !IsClothing;
    public int? ClothingSlot => IsClothing ? EditorSpawnsZombiesUI.selectedSlot : null;
    public System.Action Deselect { get; } = deselect;
    public Func<(int Table, int Tier, ISleekButton[]? Groups, int Entry, ISleekButton[]? Entries)> Selection { get; } = selection;

    public SpawnCategoryStore? GetCategoryStore()
    {
        if (!HasCategories) return null;
        ItemTable table = LevelItems.tables[EditorSpawns.selectedItem];
        return new SpawnCategoryStore(SDG.Unturned.Level.info.path, table.name, table.tiers[Items.selectedTier].name);
    }

    public static SpawnTab Bind(Type view)
    {
        if (view == typeof(Items))
            return new SpawnTab(EAssetType.ITEM, Items.itemIDField, Items.addItemButton,
                () => Items.onClickedTableButton(Items.tableButtons[EditorSpawns.selectedItem]),
                () => (EditorSpawns.selectedItem, Items.selectedTier, Items.tierButtons,
                    Items.selectItem, Items.itemButtons),
                Items.tierNameField, Items.tableIDField);

        if (view == typeof(Vehicles))
            return new SpawnTab(EAssetType.VEHICLE, Vehicles.vehicleIDField, Vehicles.addVehicleButton,
                () => Vehicles.onClickedTableButton(Vehicles.tableButtons[EditorSpawns.selectedVehicle]),
                () => (EditorSpawns.selectedVehicle, Vehicles.selectedTier, Vehicles.tierButtons,
                    Vehicles.selectVehicle, Vehicles.vehicleButtons),
                Vehicles.tierNameField, Vehicles.tableIDField);

        if (view == typeof(Animals))
            return new SpawnTab(EAssetType.ANIMAL, Animals.animalIDField, Animals.addAnimalButton,
                () => Animals.onClickedTableButton(Animals.tableButtons[EditorSpawns.selectedAnimal]),
                () => (EditorSpawns.selectedAnimal, Animals.selectedTier, Animals.tierButtons,
                    Animals.selectAnimal, Animals.animalButtons),
                Animals.tierNameField, Animals.tableIDField);

        if (view == typeof(Zombies))
            return new SpawnTab(EAssetType.ITEM, Zombies.itemIDField, Zombies.addItemButton,
                () => Zombies.onClickedTableButton(Zombies.tableButtons[EditorSpawns.selectedZombie]),
                () => (EditorSpawns.selectedZombie, Zombies.selectedSlot, Zombies.slotButtons,
                    Zombies.selectItem, Zombies.clothButtons));

        throw new ArgumentOutOfRangeException(nameof(view));
    }
}
