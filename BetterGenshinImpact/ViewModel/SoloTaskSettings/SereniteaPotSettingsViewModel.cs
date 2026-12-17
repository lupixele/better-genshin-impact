using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>The exclusive draft settings for receiving the rewards of the Chensong Pot will continue to use the original one-stop pot entry method, purchase date and product selection. </summary>
public partial class SereniteaPotSettingsViewModel : SoloTaskSettingsViewModel
{
    /// <inheritdoc />
    public override string[] EditedParameterNames => ["teleport_type", "secret_treasure_objects"];

    /// <summary>The products supported by Dongtian Baibao are in the same order as the original one-stop product check list. </summary>
    private static readonly string[] Goods = ["Fabric", "Transient Resin", "Hero's Wit", "Wanderer's Advice", "Mystic Enhancement Ore", "Mora", "Sanctifying Essence", "Sanctifying Unction"];

    /// <summary>Snapshot of the pot loading method. </summary>
    private readonly string _originalTeleportType;
    /// <summary>Purchase date when loading; when the purchase is not configured, the default display of the interface will be repeated every day. </summary>
    private readonly string _originalPurchaseSchedule;
    /// <summary>The purchased products when loading, and the order of products that have not been canceled will be retained when saving. </summary>
    private readonly string[] _originalPurchaseItems;

    /// <summary>Enter pot mode option, retain the current value in the imported configuration. </summary>
    public string[] TeleportTypeChoices { get; }
    /// <summary>Purchase date option, the date only affects the purchase of goods, and does not affect the receipt of favor and treasure money. </summary>
    public string[] PurchaseScheduleChoices { get; }
    /// <summary>Purchase items that can be checked; additional items in the imported configuration are also retained. </summary>
    public IReadOnlyList<SereniteaPotPurchaseItemViewModel> PurchaseItems { get; }

    /// <summary>The way to enter the Dust Song Pot. </summary>
    [ObservableProperty] private string _teleportType;
    /// <summary>The date of purchase of Dongtian Baobao products. </summary>
    [ObservableProperty] private string _purchaseSchedule;

    /// <summary>Restore the pot entry method and purchase selection from the effective parameters of the task, without changing the source of the parameters. </summary>
    /// <param name="original">Snapshot of current valid parameters. </param>
    public SereniteaPotSettingsViewModel(JObject original) : base(original)
    {
        _originalTeleportType = ReadString(Original, "teleport_type");
        _teleportType = _originalTeleportType;
        TeleportTypeChoices = WithCurrentChoice(["map transfer", "Dust Song Pot Props"], _originalTeleportType);

        // The first item in the array is the purchase date, and subsequent items are products; the empty configuration only provides interface default values ​​and does not automatically generate purchase parameters.
        var purchase = (Original["secret_treasure_objects"] as JArray)?.Values<string>().OfType<string>().ToArray() ?? [];
        _originalPurchaseSchedule = purchase.FirstOrDefault() ?? "Repeat every day";
        _originalPurchaseItems = purchase.Skip(1).ToArray();
        _purchaseSchedule = _originalPurchaseSchedule;
        PurchaseScheduleChoices = WithCurrentChoice(["Repeat every day", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"], _originalPurchaseSchedule);
        PurchaseItems = Goods.Concat(_originalPurchaseItems).Distinct(StringComparer.Ordinal)
            .Select(name => new SereniteaPotPurchaseItemViewModel(name, _originalPurchaseItems.Contains(name, StringComparer.Ordinal))).ToArray();
        TrackEdits(PurchaseItems);
    }

    /// <summary>Only submit the truly modified settings, and restore the date and product to the original string array of the task. </summary>
    /// <param name="changes">An object that receives changed fields. </param>
    public override void CollectChanges(JObject changes)
    {
        WriteString(changes, "teleport_type", _originalTeleportType, TeleportType);
        if (PurchaseSchedule == _originalPurchaseSchedule
            && PurchaseItems.All(item => item.IsSelected == _originalPurchaseItems.Contains(item.Name, StringComparer.Ordinal)))
        {
            return;
        }

        // The purchasing order of the configured products is retained, and the newly selected products are appended later to avoid editing the date and changing the purchasing priority of the products.
        var selected = PurchaseItems.Where(item => item.IsSelected).Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
        var goods = _originalPurchaseItems.Where(selected.Contains)
            .Concat(PurchaseItems.Where(item => item.IsSelected && !_originalPurchaseItems.Contains(item.Name, StringComparer.Ordinal)).Select(item => item.Name));
        changes["secret_treasure_objects"] = new JArray(new[] { PurchaseSchedule }.Concat(goods));
    }
}
