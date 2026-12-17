// Ported from QuestVoice 1fc59d9c; retains Genshin Impact business algorithm, see QuestVoiceSessionFactory for host adaptation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.GameTask.QuestVoice.Core.Configuration;

namespace BetterGenshinImpact.GameTask.QuestVoice.Core.Ocr;

/// <summary>SceneDecisionKind: Genshin Impact’s automatic dubbing business type. </summary>
public enum SceneDecisionKind { Selected, Rejected, Unknown }
/// <summary>SceneDecision: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record SceneDecision(SceneDecisionKind Kind, string? LayoutId, string Reason,
    string AlgorithmVersion, string? CatalogSha256, IReadOnlyDictionary<string, double> Evidence);
/// <summary>Selected catalog foreground thresholds; absent for arbitrary explicit templates.</summary>
public sealed record SpeakerInkPolicy(string Version, int MinRed, int MinGreen, int MinBlue, int MaxBlue,
    int MinRedGreen, int MinGreenBlue, int MinRedBlue, int MaxSpread);
/// <summary>SceneSelection: Genshin Impact’s automatic dubbing business type. </summary>
public sealed record SceneSelection(SceneDecision Decision, SceneProfile? Profile, SpeakerInkPolicy? SpeakerInk = null);

