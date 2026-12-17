using System.Text.Json.Serialization;

namespace BetterGenshinImpact.Service.Model.MirrorChyan;

#nullable enable
#pragma warning disable CS8618
#pragma warning disable CS8601
#pragma warning disable CS8603
public partial class LatestResponse
{
    /// <summary>
    /// Response code, https://github.com/MirrorChyan/docs/blob/main/ErrorCode.md
    /// </summary>
    [JsonPropertyName("code")]
    public long Code { get; set; }

    /// <summary>
    /// response data
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("data")]
    public Data Data { get; set; }

    /// <summary>
    /// response message
    /// </summary>
    [JsonPropertyName("msg")]
    public string Msg { get; set; }
}

/// <summary>
/// response data
/// </summary>
public partial class Data
{
    /// <summary>
    /// Update package schema
    /// </summary>
    [JsonPropertyName("arch")]
    public string Arch { get; set; }

    /// <summary>
    /// CDK expiration timestamp
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("cdk_expired_time")]
    public double? CdkExpiredTime { get; set; }

    /// <summary>
    /// Update channel, stable | beta | alpha
    /// </summary>
    [JsonPropertyName("channel")]
    public string Channel { get; set; }

    /// <summary>
    /// custom data
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("custom_data")]
    public string CustomData { get; set; }

    /// <summary>
    /// file size
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("filesize")]
    public long? Filesize { get; set; }

    /// <summary>
    /// Update package system
    /// </summary>
    [JsonPropertyName("os")]
    public string Os { get; set; }

    /// <summary>
    /// Release log
    /// </summary>
    [JsonPropertyName("release_note")]
    public string ReleaseNote { get; set; }

    /// <summary>
    /// sha256
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; }

    /// <summary>
    /// Update package type, incremental | full
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("update_type")]
    public string UpdateType { get; set; }

    /// <summary>
    /// Download address
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("url")]
    public string Url { get; set; }

    /// <summary>
    /// Resource version name
    /// </summary>
    [JsonPropertyName("version_name")]
    public string VersionName { get; set; }

    /// <summary>
    /// Resource version numbers are for internal use only
    /// </summary>
    [JsonPropertyName("version_number")]
    public long VersionNumber { get; set; }
}

#pragma warning restore CS8618
#pragma warning restore CS8601
#pragma warning restore CS8603