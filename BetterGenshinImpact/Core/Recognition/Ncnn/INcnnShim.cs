using System;
using System.Collections.Generic;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     Session-level interop abstraction for ncnn_shim.dll: production implementation is <see cref="NcnnShim" /> (dynamic loading of native libraries),
///     Unit tests can inject purely managed stand-ins to cover session pooling, blob parsing, and inference forwarding logic without the need for native DLLs.
///     The implementation does not require thread safety: the caller serializes a single session handle via <see cref="NcnnSession" />.
/// </summary>
public interface INcnnShim : IDisposable
{
    /// <summary>Create session: All parameters are delivered through the versioned structure and written before load_param. </summary>
    nint Create(NcnnNetOptions options);

    void Destroy(nint handle);

    /// <summary>
    ///     Multi-input multi-output inference: output with dims/w/h/c/elembits/cstep, the data has been copied to compact fp32.
    /// </summary>
    IReadOnlyList<NcnnOutput> InferEx(nint handle,
        IReadOnlyList<NcnnInput> inputs, IReadOnlyList<string> outputNames,
        NcnnExtractorOptions? extractor = null);

    /// <summary>Read the input blob name list of the session; slots that cannot be read are empty strings. </summary>
    string[] QueryInputBlobs(nint handle);

    /// <summary>Read the output blob name list of the session; slots that cannot be read are empty strings. </summary>
    string[] QueryOutputBlobs(nint handle);
}
