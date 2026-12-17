using System;
using System.Text;

namespace BetterGenshinImpact.GameTask.QuestVoice.Features.Continuous;

/// <summary>Plain text comparison result; to be confirmed not equal to the same sentence, must be determined by new OCR evidence of the current session. </summary>
public enum DialogueTextRelation
{
    /// <summary>The text is the same, or there are only restricted high-confidence formatting differences. </summary>
    Equivalent,
    /// <summary>Suspected word misrecognition or edge noise, keep the accepted text and request confirmation as soon as possible. </summary>
    NeedsConfirmation,
    /// <summary>Clearly differs from or does not meet the conservative fault tolerance rules, and the session accepts new dialogue in a timely manner. </summary>
    Different
}

/// <summary>Stateless comparison of dialogue OCR; comparison keys are independent of the original text and never overwrite the text sent to TTS. </summary>
public static class DialogueTextComparison
{
    /// <summary>Only single-character editing of long Chinese sentences requires confirmation; changes to short sentences should be handed over to the new voice in a timely manner. </summary>
    private const int MinimumConfirmationHanCharacters = 8;
    /// <summary>Minimum length of Chinese text with missing comma and single marginal Latin character. </summary>
    private const int MinimumNoiseHanCharacters = 6;

    /// <summary>Standardize the width, common synonymous punctuation and Chinese typesetting blanks; retain internal punctuation, English word segmentation and all text characters. </summary>
    public static string CreateComparisonKey(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return string.Empty;
        var normalized = rawText.Normalize(NormalizationForm.FormKC);
        var key = new StringBuilder(normalized.Length);
        var pendingSpace = false;
        foreach (var value in normalized)
        {
            if (char.IsWhiteSpace(value)) { pendingSpace = true; continue; }
            var current = value switch
            {
                '。' => '.',
                '“' or '”' => '"',
                '‘' or '’' => '\'',
                _ => value
            };
            // Only keep the separation when both sides are non-Chinese characters to avoid merging Model A/ModelA and 1 2/12.
            if (pendingSpace && key.Length > 0 && IsSeparatedWordCharacter(key[key.Length - 1]) && IsSeparatedWordCharacter(current))
                key.Append(' ');
            key.Append(current);
            pendingSpace = false;
        }
        return key.ToString();
    }

    /// <summary>Compare the original text; Equivalent can reuse existing tasks, NeedsConfirmation cannot submit or delete words directly. </summary>
    public static DialogueTextRelation Compare(string? acceptedRawText, string? incomingRawText)
    {
        var accepted = CreateComparisonKey(acceptedRawText);
        var incoming = CreateComparisonKey(incomingRawText);
        if (accepted == incoming) return DialogueTextRelation.Equivalent;
        if (accepted.Length == 0 || incoming.Length == 0) return DialogueTextRelation.Different;

        var acceptedBody = GetSentenceBody(accepted);
        var incomingBody = GetSentenceBody(incoming);
        // Missing sentence-ending punctuation on one side is allowed, but existing different sentence-ending moods such as ?/! will not be treated synonymously.
        // Ellipses may be recognized by OCR as …/… or a different number of periods, treated as similar terminators.
        var acceptedEnding = accepted.AsSpan(acceptedBody.Length);
        var incomingEnding = incoming.AsSpan(incomingBody.Length);
        if (!acceptedEnding.IsEmpty && !incomingEnding.IsEmpty && !acceptedEnding.SequenceEqual(incomingEnding)
            && !(IsDotRun(acceptedEnding) && IsDotRun(incomingEnding)))
            return DialogueTextRelation.Different;
        if (acceptedBody.Length == 0 || incomingBody.Length == 0) return DialogueTextRelation.Different;
        if (acceptedBody == incomingBody) return DialogueTextRelation.Equivalent;
        if (IsSafeSingleCommaDifference(acceptedBody, incomingBody)) return DialogueTextRelation.Equivalent;
        if (IsSingleEdgeNoiseDifference(acceptedBody, incomingBody) || IsSingleHanEdit(acceptedBody, incomingBody))
            return DialogueTextRelation.NeedsConfirmation;
        return DialogueTextRelation.Different;
    }

    /// <summary>Request independent evidence when there is a single K/M/H at the edge of the Chinese text in the first sentence; it will not be deleted from raw or key. </summary>
    public static bool RequiresInitialConfirmation(string? rawText)
    {
        var body = GetSentenceBody(CreateComparisonKey(rawText));
        return body.Length > 1 &&
            ((IsEdgeNoise(body[0]) && IsChineseNoiseBody(body.AsSpan(1))) ||
             (IsEdgeNoise(body[^1]) && IsChineseNoiseBody(body.AsSpan(0, body.Length - 1))));
    }

