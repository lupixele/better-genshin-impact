using System.Dynamic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.Core.Script.Settings;

/// <summary>
/// Conversion between the scheduler's settings value (ExpandoObject) and the JSON object used by the HTML settings page.
/// </summary>
public static class ScriptSettingsJson
{
    /// <summary>
    /// Nested objects and arrays are converted to ExpandoObject and List, and configuration groups can be written correctly when saved with System.Text.Json.
    /// </summary>
    private static readonly JsonSerializer ExpandoSerializer = JsonSerializer.Create(new JsonSerializerSettings
    {
        Converters = { new ExpandoObjectConverter() }
    });

    /// <summary>Read the setting value; if not set, it is an empty object. </summary>
    public static JObject FromExpando(ExpandoObject? settings)
        => settings is null ? new JObject() : JObject.FromObject(settings);

    /// <summary>Convert the object submitted by the page into the setting value saved by the scheduler. </summary>
    public static ExpandoObject ToExpando(JObject settings)
        => settings.ToObject<ExpandoObject>(ExpandoSerializer) ?? new ExpandoObject();
}
