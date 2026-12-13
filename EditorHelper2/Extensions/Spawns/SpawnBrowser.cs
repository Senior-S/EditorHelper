using System;
using System.Collections.Generic;
using EditorHelper2.Features.Spawns;
using System.Linq;
using EditorHelper2.UI.Elements;
using static EditorHelper2.UI.Builders.UIBuilder;
using SDG.Unturned;
using UnityEngine;

namespace EditorHelper2.Extensions.Spawns;

internal sealed class SpawnBrowser
{
    public static SpawnBrowser? Active { get; private set; }
    private readonly ISleekBox _panel = Glazier.Get().CreateBox();
    private readonly ISleekField _search = Glazier.Get().CreateStringField();
    private readonly ISleekLabel _status = Glazier.Get().CreateLabel();
    private readonly ISleekScrollView _categories = Glazier.Get().CreateScrollView();
    private readonly ISleekButton _pin = Glazier.Get().CreateButton();
    private readonly SpawnAssetGrid _grid;
    private readonly Action<ushort> _select;
    private readonly Dictionary<Asset, List<Asset>> _variants = new();
    private bool _showingVariants;
    private readonly ISleekElement[] _workspace;
    private readonly SpawnTab _tab;
    private List<Asset> _assets = new();
    private string _category = "";
    private string _saved = "";
    private SpawnCategoryStore? _preferences;

    public SpawnBrowser(SleekFullscreenBox root, SpawnTab tab, Action<ushort> select, ISleekElement[] workspace)
    {
        _workspace = workspace;
        _select = select;
        _grid = new SpawnAssetGrid(SelectCard, CardLabel);
        _tab = tab;
        _panel.PositionScale_X = _panel.PositionScale_Y = 0.5f;
        _panel.IsVisible = false;
        root.AddChild(_panel);

        Place(_panel, _search, 12, 12, -142, 32);
        _search.SizeScale_X = 1;
        _search.PlaceholderText = "Search by name, ID or asset filename";
        _search.OnTextChanged += (_, _) => Filter();
        ISleekButton back = Glazier.Get().CreateButton();
        Place(_panel, back, -120, 12, 108, 32);
        back.PositionScale_X = 1;
        back.Text = "Back [Esc]";
        back.OnClicked += _ => Back();
        Place(_panel, _status, 12, 50, -24, 28);
        _status.SizeScale_X = 1;
        Place(_panel, _categories, 12, 86, 190, -140);
        _categories.IsVisible = tab.AssetType == EAssetType.ITEM;
        _categories.ScaleContentToWidth = true;
        _categories.ReduceWidthWhenScrollbarVisible = true;
        _categories.SizeScale_Y = 1;
        Place(_panel, _pin, 12, -44, 158, 32);
        _pin.PositionScale_Y = 1;
        _pin.IsVisible = tab.HasCategories;
        _pin.OnClicked += _ => SaveCategory();
        Place(_panel, _grid, tab.AssetType == EAssetType.ITEM ? 214 : 12, 86, 0, -98);
        _grid.SizeScale_Y = 1;
    }

