using BetterGenshinImpact.Pulonia.Models;
using BetterGenshinImpact.Pulonia.Services;
using Newtonsoft.Json.Linq;

namespace BetterGenshinImpact.UnitTest.Pulonia;

/// <summary>
/// The persistence format of fixed running snapshots (including expanded node trees): old snapshots read in and then written out must be consistent word-for-word, and queued or interrupted runs can continue to run according to the original snapshot.
/// </summary>
public sealed class PuloniaTaskSnapshotFormatTests
{
    /// <summary>
    /// Running snapshot written in the old implementation output format: covering null, false, 0, integers and floating point, very long integers, date-like strings, escaping,
    /// Nested objects and empty collections, as well as warehouse resources, route refresh rules and inherited execution strategies.
    /// </summary>
    private const string LegacySnapshotJson = """
        {
          "plan_id": "pln-a",
          "revision": 3,
          "prepared_at": "2024-05-01T08:00:00.123+08:00",
          "account_id": "acc-a",
          "genshin_account_json": null,
          "root_task": {
            "plan_id": "pln-a",
            "task_id": "tsk-root",
            "source_task_id": "tsk-root",
            "task_address": "pln-a/tsk-root",
            "name": "根分组",
            "task_type": "group",
            "is_enabled": true,
            "path": null,
            "resource_version": null,
            "parameters": {},
            "parameter_sources": {},
            "policy": {
              "timeout_seconds": null,
              "failure_behavior": "stop_plan",
              "max_retries": 0,
              "retry_delay_seconds": 0.0
            },
            "children": [
              {
                "plan_id": "pln-a",
                "task_id": "tsk-leaf",
                "source_task_id": "tsk-leaf",
                "task_address": "pln-a/tsk-root/tsk-leaf",
                "name": "路线",
                "task_type": "pathing",
                "is_enabled": true,
                "path": null,
                "resource": {
                  "repository_id": "official",
                  "relative_path": "pathing/示例/路线.json",
                  "approved_revision": "0123456789abcdef0123456789abcdef01234567"
                },
                "resource_version": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                "refresh_rule": {
                  "file_identity": "official/pathing/示例/路线.json",
                  "material_name": "清心",
                  "mode": "rolling",
                  "hours": 12.5,
                  "days": 0,
                  "reset_hour": 4,
                  "reset_weekday": 1,
                  "is_reference": false,
                  "source": "目录自动识别"
                },
                "parameters": {
                  "text": "中文 \"引号\" \\ 斜杠",
                  "date_like": "2024-01-02T03:04:05Z",
                  "flag": false,
                  "zero": 0,
                  "ratio": 1.5,
                  "whole_float": 2.0,
                  "big": 12345678901234567890,
                  "none": null,
                  "list": [
                    1,
                    "two",
                    null
                  ],
                  "nested": {
                    "inner": {
                      "deep": true
                    }
                  },
                  "empty_object": {},
                  "empty_array": []
                },
                "parameter_sources": {
                  "text": "pln-a/tsk-root/tsk-leaf",
                  "ratio": "default/pathing"
                },
                "policy": {
                  "timeout_seconds": 30.5,
                  "failure_behavior": "continue",
                  "max_retries": 2,
                  "retry_delay_seconds": 1.25
                },
                "children": []
              }
            ]
          },
          "plan_json_by_id": {
            "pln-a": "{\"id\":\"pln-a\"}"
          },
          "preset_json_by_id": {}
        }
        """;

    /// <summary>
    /// The old snapshot is read in and then written out verbatim: field names, order, null values, numeric types and string contents remain unchanged.
    /// </summary>
    [Fact]
    public void LegacySnapshot_RoundTripsWithoutChanges()
    {
        var snapshot = PuloniaTaskJson.ReadSnapshot(LegacySnapshotJson);

        Assert.Equal(LegacySnapshotJson.ReplaceLineEndings("\n"), snapshot.ToJson().ReplaceLineEndings("\n"));
        // You will still get the same text when you read it again, and it will not drift if you archive it again after continuing the run.
        Assert.Equal(snapshot.ToJson(), PuloniaTaskJson.ReadSnapshot(snapshot.ToJson()).ToJson());
    }

    /// <summary>
    /// Expanding the node only gives a copy of the parameters and strategies to the outside world; modifying the copy or the objects passed in during construction will not affect the run tree and persistence content.
    /// </summary>
    [Fact]
    public void PreparedTask_ExposesIndependentCopies()
    {
        var snapshot = PuloniaTaskJson.ReadSnapshot(LegacySnapshotJson);
        var leaf = snapshot.RootTask.Children[0];

        // 1. Modify the read copy
        var parameters = leaf.Parameters;
        parameters["text"] = "被修改";
        ((JObject)parameters["nested"]!)["inner"] = null;
        var policy = leaf.Policy;
        policy.MaxRetries = 99;

        Assert.NotSame(leaf.Parameters, leaf.Parameters);
        Assert.NotSame(leaf.Policy, leaf.Policy);
        Assert.Equal("中文 \"引号\" \\ 斜杠", leaf.Parameters.Value<string>("text"));
        Assert.True(leaf.Parameters["nested"]!["inner"]!.Value<bool>("deep"));
        Assert.Equal(2, leaf.Policy.MaxRetries);
        Assert.Equal(LegacySnapshotJson.ReplaceLineEndings("\n"), snapshot.ToJson().ReplaceLineEndings("\n"));

        // 2. Modify the object passed in during construction
        var inputParameters = new JObject { ["value"] = 1 };
        var inputPolicy = new PuloniaTaskPolicy { MaxRetries = 1 };
        var sources = new Dictionary<string, string> { ["value"] = "node" };
        var prepared = new PuloniaTaskPreparedTask("pln-a", "tsk-a", "tsk-a", "pln-a/tsk-a", "节点", "sample.echo", true,
            null, null, inputParameters, sources, inputPolicy, []);
        inputParameters["value"] = 2;
        inputPolicy.MaxRetries = 5;
        sources["value"] = "changed";

        Assert.Equal(1, prepared.Parameters.Value<int>("value"));
        Assert.Equal(1, prepared.Policy.MaxRetries);
        Assert.Equal("node", prepared.ParameterSources["value"]);
    }
}
