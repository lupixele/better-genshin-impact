using System.Collections.Generic;

namespace BetterGenshinImpact.Infrastructure.Network.Download;

/// <summary>
/// Download category, determine the subdirectory name under Data/Downloads and the name in the storage space window
/// </summary>
/// <param name="Id">Subdirectory name, use only lowercase letters, numbers and dashes </param>
/// <param name="DisplayName">Display name</param>
/// <param name="Description">Instructions in the storage space window</param>
public sealed record DownloadCategory(string Id, string DisplayName, string Description);

/// <summary>
/// Defined download categories. Add a new feature here and add <see cref="All"/>, you can see and clean it in the storage space window
/// </summary>
public static class DownloadCategories
{
    /// <summary>
    /// Installation package of hardware acceleration runtime library (ONNX Runtime, CUDA, cuDNN, TensorRT)
    /// </summary>
    public static readonly DownloadCategory OnnxRuntime = new("onnxruntime", "Runtime installation package",
        "The installation package of the hardware acceleration runtime library is automatically deleted after successful installation, leaving behind usually incomplete or failed installation downloads.");

    /// <summary>
    /// Home page network background image, move it to User/Images after downloading is complete
    /// </summary>
    public static readonly DownloadCategory BannerImage = new("banner-image", "Network background picture",
        "The download of the homepage network background image is moved to the user directory after completion, leaving usually unfinished downloads.");

    /// <summary>
    /// Plug-in installation package downloaded from the plug-in store
    /// </summary>
    public static readonly DownloadCategory Plugins = new("plugins", "Plug-in installation package",
        "Plug-in installation packages downloaded from the plug-in store are automatically deleted after successful installation, leaving behind usually incomplete or failed installation downloads.");

    /// <summary>
    /// All categories for storage area registration
    /// </summary>
    public static IReadOnlyList<DownloadCategory> All { get; } = [OnnxRuntime, BannerImage, Plugins];
}
