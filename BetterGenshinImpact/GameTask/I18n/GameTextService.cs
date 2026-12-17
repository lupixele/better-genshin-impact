using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Service;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BetterGenshinImpact.GameTask.I18n;

/// <summary>
/// In-game text recognition service.
/// The key is <see cref="GameTextKeys"/>, and the value is the actual displayed text or matching pattern corresponding to the game client language (it may be regular, and the caller decides how to use it).
/// It is independent of the interface language (I18nService) and does not read or write any thread Culture.
/// Optional languages ​​consist of built-in languages ​​and languages ​​registered by plug-ins. Plug-in languages ​​can cover built-in languages ​​of the same code; this service only recognizes "source identification + text table" and does not rely on the plug-in system.
/// Missing text is expected (silent rollback) and is not logged; errors are logged only if the built-in text file is damaged.
/// </summary>
public sealed class GameTextService
{
    /// <summary>
    /// Base language. Every key used in the code must exist in the language table, and fall back to it when other languages ​​are missing.
    /// </summary>
    public const string BaseLanguage = "zh-Hans";

    /// <summary>
    /// Built-in game language, press the order in the drop-down box, and the text reads GameTask/I18n/&lt;code&gt;.json. Other languages ​​are provided by plugins (like the Italian plugin lang_it).
    /// </summary>
    public static IReadOnlyList<GameLanguageOption> BuiltinLanguages { get; } =
    [
        new(BaseLanguage, "Simplified Chinese"),
        new("zh-Hant", "Traditional Chinese"),
        new("en", "English"),
        new("fr", "Français"),
    ];

    private static readonly Lazy<GameTextService> LazyInstance =
        new(() => new GameTextService(Global.Absolute(Path.Combine("GameTask", "I18n"))));

    public static GameTextService Instance => LazyInstance.Value;

    /// <summary>
    /// The directory where the built-in text files are located.
    /// </summary>
    private readonly string _directory;

    /// <summary>
    /// The text table of the built-in language is lazy loaded when used for the first time and remains unchanged after loading.
    /// </summary>
    private readonly ConcurrentDictionary<string, Lazy<FrozenDictionary<string, string>>> _builtinTables = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A lock that protects the plugin's language list. The value only reads the immutable <see cref="_catalog"/> snapshot without locking.
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// The languages ​​registered by the plug-in are arranged in the order of registration; the last registered language code for the same language shall prevail.
    /// </summary>
    private readonly List<(string SourceId, GameTextPack Pack)> _pluginLanguages = [];

    /// <summary>
    /// A snapshot of the current language directory, which will be replaced entirely when the plug-in language changes.
    /// </summary>
    private volatile Catalog _catalog = new(BuiltinLanguages, FrozenDictionary<string, GameTextPack>.Empty);

    private ILogger? _logger;

    /// <param name="directory">The directory that stores the built-in language {language}.json </param>
    /// If <param name="logger"> is empty, it will be parsed from the container when the log needs to be recorded for the first time. If the parsing fails, </param> will not be recorded.
    public GameTextService(string directory, ILogger? logger = null)
    {
        _directory = directory;
        _logger = logger;
    }

    /// <summary>
    /// Triggered when the list of optional languages ​​changes (plug-in language registration or removal). Triggered on the thread that calls the registration and removal methods, that is, the interface thread.
    /// </summary>
    public event EventHandler? LanguagesChanged;

    /// <summary>
    /// Currently selectable game languages: built-in languages ​​first, plug-in languages ​​sorted by display name. Built-in languages ​​overridden by plugins retain their original locations and names.
    /// </summary>
    public IReadOnlyList<GameLanguageOption> Languages => _catalog.Languages;

    /// <summary>
    /// Game language in the configuration root (OtherConfig.GameCultureInfoName).
    /// Callers that can get the configuration should give priority to using <see cref="Get(string, string?)"/> to explicitly pass in the language;
    /// Returns the base language when the configuration has not been loaded (e.g. unit tests).
    /// </summary>
    public static string CurrentLanguage => ConfigService.Config?.OtherConfig.GameCultureInfoName ?? BaseLanguage;

    /// <summary>
    /// Whether a language is currently optional (either built-in, or provided by an enabled plugin).
    /// </summary>
    public bool IsAvailable(string? language)
    {
        return IsAvailable(language, _catalog);
    }

