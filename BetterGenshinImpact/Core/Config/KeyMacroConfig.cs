using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.Core.Config;

/// <summary>
/// Global settings for key macros. The macro itself is saved under User/BgiMacro, each macro has a txt file, see Docs/design/key-macro.md
/// </summary>
[Serializable]
public partial class KeyMacroConfig : ObservableObject
{
    /// <summary>
    /// Key macro switch. Unregisters all key macro shortcuts and stops running macros when closing
    /// </summary>
    [ObservableProperty]
    private bool _enabled = true;

    /// <summary>
    /// The view last used on the edit page, true is the script view, false is the step view
    /// </summary>
    [ObservableProperty]
    private bool _preferScriptView;
}
