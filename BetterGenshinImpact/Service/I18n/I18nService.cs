using BetterGenshinImpact.Core.Config;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace BetterGenshinImpact.Service.I18n;

/// <summary>
/// Interface language service. English text serves as both the resource key and the default copy.
/// The app is English-only; optional languages can only be added by plug-ins. See Docs/design/ui-language-plugin.md.
/// </summary>
public sealed class I18nService : INotifyPropertyChanged
{
    public const string DefaultLanguage = "en";

    /// <summary>
    /// Built-in languages, arranged in the order in the drop-down box. Translations are read from User/I18n/&lt;code&gt;.json.
    /// </summary>
    private static readonly UiLanguageOption[] BuiltinLanguages =
    [
        new(DefaultLanguage, "English"),
    ];

    /// <summary>
    /// Empty translation table.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> EmptyTranslations = new Dictionary<string, string>();
    private readonly string _i18nDirectory = Global.Absolute(Path.Combine("User", "I18n"));

    /// <summary>
    /// A lock that protects the plugin's language list and current language status. <see cref="Translate"/> Only reads immutable snapshots without locking.
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// The languages ​​registered by the plug-in are arranged in the order of registration; the last registered language code for the same language shall prevail.
    /// </summary>
    private readonly List<(string SourceId, UiLanguagePack Pack)> _pluginLanguages = [];

    /// <summary>
    /// The currently used translation table, language or plug-in language is completely replaced when the language changes.
    /// </summary>
    private volatile TranslationTable _table = new(null, EmptyTranslations);

    /// <summary>
    /// A snapshot of the list of currently selectable languages.
    /// </summary>
    private volatile IReadOnlyList<UiLanguageOption> _languages = BuiltinLanguages;

    private string _currentLanguage = DefaultLanguage;
    private string _effectiveLanguage = DefaultLanguage;
    private long _revision;

    private I18nService()
    {
    }

    public static I18nService Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Triggered when the list of optional languages ​​changes (plug-in language registration or removal). Triggered on the thread that calls the registration and removal methods, that is, the interface thread.
    /// </summary>
    public event EventHandler? LanguagesChanged;

    /// <summary>
    /// For Binding created by TExtension to listen for. Increments when the language changes, triggering the converter to revalue.
    /// </summary>
    public long Revision => Interlocked.Read(ref _revision);

    /// <summary>
    /// Currently selectable languages: built-in languages ​​first, plug-in languages ​​sorted by display name. Built-in languages ​​overridden by plugins retain their original locations and names.
    /// </summary>
    public IReadOnlyList<UiLanguageOption> Languages => _languages;

    /// <summary>
    /// The saved language selection is not changed by reverting.
    /// </summary>
    public string CurrentLanguage => _currentLanguage;

    /// <summary>
    /// The actual language used; en when the saved selection is not available (e.g. the plugin that provides it is not enabled).
    /// </summary>
    public string EffectiveLanguage => _effectiveLanguage;

