using System;
using System.Text.Json;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.ONNX;
using Xunit;

namespace BetterGenshinImpact.UnitTest.CoreTests.RecognitionTests;

/// <summary>
///     Backend plug-in configuration and pure function layer testing:
///     Numeric behavior for JSON round-trip (including legacy format compatibility), YOLO shared decoding for hardware accelerated configurations.
///     All do not rely on native runtime libraries.
/// </summary>
public class InferenceBackendConfigTests
{
    // ---------------- Configuring JSON round trip ----------------

    [Fact]
    public void HardwareAccelerationConfig_JsonRoundTrip_PreservesBackendNodes()
    {
        var config = new HardwareAccelerationConfig
        {
            FormatVersion = 1,
            InferenceDevice = InferenceDeviceType.Cpu,
            PreferredBackend = InferenceBackend.Ncnn,
        };
        config.Ncnn.UseOcr = true;
        config.Ncnn.UseYolo = true;
        config.Ncnn.ComputeMode = NcnnComputeMode.Cpu;
        config.Ncnn.GpuIndex = 2;

        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var json = JsonSerializer.Serialize(config, options);
        var roundTripped = JsonSerializer.Deserialize<HardwareAccelerationConfig>(json, options);

        Assert.NotNull(roundTripped);
        Assert.Equal(InferenceBackend.Ncnn, roundTripped.PreferredBackend);
        Assert.True(roundTripped.Ncnn.UseOcr);
        Assert.True(roundTripped.Ncnn.UseYolo);
        Assert.Equal(NcnnComputeMode.Cpu, roundTripped.Ncnn.ComputeMode);
        Assert.Equal(2, roundTripped.Ncnn.GpuIndex);
        // The old engine setting fields are also retained (round-trip compatible)
        Assert.NotNull(roundTripped.OpenVINO);
    }

    [Fact]
    public void HardwareAccelerationConfig_JsonWithoutBackendNodes_FallsBackToDefaults()
    {
        // Old configuration (without ncnn nested nodes): reads must fall back to the default without throwing an exception
        const string legacyJson = """
            {
              "formatVersion": 1,
              "inferenceDevice": 1,
              "cpuOcr": true,
              "cpu": { "deviceId": "CPU" },
              "directML": { "deviceId": "DXGI:0" }
            }
            """;
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var config = JsonSerializer.Deserialize<HardwareAccelerationConfig>(legacyJson, options);

        Assert.NotNull(config);
        Assert.Equal(InferenceDeviceType.DirectML, config.InferenceDevice);
        Assert.Equal(InferenceBackend.Onnx, config.PreferredBackend);
        Assert.False(config.Ncnn.UseOcr);
        Assert.NotNull(config.Ncnn.DetTuning);
    }

    [Fact]
    public void HardwareAccelerationConfig_JsonWithCorruptedBackendNode_FallsBackToDefaultBackendConfig()
    {
        // The nested node is damaged (ncnn.gpuIndex is a string): only the back-end sub-configuration is rolled back and does not affect the reading of other fields.
        // inferenceDevice / cpuOcr / directML.deviceId all use non-default values. Once the entire configuration is reset, it can be captured here.
        const string json = """
            {
              "formatVersion": 1,
              "inferenceDevice": 1,
              "cpuOcr": false,
              "cpu": { "deviceId": "CPU" },
              "directML": { "deviceId": "DXGI:2" },
              "ncnn": { "useOcr": true, "gpuIndex": "broken" }
            }
            """;
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var config = JsonSerializer.Deserialize<HardwareAccelerationConfig>(json, options);

        Assert.NotNull(config);
        // Corrupted ncnn subtrees must not reset non-ncnn configurations
        Assert.Equal(InferenceDeviceType.DirectML, config.InferenceDevice);
        Assert.False(config.CpuOcr);
        Assert.Equal("DXGI:2", config.DirectML.DeviceId);
        // Node damaged → fall back to default
        Assert.False(config.Ncnn.UseOcr);
        Assert.Equal(0, config.Ncnn.GpuIndex);
    }