    /// <summary>
    /// Actual language used: Return as is if optional, otherwise search along the parent region (such as en-US → en), return the base language if neither is optional.
    /// </summary>
    public string GetEffectiveLanguage(string? language)
    {
        return NormalizeLanguage(language, _catalog);
    }

    /// <summary>
    /// The value is taken according to the game language in the configuration root, and is used by static callers who cannot get the configuration.
    /// </summary>
    public string Get(string key)
    {
        return Get(key, CurrentLanguage);
    }

    /// <summary>
    /// Get the value according to the specified game language. Languages ​​that are not selectable are first searched according to the parent region (such as en-US → en), and if they are still unselectable, they are processed according to the base language;
    /// If the target language is missing, it will fall back to the base language; if there is no base language, it will return the key itself.
    /// </summary>
    public string Get(string key, string? language)
    {
        // Only one directory snapshot is used for the same value to avoid inconsistency when the plug-in is activated and deactivated.
        var catalog = _catalog;
        language = NormalizeLanguage(language, catalog);

        if (TryGet(key, language, catalog, out var value) || TryGet(key, BaseLanguage, catalog, out value))
        {
            return value;
        }

        return key;
    }

    /// <summary>
    /// Only check the specified language, without falling back to other languages: check the text of the active plug-in first, and then check the built-in text.
    /// </summary>
    public bool TryGet(string key, string language, [NotNullWhen(true)] out string? value)
    {
        return TryGet(key, language, _catalog, out value);
    }

    /// <summary>
    /// Register the game language provided by a plug-in. When there are duplicate registrations from the same source, remove the old ones first.
    /// The text that has been started is taken when the task is constructed, and the new text will be used the next time the task is started.
    /// </summary>
    /// <param name="sourceId">Source identification, that is, plug-in identification. </param>
    /// <param name="packs">The game language provided by the plug-in. </param>
    public void AddPluginLanguages(string sourceId, IReadOnlyList<GameTextPack> packs)
    {
        // Most plugins do not provide game language and do not trigger list changes at this time
        if (packs.Count == 0 && !HasPluginLanguages(sourceId))
        {
            return;
        }

        UpdatePluginLanguages(() =>
        {
            _pluginLanguages.RemoveAll(x => x.SourceId == sourceId);
            _pluginLanguages.AddRange(packs.Select(pack => (sourceId, pack)));
        });
    }

    /// <summary>
    /// Remove all game languages ​​provided by a plug-in and fall back to the built-in text or base language for the same code.
    /// </summary>
    /// <param name="sourceId">Source identification, that is, plug-in identification. </param>
    public void RemovePluginLanguages(string sourceId)
    {
        if (!HasPluginLanguages(sourceId))
        {
            return;
        }

        UpdatePluginLanguages(() => _pluginLanguages.RemoveAll(x => x.SourceId == sourceId));
    }

    /// <summary>
    /// Read the game text file: Key is the semantic identifier, the value is text or matching pattern, and the empty value is regarded as a missing item and discarded.
    /// </summary>
    /// <param name="filePath">The absolute path to the text file. </param>
    /// <returns>Compares text tables of Keys ordinally. </returns>
    /// <exception cref="Exception">File does not exist, cannot be read, or is not a string dictionary. </exception>
    public static FrozenDictionary<string, string> ReadTableFile(string filePath)
    {
        var json = File.ReadAllText(filePath, Encoding.UTF8);
        var dictionary = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
        return dictionary == null
            ? FrozenDictionary<string, string>.Empty
            : dictionary
                .Where(kv => !string.IsNullOrEmpty(kv.Value))
                .ToFrozenDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
    }

    /// <summary>
    /// Only search one language in the specified directory snapshot: the text of the active plug-in takes precedence, followed by the built-in text.
    /// </summary>
    private bool TryGet(string key, string language, Catalog catalog, [NotNullWhen(true)] out string? value)
    {
        if (catalog.Plugins.TryGetValue(language, out var pack) && pack.Table.TryGetValue(key, out value))
        {
            return true;
        }

        if (IsBuiltin(language))
        {
            return GetBuiltinTable(language).TryGetValue(key, out value);
        }

        value = null;
        return false;
    }

