using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using BetterGenshinImpact.Infrastructure.Network.Download;
using Newtonsoft.Json.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace BetterGenshinImpact.Core.Recognition.ONNX;

public interface IOnnxRuntimeInstaller
{
    string PluginsDirectory { get; }
    RuntimeInstallation Inspect(InferenceDeviceType engine);
    Task<IReadOnlyList<RuntimeDownloadPackage>> GetDownloadPlanAsync(InferenceDeviceType engine, bool dependencies, CancellationToken token);
    Task InstallAsync(InferenceDeviceType engine, IReadOnlyList<RuntimeDownloadPackage> packages, IProgress<RuntimeDownloadProgress>? progress, CancellationToken token);
    Task CleanupInstalledDownloadsAsync(CancellationToken token);
}

public sealed class OnnxRuntimeInstaller : IOnnxRuntimeInstaller, IDisposable
{
    /// <summary>
    /// Client requesting NuGet, NVIDIA metadata; registration5-gz interface returns gzip content, which needs to be automatically decompressed
    /// </summary>
    private readonly HttpClient _client;

    /// <summary>
    /// Download the installation package: resume, retry, verify, the progress is also displayed in the download center
    /// </summary>
    private readonly IDownloadService _downloads;
    private readonly SemaphoreSlim _installationLock = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    public string BaseDirectory { get; }
    public string PluginsDirectory => Path.Combine(BaseDirectory, "Plugins", "OnnxRuntime");

    /// <summary>
    /// Installation package download directory Data/Downloads/onnxruntime, determined by the download service
    /// </summary>
    private string DownloadDirectory => _downloads.GetDirectory(DownloadCategories.OnnxRuntime);

    /// <param name="baseDirectory">Program directory, the runtime library is installed under Plugins/OnnxRuntime</param>
    /// <param name="downloads">Download Service</param>
    /// <param name="metadataClient">The client requesting metadata, the life cycle is managed by the caller</param>
    public OnnxRuntimeInstaller(string baseDirectory, IDownloadService downloads, HttpClient metadataClient)
    {
        BaseDirectory = Path.GetFullPath(baseDirectory);
        _downloads = downloads;
        _client = metadataClient;
    }

    public RuntimeInstallation Inspect(InferenceDeviceType engine) => OnnxRuntimePackageCatalog.Inspect(BaseDirectory, engine);

