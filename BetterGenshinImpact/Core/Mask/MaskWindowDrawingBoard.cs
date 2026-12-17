using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;

namespace BetterGenshinImpact.Core.Mask;

/// <summary>
/// Storage of the drawing content of the mask window.
/// The business thread writes the immutable snapshot, and the UI side subscribes to <see cref="Changed"/> and then merges and pulls it.
/// </summary>
public sealed class MaskWindowDrawingBoard : IMaskWindowDrawingBoard, IMaskWindowSnapshotSource<MaskWindowDrawingSnapshot>
{
    private readonly object _lock = new();

    private ImmutableDictionary<string, MaskWindowDrawingEntry> _entries =
        ImmutableDictionary.Create<string, MaskWindowDrawingEntry>(StringComparer.Ordinal);

    private MaskWindowDrawingSnapshot _current = MaskWindowDrawingSnapshot.Empty;

    public MaskWindowDrawingSnapshot Current => Volatile.Read(ref _current);

    public event Action? Changed;

    public void Set(MaskWindowDrawingGroup group, IReadOnlyList<MaskWindowDrawingShape>? shapes)
    {
        if (shapes == null || shapes.Count == 0)
        {
            Clear(group);
            return;
        }

        // Make a copy. Modifying the original list later will not affect the existing content.
        var copy = shapes.ToArray();
        lock (_lock)
        {
            if (_entries.TryGetValue(group.Name, out var existing)
                && existing.Group == group
                && existing.Shapes.SequenceEqual(copy))
            {
                return;
            }

            _entries = _entries.SetItem(group.Name, new MaskWindowDrawingEntry(group, copy));
            PublishLocked();
        }

        Changed?.Invoke();
    }

    public void Clear(MaskWindowDrawingGroup group)
    {
        lock (_lock)
        {
            if (!_entries.ContainsKey(group.Name))
            {
                return;
            }

            _entries = _entries.Remove(group.Name);
            PublishLocked();
        }

        Changed?.Invoke();
    }

    public void ClearAll()
    {
        lock (_lock)
        {
            if (_entries.IsEmpty)
            {
                return;
            }

            _entries = _entries.Clear();
            PublishLocked();
        }

        Changed?.Invoke();
    }

    private void PublishLocked()
    {
        var entries = _entries.IsEmpty ? Array.Empty<MaskWindowDrawingEntry>() : _entries.Values.ToArray();
        Volatile.Write(ref _current, new MaskWindowDrawingSnapshot(_current.Version + 1, entries));
    }
}
