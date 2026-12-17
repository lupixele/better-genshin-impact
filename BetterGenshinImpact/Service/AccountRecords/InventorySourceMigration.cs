using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BetterGenshinImpact.Service.AccountRecords.Model;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary> Transfer the batch summaries in the old source dictionary to events at one time without adding source analysis logic. </summary>
public sealed partial class InventoryStore
{
    /// <summary>First reliably save the history of each account, and then streamline the source dictionary; Stable ID ensures that it can be executed repeatedly after interruption. </summary>
    private void MigrateSourceAttempts(Dictionary<string, AccountRecordSource> sources)
    {
        var legacy = sources.Values.SelectMany(source => source.LegacyAttempts.Select(attempt => (source, attempt))).ToArray();
        if (legacy.Length == 0) return;
        // The old source accepts a wider range of UIDs; only currently supported accounts are migrated to avoid old data blocking maintenance and writing.
        foreach (var group in legacy.Where(pair => IsValidUid(pair.attempt.Uid)).GroupBy(pair => pair.attempt.Uid))
        {
            var data = Load(group.Key);
            foreach (var (source, attempt) in group)
            {
                var id = "legacy-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.Reference + "\n" + attempt.Id)));
                if (data.Events.Any(item => item.Id == id) || HasReceipt(data, "History report", "Id:" + id)) continue;
                // The old summary lacks complete item-by-item input, retain the original summary, and do not fake inventory or relight.
                data.Events.Add(new InventoryEvent
                {
                    Id = id, Name = "History report", Source = source.Reference, AttemptId = attempt.Id,
                    Kind = "LegacyAttempt", State = attempt.Failed ? "Error" : "Completed", Archived = true,
                    RecordedAt = attempt.CreatedAt, EndedAt = attempt.CreatedAt,
                    Message = "Summary of old source reports.", History = attempt.Errors.ToList()
                });
            }
            PersistInventory(data);
        }
        foreach (var source in sources.Values) source.LegacyAttempts.Clear();
        Write(Path.Combine(_root, "sources.json"), sources);
    }
}