    public async Task<IReadOnlyList<RuntimeDownloadPackage>> GetDownloadPlanAsync(InferenceDeviceType engine,
        bool dependencies, CancellationToken token)
    {
        if (engine == InferenceDeviceType.Cpu) return [];
        if (!dependencies)
        {
            var id = engine switch
            {
                InferenceDeviceType.DirectML => "Microsoft.ML.OnnxRuntime.DirectML",
                InferenceDeviceType.OpenVINO => "Intel.ML.OnnxRuntime.OpenVino",
                _ => "Microsoft.ML.OnnxRuntime.Gpu.Windows"
            };
            var packages = new List<RuntimeDownloadPackage> { await GetNugetPackageAsync(id, OnnxRuntimeLoader.RequiredVersion, token) };
            if (engine == InferenceDeviceType.DirectML) packages.Add(await GetNugetPackageAsync("Microsoft.AI.DirectML", "1.15.4", token));
            return packages;
        }
        if (engine != InferenceDeviceType.CUDA && engine != InferenceDeviceType.TensorRT) return [];
        var directory = Inspect(engine).Directory;
        bool Missing(string prefix) => OnnxRuntimePackageCatalog.DependencyFiles(engine)
            .Where(file => file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Any(file => !File.Exists(Path.Combine(directory, file)));
        var result = new List<RuntimeDownloadPackage>();
        var cuda = await ReadJsonAsync("https://developer.download.nvidia.com/compute/cuda/redist/redistrib_12.8.0.json", token);
        foreach (var (component, prefix) in new[] { ("cuda_cudart", "cudart"), ("libcublas", "cublas"), ("cuda_nvrtc", "nvrtc"), ("libcufft", "cufft"), ("libcurand", "curand") })
        {
            if (!Missing(prefix)) continue;
            var entry = cuda[component]!;
            result.Add(GetNvidiaPackage("cuda", component, entry.Value<string>("version")!, entry["windows-x86_64"]!));
        }
        if (Missing("cudnn"))
        {
            var cudnn = await ReadJsonAsync("https://developer.download.nvidia.com/compute/cudnn/redist/redistrib_9.8.0.json", token);
            var entry = cudnn["cudnn"]!;
            result.Add(GetNvidiaPackage("cudnn", "cuDNN", entry.Value<string>("version")!, entry["windows-x86_64"]!["cuda12"]!));
        }
        if (engine == InferenceDeviceType.TensorRT && (Missing("nvinfer") || Missing("nvonnxparser")))
            result.Add(new("TensorRT 10.8.0.43", new(OnnxRuntimePackageCatalog.TensorRtUrl), 1844107899, 2_507_893_528, null, "SHA256"));
        return result;
    }

    public async Task InstallAsync(InferenceDeviceType engine, IReadOnlyList<RuntimeDownloadPackage> packages,
        IProgress<RuntimeDownloadProgress>? progress, CancellationToken token)
    {
        if (packages.Count == 0) return;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = linked.Token;
        await _installationLock.WaitAsync(token);
        var root = OnnxRuntimePackageCatalog.EngineDirectory(PluginsDirectory, engine);
        // The temporary directory is only used to ensure complete downloading and decompression. After installation, there is still only the fixed directory of the engine.
        var staging = Path.Combine(PluginsDirectory, $".{engine}.staging-{Guid.NewGuid():N}");
        var backup = Path.Combine(PluginsDirectory, $".{engine}.backup-{Guid.NewGuid():N}");
        var completedArchives = new List<string>();
        try
        {
            Directory.CreateDirectory(PluginsDirectory);
            var required = packages.Sum(p => p.DownloadBytes + p.InstalledBytes);
            var disk = new DriveInfo(Path.GetPathRoot(root)!);
            if (disk.AvailableFreeSpace < required) throw new IOException($"Insufficient disk space, expected to be needed{required / 1073741824d:F1} GB。");
            Directory.CreateDirectory(staging);
            var existing = Inspect(engine).Directory;
            if (Directory.Exists(existing))
                foreach (var file in Directory.EnumerateFiles(existing))
                {
                    token.ThrowIfCancellationRequested();
                    if (Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(file).Equals(".xml", StringComparison.OrdinalIgnoreCase))
                        File.Copy(file, Path.Combine(staging, Path.GetFileName(file)), true);
                }
            foreach (var package in packages)
            {
                var archive = await DownloadPackageAsync(package, progress, token);
                completedArchives.Add(archive);
                progress?.Report(new($"Unzipping and verifying {package.Name}", 0, 0));
                try { await RuntimePackageDownloader.ExtractAsync(archive, staging, path => IncludeFile(engine, package, path), token); }
                catch (InvalidDataException)
                {
                    // After the package file is damaged, the same download cache cannot be reused repeatedly.
                    File.Delete(archive);
                    throw;
                }
            }
            foreach (var file in OnnxRuntimePackageCatalog.ProviderFiles(engine))
                if (!File.Exists(Path.Combine(staging, file))) throw new InvalidDataException($"The installation package is missing {file}.");
            token.ThrowIfCancellationRequested();

            // The final directory name remains unchanged. First rename the old directory to the backup, and then submit the temporary directory; restore the old directory if the submission fails.
            // If the file is loaded by the current process, an IO exception will prompt the user to restart and try again.
            CommitRuntimeDirectory(staging, root, backup);
            // Clean the complete package after complete installation; retain the cache for retry and resumption when canceled or failed.
            foreach (var archive in completedArchives) TryDeleteDownload(archive);
            TryRemoveEmptyDownloadDirectory();
            progress?.Report(new("The download is completed and the runtime library has been re-identified; verification is restarted after applying the settings.", 1, 1));
        }
        catch (InvalidDataException)
        {
            // The cache is not retained when the package content is damaged or the file list is incomplete to avoid reusing the wrong package next time.
            foreach (var archive in completedArchives) TryDeleteDownload(archive);
            TryRemoveEmptyDownloadDirectory();
            throw;
        }
        finally
        {
            // Only delete the temporary directory for this installation. Preserve the backup directory when a rollback fails to avoid destroying recoverable content again.
            try
            {
                if (Directory.Exists(staging) && IsDirectChildOf(staging, PluginsDirectory))
                    Directory.Delete(staging, true);
            }
            finally { _installationLock.Release(); }
        }
    }

    public async Task CleanupInstalledDownloadsAsync(CancellationToken token)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        await _installationLock.WaitAsync(linked.Token);
        try
        {
            foreach (var engine in Enum.GetValues<InferenceDeviceType>().Where(engine => engine != InferenceDeviceType.Cpu))
            {
                linked.Token.ThrowIfCancellationRequested();
                CleanupAbandonedInstallationDirectories(engine);
            }

            var cache = DownloadDirectory;
            if (Directory.Exists(cache))
            {
                foreach (var path in Directory.EnumerateFiles(cache).Where(file => !file.EndsWith(".part", StringComparison.OrdinalIgnoreCase)))
                {
                    linked.Token.ThrowIfCancellationRequested();
                    // After installation, delete the download packages left behind after failure (the file is occupied), and only clean up the packages that are completely consistent with the current installation content.
                    var key = Path.GetFileNameWithoutExtension(path);
                    if (key.Length != 64 || !key.All(Uri.IsHexDigit)) continue;
                    try
                    {
                        if (await MatchesInstalledFilesAsync(path, linked.Token)) TryDeleteDownload(path);
                    }
                    catch (InvalidDataException) { /* Unrecognized packages are submitted to download verification. */ }
                    catch (IOException) { /* The file is retained when it is occupied and will be cleared next time it is refreshed. */ }
                    catch (UnauthorizedAccessException) { /* Cache cleaning cannot prevent device recognition. */ }
                }
            }
            TryRemoveEmptyDownloadDirectory();
        }
        finally { _installationLock.Release(); }
    }

