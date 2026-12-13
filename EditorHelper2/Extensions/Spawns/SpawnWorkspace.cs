using EditorHelper2.Features.Spawns;
using SDG.Unturned;
using UnityEngine;

namespace EditorHelper2.Extensions.Spawns;

internal sealed class SpawnWorkspace
{
    private static readonly Color Highlight = new(0.18f, 0.52f, 0.68f);
    private readonly SpawnTab _tab;
    private readonly SpawnAssetInput _input;
    private readonly ISleekBox _guide = Glazier.Get().CreateBox();
    private readonly ISleekBox _selected;
    private readonly SleekButtonIcon _add;
    private readonly SleekButtonIcon _remove;
    private readonly ISleekButton _deselect = Glazier.Get().CreateButton();
    private readonly ISleekField _name;
    private readonly ISleekScrollView _details;

    public SpawnWorkspace(SpawnTab tab, SleekFullscreenBox root, ISleekScrollView tables, ISleekScrollView details,
        ISleekField name, SleekButtonIcon add, SleekButtonIcon remove, ISleekBox selected)
    {
        _tab = tab;
        _details = details;
        _name = name;
        _selected = selected;
        _add = add;
        _remove = remove;

        tables.PositionScale_X = name.PositionScale_X = add.PositionScale_X = remove.PositionScale_X = selected.PositionScale_X = 0;
        tables.PositionOffset_X = 0;
        tables.SizeOffset_X = 230;
        tables.SizeScale_Y = 1;
        tables.SizeOffset_Y = -350;
        name.UpdateLabel("");
        name.PositionOffset_X = add.PositionOffset_X = 0;
        remove.PositionOffset_X = 120;
        name.PositionScale_Y = add.PositionScale_Y = remove.PositionScale_Y = 1;
        name.PositionOffset_Y = -220;
        add.PositionOffset_Y = remove.PositionOffset_Y = -180;
        add.text = "Create";
        _deselect.PositionScale_Y = 1;
        _deselect.PositionOffset_X = 0;
        _deselect.PositionOffset_Y = -180;
        _deselect.SizeOffset_X = 110;
        _deselect.SizeOffset_Y = 30;
        _deselect.Text = "New table";
        _deselect.OnClicked += _ => tab.Deselect();
        root.AddChild(_deselect);
        remove.text = "Delete";
        selected.UpdateLabel("");
        selected.PositionOffset_X = 0;
        details.PositionOffset_Y = 120;
        details.SizeOffset_Y = -120;

        _guide.PositionScale_X = 1;
        _guide.PositionOffset_X = -300;
        _guide.PositionOffset_Y = 80;
        _guide.SizeOffset_X = 300;
        _guide.SizeOffset_Y = 30;
        root.AddChild(_guide);

        if (tab.ExternalId != null)
        {
            tab.ExternalId.UpdateLabel("External table ID");
            tab.ExternalId.TooltipText = "Leave at 0 to use these tiers. A nonzero spawn asset ID overrides them.";
        }

        _input = new SpawnAssetInput(tab, root, details,
            new ISleekElement[] { tables, details, name, _deselect, remove, selected, _guide });
    }

    public void Close() => _input.Close();

    public void ClickEntry(ISleekElement button)
    {
        var selection = _tab.Selection();
        int index = System.Array.IndexOf(selection.Entries!, button);
        _input.ClickEntry(selection.Table, selection.Tier, index);
    }

    public void Refresh(ISleekButton[] tables)
    {
        (int table, int tier, ISleekButton[]? groups, int entry, ISleekButton[]? entries) = _tab.Selection();
        bool hasTier = groups != null && tier < groups.Length;

        for (int i = 0; i < tables.Length; i++)
        {
            tables[i].PositionOffset_X = 0;
            tables[i].BackgroundColor = i == table ? Highlight : SleekColor.BackgroundIfLight(Color.black);
        }

        bool selected = table < tables.Length;
        _details.IsVisible = selected;
        _add.IsVisible = !selected;
        _deselect.IsVisible = selected;
        _remove.isClickable = selected;
        _name.PlaceholderText = selected ? "Rename table" : "New table name";
        _name.TooltipText = selected ? "Renames the selected table as you type" : "Enter a name, then click Create";
        if (!selected) _selected.Text = $"Spawn tables  /  {tables.Length}";
        _input.Refresh(selected && hasTier, table, tier);
        _guide.Text = _input.EditHint ?? (!selected ? "Select or create a table on the left"
            : _tab.IsClothing ? "Select a slot to browse clothing"
            : !hasTier ? "Choose a tier or enter a new tier name"
            : "Set chances and add entries");
        if (_tab.TierName != null)
        {
            _tab.TierName.UpdateLabel(hasTier ? "Rename tier" : "New tier");
            _tab.TierName.TooltipText = "Click the selected tier again to start a new one.";
        }

        if (selected && hasTier) groups![tier].BackgroundColor = Highlight;
        if (_tab.AssetType == EAssetType.VEHICLE && selected && hasTier && entries != null)
        {
            VehicleTier vehicleTier = LevelVehicles.tables[table].tiers[tier];
            for (int i = 0; i < entries.Length; i++)
            {
                ushort id = vehicleTier.table[i].vehicle;
                if (SDG.Unturned.Assets.find(EAssetType.VEHICLE, id) is VehicleRedirectorAsset redirect)
                    entries[i].Text = $"{id} {SpawnAssetCatalog.EntryTitle(redirect)}";
            }
        }
        if (entries != null && entry < entries.Length) entries[entry].BackgroundColor = Highlight;
    }
}
