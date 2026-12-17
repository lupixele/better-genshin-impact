using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.GameTask.AutoFight.Strategy;

/// <summary>Scan the policy file name and time and generate a directory tree; do not read the content or create the directory. </summary>
public static class CombatStrategyCatalog
{
    /// <summary> Scan the allowed policy types in the thread pool, and only text policies are counted in the automatic matching range. </summary>
    public static Task<CombatStrategyCatalogSnapshot> LoadAsync(CombatStrategyKind allowedKinds, CancellationToken ct)
        => Task.Run(() =>
        {
            var roots = new Dictionary<CombatStrategyKind, CombatStrategyNode>();
            var scopes = new List<CombatStrategyNode>();
            foreach (var kind in new[] { CombatStrategyKind.Txt, CombatStrategyKind.Json, CombatStrategyKind.KeyMouse })
            {
                ct.ThrowIfCancellationRequested();
                if ((allowedKinds & kind) == 0 && !(kind == CombatStrategyKind.Txt && allowedKinds.HasFlag(CombatStrategyKind.AutoSelect))) continue;
                var path = Global.Absolute(kind == CombatStrategyKind.KeyMouse ? @"User\KeyMouseScript" : @"User\AutoFight");
                var root = ScanRoot(Path.GetFullPath(path), kind, ct);
                if ((allowedKinds & kind) != 0) roots.Add(kind, root);
                if (kind == CombatStrategyKind.Txt && allowedKinds.HasFlag(CombatStrategyKind.AutoSelect))
                    AddScopes(root, scopes);
            }
            return new CombatStrategyCatalogSnapshot(roots, scopes.AsReadOnly());
        }, ct);

    /// <summary>Tile policy files in depth-first order. </summary>
    public static IEnumerable<CombatStrategyNode> Flatten(CombatStrategyNode root)
    {
        if (!root.IsFolder) yield return root;
        foreach (var child in root.Children)
            foreach (var file in Flatten(child)) yield return file;
    }

    /// <summary>Scan file information, ignore unprivileged directories and reparse points, and avoid directory connection loops. </summary>
    private static CombatStrategyNode ScanRoot(string path, CombatStrategyKind kind, CancellationToken ct)
    {
        var files = new List<FileInfo>();
        if (Directory.Exists(path))
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            var extension = kind == CombatStrategyKind.Txt ? ".txt" : ".json";
            foreach (var entry in Directory.EnumerateFileSystemEntries(path, "*", options))
            {
                ct.ThrowIfCancellationRequested();
                if (entry.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(entry))
                    files.Add(new FileInfo(entry));
            }
        }
        return BuildDirectory(path, path, files, ct);
    }

    /// <summary>Build a subtree from file information, and directories without policies will naturally not enter the snapshot. </summary>
    private static CombatStrategyNode BuildDirectory(string root, string folder, IReadOnlyList<FileInfo> files, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var children = new List<CombatStrategyNode>();
        foreach (var file in files.Where(f => string.Equals(f.DirectoryName, folder, StringComparison.OrdinalIgnoreCase)))
            children.Add(new CombatStrategyNode
            {
                Name = Path.GetFileNameWithoutExtension(file.Name),
                RelativePath = Path.GetRelativePath(root, file.FullName),
                Strategy = CombatStrategyResolver.Parse(file.FullName),
                CreationTimeUtc = file.CreationTimeUtc,
                LastWriteTimeUtc = file.LastWriteTimeUtc,
                FileCount = 1,
            });
        foreach (var group in files.Where(f => !string.Equals(f.DirectoryName, folder, StringComparison.OrdinalIgnoreCase))
                     .GroupBy(f => Path.GetRelativePath(folder, f.FullName).Split(Path.DirectorySeparatorChar)[0], StringComparer.OrdinalIgnoreCase))
            children.Add(BuildDirectory(root, Path.Combine(folder, group.Key), group.ToArray(), ct));
        return new CombatStrategyNode
        {
            Name = Path.GetFileName(folder),
            RelativePath = Path.GetRelativePath(root, folder) is "." ? "" : Path.GetRelativePath(root, folder),
            IsFolder = true,
            Children = children.OrderByDescending(n => n.IsFolder).ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            FileCount = files.Count,
        };
    }

    /// <summary>Keep the root directory and all subdirectories containing text policies in tree order. </summary>
    private static void AddScopes(CombatStrategyNode node, List<CombatStrategyNode> scopes)
    {
        scopes.Add(node);
        foreach (var child in node.Children.Where(n => n.IsFolder)) AddScopes(child, scopes);
    }
}

/// <summary>An immutable snapshot of a policy directory scan. </summary>
/// <param name="Roots"> Allowed manual policy types and their root nodes. </param>
/// <param name="AutoMatchScopes">The range of matching by team, the root directory is in the first item. </param>
public sealed record CombatStrategyCatalogSnapshot(
    IReadOnlyDictionary<CombatStrategyKind, CombatStrategyNode> Roots,
    IReadOnlyList<CombatStrategyNode> AutoMatchScopes);
