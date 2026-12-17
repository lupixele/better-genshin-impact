using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.AccountRecords;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>Multiple cards at the bottom are displayed and operated independently, following the verification rules of item selection, hovering and storage services. </summary>
public partial class AccountRecordsInventoryViewModel
{
    /// <summary>All unarchived items of the current item; each group of prompts has an independent fixed operation target. </summary>
    public ObservableCollection<AccountRecordsNoticeCard> NoticeCards { get; } = [];
    /// <summary> Whether the event card is being displayed. </summary>
    public bool HasNoticeCards => NoticeCards.Count > 0;
    /// <summary>When there is no card, the normal status is displayed. When there is a card, independent operation errors or import summaries are still displayed. </summary>
    public bool ShowStatusMessage => !HasNoticeCards || Status != AccountRecordsErrorMessages.ForDisplay(NoticeRow?.Event?.Message ?? NoticeRow?.Error?.Message ?? "");

    /// <summary>Replaces the card with the current snapshot and refreshes the visibility of the status area. </summary>
    private void RefreshNoticeCards()
    {
        NoticeCards.Clear();
        if (NoticeRow != null && _noticeUid == Uid)
            foreach (var card in AccountRecordsNoticeCard.Build(_workspace, NoticeRow.Name)) NoticeCards.Add(card);
        OnPropertyChanged(nameof(HasNoticeCards));
        OnPropertyChanged(nameof(ShowStatusMessage));
        OnPropertyChanged(nameof(HasStatus));
    }

    /// <summary>Reject button requests from old accounts, old hover targets, or button requests that have been replaced by refresh. </summary>
    private bool IsCurrentCard(AccountRecordsNoticeCard? card) => card != null && card.Uid == Uid &&
        card.Uid == _noticeUid && NoticeRow?.Name == card.Name && NoticeCards.Contains(card);

    /// <summary>Open the item event corresponding to this card and locate the latest event in the group. </summary>
    [RelayCommand]
    private Task OpenNoticeCardEvents(AccountRecordsNoticeCard? card) => IsCurrentCard(card)
        ? OpenEventRecordsAsync(card!.Uid, card.Name, card.EventIds.FirstOrDefault()) : Task.CompletedTask;

    /// <summary>Error merge card uses explicit discard entry for current inventory exception. </summary>
    [RelayCommand]
    private async Task ResolveNoticeCard(AccountRecordsNoticeCard? card)
    {
        if (!IsCurrentCard(card) || !card!.CanResolve) return;
        await RunManualAsync(() => _store.ResolveAsync(card.Uid, card.Name, card.ErrorId!, false,
            card.EventVersions));
    }

    /// <summary>Only the events fixed in this card when displayed are archived; matters to be verified cannot be archived. </summary>
    [RelayCommand]
    private async Task ArchiveNoticeCard(AccountRecordsNoticeCard? card)
    {
        if (!IsCurrentCard(card) || !card!.CanArchive) return;
        if (card.State == "Completed")
        {
            await RunManualAsync(() => _store.ArchiveCompletedEventsAsync(card.Uid, card.Kind, card.EventIds));
            return;
        }
        await RunManualAsync(() => _store.ArchiveNoticeEventsAsync(card.Uid, card.Name, card.EventVersions));
    }

    /// <summary>Batch archiving still uses the same qualifications on the server side and will not be expanded by the card to relieve the original blocking conditions. </summary>
    [RelayCommand]
    private async Task ArchiveNoticeCardBatch(AccountRecordsNoticeCard? card)
    {
        if (!IsCurrentCard(card) || !card!.CanBatchArchive) return;
        await RunManualAsync(() => _store.ArchiveCompletedEventsAsync(card.Uid, card.Kind, card.BatchArchiveIds));
    }
}