    [Fact]
    public void HardwareAccelerationConfig_JsonFromOpenVinoBackendBuild_LoadsWithoutReset()
    {
        // The previous "independent OpenVINO backend" configuration (preferredBackend=2 + openVino node): the node no longer exists,
        // Unknown nodes must be ignored, and out-of-bounds enumeration must be dropped back to Onnx, rather than the entire configuration reset.
        const string json = """
            {
              "formatVersion": 1,
              "inferenceDevice": 1,
              "preferredBackend": 2,
              "cpuOcr": false,
              "openVino": { "useOcr": true, "deviceId": "GPU.0", "npuRecWidth": 640 },
              "ncnn": { "useYolo": true },
              "cpu": { "deviceId": "CPU" },
              "directML": { "deviceId": "DXGI:1" }
            }
            """;
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var config = JsonSerializer.Deserialize<HardwareAccelerationConfig>(json, options);

        Assert.NotNull(config);
        Assert.Equal(InferenceBackend.Onnx, config.PreferredBackend);
        Assert.Equal(InferenceDeviceType.DirectML, config.InferenceDevice);
        Assert.Equal("DXGI:1", config.DirectML.DeviceId);
        Assert.True(config.Ncnn.UseYolo);
    }

    [Fact]
    public void HardwareAccelerationConfig_JsonWithUnknownBackendEnum_FallsBackToOnnx()
    {
        const string json = """
            { "formatVersion": 1, "inferenceDevice": 0, "preferredBackend": 99, "cpuOcr": true }
            """;
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var config = JsonSerializer.Deserialize<HardwareAccelerationConfig>(json, options);

        Assert.NotNull(config);
        // Out-of-bounds enumeration falls back to Onnx (the same applies when callers such as scripts write unknown values)
        Assert.Equal(InferenceBackend.Onnx, config.PreferredBackend);
    }

    // ---------------- YOLO shared decoding (pure function) ----------------

    [Fact]
    public void YoloBackendShared_ResolveOutputLayout_UsesTensorShapeFirst()
    {
        // The output shape of [1, 4+nc, N] is (N, 4+nc): anchor=N, attributes=4+nc
        var (anchors, attributes) = YoloBackendShared.ResolveOutputLayout(infoWidth: 8400, infoHeight: 9, infoChannels: null,
            count: 8400 * 9, classCount: 5);
        Assert.Equal((8400, 9), (anchors, attributes));

        // Divide by the number of elements and fall back when meta-information is missing
        var (anchors2, attributes2) = YoloBackendShared.ResolveOutputLayout(null, null, null, 8400 * 9, 5);
        Assert.Equal((8400, 9), (anchors2, attributes2));

        // not divisible → exception
        Assert.Throws<InvalidOperationException>(() =>
            YoloBackendShared.ResolveOutputLayout(null, null, null, 12345, 5));
    }

    [Fact]
    public void YoloBackendShared_DecodeAndNms_SuppressesSameClassOverlappingBoxes()
    {
        // 3 candidates: 2 homogeneous high overlaps (1 should be suppressed), 1 heterogeneous overlap (retained)
        const int anchors = 3, attributes = 4 + 2, classes = 2;
        var output = new float[anchors * attributes];
        void WriteBox(int anchor, int cls, float conf, float cx, float cy, float w, float h)
        {
            output[anchor] = cx;
            output[anchors + anchor] = cy;
            output[2 * anchors + anchor] = w;
            output[3 * anchors + anchor] = h;
            output[(4 + cls) * anchors + anchor] = conf;
        }

        WriteBox(0, cls: 0, conf: 0.9f, cx: 10, cy: 10, w: 10, h: 10);
        WriteBox(1, cls: 0, conf: 0.8f, cx: 11, cy: 11, w: 10, h: 10);   // Almost coincident with 0 in the same category → IoU≈0.68 > 0.45
        WriteBox(2, cls: 1, conf: 0.7f, cx: 10.5f, cy: 10.5f, w: 10, h: 10); // Heterogeneous overlap → reserved

        var kept = YoloBackendShared.DecodeAndNmsCore(output, anchors, attributes, classes,
            confidenceThreshold: 0.3f, iouThreshold: 0.45f);

        Assert.Equal(2, kept.Count);
        Assert.Contains(kept, b => b.ClassIndex == 0 && b.Confidence > 0.85f);
        Assert.Contains(kept, b => b.ClassIndex == 1);
        // Candidates below the threshold are directly excluded
        Assert.All(kept, b => Assert.True(b.Confidence > 0.3f));
    }

    [Fact]
    public void YoloBackendShared_ComputeAdjustment_MapsModelCoordsBackToImage()
    {
        // 1280x720 original → 640x640 model: inline scaling 0.5, horizontal padding (640-640)/2=0, vertical (640-360)/2=140
        var (padX, padY, ratio) = YoloBackendShared.ComputeAdjustment(new SixLabors.ImageSharp.Size(1280, 720), 640, 640);
        Assert.Equal(0, padX);
        Assert.Equal(140, padY);
        Assert.Equal(2f, ratio, precision: 2);
    }
}
