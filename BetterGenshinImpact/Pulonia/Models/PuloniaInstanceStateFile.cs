namespace BetterGenshinImpact.Pulonia.Models;

/// <summary>
/// The running status file of another instance <c>instances/&lt;Instance directory name&gt;/state.json</c> and its modification mark are used for cross-instance read-only display of execution records.
/// </summary>
/// <param name="DirectoryName">Instance directory name</param>
/// Full path to <param name="Path">state.json</param>
/// <param name="Stamp">Modification mark: file length and last writing time; it will change after the file is replaced </param>
public sealed record PuloniaInstanceStateFile(string DirectoryName, string Path, string Stamp);
