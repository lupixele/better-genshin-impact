using System;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Core.Script.Settings;

/// <summary>
/// The information needed to open an HTML settings page: the page, the opening portal, and methods to read and save the settings values.
/// </summary>
/// <param name="Page">Script settings page. </param>
/// <param name="Host">Open the setting entry, scheduler or pulonia, and write the page context. </param>
/// <param name="IsCreation">Whether to open when adding a task. </param>
/// <param name="Load">Read the currently saved setting value, and return an empty object if it has not been saved. </param>
/// <param name="Save">Replace the setting value with the object submitted by the page as a whole; throw an InvalidOperationException when writing is rejected, and the message will be returned to the page. </param>
public sealed record ScriptSettingsEditRequest(
    ScriptSettingsHtmlPage Page,
    string Host,
    bool IsCreation,
    Func<JObject> Load,
    Action<JObject> Save);
