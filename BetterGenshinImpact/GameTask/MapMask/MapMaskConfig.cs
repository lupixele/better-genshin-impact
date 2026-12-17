using System;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.GameTask.MapMask;

/// <summary>
/// Automatic medication configuration
/// </summary>
[Serializable]
public partial class MapMaskConfig : ObservableObject
{
    public const string HoYoLabLanguageEnUs = "en-us";
    public const string HoYoLabLanguagePtPt = "pt-pt";
    public const string HoYoLabLanguageEsEs = "es-es";

    /// <summary>
    /// Whether to enable
    /// </summary>
    [ObservableProperty]
    private bool _enabled = false;
    
    /// <summary>
    /// Whether the minimap mask is enabled
    /// </summary>
    [ObservableProperty]
    private bool _miniMapMaskEnabled = false;
    
    /// <summary>
    /// Whether the automatic path recording function is enabled
    /// </summary>
    [ObservableProperty]
    private bool _pathAutoRecordEnabled = false;

    private MapPointApiProvider _mapPointApiProvider = MapPointApiProvider.MihoyoMap;

    private string _hoYoLabLanguage = HoYoLabLanguageEnUs;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MapPointApiProvider MapPointApiProvider
    {
        get => _mapPointApiProvider;
        set => SetProperty(ref _mapPointApiProvider, value);
    }

    public string HoYoLabLanguage
    {
        get => _hoYoLabLanguage;
        set => SetProperty(ref _hoYoLabLanguage, value);
    }
}