    private void CleanupAbandonedInstallationDirectories(InferenceDeviceType engine)
    {
        if (!Directory.Exists(PluginsDirectory)) return;
        foreach (var directory in Directory.EnumerateDirectories(PluginsDirectory, $".{engine}.staging-*"))
        {
            try { if (IsDirectChildOf(directory, PluginsDirectory)) Directory.Delete(directory, true); }
            catch (IOException) { /* Failure to clean cannot affect the current installation. */ }
            catch (UnauthorizedAccessException) { /* Failure to clean cannot affect the current installation. */ }
        }
        // When the fixed directory exists, the backup no longer assumes the responsibility of rollback; if it cannot be deleted, it will be left until the next refresh.
        var root = OnnxRuntimePackageCatalog.EngineDirectory(PluginsDirectory, engine);
        if (!Directory.Exists(root)) return;
        foreach (var directory in Directory.EnumerateDirectories(PluginsDirectory, $".{engine}.backup-*"))
        {
            try { if (IsDirectChildOf(directory, PluginsDirectory)) Directory.Delete(directory, true); }
            catch (IOException) { /* Failure to clean cannot affect the current installation. */ }
            catch (UnauthorizedAccessException) { /* Failure to clean cannot affect the current installation. */ }
        }
    }

    private static void CommitRuntimeDirectory(string staging, string root, string backup)
    {
        var originalMoved = false;
        try
        {
            if (Directory.Exists(root))
            {
                Directory.Move(root, backup);
                originalMoved = true;
            }
            Directory.Move(staging, root);
        }
        catch (Exception commitError) when (commitError is IOException or UnauthorizedAccessException)
        {
            if (!originalMoved) throw;
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                if (Directory.Exists(backup)) Directory.Move(backup, root);
            }
            catch (Exception rollbackError) when (rollbackError is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"Both runtime submission and rollback failed, and the old runtime backup remains at: {backup}",
                    new AggregateException(commitError, rollbackError));
            }
            throw;
        }

        if (!originalMoved) return;
        try { Directory.Delete(backup, true); }
        catch (IOException) { /* The old runtime library may still be occupied by other processes and will be cleaned up by the next refresh. */ }
        catch (UnauthorizedAccessException) { /* The new directory has been submitted, and the backup will be left for the next refresh and cleanup. */ }
    }

    private static bool IsDirectChildOf(string path, string parent)
        => string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(parent),
            StringComparison.OrdinalIgnoreCase);

    private async Task<bool> MatchesInstalledFilesAsync(string path, CancellationToken token)
    {
        using var archive = ZipFile.OpenRead(path);
        var nuget = new RuntimeDownloadPackage("cache", new Uri("https://api.nuget.org/"), 0, 0, null, "SHA256", "cache");
        foreach (var engine in Enum.GetValues<InferenceDeviceType>().Where(e => e != InferenceDeviceType.Cpu))
        {
            var directory = Inspect(engine).Directory;
            var entries = archive.Entries.Where(e => IncludeFile(engine, nuget, e.FullName.Replace('\\', '/'))).ToArray();
            if (entries.Length == 0) continue;
            var matched = true;
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                var file = Path.Combine(directory, Path.GetFileName(entry.FullName));
                if (!File.Exists(file) || new FileInfo(file).Length != entry.Length) { matched = false; break; }
                await using var input = entry.Open();
                await using var installed = File.OpenRead(file);
                var downloadedHash = await SHA256.HashDataAsync(input, token);
                var installedHash = await SHA256.HashDataAsync(installed, token);
                if (!CryptographicOperations.FixedTimeEquals(downloadedHash, installedHash))
                { matched = false; break; }
            }
            if (matched) return true;
        }
        return false;
    }

    /// <summary>
    /// Download an installation package through the download service and return the file path in the download directory. The page continues to show its progress, and the same task also appears in the download center
    /// </summary>
    private async Task<string> DownloadPackageAsync(RuntimeDownloadPackage package,
        IProgress<RuntimeDownloadProgress>? progress, CancellationToken token)
    {
        var task = _downloads.Start(new DownloadRequest(package.Url, package.Name, DownloadCategories.OnnxRuntime)
        {
            ExpectedSize = package.DownloadBytes > 0 ? package.DownloadBytes : null,
            ExpectedHash = package.Hash is null ? null : new DownloadHash(package.HashAlgorithm, package.Hash),
            // After the download is complete, you still need to decompress and install it. You need to return to the settings page to try again.
            Origin = "Hardware Acceleration",
        }, token);
        task.ProgressChanged += (_, p) =>
        {
            var message = p.State switch
            {
                DownloadState.Queued => $"Waiting for other downloads to complete: {package.Name}",
                DownloadState.Downloading => $"Downloading {package.Name}",
                DownloadState.Verifying => $"Verifying {package.Name}",
                _ => null,
            };
            if (message != null) progress?.Report(new(message, p.ReceivedBytes, p.TotalBytes ?? 0));
        };
        return await task.Completion;
    }

    private void TryDeleteDownload(string path)
    {
        // After verifying the absolute path, only the single installation package in the download directory is deleted, and the runtime directory or resume file is not touched.
        var cache = Path.GetFullPath(DownloadDirectory);
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), cache, StringComparison.OrdinalIgnoreCase)) return;
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void TryRemoveEmptyDownloadDirectory()
    {
        var cache = Path.GetFullPath(DownloadDirectory);
        try { if (Directory.Exists(cache) && !Directory.EnumerateFileSystemEntries(cache).Any()) Directory.Delete(cache); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool IncludeFile(InferenceDeviceType engine, RuntimeDownloadPackage package, string path)
    {
        var name = Path.GetFileName(path);
        if (package.NugetId == "Microsoft.AI.DirectML") return path.Contains("x64", StringComparison.OrdinalIgnoreCase) && name.Equals("DirectML.dll", StringComparison.OrdinalIgnoreCase);
        if (package.NugetId != null)
        {
            if (!path.StartsWith("runtimes/win-x64/native/", StringComparison.OrdinalIgnoreCase)) return false;
            if (engine == InferenceDeviceType.OpenVINO) return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
            return OnnxRuntimePackageCatalog.ProviderFiles(engine).Contains(name, StringComparer.OrdinalIgnoreCase);
        }
        return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && (path.Contains("/bin/", StringComparison.OrdinalIgnoreCase) || path.Contains("/lib/", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<RuntimeDownloadPackage> GetNugetPackageAsync(string id, string version, CancellationToken token)
    {
        var lower = id.ToLowerInvariant();
        var registration = await ReadJsonAsync($"https://api.nuget.org/v3/registration5-gz-semver2/{lower}/{version}.json", token);
        var catalogUrl = new Uri(registration.Value<string>("catalogEntry")!);
        if (catalogUrl.Scheme != "https" || catalogUrl.Host != "api.nuget.org") throw new InvalidDataException("The NuGet metadata address is invalid.");
        JObject entry;
        try
        {
            entry = await ReadJsonAsync(catalogUrl.AbsoluteUri, token);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            // NuGet's Catalog is not available in China, but the package contents are still available for download; get the size and summary of the same version via V2.
            var metadata = XDocument.Parse(await ReadTextAsync(
                $"https://www.nuget.org/api/v2/Packages(Id='{Uri.EscapeDataString(id)}',Version='{Uri.EscapeDataString(version)}')",
                token, "application/atom+xml"));
            XNamespace metadataNamespace = "http://schemas.microsoft.com/ado/2007/08/dataservices/metadata";
            XNamespace dataNamespace = "http://schemas.microsoft.com/ado/2007/08/dataservices";
            var package = metadata.Root?.Element(metadataNamespace + "properties")
                ?? throw new InvalidDataException("NuGet V2 package metadata is invalid.");
            entry = new JObject
            {
                ["packageSize"] = (string?)package.Element(dataNamespace + "PackageSize"),
                ["packageHashAlgorithm"] = (string?)package.Element(dataNamespace + "PackageHashAlgorithm"),
                ["packageHash"] = (string?)package.Element(dataNamespace + "PackageHash")
            };
        }
        var size = entry.Value<long>("packageSize");
        if (size <= 0 || size > long.MaxValue / 4) throw new InvalidDataException("Invalid NuGet package size.");
        var algorithm = entry.Value<string>("packageHashAlgorithm")!;
        if (algorithm != "SHA512") throw new InvalidDataException("The NuGet package digest algorithm does not behave as expected.");
        var hash = entry.Value<string>("packageHash");
        if (hash == null || !Convert.TryFromBase64String(hash, new byte[64], out var hashLength) || hashLength != 64)
            throw new InvalidDataException("NuGet package SHA512 digest is invalid.");
        return new($"{id} {version}", new($"https://api.nuget.org/v3-flatcontainer/{lower}/{version}/{lower}.{version}.nupkg"), size, size * 4,
            hash, algorithm, id);
    }

    private static RuntimeDownloadPackage GetNvidiaPackage(string product, string component, string version, JToken entry)
    {
        var size = long.Parse(entry["size"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture);
        var url = new Uri($"https://developer.download.nvidia.com/compute/{product}/redist/{entry.Value<string>("relative_path")}");
        if (url.Host != "developer.download.nvidia.com" || url.Scheme != "https") throw new InvalidDataException("The NVIDIA download address is invalid.");
        return new($"{component} {version}", url, size, size * 4, entry.Value<string>("sha256"), "SHA256");
    }

    private async Task<JObject> ReadJsonAsync(string url, CancellationToken token)
        => JObject.Parse(await ReadTextAsync(url, token));

    private async Task<string> ReadTextAsync(string url, CancellationToken token, string? accept = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (accept != null) request.Headers.Accept.ParseAdd(accept);
        using var response = await _client.SendAsync(request, timeout.Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(timeout.Token);
    }

    public async Task StopAsync()
    {
        _lifetime.Cancel();
        await _installationLock.WaitAsync();
        _installationLock.Release();
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _installationLock.Dispose();
    }
}
