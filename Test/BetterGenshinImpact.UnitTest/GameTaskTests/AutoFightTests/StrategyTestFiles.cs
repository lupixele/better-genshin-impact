using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoFightTests;

/// <summary>Each test has an exclusive subdirectory and does not modify the global startup path or user's existing policies. </summary>
internal sealed class StrategyTestFiles : IDisposable
{
    /// <summary>The relative directory name unique to this test. </summary>
    public string Prefix { get; } = "__策略测试_" + Guid.NewGuid().ToString("N");
    /// <summary>External temporary directory owned by tests. </summary>
    private readonly string _external = Path.Combine(Path.GetTempPath(), "BetterGI-StrategyTests", Guid.NewGuid().ToString("N"));
    /// <summary>The test directories that have been created, delete only these directories. </summary>
    private readonly List<string> _owned = [];

    /// <summary>Write a text or JSON battle strategy and return an absolute path. </summary>
    public string Fight(string relative, string content = "钟离 e")
        => Write(Global.Absolute(Path.Combine("User", "AutoFight", Prefix)), relative, content);
    /// <summary>Write keyboard and mouse macros. </summary>
    public string Macro(string relative, string content = "{\"macroEvents\":[]}")
        => Write(Global.Absolute(Path.Combine("User", "KeyMouseScript", Prefix)), relative, content);
    /// <summary>Write a JSON file that is not located in the root directory of either policy. </summary>
    public string External(string relative, string content) => Write(_external, relative, content);

    /// <summary>Create files only in subdirectories owned by the test. </summary>
    private string Write(string root, string relative, string content)
    {
        root = Path.GetFullPath(root);
        if (!_owned.Contains(root)) _owned.Add(root);
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Clean the only directory created by this test, keeping the root directory and all other test/user files. </summary>
    public void Dispose()
    {
        foreach (var root in _owned)
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}

/// <summary>File directory tests run serially to prevent one test from cleaning the directory while another is still scanning. </summary>
[CollectionDefinition("CombatStrategyFiles", DisableParallelization = true)]
public sealed class CombatStrategyFilesCollection { }
