using BetterGenshinImpact.Service.Interface;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.ViewModel.Windows;

public partial class WebImageInputViewModel : ViewModel
{
    public event Action? SubmitCompleted;
    public event Action? RequestClose;

    private readonly IBannerImageService _bannerImageService;
    private readonly ILogger<WebImageInputViewModel> _logger = App.GetLogger<WebImageInputViewModel>();
    private CancellationTokenSource? _downloadCancellationTokenSource;

    [ObservableProperty]
    private string _url = "";

    [ObservableProperty]
    private string _buttonText = "OK";

    [ObservableProperty]
    private bool _isEnabled = true;

    public WebImageInputViewModel(IBannerImageService bannerImageService)
    {
        _bannerImageService = bannerImageService;
        try
        {
            Url = _bannerImageService.ReadConfiguredUrl() ?? "";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read network background image address");
            Toast.Warning($"Failed to read network background image address: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task SubmitWebImageUrlAsync()
    {
        var url = Url.Trim();
        if (string.IsNullOrEmpty(url))
        {
            Toast.Warning("Please enter the network image address.");
            return;
        }

        CancelDownload();
        var cancellationTokenSource = new CancellationTokenSource();
        _downloadCancellationTokenSource = cancellationTokenSource;
        IsEnabled = false;
        ButtonText = "Downloading...";

        try
        {
            // Download pictures
            // Save pictures locally
            if (!await _bannerImageService.DownloadAndSaveAsync(url, cancellationTokenSource.Token))
            {
                return;
            }

            cancellationTokenSource.Token.ThrowIfCancellationRequested();
            // write file
            _bannerImageService.SaveConfiguredUrl(url);
            Url = url;
            SubmitCompleted?.Invoke();
            RequestClose?.Invoke();
        }
        catch (OperationCanceledException) when (cancellationTokenSource.IsCancellationRequested)
        {
            // There is no need to prompt the user when closing the window or when a new download replaces an old one.
        }
        catch (ArgumentException ex)
        {
            Toast.Warning(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to download network background image");
            Toast.Error($"Image download failed: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_downloadCancellationTokenSource, cancellationTokenSource))
            {
                _downloadCancellationTokenSource = null;
            }

            cancellationTokenSource.Dispose();
            IsEnabled = true;
            ButtonText = "OK";
        }
    }

    public void CancelDownload()
    {
        var cancellationTokenSource = _downloadCancellationTokenSource;
        if (cancellationTokenSource is null)
        {
            return;
        }

        _downloadCancellationTokenSource = null;
        cancellationTokenSource.Cancel();
        _bannerImageService.InvalidatePendingDownloads();
    }
}