    /// <summary>
    /// Whether it is a built-in language.
    /// </summary>
    private static bool IsBuiltin(string language)
    {
        return BuiltinLanguages.Any(l => string.Equals(l.Code, language, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether a certain language is selectable in the specified directory snapshot.
    /// </summary>
    private static bool IsAvailable(string? language, Catalog catalog)
    {
        return !string.IsNullOrEmpty(language) && (IsBuiltin(language) || catalog.Plugins.ContainsKey(language));
    }

    /// <summary>
    /// Standardize the language name as an optional language: return it as is if it is optional, otherwise search along the parent region, and return the base language if neither is optional.
    /// </summary>
    private static string NormalizeLanguage(string? language, Catalog catalog)
    {
        if (IsAvailable(language, catalog))
        {
            return language!;
        }

        if (!string.IsNullOrEmpty(language))
        {
            try
            {
                for (var culture = CultureInfo.GetCultureInfo(language).Parent; !string.IsNullOrEmpty(culture.Name); culture = culture.Parent)
                {
                    if (IsAvailable(culture.Name, catalog))
                    {
                        return culture.Name;
                    }
                }
            }
            catch (CultureNotFoundException)
            {
                // Unrecognized language names are processed according to the base language
            }
        }

        return BaseLanguage;
    }

    /// <summary>
    /// Whether a source has registered game languages.
    /// </summary>
    private bool HasPluginLanguages(string sourceId)
    {
        lock (_gate)
        {
            return _pluginLanguages.Any(x => x.SourceId == sourceId);
        }
    }

    /// <summary>
    /// Modify the plugin language list and rebuild the directory snapshot, then notify the list of changes.
    /// </summary>
    private void UpdatePluginLanguages(Action update)
    {
        lock (_gate)
        {
            update();
            _catalog = BuildCatalog();
        }

        LanguagesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Generate a directory snapshot: each language code takes the last registered plug-in language; the optional languages ​​are built-in languages ​​plus plug-in languages ​​that do not duplicate the built-in languages ​​(sorted by display name).
    /// The caller holds <see cref="_gate"/>.
    /// </summary>
    private Catalog BuildCatalog()
    {
        var plugins = new Dictionary<string, GameTextPack>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, pack) in _pluginLanguages)
        {
            // Covered in the order of registration, the last registered one will take effect
            plugins[pack.Code] = pack;
        }

        var languages = new List<GameLanguageOption>(BuiltinLanguages);
        languages.AddRange(plugins.Values
            .Where(pack => !IsBuiltin(pack.Code))
            .Select(pack => new GameLanguageOption(pack.Code, pack.DisplayName))
            .OrderBy(option => option.DisplayName, StringComparer.CurrentCulture));
        return new Catalog(languages, plugins.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase));
    }

    private FrozenDictionary<string, string> GetBuiltinTable(string language)
    {
        return _builtinTables.GetOrAdd(language, l => new Lazy<FrozenDictionary<string, string>>(() => LoadBuiltinTable(l))).Value;
    }

    /// <summary>
    /// Read a text table for a built-in language. When the file does not exist, it is treated as an empty table; when the file is damaged, an error is logged and treated as an empty table, and no exception is thrown.
    /// </summary>
    private FrozenDictionary<string, string> LoadBuiltinTable(string language)
    {
        var filePath = Path.Combine(_directory, $"{language}.json");
        if (!File.Exists(filePath))
        {
            return FrozenDictionary<string, string>.Empty;
        }

        try
        {
            return ReadTableFile(filePath);
        }
        catch (Exception e)
        {
            // Each language is only loaded once, so it is recorded here at most once
            Logger.LogError(e, "Failed to load game text file: {FilePath}", filePath);
            return FrozenDictionary<string, string>.Empty;
        }
    }

    private ILogger Logger
    {
        get
        {
            if (_logger != null)
            {
                return _logger;
            }

            try
            {
                _logger = App.GetLogger<GameTextService>() ?? (ILogger)NullLogger.Instance;
            }
            catch
            {
                // Unit testing and other scenarios without Host
                _logger = NullLogger.Instance;
            }

            return _logger;
        }
    }

    /// <summary>
    /// Language directory snapshot, immutable.
    /// </summary>
    /// <param name="Languages">Optional language. </param>
    /// <param name="Plugins">The plug-in language currently in effect for each language code, not case sensitive. </param>
    private sealed record Catalog(IReadOnlyList<GameLanguageOption> Languages, FrozenDictionary<string, GameTextPack> Plugins);
}
