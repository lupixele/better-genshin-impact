using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Globalization;
using System.Text;

namespace BetterGenshinImpact.I18nSync;

internal sealed record LanguageFilePlan(
    string FilePath,
    IReadOnlyList<string> MissingKeys,
    IReadOnlyList<string> ObsoleteKeys,
    string OriginalContent,
    string UpdatedContent)
{
    public bool RequiresWrite => !string.Equals(OriginalContent, UpdatedContent, StringComparison.Ordinal);
}

internal static class I18nJsonSynchronizer
{
    /// <summary>
    /// Generate synchronization plans for each JSON file in the main program's language directory and additional language directories (such as language plugins in the plugin repository).
    /// </summary>
    /// <param name="projectDirectory">BetterGenshinImpact project directory, language files are in User/I18n. </param>
    /// <param name="extraDirectories">Additional language directories are synchronized according to the Key scanned by the main program. </param>
    /// <param name="sourceKeys">Key scanned by the main program. </param>
    /// <param name="addOnly">Whether to only add and not delete obsolete keys. </param>
    public static IReadOnlyList<LanguageFilePlan> CreatePlans(
        string projectDirectory,
        IReadOnlyList<string> extraDirectories,
        IReadOnlyList<string> sourceKeys,
        bool addOnly)
    {
        if (sourceKeys.Count == 0)
        {
            throw new InvalidOperationException("No i18n Key was scanned, and synchronization has been terminated to avoid accidental deletion.");
        }

        var directories = new[] { Path.Combine(projectDirectory, "User", "I18n") }
            .Concat(extraDirectories.Select(Path.GetFullPath))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var languageFiles = directories.SelectMany(EnumerateLanguageFiles).ToArray();

        var sourceKeySet = sourceKeys.ToHashSet(StringComparer.Ordinal);
        return languageFiles
            .Select(path => CreatePlan(path, sourceKeys, sourceKeySet, addOnly))
            .ToArray();
    }

    /// <summary>
    /// Lists JSON files in the language directory that can be synced; files starting with an underscore are not synced.
    /// </summary>
    private static string[] EnumerateLanguageFiles(string i18nDirectory)
    {
        if (!Directory.Exists(i18nDirectory))
        {
            throw new DirectoryNotFoundException($"Multilingual directory does not exist: {i18nDirectory}");
        }

        var languageFiles = Directory
            .EnumerateFiles(i18nDirectory, "*.json", SearchOption.TopDirectoryOnly)
            .Where(path => !Path.GetFileName(path).StartsWith("_", StringComparison.Ordinal))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (languageFiles.Length == 0)
        {
            throw new InvalidOperationException($"There are no syncable JSON files in the multilingual directory: {i18nDirectory}");
        }

        return languageFiles;
    }

    public static void Write(LanguageFilePlan plan)
    {
        if (!plan.RequiresWrite)
        {
            return;
        }

        var temporaryPath = $"{plan.FilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporaryPath, plan.UpdatedContent, new UTF8Encoding(false));
            File.Move(temporaryPath, plan.FilePath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static LanguageFilePlan CreatePlan(
        string filePath,
        IReadOnlyList<string> sourceKeys,
        IReadOnlySet<string> sourceKeySet,
        bool addOnly)
    {
        var originalContent = File.ReadAllText(filePath, Encoding.UTF8);
        var root = ParseLanguageFile(filePath, originalContent);
        var existingKeys = root.Properties().Select(property => property.Name).ToArray();
        var existingKeySet = existingKeys.ToHashSet(StringComparer.Ordinal);

        var missingKeys = sourceKeys.Where(key => !existingKeySet.Contains(key)).ToArray();
        var obsoleteKeys = existingKeys.Where(key => !sourceKeySet.Contains(key)).ToArray();

        var outputKeys = addOnly
            ? sourceKeys.Concat(obsoleteKeys)
            : sourceKeys;
        var updatedRoot = new JObject();
        foreach (var key in outputKeys.OrderBy(key => key, StringComparer.Ordinal))
        {
            updatedRoot.Add(key, root.TryGetValue(key, StringComparison.Ordinal, out var value)
                ? value.DeepClone()
                : string.Empty);
        }

        return new LanguageFilePlan(
            filePath,
            missingKeys,
            obsoleteKeys,
            originalContent,
            Serialize(updatedRoot));
    }

    private static JObject ParseLanguageFile(string filePath, string json)
    {
        try
        {
            using var stringReader = new StringReader(json);
            using var jsonReader = new JsonTextReader(stringReader)
            {
                DateParseHandling = DateParseHandling.None,
            };
            var token = JToken.Load(jsonReader, new JsonLoadSettings
            {
                CommentHandling = CommentHandling.Ignore,
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
                LineInfoHandling = LineInfoHandling.Load,
            });

            if (token is not JObject root)
            {
                throw new InvalidDataException("The root node must be a JSON object.");
            }

            var nonStringProperty = root.Properties().FirstOrDefault(property => property.Value.Type != JTokenType.String);
            if (nonStringProperty != null)
            {
                throw new InvalidDataException($"The translation value of Key '{nonStringProperty.Name}' must be a string.");
            }

            return root;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            throw new InvalidDataException($"Language file format error: {filePath}\n{exception.Message}", exception);
        }
    }

    private static string Serialize(JObject root)
    {
        var builder = new StringBuilder();
        using var stringWriter = new StringWriter(builder, CultureInfo.InvariantCulture)
        {
            NewLine = "\n",
        };
        using (var jsonWriter = new JsonTextWriter(stringWriter)
               {
                   Formatting = Formatting.Indented,
                   Indentation = 2,
                   IndentChar = ' ',
               })
        {
            root.WriteTo(jsonWriter);
        }

        builder.Append('\n');
        return builder.ToString();
    }
}
