using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using BetterGenshinImpact.Infrastructure.Cache;
using BetterGenshinImpact.Infrastructure.Storage;
using BetterGenshinImpact.Service;
using BetterGenshinImpact.Service.Interface;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.ViewModel.Pages.Plugins;

/// <summary>
/// Pictures of plug-in cards and details pages: cover, icon, and placeholder background and initials when there are no pictures.
/// Images are loaded asynchronously, and the source order is the files in the plug-in directory and the address in the store; when neither is available, the interface displays a placeholder cover. See Docs/design/plugin-store.md section 6.
/// </summary>
public sealed partial class PluginArtwork : ObservableObject
{
    /// <summary>
    /// The maximum size of local images.
    /// </summary>
    private const long MaxLocalImageBytes = 5 * 1024 * 1024;

    /// <summary>
    /// Placeholder background color. They are all medium-dark colors, and the contrast ratio of white text is no less than 4.5:1.
    /// </summary>
    private static readonly Color[] Palette =
    [
        Color.FromRgb(0x2B, 0x5A, 0x8C),
        Color.FromRgb(0x6B, 0x4A, 0x8C),
        Color.FromRgb(0x2F, 0x6B, 0x4F),
        Color.FromRgb(0x7A, 0x3D, 0x4A),
        Color.FromRgb(0x33, 0x5F, 0x7A),
        Color.FromRgb(0x8A, 0x52, 0x2B),
        Color.FromRgb(0x4A, 0x55, 0x7A),
        Color.FromRgb(0x56, 0x66, 0x2B),
    ];

    /// <summary>
    /// The source of the cover (local path or address), used to avoid repeated loading.
    /// </summary>
    private string? _coverKey;

    /// <summary>
    /// The source of the icon (local path or address), used to avoid repeated loading.
    /// </summary>
    private string? _iconKey;

    /// <summary>
    /// Cover; null if none or not yet loaded.
    /// </summary>
    [ObservableProperty]
    private ImageSource? _cover;

    /// <summary>
    /// The icon; null if none or not yet loaded.
    /// </summary>
    [ObservableProperty]
    private ImageSource? _icon;

    /// <summary>
    /// Create plugin images.
    /// </summary>
    /// <param name="pluginId">Plug-in logo, determines the placeholder background color, the same plug-in will be the same every time. </param>
    /// <param name="name">Plug-in name, displayed on the placeholder cover. </param>
    public PluginArtwork(string pluginId, string name)
    {
        Title = name;
        Initial = GetInitial(name);
        var brush = new SolidColorBrush(Palette[StableHash(pluginId) % (uint)Palette.Length]);
        brush.Freeze();
        Background = brush;
    }

    /// <summary>
    /// Placeholder background color.
    /// </summary>
    public Brush Background { get; }

    /// <summary>
    /// Placeholder for the title on the cover.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// The first word displayed when there is no icon.
    /// </summary>
    public string Initial { get; }

    /// <summary>
    /// Whether there is a cover image; if not, a placeholder title will be displayed.
    /// </summary>
    public bool HasCover => Cover is not null;

    /// <summary>
    /// Whether there is an icon picture; if not, the first word is displayed.
    /// </summary>
    public bool HasIcon => Icon is not null;

    /// <summary>
    /// Load covers and icons in order of source: files within the plugin directory first, followed by the store address. Do not load repeatedly when the source does not change. Called on the interface thread.
    /// </summary>
    /// <param name="images">Remote picture service. </param>
    /// <param name="directory">Plug-in directory, null if not installed. </param>
    /// <param name="localCover">Relative path to the cover in the manifest. </param>
    /// <param name="localIcon">The relative path of the icon in the manifest. </param>
    /// <param name="remoteCover">Cover address in store. </param>
    /// <param name="remoteIcon">The address of the icon in the store. </param>
    public async Task LoadAsync(IRemoteImageService images, string? directory, string? localCover, string? localIcon,
        string? remoteCover, string? remoteIcon)
    {
        var coverPath = GetLocalPath(directory, localCover);
        var iconPath = GetLocalPath(directory, localIcon);
        var coverKey = coverPath ?? NullIfEmpty(remoteCover);
        var iconKey = iconPath ?? NullIfEmpty(remoteIcon);

        if (coverKey != _coverKey)
        {
            _coverKey = coverKey;
            var cover = await LoadAsync(images, coverPath, remoteCover);
            // The source changed again during loading, whichever comes later shall prevail.
            if (_coverKey == coverKey)
            {
                Cover = cover;
            }
        }

        if (iconKey != _iconKey)
        {
            _iconKey = iconKey;
            var icon = await LoadAsync(images, iconPath, remoteIcon);
            if (_iconKey == iconKey)
            {
                Icon = icon;
            }
        }
    }

    /// <summary>
    /// Load an image: only use the local file if there is one, otherwise use the remote address. Returns null on failure.
    /// </summary>
    private static async Task<ImageSource?> LoadAsync(IRemoteImageService images, string? localPath, string? remoteUrl)
    {
        if (localPath is not null)
        {
            try
            {
                var info = new FileInfo(localPath);
                if (info.Length > MaxLocalImageBytes)
                {
                    return null;
                }

                // Decode after reading into the memory once, the file is not locked, and the directory can be deleted when uninstalling the plug-in.
                var bytes = await File.ReadAllBytesAsync(localPath);
                return await ImageSourceDecoder.DecodeAsync(bytes);
            }
            catch (Exception)
            {
                return null;
            }
        }

        return string.IsNullOrWhiteSpace(remoteUrl) ? null : await images.GetAsync(CachePartitions.PluginStore, remoteUrl);
    }

    /// <summary>
    /// The local file corresponding to the relative path in the manifest; null if the path is unsafe or the file does not exist.
    /// </summary>
    private static string? GetLocalPath(string? directory, string? relative)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(relative) || !SafePath.IsSafeRelativePath(relative))
        {
            return null;
        }

        var path = Path.GetFullPath(Path.Combine(directory, relative));
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Empty strings are treated as null.
    /// </summary>
    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// The first letter or number in the name is converted to uppercase letters.
    /// </summary>
    private static string GetInitial(string name)
    {
        foreach (var c in name)
        {
            if (char.IsLetterOrDigit(c))
            {
                return char.ToUpperInvariant(c).ToString();
            }
        }

        return "?";
    }

    /// <summary>
    /// Process-independent string hashing (FNV-1a) ensures that the same plugin has the same background color every time.
    /// </summary>
    private static uint StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var c in text)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return hash;
    }

    /// <summary>
    /// Notify <see cref="HasCover"/> when cover changes.
    /// </summary>
    partial void OnCoverChanged(ImageSource? value) => OnPropertyChanged(nameof(HasCover));

    /// <summary>
    /// Notify <see cref="HasIcon"/> when icon changes.
    /// </summary>
    partial void OnIconChanged(ImageSource? value) => OnPropertyChanged(nameof(HasIcon));
}
