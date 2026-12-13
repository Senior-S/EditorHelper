using System;
using System.Collections.Generic;
using System.Linq;
using EditorHelper2.Features.Spawns;
using SDG.Unturned;

namespace EditorHelper2.Extensions.Spawns;

internal sealed class SpawnAssetInput
{
    private readonly ISleekButton _browse = Glazier.Get().CreateButton();
    private readonly ISleekButton _manual = Glazier.Get().CreateButton();
    private readonly SpawnBrowser _browser;
    private readonly SpawnTab _tab;
    private bool _manualEntry;
    private object? _editing;
    private (int Table, int Tier) _location;
    public string? EditHint { get; private set; }

    public SpawnAssetInput(SpawnTab tab, SleekFullscreenBox root, ISleekScrollView details, ISleekElement[] workspace)
    {
        _tab = tab;
        _tab.Id.SizeOffset_X = 146;
        _tab.Id.IsVisible = false;
        _browse.PositionOffset_X = 240;
        _browse.SizeOffset_X = 146;
        _browse.SizeOffset_Y = 30;
        details.AddChild(_browse);
        _manual.PositionOffset_X = 392;
        _manual.SizeOffset_X = 48;
        _manual.SizeOffset_Y = 30;
        _manual.Text = "ID";
        _manual.TooltipText = "Switch between manual ID entry and browsing";
        details.AddChild(_manual);
        _browser = new SpawnBrowser(root, tab, id =>
        {
            tab.Id.Value = id;
            UpdateInput();
        }, workspace);
        _browse.OnClicked += _ => _browser.Open();
        _manual.OnClicked += _ =>
        {
            _manualEntry = !_manualEntry;
            _manual.Text = _manualEntry ? "Grid" : "ID";
            _tab.Id.IsVisible = _manualEntry;
            _browse.IsVisible = !_manualEntry;
            if (!_manualEntry)
            {
                UpdateInput();
                _browser.Open();
            }
        };
        tab.AddEntry.onClickedButton += _ =>
        {
            _editing = null;
            EditHint = null;
            UpdateInput();
        };
        UpdateInput();
    }

    public void Close()
    {
        _editing = null;
        EditHint = null;
        _browser.Close();
    }

    public void ClickEntry(int table, int tier, int index)
    {
        if (_tab.IsClothing)
            Edit(LevelZombies.tables[table].slots[tier].table, row => row.item, id => new ZombieCloth(id));
        else if (_tab.AssetType == EAssetType.ITEM)
            Edit(LevelItems.tables[table].tiers[tier].table, row => row.item, id => new ItemSpawn(id));
        else if (_tab.AssetType == EAssetType.ANIMAL)
            Edit(LevelAnimals.tables[table].tiers[tier].table, row => row.animal, id => new AnimalSpawn(id));
        else
            Edit(LevelVehicles.tables[table].tiers[tier].table, row => row.vehicle, id => new VehicleSpawn(id));

        void Edit<T>(List<T> rows, Func<T, ushort> getId, Func<ushort, T> create) where T : class
        {
            T row = rows[index];
            ushort candidate = _tab.Id.Value;
            if (_editing == row && candidate != getId(row))
            {
                Asset? asset = SDG.Unturned.Assets.find(_tab.AssetType, candidate);
                if (!SpawnAssetCatalog.Accepts(asset, _tab.ClothingSlot) || rows.Any(other => getId(other) == candidate))
                {
                    EditHint = "Choose a valid, non-duplicate entry";
                    return;
                }

                rows[index] = create(candidate);
                EditHint = null;
                _editing = null;
            }
            else
            {
                _editing = row;
                EditHint = "Pick a replacement, then click this row again";
                _tab.Id.Value = getId(row);
            }
            UpdateInput();
        }
    }

    public void Refresh(bool visible, int table, int tier)
    {
        if (_location != (table, tier))
        {
            _location = (table, tier);
            _editing = null;
            EditHint = null;
        }
        _manual.PositionOffset_Y = _browse.PositionOffset_Y = _tab.Id.PositionOffset_Y;
        _manual.IsVisible = visible;
        _tab.Id.IsVisible = visible && _manualEntry;
        _browse.IsVisible = visible && !_manualEntry;
    }

    private void UpdateInput()
    {
        Asset? asset = _tab.Id.Value == 0 ? null : SDG.Unturned.Assets.find(_tab.AssetType, _tab.Id.Value);
        _browse.Text = asset != null ? SpawnAssetCatalog.EntryTitle(asset) : (_tab.Id.Value != 0 ? $"#{_tab.Id.Value}" : $"Choose {_tab.AssetType.ToString().ToLowerInvariant()}");
        _browse.TooltipText = asset == null ? "Browse by name or ID" : $"{asset.name}  /  #{asset.id}";
    }
}
