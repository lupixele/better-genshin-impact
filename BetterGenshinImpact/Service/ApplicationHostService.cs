using BetterGenshinImpact.View;
using BetterGenshinImpact.View.Pages;
using BetterGenshinImpact.ViewModel.Pages;
using Microsoft.Extensions.Hosting;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Recognition.ONNX;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Instance;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui;

namespace BetterGenshinImpact.Service;

/// <summary>
/// Managed host of the application.
/// </summary>
/// <param name="config">Injected configuration root, read the automatic update switch of script subscription when starting the command line </param>
public class ApplicationHostService(
    IServiceProvider serviceProvider,
    InstanceService instanceService,
    IInferenceModelDiagnostics inferenceDiagnostics,
    AllConfig config) : IHostedService
{
    private INavigationWindow? _navigationWindow;

    /// <summary>
    /// Triggered when the application host is ready to start the service.
    /// </summary>
    /// <param name="cancellationToken">Indicates that the start process has been aborted.</param>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await HandleActivationAsync();
        instanceService.MarkApplicationReady();
    }

    /// <summary>
    /// Triggered when the application host is performing a graceful shutdown.
    /// </summary>
    /// <param name="cancellationToken">Indicates that the shutdown process should no longer be graceful.</param>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
    }

    /// <summary>
    /// The Yunyuan Shenzi instance displays the same BetterGI main interface as the desktop clone, and at the same time creates a fixed 1080P web page host in the background.
    /// Command line tasks are still directly handed over to the corresponding ViewModel to avoid the main interface navigation timing affecting automatic startup.
    /// </summary>
    private void HandleWebViewActivation(CommandLineOptions cmdOptions)
    {
        // Always start the screenshotter first: create a background 1080P host and wait to enter the game. HomePageViewModel is also responsible for masking the window and monitoring the keyboard and mouse.
        // The BetterGI main window has been created, and subsequent command line task pop-ups will naturally use it as the Owner; the task itself is processed by TaskRunner
        // When obtaining the running environment, it will wait for the startup to complete.
        serviceProvider.GetRequiredService<HomePageViewModel>().HandleActivation(cmdOptions);

        switch (cmdOptions.Action)
        {
            case CommandLineAction.StartOneDragon:
                // After you have the main interface, go to normal navigation and let the page load the configuration and execute it according to the original life cycle.
                _ = _navigationWindow?.Navigate(typeof(OneDragonFlowPage));
                break;

            case CommandLineAction.StartGroups when cmdOptions.GroupNames.Length > 0:
                _ = _navigationWindow?.Navigate(typeof(ScriptControlPage));
                _ = serviceProvider.GetRequiredService<ScriptControlViewModel>()
                    .OnStartMultiScriptGroupWithNamesAsync(cmdOptions.GroupNames);
                break;

        }
    }

    /// <summary>
    /// Creates main window during activation.
    /// </summary>
    private async Task HandleActivationAsync()
    {
        if (!Application.Current.Windows.OfType<MainWindow>().Any())
        {
            _navigationWindow = (serviceProvider.GetService(typeof(INavigationWindow)) as INavigationWindow)!;
            if (_navigationWindow is Window window) Application.Current.MainWindow = window;
            _navigationWindow!.ShowWindow();

            var cmdOptions = CommandLineOptions.Instance;
            if (instanceService.Context.IsWebView)
            {
                // Display the homepage first to avoid the interfaceless process during OCR warm-up; failure of warm-up does not prevent users from logging into Yuanyuanshin.
                _ = _navigationWindow.Navigate(typeof(HomePage));
                try
                {
                    await inferenceDiagnostics.PreheatOcrAsync();
                }
                catch (Exception e)
                {
                    await BetterGenshinImpact.View.Windows.ThemedMessageBox.WarningAsync($"OCR warm-up failed: {e.Message}");
                }

                HandleWebViewActivation(cmdOptions);
                // The Yuanyuanshen instance is also a local Pulonia coordinator: after the screenshot is started, --pulonia-run is submitted to the queue of this instance.
                // Stay on the homepage (Yun Yuanshen screen preview) without navigating to the execution record page; the game node will wait for the screenshot maker to be ready when obtaining the running environment.
                if (cmdOptions.IsPuloniaAction)
                    await serviceProvider.GetRequiredService<Pulonia.Services.PuloniaTaskTriggerHost>().HandleActivationAsync(cmdOptions);
                return;
            }

            // The main instance and desktop clone: ​​--pulonia-run are also submitted to the queue of this instance, and the execution record page is opened to view the progress.
            if (cmdOptions.IsPuloniaAction)
            {
                _ = _navigationWindow.Navigate(typeof(PuloniaTaskHistoryPage));
                await serviceProvider.GetRequiredService<Pulonia.Services.PuloniaTaskTriggerHost>().HandleActivationAsync(cmdOptions);
                return;
            }

            if (cmdOptions.HasTaskArgs)
            {
                //Anyway, jump to the home page first, otherwise the shortcut keys will not be loaded until the task passed the parameter is executed.
                _ = _navigationWindow.Navigate(typeof(HomePage));

                // When starting from the command line, update the subscription script in parallel (without blocking game startup and navigation)
                // After TaskRunner obtains the running environment, it will wait for the update to complete before starting to execute the task.
                var scriptConfig = config.ScriptConfig;
                if (instanceService.Context.IsRoot && scriptConfig.AutoUpdateBeforeCommandLineRun)
                {
                    ScriptRepoUpdater.Instance.StartAutoUpdate();
                }

                switch (cmdOptions.Action)
                {
                    case CommandLineAction.StartOneDragon:
                        // Start "One-stop" through command line parameters => Jump to the One-stop configuration page.
                        _ = _navigationWindow.Navigate(typeof(OneDragonFlowPage));
                        // The subsequent code is in OneDragonFlowViewModel / OnLoaded.
                        break;

                    case CommandLineAction.StartGroups:
                        // Start "Scheduling Group" through command line parameters => Jump to the scheduler configuration page.
                        _ = _navigationWindow.Navigate(typeof(ScriptControlPage));
                        if (cmdOptions.GroupNames.Length > 0)
                        {
                            var scheduler = App.GetService<ScriptControlViewModel>();
                            scheduler?.OnStartMultiScriptGroupWithNamesAsync(cmdOptions.GroupNames);
                        }
                        break;

                    case CommandLineAction.Start:
                        // Turn on the "Start Page Switch" through command line parameters => Jump to the home page.
                        _ = _navigationWindow.Navigate(typeof(HomePage));
                        // The subsequent code is in HomePageViewModel / OnLoaded.
                        break;
                }
            }
            else
            {
                // Launch the program by double-clicking => Jump to home page.
                _ = _navigationWindow.Navigate(typeof(HomePage));
            }
        }
        //
        await Task.CompletedTask;
    }
}
