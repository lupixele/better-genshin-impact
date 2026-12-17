using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using BetterGenshinImpact.Core.Monitor;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.Runtime;
using Gma.System.MouseKeyHook;
using Microsoft.ClearScript;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Script.Dependence;

public class KeyMouseHook: IDisposable
{
    private IKeyboardMouseEvents? _appEvents;
    private IKeyboardMouseEvents AppHook => _appEvents ??= MouseKeyMonitor.GlobalHook;
    
    private readonly List<ScriptObject> _keyDownDataCallbacks = new();
    private readonly List<ScriptObject> _keyUpDataCallbacks = new();
    private readonly List<ScriptObject> _keyDownCodeCallbacks = new();
    private readonly List<ScriptObject> _keyUpCodeCallbacks = new();
    private readonly List<ScriptObject> _mouseDownCallbacks = new();
    private readonly List<ScriptObject> _mouseUpCallbacks = new();
    private readonly List<ScriptObject> _mouseMoveCallbacks = new();
    private readonly List<ScriptObject> _mouseWheelCallbacks = new();
    
    /// <summary>
    /// Store the interval between each mouse movement callback (milliseconds)
    /// </summary>
    private readonly Dictionary<ScriptObject, int> _mouseMoveCallbackIntervals = new();
    
    /// <summary>
    /// Stores the last time each mouse movement callback was called
    /// </summary>
    private readonly Dictionary<ScriptObject, DateTime> _lastMouseMoveCallbackTimes = new();
    
    private KeyEventHandler? _keyDownHandler;
    private KeyEventHandler? _keyUpHandler;
    private EventHandler<MouseEventExtArgs>? _mouseDownExtHandler;
    private EventHandler<MouseEventExtArgs>? _mouseUpExtHandler;
    private EventHandler<MouseEventExtArgs>? _mouseMoveExtHandler;
    private EventHandler<MouseEventExtArgs>? _mouseWheelExtHandler;
    
    private readonly object _mouseMoveLock = new();
    private DateTime _lastProcessMouseMoveTime = DateTime.MinValue;
    
    private readonly ILogger<KeyMouseHook> _logger = App.GetLogger<KeyMouseHook>();
    
    /// <summary>
    /// Unified handling of exceptions during callback function execution
    /// </summary>
    /// <param name="ex">Exception caught</param>
    /// <param name="eventType">Event type description</param>
    private void HandleCallbackException(Exception ex, string eventType)
    {
        if (ex is ScriptEngineException scriptEx)
        {
            _logger.LogError("An error occurred while executing {eventType}JS callback: {scriptEx.Message}, clear all callbacks",eventType, scriptEx.Message); 
            _logger.LogDebug("{scriptEx}",scriptEx);
        }
        else
        {
            _logger.LogError("An error occurred when executing the {eventType} callback: {ex.Message}, clear all callbacks. If this exception occurs at the end of the JS script, please manually call the Dispose() method before the JS script ends.",eventType,ex.Message);
            _logger.LogDebug("{ex}",ex);
        }

        Dispose();
    }
    
    /// <summary>
    /// Convert global screen coordinates to game window local coordinates
    /// </summary>
    /// <param name="globalX">Global X coordinate </param>
    /// <param name="globalY">Global Y coordinate </param>
    /// <returns>Local coordinates of the game window (X, Y), if the conversion fails, return (-1, -1)</returns>
    private (int X, int Y) ConvertToLocalCoordinates(int globalX, int globalY)
    {
        try
        {
            // Check whether the running environment bound when creating the hook has stopped (window information is no longer reliable after stopping)
            if (_runtime.IsStopping)
            {
                _logger.LogError("The running environment has stopped and the game window information cannot be obtained");
                return (-1, -1); 
            }
            
            var gameHandle = _runtime.Window.Handle;
            if (gameHandle == IntPtr.Zero)
            {
                _logger.LogError("The game window handle is invalid and the game window position cannot be obtained.");
                return (-1, -1); 
            }
            
            // Get the game window capture area
            var captureRect = SystemControl.GetCaptureRect(gameHandle);
            
            // Check if the capture area is valid
            if (captureRect.Width <= 0 || captureRect.Height <= 0)
            {
                _logger.LogError("The obtained game window capture area is invalid, the width or height is 0");
                return (-1, -1); 
            }
            
            // Calculate local coordinates
            int localX = globalX - captureRect.Left;
            int localY = globalY - captureRect.Top;
            
            return (localX, localY);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred while converting mouse coordinates");
            return (-1, -1); 
        }
    }
    