    /// <summary>Only the missing periods, question marks, and exclamation marks at the end of sentences are removed; internal punctuation and trailing commas still belong to the main text. </summary>
    private static string GetSentenceBody(string key)
    {
        var length = key.Length;
        while (length > 0 && key[length - 1] is '.' or '?' or '!') length--;
        return length == key.Length ? key : key[..length];
    }

    /// <summary>Only tolerate the addition or deletion of a single comma after the modal particle; at least three Chinese characters on both sides and no negative characters, it is still a conservative heuristic. </summary>
    private static bool IsSafeSingleCommaDifference(string left, string right)
    {
        if (left.Length < right.Length) (left, right) = (right, left);
        if (left.Length != right.Length + 1 || right.Length < MinimumNoiseHanCharacters) return false;
        var comma = left.IndexOf(',');
        if (comma < 3 || comma > left.Length - 4 || left.LastIndexOf(',') != comma) return false;
        // The particle itself retains pause clues and eliminates attributive segmentation of nouns such as "my dad, sister is here".
        if (left[comma - 1] is not ('啊' or '呀' or '啦' or '哦' or '呢' or '吧' or '哟' or '呐')) return false;
        foreach (var value in right)
        {
            // Chinese commas may still affect semantics; negation, English, numbers, and other punctuation do not enter the direct equivalence heuristic.
            if (!IsHan(value) || value is '不' or '没' or '别' or '勿' or '莫' or '无' or '非' or '未') return false;
        }
        return left.AsSpan(0, comma).SequenceEqual(right.AsSpan(0, comma)) &&
               left.AsSpan(comma + 1).SequenceEqual(right.AsSpan(comma));
    }

    /// <summary>Exactly one more KMH on one side is only classified as pending confirmation, and real Latin characters are not considered equivalent text. </summary>
    private static bool IsSingleEdgeNoiseDifference(string left, string right)
    {
        if (left.Length < right.Length) (left, right) = (right, left);
        if (left.Length != right.Length + 1 || !IsChineseNoiseBody(right.AsSpan())) return false;
        return (IsEdgeNoise(left[0]) && left.AsSpan(1).SequenceEqual(right.AsSpan())) ||
               (IsEdgeNoise(left[^1]) && left.AsSpan(0, right.Length).SequenceEqual(right.AsSpan()));
    }

    /// The text after the <summary>margin characters can only contain Chinese characters and punctuation to avoid treating models, numbers, and English names as noise. </summary>
    private static bool IsChineseNoiseBody(ReadOnlySpan<char> body)
    {
        var hanCharacters = 0;
        foreach (var value in body)
        {
            if (IsHan(value)) hanCharacters++;
            else if (!char.IsPunctuation(value)) return false;
        }
        return hanCharacters >= MinimumNoiseHanCharacters;
    }

    /// <summary>Recognize only one Chinese character substitution, insertion or deletion for longer Chinese sentences; merge directly without using any editing distance. </summary>
    private static bool IsSingleHanEdit(string left, string right)
    {
        if (Math.Abs(left.Length - right.Length) > 1 ||
            CountHanCharacters(left) < MinimumConfirmationHanCharacters ||
            CountHanCharacters(right) < MinimumConfirmationHanCharacters) return false;
        var common = 0;
        while (common < left.Length && common < right.Length && left[common] == right[common]) common++;
        if (left.Length == right.Length)
            return common < left.Length && IsHan(left[common]) && IsHan(right[common]) &&
                   left.AsSpan(common + 1).SequenceEqual(right.AsSpan(common + 1));
        if (left.Length < right.Length) (left, right) = (right, left);
        return common < left.Length && IsHan(left[common]) &&
               left.AsSpan(common + 1).SequenceEqual(right.AsSpan(common));
    }

    /// <summary> Count the number of Chinese characters, and do not mistakenly classify long English or numerical strings into missing Chinese characters for confirmation. </summary>
    private static int CountHanCharacters(string text)
    {
        var count = 0;
        foreach (var value in text) if (IsHan(value)) count++;
        return count;
    }

    /// <summary> Covers common and extended A Chinese characters; rarely used proxy pairs do not participate in fuzzy fault tolerance and are treated as clear differences. </summary>
    private static bool IsHan(char value) => value is >= '\u3400' and <= '\u4dbf' or >= '\u4e00' and <= '\u9fff';

    /// <summary>All periods indicate that this is a quantitative difference between ellipses/sentence-end periods and does not constitute a semantic change. </summary>
    private static bool IsDotRun(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty) return false;
        foreach (var item in value) if (item != '.') return false;
        return true;
    }

    /// <summary>Studying only the three uppercase marginal characters appearing in the record requires supplementary evidence. </summary>
    private static bool IsEdgeNoise(char value) => value is 'K' or 'M' or 'H';

    /// <summary> Leave spaces between non-Chinese letters or numbers to retain English word segmentation and number grouping. </summary>
    private static bool IsSeparatedWordCharacter(char value) => char.IsLetterOrDigit(value) && !IsHan(value);
}