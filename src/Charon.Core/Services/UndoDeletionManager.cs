using Charon.Core.Models;

namespace Charon.Core.Services;

public sealed class UndoDeletionManager
{
    private List<TransferItem>? _pendingItems;

    public bool HasPending => _pendingItems is { Count: > 0 };
    public int PendingCount => _pendingItems?.Count ?? 0;

    /// <summary>
    /// Stages items for deletion during the undo window.
    /// Any previously staged batch is returned so the caller can commit physical cache deletion for it.
    /// </summary>
    public IReadOnlyList<TransferItem> StageDeletion(IEnumerable<TransferItem> items)
    {
        var previous = _pendingItems ?? [];
        _pendingItems = items.ToList();
        return previous;
    }

    /// <summary>
    /// Cancels the pending deletion and returns the items to restore.
    /// </summary>
    public IReadOnlyList<TransferItem> Undo()
    {
        if (_pendingItems is null || _pendingItems.Count == 0)
            return [];

        var restored = _pendingItems;
        _pendingItems = null;
        return restored;
    }

    /// <summary>
    /// Finalizes the pending deletion (e.g. after 3s timeout or app shutdown) and returns items ready for physical cache cleanup.
    /// </summary>
    public IReadOnlyList<TransferItem> FlushForPhysicalCleanup()
    {
        if (_pendingItems is null || _pendingItems.Count == 0)
            return [];

        var toCommit = _pendingItems;
        _pendingItems = null;
        return toCommit;
    }
}
