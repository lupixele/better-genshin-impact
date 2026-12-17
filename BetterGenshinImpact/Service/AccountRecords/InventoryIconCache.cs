using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Infrastructure.Storage;
using System.Threading.Tasks;
using OpenCvSharp;

namespace BetterGenshinImpact.Service.AccountRecords;

/// <summary>A 36×36 icon cache shared across accounts; returns empty when missing or damaged, and does not affect inventory. </summary>
public sealed class InventoryIconCache : IStorageAreaProvider
{
    /// <summary>Serial writing and cleaning to prevent the same process from deleting the cache in use. </summary>
    private readonly object _gate = new();
    /// <summary>Icons can only be completed through re-collection or uploading, and are stored independently and will not participate in the automatic elimination of the general cache. </summary>
    private readonly string _cacheRoot = Path.Combine(AppPaths.Cache, "AccountRecords");

    /// <summary>Use different cache directories after the model version changes to avoid reusing expired identification icons. </summary>
    private readonly string _root = Path.Combine(AppPaths.Cache, "AccountRecords", "icons",
        File.GetLastWriteTimeUtc(Global.Absolute(@"Assets\Model\ItemV2\item.csv")).Ticks.ToString());

    /// <summary>Qualified names generate safe filenames. </summary>
    private string PathFor(string name) => Path.Combine(_root, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name))) + ".png");

    /// <summary>Collect or user-provided cropped images; only the standardized cache is saved, and the original uploaded image is not retained. </summary>
    /// <remarks>TODO: The write entry has not been connected to UseImageCache; the peripheral program should ignore the creation and update requests when closing the cache. </remarks>
    public void Store(string name, byte[] encodedImage)
    {
        lock (_gate) StoreCore(name, encodedImage);
    }

    /// <summary> Checks if an item cache file exists under the current model, without loading or decoding the image. </summary>
    public bool Exists(string name)
    {
        lock (_gate) return File.Exists(PathFor(name));
    }

    /// <summary>Delete the shared cache of a single item under the current model and wait for re-collection. </summary>
    public void Delete(string name)
    {
        lock (_gate) File.Delete(PathFor(name));
    }

    /// <summary> Generate standard sizes; old icons are not automatically deleted, cleanup must be explicitly initiated by the user. </summary>
    private void StoreCore(string name, byte[] encodedImage)
    {
        if (encodedImage.Length > 4 * 1024 * 1024) throw new ArgumentException("Icon file exceeds 4 MiB and is not saved.");
        using var input = Cv2.ImDecode(encodedImage, ImreadModes.Unchanged);
        if (input.Empty()) throw new ArgumentException("The image cannot be decoded and the icon is not saved.");
        if (input.Width > 4096 || input.Height > 4096)
            throw new ArgumentException($"The icon size is {input.Width}×{input.Height} and is not saved. Both width and height cannot exceed 4096 pixels.");
        using var color = new Mat();
        switch (input.Channels())
        {
            case 1: Cv2.CvtColor(input, color, ColorConversionCodes.GRAY2BGRA); break;
            case 3: Cv2.CvtColor(input, color, ColorConversionCodes.BGR2BGRA); break;
            case 4: input.CopyTo(color); break;
            default: throw new ArgumentException("Icon color channel is not supported and not saved. Only grayscale, RGB, or RGBA images are supported.");
        }
        var scale = Math.Min(36d / color.Width, 36d / color.Height);
        var size = new Size(Math.Max(1, (int)Math.Round(color.Width * scale)), Math.Max(1, (int)Math.Round(color.Height * scale)));
        using var resized = new Mat();
        Cv2.Resize(color, resized, size, 0, 0, InterpolationFlags.Area);
        using var square = new Mat(36, 36, MatType.CV_8UC4, Scalar.All(0));
        using (var region = new Mat(square, new Rect((36 - size.Width) / 2, (36 - size.Height) / 2, size.Width, size.Height))) resized.CopyTo(region);
        Directory.CreateDirectory(_root);
        var path = PathFor(name);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Cv2.ImEncode(".png", square, out var bytes);
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, true);
            // The collected and uploaded icons cannot be rebuilt on the fly when the cache misses, so they are not eliminated based on capacity or time.
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>The file is released immediately after it is completely decoded into the memory, and the frozen image can be displayed across threads. </summary>
    public BitmapSource? Load(string name)
    {
        lock (_gate) return LoadCore(name);
    }

    /// <summary>Cache failure returns placeholder image. </summary>
    private BitmapSource? LoadCore(string name)
    {
        try
        {
            var path = PathFor(name);
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or System.IO.FileFormatException) { return null; }
    }

    /// <summary>Clear all derived image caches in the AccountRecords unified directory without touching account data. </summary>
    public void Clear()
    {
        lock (_gate)
        {
            if (Directory.Exists(_cacheRoot)) Directory.Delete(_cacheRoot, true);
        }
    }

    /// <summary>Register an independent icon area that needs to be confirmed and does not participate in one-click cleanup; use the same lock as icon writing. </summary>
    public IEnumerable<StorageArea> GetAreas()
    {
        yield return new StorageArea("account-records:icons", "Komagaya item icon", StorageGroup.Cache, [_cacheRoot])
        {
            Description = "Item icons collected or manually uploaded will not automatically expire or be eliminated based on capacity.",
            CleanupEffect = "After deletion, you need to collect it again or upload it manually. Inventory quantity and event records will not be affected.",
            RequiresConfirmation = true,
            IncludedInQuickCleanup = false,
            CleanupAsync = ct => Task.Run(() =>
            {
                lock (_gate) return StorageFileOperations.Clear(_cacheRoot, ct);
            }, ct),
        };
    }
}