    private readonly System.Threading.Channels.Channel<Action> _eventChannel =
        System.Threading.Channels.Channel.CreateBounded<Action>(
            new System.Threading.Channels.BoundedChannelOptions(2048)
            {
                FullMode = System.Threading.Channels.BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false
            });
    private readonly CancellationTokenSource _cts = new();

    /// <summary>
    /// The running environment of hook binding is used to convert global mouse coordinates to local coordinates of the game window.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Create a keyboard and mouse hook bound to the specified runtime environment.
    /// The script side still writes <c>new KeyMouseHook()</c>, and the JS constructor with the same name registered by EngineExtend is added to the runtime through the factory.
    /// </summary>
    /// <param name="runtime">The running environment used to run this script</param>
    public KeyMouseHook(GameRuntime runtime)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));

        // Start the background event handler to ensure that the hook thread is not blocked
        _ = Task.Run(async () =>
        {
            try
            {
                var reader = _eventChannel.Reader;
                while (await reader.WaitToReadAsync(_cts.Token))
                {
                    while (reader.TryRead(out var action))
                    {
                        try
                        {
                            action();
                        }
                        catch (Exception ex)
                        {
                             // The internal error was handled via HandleCallbackException in the action closure
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An exception occurred in the keyboard and mouse hook background processor");
            }
        });

        // Initialize event handler
        _keyDownHandler = (_, args) =>
        {
            if (_keyDownDataCallbacks.Count == 0 && _keyDownCodeCallbacks.Count == 0) return;

            var keyDownDataCallbacksCopy = new List<ScriptObject>(_keyDownDataCallbacks);
            var keyDownCodeCallbacksCopy = new List<ScriptObject>(_keyDownCodeCallbacks);
            var keyDataStr = args.KeyData.ToString();
            var keyCodeStr = args.KeyCode.ToString();

            if (!_eventChannel.Writer.TryWrite(() =>
                {
                    // Call KeyData callback
                    foreach (var callback in keyDownDataCallbacksCopy)
                    {
                        try
                        {
                            callback.InvokeAsFunction(keyDataStr);
                        }
                        catch (Exception ex)
                        {
                            HandleCallbackException(ex, "keyboard press event");
                            return;
                        }
                    }

                    // Call KeyCode callback
                    foreach (var callback in keyDownCodeCallbacksCopy)
                    {
                        try
                        {
                            callback.InvokeAsFunction(keyCodeStr);
                        }
                        catch (Exception ex)
                        {
                            HandleCallbackException(ex, "keyboard press event");
                            return;
                        }
                    } 
                }))
            { 
                _logger.LogWarning("Event queue is full or closed, keyboard press callback ignored");
            }
        };
        
        _keyUpHandler = (_, args) =>
        {
            if (_keyUpDataCallbacks.Count == 0 && _keyUpCodeCallbacks.Count == 0) return;

            var keyUpDataCallbacksCopy = new List<ScriptObject>(_keyUpDataCallbacks);
            var keyUpCodeCallbacksCopy = new List<ScriptObject>(_keyUpCodeCallbacks);
            var keyDataStr = args.KeyData.ToString();
            var keyCodeStr = args.KeyCode.ToString();
            if (!_eventChannel.Writer.TryWrite(() =>
                {
                    // Call KeyData callback
                    foreach (var callback in keyUpDataCallbacksCopy)
                    {
                        try
                        {
                            callback.InvokeAsFunction(keyDataStr);
                        }
                        catch (Exception ex)
                        {
                            HandleCallbackException(ex, "keyboard release event");
                            return;
                        }
                    }

                    // Call KeyCode callback
                    foreach (var callback in keyUpCodeCallbacksCopy)
                    {
                        try
                        {
                            callback.InvokeAsFunction(keyCodeStr);
                        }
                        catch (Exception ex)
                        {
                            HandleCallbackException(ex, "keyboard release event");
                            return;
                        }
                    }
                }))
            { 
                _logger.LogWarning("Event queue is full or closed, keyboard release callback ignored");
            }
        };
        
        _mouseDownExtHandler = (_, args) =>
        {
            if (_mouseDownCallbacks.Count == 0) return;

            var mouseDownCallbacksCopy = new List<ScriptObject>(_mouseDownCallbacks);
            var (localX, localY) = ConvertToLocalCoordinates(args.X, args.Y);
            var buttonStr = args.Button.ToString();

            if (!_eventChannel.Writer.TryWrite(() =>
                {
                    foreach (var callback in mouseDownCallbacksCopy)
                    {
                        try
                        {
                            callback.InvokeAsFunction(buttonStr, localX, localY);
                        }
                        catch (Exception ex)
                        {
                            HandleCallbackException(ex, "mouse press event");
                            return;
                        }
                    }
                }))
            { 
                _logger.LogWarning("Event queue is full or closed, mouse down callback ignored");
            }
        };
        
        _mouseUpExtHandler = (_, args) =>
        {
            if (_mouseUpCallbacks.Count == 0) return;

            var mouseUpCallbacksCopy = new List<ScriptObject>(_mouseUpCallbacks);
            var (localX, localY) = ConvertToLocalCoordinates(args.X, args.Y);
            var buttonStr = args.Button.ToString();

            if (!_eventChannel.Writer.TryWrite(() =>
                {
                    foreach (var callback in mouseUpCallbacksCopy)
                    {
                        try
                        {
                            callback.InvokeAsFunction(buttonStr, localX, localY);
                        }
                        catch (Exception ex)
                        {
                            HandleCallbackException(ex, "mouse release event");
                            return;
                        }
                    }
                }))
            {
                _logger.LogWarning("Event queue is full or closed, mouse release callback ignored");
            }
        };
        
        _mouseMoveExtHandler = (_, args) =>
        {
            if (_mouseMoveCallbacks.Count == 0) return;

            var now = DateTime.Now;
            if ((now - _lastProcessMouseMoveTime).TotalMilliseconds < 10) return;
            _lastProcessMouseMoveTime = now;

            var mouseMoveCallbacksCopy = new List<ScriptObject>(_mouseMoveCallbacks);
            var (localX, localY) = ConvertToLocalCoordinates(args.X, args.Y);

            if (!_eventChannel.Writer.TryWrite(() =>
                {
                    foreach (var callback in mouseMoveCallbacksCopy)
                    {
                        
                        try
                        {
                            lock (_mouseMoveLock)
                            {
                                if (_mouseMoveCallbackIntervals.TryGetValue(callback, out var interval) &&
                                    _lastMouseMoveCallbackTimes.TryGetValue(callback, out var lastTime))
                                {
                                    var timeSpan = now - lastTime;
                                    if (timeSpan.TotalMilliseconds >= interval)
                                    {
                                        callback.InvokeAsFunction(localX, localY);
                                        _lastMouseMoveCallbackTimes[callback] = now;
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            HandleCallbackException(ex, "mouse move event");
                            return;
                        }
                    }
                }))
            {
                _logger.LogWarning("Event queue is full or closed, mouse movement callbacks ignored");
            }
        };
        
        _mouseWheelExtHandler = (_, args) =>
        {
            if (_mouseWheelCallbacks.Count == 0) return;

            var mouseWheelCallbacksCopy = new List<ScriptObject>(_mouseWheelCallbacks);
            var (localX, localY) = ConvertToLocalCoordinates(args.X, args.Y);
            var delta = args.Delta;

            if (!_eventChannel.Writer.TryWrite(() =>
                {
                    foreach (var callback in mouseWheelCallbacksCopy)
                    {
                        try
                        {
                            callback.InvokeAsFunction(delta, localX, localY);
                        }
                        catch (Exception ex)
                        {
                            HandleCallbackException(ex, "Mouse wheel event");
                            return;
                        }
                    }
                }))
            {
                _logger.LogWarning("Event queue is full or closed, mouse wheel callback ignored");
            }
        };
        
        // Add event listener
        AppHook.KeyDown += _keyDownHandler;
        AppHook.KeyUp += _keyUpHandler;
        AppHook.MouseDownExt += _mouseDownExtHandler;
        AppHook.MouseUpExt += _mouseUpExtHandler;
        AppHook.MouseMoveExt += _mouseMoveExtHandler;
        AppHook.MouseWheelExt += _mouseWheelExtHandler;
    }
    
    /// <summary>
    /// Register keyboard press event callback
    /// </summary>
    /// <param name="callback">Callback function</param>
    /// <param name="useCodeOnly">Whether only KeyCode is returned, the default is true (only KeyCode is returned) </param>
    public void OnKeyDown(ScriptObject callback, bool useCodeOnly = true)
    {
        if (useCodeOnly)
            _keyDownCodeCallbacks.Add(callback);
        else
            _keyDownDataCallbacks.Add(callback);
    }
    
    /// <summary>
    /// Register keyboard release event callback
    /// </summary>
    /// <param name="callback">Callback function</param>
    /// <param name="useCodeOnly">Whether only KeyCode is returned, the default is true (only KeyCode is returned) </param>
    public void OnKeyUp(ScriptObject callback, bool useCodeOnly = true)
    {
        if (useCodeOnly)
            _keyUpCodeCallbacks.Add(callback);
        else
            _keyUpDataCallbacks.Add(callback);
    }

    public void OnMouseDown(ScriptObject callback)
    {
        _mouseDownCallbacks.Add(callback);
    }

    public void OnMouseUp(ScriptObject callback)
    {
        _mouseUpCallbacks.Add(callback);
    }
    
    /// <summary>
    /// Register mouse movement event callback
    /// </summary>
    /// <param name="callback">Callback function</param>
    /// <param name="interval">Callback interval (milliseconds), default 200ms</param>
    public void OnMouseMove(ScriptObject callback, int interval = 200)
    {
        _mouseMoveCallbacks.Add(callback);
        _mouseMoveCallbackIntervals[callback] = interval;
        _lastMouseMoveCallbackTimes[callback] = DateTime.MinValue;
    }
    
    public void OnMouseWheel(ScriptObject callback)
    {
        _mouseWheelCallbacks.Add(callback);
    }
    
    public void RemoveAllListeners()
    {
        _keyDownDataCallbacks.Clear();
        _keyUpDataCallbacks.Clear();
        _keyDownCodeCallbacks.Clear();
        _keyUpCodeCallbacks.Clear();
        _mouseDownCallbacks.Clear();
        _mouseUpCallbacks.Clear();
        _mouseMoveCallbacks.Clear();
        _mouseWheelCallbacks.Clear();
        
        _mouseMoveCallbackIntervals.Clear();
        _lastMouseMoveCallbackTimes.Clear();
    }
    
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
    
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cts.Cancel();
            _eventChannel.Writer.TryComplete();
            // Remove all event listeners
            if (_keyDownHandler != null)
            {
                AppHook.KeyDown -= _keyDownHandler;
                _keyDownHandler = null;
            }
            
            if (_keyUpHandler != null)
            {
                AppHook.KeyUp -= _keyUpHandler;
                _keyUpHandler = null;
            }
            
            if (_mouseDownExtHandler != null)
            {
                AppHook.MouseDownExt -= _mouseDownExtHandler;
                _mouseDownExtHandler = null;
            }
            
            if (_mouseUpExtHandler != null)
            {
                AppHook.MouseUpExt -= _mouseUpExtHandler;
                _mouseUpExtHandler = null;
            }
            
            if (_mouseMoveExtHandler != null)
            {
                AppHook.MouseMoveExt -= _mouseMoveExtHandler;
                _mouseMoveExtHandler = null;
            }
            
            if (_mouseWheelExtHandler != null)
            {
                AppHook.MouseWheelExt -= _mouseWheelExtHandler;
                _mouseWheelExtHandler = null;
            }
            
            // Clear callback list
            RemoveAllListeners();
        }
    }
}