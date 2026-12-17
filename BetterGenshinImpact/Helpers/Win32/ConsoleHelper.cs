using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace BetterGenshinImpact.Helpers.Win32;

/// <summary>
/// Console helper class for allocating and managing console windows in WPF applications
/// </summary>
public static class ConsoleHelper
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleTitle(string lpConsoleTitle);

    private const int STD_OUTPUT_HANDLE = -11;
    private const int STD_INPUT_HANDLE = -10;
    private const int STD_ERROR_HANDLE = -12;
    private const int ATTACH_PARENT_PROCESS = -1;

    private static bool _consoleAllocated = false;

    /// <summary>
    /// Assign console window
    /// </summary>
    /// <param name="title">Console window title</param>
    /// <returns> Whether the console was successfully allocated </returns>
    public static bool AllocateConsole(string title = "BetterGI Console")
    {
        if (_consoleAllocated)
        {
            return true;
        }

        // Try attaching to the console of the parent process (if launched from the command line)
        if (AttachConsole(ATTACH_PARENT_PROCESS))
        {
            _consoleAllocated = true;
            InitializeConsoleStreams();
            Console.WriteLine("\n=== BetterGI console output ===");
            return true;
        }

        // If unable to attach to parent process, allocate new console
        // if (AllocConsole())
        // {
        //     _consoleAllocated = true;
        //     SetConsoleTitle(title);
        //     InitializeConsoleStreams();
        //     Console.WriteLine("=== BetterGI console output ===");
        //     return true;
        // }

        return false;
    }

    /// <summary>
    /// Release the console window
    /// </summary>
    public static void FreeConsoleWindow()
    {
        if (_consoleAllocated)
        {
            FreeConsole();
            _consoleAllocated = false;
        }
    }

    /// <summary>
    /// Initialize the console stream
    /// </summary>
    private static void InitializeConsoleStreams()
    {
        // Redirect the standard output stream
        var stdOutHandle = GetStdHandle(STD_OUTPUT_HANDLE);
        var stdOutStream = new FileStream(stdOutHandle, FileAccess.Write);
        var stdOutWriter = new StreamWriter(stdOutStream, Console.OutputEncoding) { AutoFlush = true };
        Console.SetOut(stdOutWriter);

        // Redirect the standard error stream
        var stdErrHandle = GetStdHandle(STD_ERROR_HANDLE);
        var stdErrStream = new FileStream(stdErrHandle, FileAccess.Write);
        var stdErrWriter = new StreamWriter(stdErrStream, Console.OutputEncoding) { AutoFlush = true };
        Console.SetError(stdErrWriter);

        // Redirect the standard input stream
        var stdInHandle = GetStdHandle(STD_INPUT_HANDLE);
        var stdInStream = new FileStream(stdInHandle, FileAccess.Read);
        var stdInReader = new StreamReader(stdInStream, Console.InputEncoding);
        Console.SetIn(stdInReader);
    }

    /// <summary>
    /// Check if the console is assigned
    /// </summary>
    /// Is the <returns> console assigned to </returns>?
    public static bool IsConsoleAllocated => _consoleAllocated;

    /// <summary>
    /// Output information to the console
    /// </summary>
    /// <param name="message">Message to be output</param>
    public static void WriteLine(string message)
    {
        if (_consoleAllocated)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
        }
    }

    /// <summary>
    /// Output error message to console
    /// </summary>
    /// <param name="message">Error message to output</param>
    public static void WriteError(string message)
    {
        if (_consoleAllocated)
        {
            Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] ERROR: {message}");
        }
    }
}