    public void Open()
    {
        Active = this;
        SDG.Unturned.Level.onLevelExited += Close;
        float scale = GraphicsSettings.userInterfaceScale;
        float space = Screen.width / scale - 48 - _grid.PositionOffset_X - 32;
        int columns = Mathf.Clamp(Mathf.FloorToInt(space / 158), 1, _tab.AssetType == EAssetType.ITEM ? 5 : 6);
        _grid.SizeOffset_X = columns * 158 + 20;
        _panel.SizeOffset_X = _grid.PositionOffset_X + _grid.SizeOffset_X + 12;
        _panel.SizeOffset_Y = Mathf.Min(760, Screen.height / scale - 196);
        _panel.PositionOffset_X = -_panel.SizeOffset_X / 2;
        _panel.PositionOffset_Y = -_panel.SizeOffset_Y / 2;
        _assets = SpawnAssetCatalog.Load(_tab.AssetType, _tab.ClothingSlot);
        _preferences = _tab.GetCategoryStore();
        _saved = _preferences?.Load() ?? "";

        _categories.RemoveAllChildren();
        string[] types = _assets.OfType<ItemAsset>().Select(item => item.type.ToString()).Distinct().OrderBy(t => t).Prepend("").ToArray();
        _category = types.Contains(_saved) ? _saved : "";
        for (int i = 0; i < types.Length; i++)
        {
            string category = types[i];
            ISleekButton button = Glazier.Get().CreateButton();
            Place(_categories, button, 0, i * 36, 158, 30);
            button.Text = category == "" ? "All types" : category.Replace('_', ' ');
            button.OnClicked += _ =>
            {
                _category = category;
                Filter();
            };
        }
        _categories.ContentSizeOffset = new Vector2(0, types.Length * 36);
        _categories.ScrollToTop();
        foreach (ISleekElement element in _workspace) element.IsVisible = false;
        _panel.IsVisible = true;
        _search.Text = "";
        Filter();
        _search.FocusControl();
    }

    private void SelectCard(Asset asset)
    {
        if (!_showingVariants && _variants.TryGetValue(asset, out List<Asset> variants))
        {
            _showingVariants = true;
            _status.Text = $"{SpawnAssetCatalog.Title(asset)}   /   Choose a variant   /   Esc to return to models";
            _grid.ShowResults(variants);
            return;
        }

        _select(asset.id);
        Close();
    }

    private string CardLabel(Asset asset)
    {
        return !_showingVariants && _variants.TryGetValue(asset, out List<Asset> variants)
            ? $"{SpawnAssetCatalog.Title(asset)}\n{variants.Count} variants"
            : SpawnAssetCatalog.EntryTitle(asset);
    }

    private void Back()
    {
        if (_showingVariants) Filter();
        else Close();
    }

    private void SaveCategory()
    {
        if (_preferences == null) return;
        _saved = _category == _saved ? "" : _category;
        _preferences.Save(_saved);
        Filter();
    }

    public void Close()
    {
        if (Active != this) return;
        Active = null;
        SDG.Unturned.Level.onLevelExited -= Close;
        _search.ClearFocus();
        _panel.IsVisible = false;
        _grid.ShowResults(new());
        foreach (ISleekElement element in _workspace) element.IsVisible = true;
    }

    private void Filter()
    {
        List<Asset> matches = SpawnAssetCatalog.Filter(_assets, _category, _search.Text.Trim());
        _showingVariants = false;
        _variants.Clear();
        if (_tab.AssetType == EAssetType.VEHICLE)
        {
            List<Asset> models = new();
            foreach (IGrouping<Guid, Asset> group in matches.GroupBy(SpawnAssetCatalog.VehicleModel))
            {
                List<Asset> variants = group.OrderBy(asset => asset.id).ToList();
                Asset card = variants[0];
                if (variants.Count > 1)
                {
                    if (card is VehicleRedirectorAsset redirect && redirect.TargetVehicle.Find() is { DefaultPaintColors.Count: > 0 } model)
                        card = model;
                    _variants.Add(card, variants);
                }
                models.Add(card);
            }
            matches = models;
        }

        string heading = _tab.AssetType == EAssetType.VEHICLE ? "Vehicle models" : _category == "" ? "All types" : _category;
        _status.Text = heading + "   /   " +
            (matches.Count == 0 ? "No matches. Try another name or type." : $"{matches.Count} results   /   Arrows to move   /   Enter to select");
        _pin.Text = _saved != "" && (_saved == _category || _category == "") ? "Clear tier default" : "Set tier default";
        _pin.IsClickable = _saved != "" || _category != "";
        _grid.ShowResults(matches);
    }

    public void HandleModalInput()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Back();
            return;
        }

        _grid.HandleInput(_search);
    }
}