    /// <summary>
    /// Is the saved language selection unavailable and has fallen back to Simplified Chinese.
    /// </summary>
    public bool IsFallback => !string.Equals(_currentLanguage, _effectiveLanguage, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Switch interface language. When the language is unavailable, it will fall back to Simplified Chinese, and the saved selection will not change. It will automatically take effect after the plug-in registers the language.
    /// </summary>
    /// <param name="language">Language code, when empty, it is Simplified Chinese. </param>
    public void ChangeLanguage(string? language)
    {
        lock (_gate)
        {
            _currentLanguage = string.IsNullOrWhiteSpace(language) ? DefaultLanguage : language;
            ApplyCurrentLanguage();
        }

        RaiseRevisionChanged();
    }

    /// <summary>
    /// Register the languages ​​provided by a plug-in. When there are duplicate registrations from the same source, remove the old ones first.
    /// Reapply immediately when affecting the current language, and the interface will refresh.
    /// </summary>
    /// <param name="sourceId">Source identification, that is, plug-in identification. </param>
    /// <param name="packs">The languages ​​provided by the plugin. </param>
    public void AddPluginLanguages(string sourceId, IReadOnlyList<UiLanguagePack> packs)
    {
        // Most plugins do not provide languages ​​and do not trigger list changes at this time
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
    /// Remove all languages ​​provided by a plugin. Immediately reapply when affecting the current language (fallback to built-in translation or Simplified Chinese).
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
    /// Whether a source has registered languages.
    /// </summary>
    private bool HasPluginLanguages(string sourceId)
    {
        lock (_gate)
        {
            return _pluginLanguages.Any(x => x.SourceId == sourceId);
        }
    }

    public string Translate(string key)
    {
        var table = _table;
        // 1. Translation of effective plug-ins; 2. Translation of built-in language files; 3. Traditional Chinese is converted using OpenCC, and other keys are returned to Chinese Key
        if (table.Plugin is not null && table.Plugin.TryGetValue(key, out var translation) && !string.IsNullOrWhiteSpace(translation))
        {
            return translation;
        }

        if (table.Builtin.TryGetValue(key, out translation) && !string.IsNullOrWhiteSpace(translation))
        {
            return translation;
        }

        return key;
    }

    /// <summary>
    /// Read the language file: Key is the original Simplified Chinese text, and the value is the translation.
    /// </summary>
    /// <param name="filePath">The absolute path to the language file. </param>
    /// <returns>Compare Key’s translation table ordinally. </returns>
    /// <exception cref="Exception">File does not exist, cannot be read, or is not a string dictionary. </exception>
    public static IReadOnlyDictionary<string, string> ReadTranslationFile(string filePath)
    {
        var json = File.ReadAllText(filePath, Encoding.UTF8);
        var dictionary = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
        return dictionary == null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string>(dictionary, StringComparer.Ordinal);
    }

    /// <summary>
    /// Modify the plug-in language list and rebuild the optional languages; re-apply when the translation source of the current language changes.
    /// </summary>
    private void UpdatePluginLanguages(Action update)
    {
        bool currentChanged;
        lock (_gate)
        {
            var before = FindPluginPack(_currentLanguage);
            update();
            _languages = BuildLanguages();
            currentChanged = !ReferenceEquals(before, FindPluginPack(_currentLanguage));
            if (currentChanged)
            {
                ApplyCurrentLanguage();
            }
        }

        LanguagesChanged?.Invoke(this, EventArgs.Empty);
        if (currentChanged)
        {
            RaiseRevisionChanged();
        }
    }

    /// <summary>
    /// Determines the actual language according to the saved selection, generates a new translation table and sets the CurrentUICulture for .NET. The caller holds <see cref="_gate"/>.
    /// </summary>
    private void ApplyCurrentLanguage()
    {
        var builtin = BuiltinLanguages.FirstOrDefault(l => string.Equals(l.Code, _currentLanguage, StringComparison.OrdinalIgnoreCase));
        var plugin = FindPluginPack(_currentLanguage);
        // Fallback to English when neither built-in nor plug-in is available
        var effective = builtin?.Code ?? plugin?.Code ?? DefaultLanguage;
        _effectiveLanguage = effective;
        _table = new TranslationTable(
            plugin?.Translations,
            builtin is null ? EmptyTranslations : LoadBuiltinTranslations(builtin.Code));

        try
        {
            var culture = CultureInfo.GetCultureInfo(effective);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
        }
        catch (CultureNotFoundException)
        {
            // The plug-in language code does not have to be a cultural name that .NET recognizes; at this time, it just does not modify .NET's CurrentUICulture.
        }
    }

    /// <summary>
    /// The plug-in language currently in effect for a certain language code (the last one registered), or null if there is none. The caller holds <see cref="_gate"/>.
    /// </summary>
    private UiLanguagePack? FindPluginPack(string code)
    {
        for (var i = _pluginLanguages.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_pluginLanguages[i].Pack.Code, code, StringComparison.OrdinalIgnoreCase))
            {
                return _pluginLanguages[i].Pack;
            }
        }

        return null;
    }

    /// <summary>
    /// Generate a list of optional languages: built-in languages ​​first, followed by plug-in languages ​​that do not duplicate the built-in languages, sorted by display name. The caller holds <see cref="_gate"/>.
    /// </summary>
    private List<UiLanguageOption> BuildLanguages()
    {
        var languages = new List<UiLanguageOption>(BuiltinLanguages);
        var pluginOnly = _pluginLanguages
            .Select(x => x.Pack.Code)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(code => BuiltinLanguages.All(l => !string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)))
            .Select(code => FindPluginPack(code)!)
            .Select(pack => new UiLanguageOption(pack.Code, pack.DisplayName))
            .OrderBy(option => option.DisplayName, StringComparer.CurrentCulture);
        languages.AddRange(pluginOnly);
        return languages;
    }

    /// <summary>
    /// Read translations for built-in languages. When the read fails, an empty table is returned and the interface displays English keys.
    /// </summary>
    private IReadOnlyDictionary<string, string> LoadBuiltinTranslations(string language)
    {
        try
        {
            var filePath = Path.Combine(_i18nDirectory, $"{language}.json");
            return File.Exists(filePath) ? ReadTranslationFile(filePath) : EmptyTranslations;
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Failed to load language file {language}.json: {exception}");
            return EmptyTranslations;
        }
    }

    /// <summary>
    /// Increment it by <see cref="Revision"/> to revalue the translation binding on the interface.
    /// </summary>
    private void RaiseRevisionChanged()
    {
        Interlocked.Increment(ref _revision);
        OnPropertyChanged(nameof(Revision));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    /// Translation table for the current language, immutable.
    /// </summary>
    /// <param name="Plugin">The translation of the effective plug-in, which is null when no plug-in provides the current language. </param>
    /// <param name="Builtin">Built-in translation of language files. </param>
    private sealed record TranslationTable(
        IReadOnlyDictionary<string, string>? Plugin,
        IReadOnlyDictionary<string, string> Builtin);
}
