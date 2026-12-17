using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Core.Recognition.Ncnn;

/// <summary>
///     Inference sessions for a single shape bucket: built-in single-purpose session pool + lazy parsing of blob names + single-input single-output inference + multiplexed input buffers.
///     det / rec / yolo is the smallest unit shared by the three reasoning paths, replacing the repeated SessionEntry pattern.
///     The input name does not have to be real: after the blob parsing is completed, it will be overwritten with the real name in the session <see cref="NcnnInput.Name" />.
///     <para>
///         The built-in pool holds 1–<see cref="NcnnTuningSettings.MaxParallelSessions" /> handles for <c>ncnn::Net</c>,
///         Create on demand and return after use, for <c>Parallel.ForEach</c> parallel reasoning; the default parallel number is 1,
///         At this time, the behavior is exactly the same as the historical single session. Only if the configuration is greater than 1, additional sessions will be created.
///         All sessions share the same <see cref="INcnnShim" /> (library handles are cached in-process, only net handles are differentiated by session).
///     </para>
/// </summary>
internal sealed class NcnnSession : IDisposable
{
    private const string DefaultInputName = "in0";
    private const string DefaultOutputName = "out0";

    private readonly INcnnShim _shim;
    private readonly NcnnNetOptions _template;
    private readonly int _maxSessions;
    private readonly SemaphoreSlim _gate;
    private readonly object _createLock = new();
    private readonly List<nint> _owned = [];
    private readonly Stack<nint> _idle = [];
    private bool _disposed;

    private string _inputName = DefaultInputName;
    private string _outputName = DefaultOutputName;
    private bool _blobsResolved;

    public NcnnSession(INcnnShim shim, NcnnNetOptions options, int maxSessions, int inputBufferSize)
    {
        _shim = shim ?? throw new ArgumentNullException(nameof(shim));
        _template = options ?? throw new ArgumentNullException(nameof(options));
        _maxSessions = Math.Clamp(maxSessions, 1, NcnnTuningSettings.MaxParallelSessions);
        _gate = new SemaphoreSlim(_maxSessions, _maxSessions);
        InputBuffer = new float[inputBufferSize];
    }

    /// <summary>Reused model input buffer (CHW fp32), written by the caller and passed as input to <see cref="Infer" />. </summary>
    public float[] InputBuffer { get; }

    /// <summary>Single-input single-output inference; the real blob name is parsed from the model during the first inference (in0 / out0 cannot be parsed). </summary>
    public NcnnOutput Infer(NcnnInput input)
    {
        return Use(net =>
        {
            if (!_blobsResolved) ResolveBlobs(net);
            var outputs = _shim.InferEx(net, [input with { Name = _inputName }], [_outputName]);
            if (outputs.Count == 0) throw new InvalidOperationException("ncnn did not return inference output.");
            return outputs[0];
        });
    }

    /// <summary>Static factory: spell the model path → verify the existence of the product (throw <see cref="FileNotFoundException" /> if missing) → create a session; det / rec assembly common. </summary>
    public static NcnnSession Create(INcnnShim shim, string modelDir, string paramFile, string modelFile,
        NcnnTuningSettings tuning, int gpuIndex, int inputBufferSize, string missingModelMessage)
    {
        var paramPath = Path.Combine(modelDir, paramFile);
        var modelPath = Path.Combine(modelDir, modelFile);
        if (!File.Exists(paramPath) || !File.Exists(modelPath))
            throw new FileNotFoundException(missingModelMessage, paramPath);
        return new NcnnSession(shim, tuning.ToNetOptions(paramPath, modelPath, gpuIndex),
            tuning.ParallelSessions, inputBufferSize);
    }

    private void ResolveBlobs(nint net)
    {
        var inputs = _shim.QueryInputBlobs(net);
        var outputs = _shim.QueryOutputBlobs(net);
        if (inputs.Length > 0 && !string.IsNullOrWhiteSpace(inputs[0])) _inputName = inputs[0];
        if (outputs.Length > 0 && !string.IsNullOrWhiteSpace(outputs[0])) _outputName = outputs[0];
        _blobsResolved = true;
    }

    /// <summary>Perform a synchronization operation within the lease to ensure that abnormal paths will also return the session. </summary>
    private T Use<T>(Func<nint, T> action)
    {
        var net = Rent();
        try
        {
            return action(net);
        }
        finally
        {
            Return(net);
        }
    }

    /// <summary>Lease a session; block and wait for return when the parallel number is exhausted. </summary>
    private nint Rent()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _gate.Wait();
        try
        {
            lock (_createLock)
            {
                if (_idle.Count > 0) return _idle.Pop();
            }

            return CreateNet();
        }
        catch
        {
            _gate.Release();
            throw;
        }
    }

    /// <summary>Return the session; the handle of the released session is destroyed directly. </summary>
    private void Return(nint net)
    {
        if (net == nint.Zero)
        {
            _gate.Release();
            return;
        }

        // All handles (including those being rented out) have been destroyed uniformly during Dispose, and the return path cannot be destroyed again.
        if (!_disposed)
        {
            lock (_createLock) _idle.Push(net);
        }

        _gate.Release();
    }

    private nint CreateNet()
    {
        var net = _shim.Create(_template);
        if (net == nint.Zero)
            throw new InvalidOperationException(
                $"ncnn session creation failed ({Path.GetFileName(_template.ParamPath)}, parallel limit {_maxSessions})");

        lock (_createLock) _owned.Add(net);
        return net;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        List<nint> owned;
        lock (_createLock)
        {
            owned = [.. _owned];
            _owned.Clear();
            _idle.Clear();
        }

        foreach (var net in owned)
        {
            if (net != nint.Zero) _shim.Destroy(net);
        }

        // Intentionally not Dispose the semaphore: the lease may be returned after the session is released, Release requires that it is still available (SemaphoreSlim has no handle, and is recycled by the GC).
    }
}
