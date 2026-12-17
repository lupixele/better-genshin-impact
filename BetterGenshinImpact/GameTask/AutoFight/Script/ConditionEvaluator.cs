using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BetterGenshinImpact.GameTask.AutoFight.Model;
using BetterGenshinImpact.GameTask.Common.BgiVision;
using BetterGenshinImpact.GameTask.Model.Area;
using Microsoft.Extensions.Logging;
using static BetterGenshinImpact.GameTask.Common.TaskControl;
using AutoFightSkill = BetterGenshinImpact.GameTask.AutoFight.AutoFightSkill;

namespace BetterGenshinImpact.GameTask.AutoFight.Script;

/// <summary>
/// conditional expression evaluator
/// Supported syntax: ||, &&, !, (), +, -, *, /, >, <, =, function call
/// Supported functions: last-exec, q-ready, e-ready, e-cd, low-hp, battle-time, in-party, onfield, t, since, count, min, max, last-check
/// </summary>
public class ConditionEvaluator
{
    /// <summary>Built-in conditional function name (hyphens are first combined according to the function name during lexical analysis) </summary>
    public static readonly HashSet<string> FunctionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "last-exec", "q-ready", "e-ready", "e-cd", "low-hp", "battle-time", "in-party", "onfield", "t", "since", "count", "min", "max", "last-check"
    };

    /// <summary>
    /// Verify that the action name resolves as a single identifier in a conditional expression:
    /// Put the action name in the known table of "all action names + built-in function names" for lexical analysis, and it is required to be exactly resolved into an identifier.
    /// Reject Boolean literals (true/false, case-insensitive), pure numbers, names containing spaces/commas/operators that cannot be used as action identifiers, and built-in function names.
    /// </summary>
    public static bool IsValidActionName(string name, IEnumerable<string> allActionNames)
    {
        if (string.IsNullOrEmpty(name) || bool.TryParse(name, out _)) return false;
        if (FunctionNames.Contains(name)) return false;

        var known = new HashSet<string>(FunctionNames, StringComparer.OrdinalIgnoreCase);
        foreach (var n in allActionNames) known.Add(n);

        List<Token> tokens;
        try
        {
            tokens = Tokenize(name, known);
        }
        catch (InvalidOperationException)
        {
            return false; // Contains unrecognized characters
        }

        // Expects exactly one Identifier token, consistent with the action name, and the rest is End
        return tokens.Count == 2
               && tokens[0].Type == TokenType.Identifier
               && string.Equals(tokens[0].Value, name, StringComparison.OrdinalIgnoreCase);
    }

    // Action execution event record: serial number, name, relative time (seconds) from the start of the war, for since/count, etc. to query by serial number or name
    private readonly List<(int Index, string Name, double Time)> _execHistory = new();
    private readonly DateTime _battleStartTime;
    private readonly CombatScenes _combatScenes;
    private readonly Func<ImageRegion> _captureFunc;
    // The action name declared in the policy (used for hyphen merging judgment during lexical parsing)
    private readonly HashSet<string> _actionNames;
    private HashSet<string>? _knownIdentifiers;
    private ImageRegion? _cachedCapture;
    private string? _currentCharacterName;
    private string? _currentActionName;
    private HashSet<int>? _qReadyCache;
    private bool? _lowHpCache;
    // Battle character recognition context: Arrow recognition must accumulate the same result twice in the same context before returning a valid number.
    // Cross-round reuse avoids counting from zero every time onfield() is evaluated, resulting in permanent recognition failure.
    private readonly AvatarActiveCheckContext _avatarActiveCheckContext = new();

    public ConditionEvaluator(CombatScenes combatScenes, Func<ImageRegion> captureFunc, IEnumerable<string>? actionNames = null)
    {
        _battleStartTime = DateTime.Now;
        _combatScenes = combatScenes;
        _captureFunc = captureFunc;
        _actionNames = actionNames != null
            ? new HashSet<string>(actionNames, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The set of known identifiers during lexical parsing: built-in function name + policy action name (built when first used) </summary>
    private HashSet<string> GetKnownIdentifiers()
    {
        if (_knownIdentifiers == null)
        {
            _knownIdentifiers = new HashSet<string>(FunctionNames, StringComparer.OrdinalIgnoreCase);
            foreach (var name in _actionNames) _knownIdentifiers.Add(name);
        }
        return _knownIdentifiers;
    }

    /// <summary>
    /// Set cache screenshots for reuse in condition evaluation in this loop (q-ready, low-hp, etc.).
    /// Intercept once and pass it in at the beginning of each loop to avoid the performance overhead caused by multiple screenshots.
    /// </summary>
    public void SetCachedCapture(ImageRegion? capture)
    {
        _cachedCapture = capture;
        _qReadyCache = null;
        _lowHpCache = null;
    }

    /// <summary>
    /// Get screenshots: Prioritize using cached screenshots, otherwise create new screenshots
    /// </summary>
    private ImageRegion GetCapture()
    {
        return _cachedCapture ?? _captureFunc();
    }

    /// <summary>
    /// Update the last execution time of the action and record an execution event (serial number + name + relative time from the start of the war).
    /// Queries such as since/count are based on this event record.
    /// </summary>
    /// <param name="index">Action number</param>
    /// <param name="name">Action name</param>
    public void UpdateLastExecTime(int index, string name)
    {
        var now = DateTime.Now;
        _execHistory.Add((index, name, (now - _battleStartTime).TotalSeconds));
    }

    /// <summary>
    /// Evaluate conditional expression
    /// </summary>
    /// <param name="expression">Expression string</param>
    /// <param name="currentIndex">Current action index</param>
    /// <param name="characterName">Current character name</param>
    /// <param name="actionName">Current action name (used since/count/last-exec by default strictly refers to the current action) </param>
    /// <returns>expression result</returns>
    public bool Evaluate(string expression, int currentIndex, string? characterName = null, string? actionName = null)
    {
        _currentCharacterName = characterName;
        _currentActionName = actionName;
        if (string.IsNullOrWhiteSpace(expression))
            return true;

        try
        {
            var tokens = Tokenize(expression, GetKnownIdentifiers());
            var pos = 0;
            var ast = ParseOrExpr(tokens, ref pos);
            return ToBool(Eval(ast, currentIndex));
        }
        catch (Exception e)
        {
            Logger.LogWarning("Conditional expression evaluation failed: {Expr}, {Msg}", expression, e.Message);
            return false;
        }
    }

    // ========== Lexical Analysis ==========

    private enum TokenType { Identifier, Number, Bool, And, Or, Not, Plus, Minus, Mul, Div, Greater, Less, Equal, LParen, RParen, Comma, End }

    private readonly struct Token(TokenType type, string value)
    {
        public TokenType Type { get; } = type;
        public string Value { get; } = value;
    }

    private static List<Token> Tokenize(string expr, HashSet<string> knownIdentifiers)
    {
        var tokens = new List<Token>();
        var i = 0;

        while (i < expr.Length)
        {
            if (char.IsWhiteSpace(expr[i])) { i++; continue; }

            if (i + 1 < expr.Length)
            {
                if (expr[i] == '&' && expr[i + 1] == '&') { tokens.Add(new Token(TokenType.And, "&&")); i += 2; continue; }
                if (expr[i] == '|' && expr[i + 1] == '|') { tokens.Add(new Token(TokenType.Or, "||")); i += 2; continue; }
            }

            var c = expr[i];
            if (c == '(') { tokens.Add(new Token(TokenType.LParen, "(")); i++; continue; }
            if (c == ')') { tokens.Add(new Token(TokenType.RParen, ")")); i++; continue; }
            if (c == ',') { tokens.Add(new Token(TokenType.Comma, ",")); i++; continue; }
            if (c == '!') { tokens.Add(new Token(TokenType.Not, "!")); i++; continue; }
            if (c == '+') { tokens.Add(new Token(TokenType.Plus, "+")); i++; continue; }
            if (c == '-') { tokens.Add(new Token(TokenType.Minus, "-")); i++; continue; }
            if (c == '*') { tokens.Add(new Token(TokenType.Mul, "*")); i++; continue; }
            if (c == '/') { tokens.Add(new Token(TokenType.Div, "/")); i++; continue; }
            if (c == '>') { tokens.Add(new Token(TokenType.Greater, ">")); i++; continue; }
            if (c == '<') { tokens.Add(new Token(TokenType.Less, "<")); i++; continue; }
            if (c == '=') { tokens.Add(new Token(TokenType.Equal, "=")); i++; continue; }

            if (char.IsDigit(c) || (c == '.' && i + 1 < expr.Length && char.IsDigit(expr[i + 1])))
            {
                var start = i;
                while (i < expr.Length && (char.IsDigit(expr[i]) || expr[i] == '.')) i++;
                tokens.Add(new Token(TokenType.Number, expr[start..i]));
                continue;
            }

            if (char.IsLetter(c))
            {
                var start = i;
                // First read the basic letter/number fields (Chinese name, character name, first paragraph of function name)
                while (i < expr.Length && char.IsLetterOrDigit(expr[i])) i++;
                // Hyphen merging: Scan out the longest "alphanumeric + hyphen" candidate after the base segment first, and then fall back to the longest known identifier.
                // Multiple action names (such as Fufu-e-opening) can be integrated as a whole as long as their complete names have been declared, and the middle paragraphs do not need to be declared separately;
                // `-` remains a stand-alone minus operator without any known prefix (e.g. t-5, since(1)-3)
                if (i < expr.Length && expr[i] == '-')
                {
                    var candidateEnd = i + 1;
                    while (candidateEnd < expr.Length && (char.IsLetterOrDigit(expr[candidateEnd]) || expr[candidateEnd] == '-'))
                        candidateEnd++;
                    while (candidateEnd > i && !knownIdentifiers.Contains(expr[start..candidateEnd]))
                        candidateEnd--;
                    if (candidateEnd > i) i = candidateEnd;
                }
                var word = expr[start..i];
                tokens.Add(word is "true" or "false"
                    ? new Token(TokenType.Bool, word)
                    : new Token(TokenType.Identifier, word));
                continue;
            }

            throw new InvalidOperationException($"Unrecognized character: '{c}'");
        }

        tokens.Add(new Token(TokenType.End, ""));
        return tokens;
    }

    // ========== Syntax Analysis (Recursive Descent) ==========

    private abstract class AstNode { }

    private class BoolNode(bool value) : AstNode { public bool Value { get; } = value; }

    private class NumberNode(double value) : AstNode { public double Value { get; } = value; }

    private class FuncCallNode(string name, List<AstNode> args) : AstNode
    {
        public string Name { get; } = name;
        public List<AstNode> Args { get; } = args;
    }

    private class UnaryOpNode(string op, AstNode operand) : AstNode
    {
        public string Op { get; } = op;
        public AstNode Operand { get; } = operand;
    }

    private class BinaryOpNode(string op, AstNode left, AstNode right) : AstNode
    {
        public string Op { get; } = op;
        public AstNode Left { get; } = left;
        public AstNode Right { get; } = right;
    }

    // Priority: || < && < comparison < +- < */ < unary < basic

    private static AstNode ParseOrExpr(List<Token> tokens, ref int pos)
    {
        var left = ParseAndExpr(tokens, ref pos);
        while (tokens[pos].Type == TokenType.Or)
        {
            var op = tokens[pos].Value; pos++;
            var right = ParseAndExpr(tokens, ref pos);
            left = new BinaryOpNode(op, left, right);
        }
        return left;
    }

    private static AstNode ParseAndExpr(List<Token> tokens, ref int pos)
    {
        var left = ParseCompareExpr(tokens, ref pos);
        while (tokens[pos].Type == TokenType.And)
        {
            var op = tokens[pos].Value; pos++;
            var right = ParseCompareExpr(tokens, ref pos);
            left = new BinaryOpNode(op, left, right);
        }
        return left;
    }

    private static AstNode ParseCompareExpr(List<Token> tokens, ref int pos)
    {
        var left = ParseAddExpr(tokens, ref pos);
        while (tokens[pos].Type is TokenType.Greater or TokenType.Less or TokenType.Equal)
        {
            var op = tokens[pos].Value; pos++;
            var right = ParseAddExpr(tokens, ref pos);
            left = new BinaryOpNode(op, left, right);
        }
        return left;
    }

    private static AstNode ParseAddExpr(List<Token> tokens, ref int pos)
    {
        var left = ParseMulExpr(tokens, ref pos);
        while (tokens[pos].Type is TokenType.Plus or TokenType.Minus)
        {
            var op = tokens[pos].Value; pos++;
            var right = ParseMulExpr(tokens, ref pos);
            left = new BinaryOpNode(op, left, right);
        }
        return left;
    }

    private static AstNode ParseMulExpr(List<Token> tokens, ref int pos)
    {
        var left = ParseUnaryExpr(tokens, ref pos);
        while (tokens[pos].Type is TokenType.Mul or TokenType.Div)
        {
            var op = tokens[pos].Value; pos++;
            var right = ParseUnaryExpr(tokens, ref pos);
            left = new BinaryOpNode(op, left, right);
        }
        return left;
    }

    private static AstNode ParseUnaryExpr(List<Token> tokens, ref int pos)
    {
        if (tokens[pos].Type == TokenType.Not)
        {
            var op = tokens[pos].Value; pos++;
            return new UnaryOpNode(op, ParseUnaryExpr(tokens, ref pos));
        }
        if (tokens[pos].Type == TokenType.Minus)
        {
            pos++;
            return new UnaryOpNode("-u", ParseUnaryExpr(tokens, ref pos));
        }
        return ParsePrimary(tokens, ref pos);
    }

    private static AstNode ParsePrimary(List<Token> tokens, ref int pos)
    {
        if (tokens[pos].Type == TokenType.LParen)
        {
            pos++;
            var node = ParseOrExpr(tokens, ref pos);
            if (tokens[pos].Type != TokenType.RParen) throw new InvalidOperationException("missing closing bracket");
            pos++;
            return node;
        }

        if (tokens[pos].Type == TokenType.Identifier)
        {
            var name = tokens[pos].Value; pos++;
            if (tokens[pos].Type == TokenType.LParen)
            {
                pos++;
                var args = new List<AstNode>();
                if (tokens[pos].Type != TokenType.RParen)
                {
                    args.Add(ParseOrExpr(tokens, ref pos));
                    while (tokens[pos].Type == TokenType.Comma)
                    {
                        pos++;
                        args.Add(ParseOrExpr(tokens, ref pos));
                    }
                }
                if (tokens[pos].Type != TokenType.RParen) throw new InvalidOperationException($"Function {name} missing closing bracket");
                pos++;
                return new FuncCallNode(name, args);
            }
            return new FuncCallNode(name, []);
        }

        if (tokens[pos].Type == TokenType.Number)
        {
            var val = double.Parse(tokens[pos].Value, CultureInfo.InvariantCulture); pos++;
            return new NumberNode(val);
        }

        if (tokens[pos].Type == TokenType.Bool)
        {
            var val = tokens[pos].Value == "true"; pos++;
            return new BoolNode(val);
        }

        throw new InvalidOperationException($"Unexpected token:{tokens[pos].Value}");
    }

    // ========== AST evaluation (uniformly returns object: double or bool) ==========

    /// <summary>Evaluates AST node </summary>
    private object Eval(AstNode node, int currentIndex)
    {
        return node switch
        {
            BoolNode b => b.Value,
            NumberNode n => n.Value,
            UnaryOpNode u => EvalUnary(u, currentIndex),
            BinaryOpNode b => EvalBinary(b, currentIndex),
            FuncCallNode f => EvalFunc(f.Name, f.Args, currentIndex),
            _ => false
        };
    }

    /// <summary>Evaluates the binary operation node </summary>
    private object EvalBinary(BinaryOpNode node, int currentIndex)
    {
        var left = Eval(node.Left, currentIndex);

        // short circuit evaluation
        if (node.Op == "&&") return ToBool(left) && ToBool(Eval(node.Right, currentIndex));
        if (node.Op == "||") return ToBool(left) || ToBool(Eval(node.Right, currentIndex));

        var right = Eval(node.Right, currentIndex);
        return node.Op switch
        {
            ">" => ToNumber(left) > ToNumber(right),
            "<" => ToNumber(left) < ToNumber(right),
            "=" => Math.Abs(ToNumber(left) - ToNumber(right)) < 0.0001, // Floating point equality comparison
            "+" => ToNumber(left) + ToNumber(right),
            "-" => ToNumber(left) - ToNumber(right),
            "*" => ToNumber(left) * ToNumber(right),
            "/" => ToNumber(right) != 0 ? ToNumber(left) / ToNumber(right) : 0,
            _ => false
        };
    }

    /// <summary>Evaluate unary operation node </summary>
    private object EvalUnary(UnaryOpNode node, int currentIndex)
    {
        var operand = Eval(node.Operand, currentIndex);
        return node.Op switch
        {
            "!" => !ToBool(operand),
            "-u" => -ToNumber(operand),
            _ => false
        };
    }

    /// <summary>Evaluation function call node </summary>
    private object EvalFunc(string name, List<AstNode> args, int currentIndex)
    {
        // Function names are not case-sensitive (min/MIN, MAX/max are acceptable)
        name = name.ToLowerInvariant();
        return name switch
        {
            "last-exec" => EvalLastExec(args, currentIndex),
            "q-ready" => EvalQReady(args),
            "e-ready" => EvalEReady(args),
            "e-cd" => EvalECd(args),
            "low-hp" => EvalLowHp(),
            "battle-time" => EvalBattleTime(args),
            "in-party" => EvalInParty(args),
            "onfield" => EvalOnField(),
            "t" => EvalT(),
            "since" => EvalSince(args, currentIndex),
            "count" => EvalCount(args, currentIndex),
            "min" => EvalMinMax(args, currentIndex, isMax: false),
            "max" => EvalMinMax(args, currentIndex, isMax: true),
            "last-check" => EvalLastCheck(),
            _ => throw new InvalidOperationException($"Unknown condition function: {name}")
        };
    }

    // ========== Type conversion ==========

    /// <summary>Convert object to bool</summary>
    private static bool ToBool(object val)
    {
        return val switch
        {
            bool b => b,
            double d => d > 0,
            _ => false
        };
    }

    /// <summary>Convert object to double</summary>
    private static double ToNumber(object val)
    {
        return val switch
        {
            double d => d,
            bool b => b ? 1 : 0,
            _ => 0
        };
    }

    /// <summary>Evaluated and converted to double</summary>
    private double EvalNumber(AstNode node, int currentIndex)
    {
        return ToNumber(Eval(node, currentIndex));
    }

    /// <summary>
    /// Target action identifier: parsed by serial number (Index) and/or action name (Name).
    /// The default is strict reference when referring to the current action (Index and Name are given at the same time, and both must match).
    /// </summary>
    private readonly record struct TargetRef(int? Index, string? Name);

    /// <summary>
    /// Parse the target action identifier: pure numeric parameters are parsed by serial number; naked names (such as since (action name)) are parsed by action names;
    /// Other expressions (such as since(1+1)) are evaluated and parsed sequentially.
    /// </summary>
    private TargetRef ResolveTarget(AstNode node, int currentIndex)
    {
        if (node is NumberNode n)
            return new TargetRef((int)n.Value, null);

        if (node is FuncCallNode f && f.Args.Count == 0)
        {
            // The naked name must have been declared as a policy action name: a misspelled/unknown name will directly report an error (Evaluate returns false after capture),
            // Otherwise, it will be treated as "never executed". since(misspelled name)>N and last-exec(N,true,misspelled name) will be true at the beginning of the battle.
            if (!_actionNames.Contains(f.Name))
                throw new InvalidOperationException($"Unknown action name: {f.Name}, query by name must use the action name declared in the policy");
            return new TargetRef(null, f.Name);
        }

        return new TargetRef((int)ToNumber(Eval(node, currentIndex)), null);
    }

    /// <summary>
    /// Whether the event matches the target ID: by sequence number only, by name only, or by both sequence number and name (strictly speaking, both must match).
    /// </summary>
    private static bool MatchesTarget((int Index, string Name, double Time) e, TargetRef target)
    {
        if (target.Name is not null && target.Index.HasValue)
            return e.Index == target.Index.Value && string.Equals(e.Name, target.Name, StringComparison.OrdinalIgnoreCase);
        if (target.Name is not null)
            return string.Equals(e.Name, target.Name, StringComparison.OrdinalIgnoreCase);
        return target.Index == e.Index;
    }

    /// <summary>
    /// Get the time since the last execution of the target action (seconds):
    /// Reversely search for the latest event in the event history that matches the target identifier. Returns null if never executed.
    /// </summary>
    private double? GetLastExecElapsed(TargetRef target)
    {
        var currentT = (DateTime.Now - _battleStartTime).TotalSeconds;
        for (var i = _execHistory.Count - 1; i >= 0; i--)
        {
            if (MatchesTarget(_execHistory[i], target))
                return currentT - _execHistory[i].Time;
        }
        return null;
    }

    // ========== Boolean function (return bool) ==========

    /// <summary>
    /// Determine whether the time since the last execution of the action is more than/less than the specified time.
    /// The target action supports sequence number or action name (such as last-exec(2,true,3), last-exec(2,true,xiangling)), which defaults to the current action.
    /// </summary>
    private bool EvalLastExec(List<AstNode> args, int currentIndex)
    {
        if (args.Count < 1) return false;

        var timeSec = EvalNumber(args[0], currentIndex);
        var greater = args.Count >= 2 && args[1] is BoolNode b ? b.Value : true;
        var target = args.Count >= 3 ? ResolveTarget(args[2], currentIndex) : new TargetRef(currentIndex, _currentActionName);

        var elapsed = GetLastExecElapsed(target);
        if (elapsed is null) return greater;

        return greater ? elapsed > timeSec : elapsed < timeSec;
    }

    /// <summary>
    /// Determine whether character Q is ready.
    /// Each main loop only detects once, and the results are cached for reuse by all q-ready in this loop.
    /// Use cached screenshots to detect the Q status of all 4 characters in the team to avoid repeated screenshots.
    /// q-ready() checks the role to which this action belongs; q-ready(role name) checks the specified role.
    /// The detection adopts two independent detection methods and then merges them: sidebar detection background role + central detection field role, OR merge.
    /// </summary>
    private bool EvalQReady(List<AstNode> args)
    {
        string? targetName;
        if (args.Count >= 1 && args[0] is FuncCallNode f && f.Args.Count == 0)
            targetName = f.Name;
        else
            targetName = _currentCharacterName;

        try
        {
            if (_qReadyCache == null)
            {
                var capture = GetCapture();
                var ownCapture = _cachedCapture == null;
                try
                {
                    using var clonedMat = capture.SrcMat.Clone();
                    using var clone = new ImageRegion(clonedMat, 0, 0);

                    // ① Sidebar detection: Detect all 4 character sidebar Q icons (mainly capture background characters)
                    var sidePanelReady = AutoFightSkill.AvatarQSkillAsync(_combatScenes.Runtime, clone).Result;

                    // ② Center detection of characters on the field: Only detect the center Q icon of the character currently on the field
                    var centerReady = new List<int>();
                    var currentOnFieldIndex = _combatScenes.LastActiveAvatarIndex;
                    if (currentOnFieldIndex > 0)
                    {
                        // Only detect the central Q area individually for characters on the field
                        centerReady = AutoFightSkill.AvatarQSkillAsync(_combatScenes.Runtime, clone,
                            new List<int> { currentOnFieldIndex }, currentOnFieldIndex).Result;
                    }

                    // ③ Merge: OR logic, as long as one path is detected, it is considered ready.
                    _qReadyCache = new HashSet<int>(sidePanelReady.Union(centerReady));
                }
                finally
                {
                    if (ownCapture) capture.Dispose();
                }
            }

            foreach (var avatar in _combatScenes.GetAvatars())
            {
                if (targetName != null && !avatar.Name.Equals(targetName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (_qReadyCache.Contains(avatar.Index))
                {
                    return true;
                }
            }
        }
        catch (Exception e)
        {
            Logger.LogWarning("[Q检测] 异常：{Msg}", e.Message);
        }

        return false;
    }

    /// <summary>
    /// Determine whether the specified character's E skill is ready.
    /// e-ready() checks the role to which this action belongs; e-ready(role name) checks the specified role.
    /// Data source is <see cref="ESkillCdTracker"/> (OCR cooldown records persisted across combat).
    /// </summary>
    private bool EvalEReady(List<AstNode> args)
    {
        string? targetName;
        if (args.Count >= 1 && args[0] is FuncCallNode f && f.Args.Count == 0)
            targetName = f.Name;
        else
            targetName = _currentCharacterName;

        if (targetName == null) return false;
        return ESkillCdTracker.IsReady(targetName);
    }

    /// <summary>
    /// Get the remaining cooldown seconds of the specified character's E skill.
    /// e-cd() returns the remaining CD of the character to which this action belongs; e-cd(character name) returns the remaining CD of the specified character.
    /// Data source is <see cref="ESkillCdTracker"/> (OCR cooldown records persisted across combat).
    /// Returns 0 to indicate ready or no cooling required.
    /// </summary>
    private double EvalECd(List<AstNode> args)
    {
        string? targetName;
        if (args.Count >= 1 && args[0] is FuncCallNode f && f.Args.Count == 0)
            targetName = f.Name;
        else
            targetName = _currentCharacterName;

        if (targetName == null) return 0;
        return ESkillCdTracker.GetRemainingCd(targetName);
    }

    /// <summary>
    /// Determine whether the current character has low health (use cached screenshots, only detect once per cycle)
    /// </summary>
    private bool EvalLowHp()
    {
        if (_lowHpCache.HasValue)
            return _lowHpCache.Value;

        try
        {
            var ra = GetCapture();
            var ownRa = _cachedCapture == null;
            try
            {
                _lowHpCache = Bv.CurrentAvatarIsLowHp(ra);
                return _lowHpCache.Value;
            }
            finally
            {
                if (ownRa) ra.Dispose();
            }
        }
        catch (Exception e)
        {
            Logger.LogWarning("[低血检测] 异常：{Msg}", e.Message);
            _lowHpCache = false;
            return false;
        }
    }

    /// <summary>
    /// Determine the duration of the battle (retain the old function, unit is milliseconds)
    /// </summary>
    private bool EvalBattleTime(List<AstNode> args)
    {
        // Use currentIndex=0 to evaluate because the battle-time parameter does not involve the action index
        if (args.Count < 1) return false;

        var timeSec = EvalNumber(args[0], 0);
        var greater = args.Count >= 2 && args[1] is BoolNode b ? b.Value : true;
        var elapsed = (DateTime.Now - _battleStartTime).TotalSeconds;
        return greater ? elapsed > timeSec : elapsed < timeSec;
    }

    /// <summary>
    /// Determine whether the specified character is in the current team
    /// </summary>
    private bool EvalInParty(List<AstNode> args)
    {
        if (args.Count < 1 || !(args[0] is FuncCallNode f) || f.Args.Count != 0)
            return false;

        var targetName = f.Name;
        return _combatScenes.SelectAvatar(targetName) != null;
    }

    /// <summary>
    /// Determine whether the character to whom the action belongs is on the field.
    /// Returns false when the action has no assigned character (Character is empty), or the assigned character is not in the team or not on the field.
    /// </summary>
    private bool EvalOnField()
    {
        if (string.IsNullOrEmpty(_currentCharacterName)) return false;

        // When evaluated for the first time, LastActiveAvatarIndex has not yet been initialized (InitializeTeam only identifies the team, not the combat character),
        // Directly use the cached screenshot to refresh the current battle number; return false only if the recognition fails to avoid onfield() misjudgment in the first round of the battle.
        if (_combatScenes.LastActiveAvatarIndex <= 0)
        {
            var capture = GetCapture();
            try
            {
                // Reuse cross-wheel recognition context: arrow recognition requires the same context to accumulate the same result twice before returning a valid number.
                // Creating a new context will cause statistics to start from zero in each round, arrow recognition will always return -2 (retry), and the LastActiveAvatarIndex cannot be refreshed.
                if (_combatScenes.GetActiveAvatarIndex(capture, _avatarActiveCheckContext) <= 0) return false;
            }
            finally
            {
                // Only the newly created screenshots are released; cached screenshots are managed by the caller and are not released here.
                if (_cachedCapture == null) capture.Dispose();
            }
        }

        var avatar = _combatScenes.SelectAvatar(_currentCharacterName);
        return avatar != null && avatar.Index == _combatScenes.LastActiveAvatarIndex;
    }

    // ========== Numeric functions (return double) ==========

    /// <summary>
    /// The time since the war started, in seconds
    /// </summary>
    private double EvalT()
    {
        return (DateTime.Now - _battleStartTime).TotalSeconds;
    }

    /// <summary>
    /// The time since the last combat end check, in seconds (such as last-check() > 3)
    /// The data source is AutoFightTask.LastFightFinishCheckTime: updated by the check command in the battle end check and strategy,
    /// Reset in AutoFightJsonTask when the fight starts, for JSON strategy to orchestrate actions at check intervals.
    /// </summary>
    private double EvalLastCheck()
    {
        return (DateTime.Now - AutoFightTask.LastFightFinishCheckTime).TotalSeconds;
    }

    /// <summary>
    /// The time since the last execution of the action, in seconds
    /// When no parameters are passed, it strictly refers to the current action (only if the serial number and name are the same); the target action supports serial numbers or action names (such as since(3), since(xiangling)); it returns positive infinity if it is never executed.
    /// </summary>
    private double EvalSince(List<AstNode> args, int currentIndex)
    {
        var target = args.Count >= 1 ? ResolveTarget(args[0], currentIndex) : new TargetRef(currentIndex, _currentActionName);

        var elapsed = GetLastExecElapsed(target);
        return elapsed ?? double.PositiveInfinity;
    }

    /// <summary>
    /// The number of times an action is executed within a specified time range
    /// When the target action is not passed, it strictly refers to itself (only if the serial number and name are the same), and supports serial numbers or action names (such as count(3), count(xiangling)); start defaults to 0 (the battle starts); end defaults to the current time t
    /// </summary>
    private double EvalCount(List<AstNode> args, int currentIndex)
    {
        var currentT = (DateTime.Now - _battleStartTime).TotalSeconds;
        var target = args.Count >= 1 ? ResolveTarget(args[0], currentIndex) : new TargetRef(currentIndex, _currentActionName);
        var start = args.Count >= 2 ? ToNumber(Eval(args[1], currentIndex)) : 0;
        var end = args.Count >= 3 ? ToNumber(Eval(args[2], currentIndex)) : currentT;

        return _execHistory.Count(e => MatchesTarget(e, target) && e.Time >= start && e.Time <= end);
    }

    /// <summary>
    /// Returns the minimum or maximum value of a comma-separated list of expressions (such as min(since(), 5), max(since(1), since(2))).
    /// The value is obtained after each item is evaluated; 0 is returned when there are no parameters.
    /// </summary>
    private double EvalMinMax(List<AstNode> args, int currentIndex, bool isMax)
    {
        if (args.Count == 0) return 0;

        var result = isMax ? double.NegativeInfinity : double.PositiveInfinity;
        foreach (var arg in args)
        {
            var value = ToNumber(Eval(arg, currentIndex));
            result = isMax ? Math.Max(result, value) : Math.Min(result, value);
        }
        return result;
    }
}
