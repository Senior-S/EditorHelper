using System;
using System.Collections.Generic;
using EditorHelper2.common.Helpers;
using EditorHelper2.Features.Spawns;
using static EditorHelper2.UI.Builders.UIBuilder;
using SDG.Unturned;
using UnityEngine;

namespace EditorHelper2.UI.Elements;

internal sealed class SpawnAssetGrid : SleekGrid<Asset>
{
    private readonly Dictionary<ISleekElement, Asset> _cards = new();
    private List<Asset> _matches = new();
    private int _cursor = -1;
    private IconStore? _icons;
    private readonly Action<Asset> _select;
    private readonly Func<Asset, string> _label;

    public SpawnAssetGrid(Action<Asset> select, Func<Asset, string> label)
    {
        _select = select;
        _label = label;
        itemWidth = 150;
        itemHeight = 128;
        itemPadding = 8;
        OnCreateElement = Card;
        OnRemoveElement = element => _cards.Remove(element);
    }

    public void ShowResults(List<Asset> matches)
    {
        _icons?.ClearPending();
        _cursor = -1;
        _matches = matches;
        SetData(matches, scrollToTop: true);
    }

    public override void OnDestroy()
    {
        _icons?.Dispose();
        base.OnDestroy();
    }

    public void HandleInput(ISleekField search)
    {
        _icons?.CustomUpdate();
        if (_matches.Count == 0) return;
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            _select(_matches[Mathf.Max(_cursor, 0)]);
            return;
        }

        int step = Input.GetKeyDown(KeyCode.DownArrow) ? Columns
            : Input.GetKeyDown(KeyCode.UpArrow) ? -Columns
            : Input.GetKeyDown(KeyCode.LeftArrow) ? -1
            : Input.GetKeyDown(KeyCode.RightArrow) ? 1 : 0;
        if (step == 0) return;
        search.ClearFocus();
        _cursor = Mathf.Clamp(Mathf.Max(0, _cursor) + step, 0, _matches.Count - 1);
        Reveal(_cursor);
        foreach (KeyValuePair<ISleekElement, Asset> card in _cards)
            ((ISleekButton)card.Key).BackgroundColor = CardColor(card.Value);
    }

    private SleekColor CardColor(Asset asset) => _cursor >= 0 && asset == _matches[_cursor]
        ? new Color(0.18f, 0.52f, 0.68f)
        : GlazierConst.DefaultButtonBackgroundColor;

    private ISleekElement Card(Asset asset)
    {
        ISleekButton button = Glazier.Get().CreateButton();
        _cards.Add(button, asset);
        button.BackgroundColor = CardColor(asset);
        button.TooltipText = asset.id == 0
            ? SpawnAssetCatalog.Title(asset)
            : $"{SpawnAssetCatalog.EntryTitle(asset)}  /  {asset.name}  /  #{asset.id}";
        if (asset is VehicleRedirectorAsset { SpawnPaintColor: null, LoadPaintColor: not null })
            button.TooltipText += "\nOriginal paint shown. Spawn color may vary.";

        _icons ??= new IconStore(264, 156);
        ISleekImage image = Glazier.Get().CreateImage();
        image.ShouldDestroyTexture = false;
        Place(button, image, 9, 4, 132, 78);
        _icons.RequestSpawnIcon(asset, (_, texture) =>
        {
            if (_cards.ContainsKey(button)) image.UpdateTexture(texture);
        });

        ISleekLabel label = Glazier.Get().CreateLabel();
        Place(button, label, 4, 78, 142, 48);
        label.Text = _label(asset);
        button.OnClicked += _ => _select(asset);
        return button;
    }
}
