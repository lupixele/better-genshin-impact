using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;

namespace BetterGenshinImpact.ViewModel.Pages.View;

/// <summary>
///     The backend sets the interactive surface of the sub-ViewModel (ncnn) to the host page.
///     The child ViewModel only relies on this interface instead of <c>HardwareAccelerationViewModel</c> Specific type:
///     The page implementation can be replaced, unit testing can use fake, and the coupling between the page and the sub-ViewModel converges here.
/// </summary>
public interface IInferencePageContext
{
    /// <summary>The current global backend intent draft of the page (child ViewModel generates coverage prompt copy based on this). </summary>
    InferenceBackend SelectedBackendDraft { get; }

    /// <summary>The ONNX execution engine card currently selected on the page; null means that the first refresh has not been completed. </summary>
    InferenceEngineCardViewModel? SelectedEngine { get; }

    /// <summary> "OCR uses CPU" switch draft (target description that affects usage override prompts). </summary>
    bool ForceCpuOcr { get; }

    /// <summary>Execute a background operation (IsBusy/Progress Area/Cancel Button) with the unified operation semantics of the page. </summary>
    Task RunOperationAsync(Func<CancellationToken, Task> action);

    /// <summary>Runtime library download confirmation pop-up window (displaying package list and estimated size). </summary>
    Task<bool> ConfirmDownloadAsync(IReadOnlyList<RuntimeDownloadPackage> packages);

    /// <summary>The page progress area status is updated. </summary>
    void ReportProgress(string message, double percentage, bool indeterminate);
}
