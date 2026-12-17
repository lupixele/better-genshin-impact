using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Recognition.OpenCv;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Assets;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.GameTask.SoloTask;
using BetterGenshinImpact.Service.Notification;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Service.Notification.Model.Enum;

namespace BetterGenshinImpact.GameTask.AutoGeniusInvokation.Model;

/// <summary>
/// game
/// </summary>
public class Duel
{
    private readonly ILogger<Duel> _logger = App.GetLogger<Duel>();

    /// <summary>
    /// The running environment used in this game: only use it for resolution check, screen information and mask cleaning.
    /// </summary>
    private readonly GameRuntime _runtime;

    /// <summary>
    /// Configuration root, passed in by the creator
    /// </summary>
    private readonly AllConfig _config;

    /// <summary>
    /// The game control object of this game is created by <see cref="AutoGeniusInvokationTask"/> each time it is run.
    /// </summary>
    private readonly GeniusInvokationControl _control;

    /// <summary>
    /// Create a match
    /// </summary>
    /// <param name="runtime">The operating environment used in this game</param>
    /// <param name="config">Configure root </param>
    /// <param name="control">The game controlled object in this game</param>
    public Duel(GameRuntime runtime, AllConfig config, GeniusInvokationControl control)
    {
        _runtime = runtime;
        _config = config;
        _control = control;
    }

    public Character CurrentCharacter { get; set; } = default!;
    public Character[] Characters { get; set; } = new Character[4];

    /// <summary>
    /// action order queue
    /// </summary>
    public List<ActionCommand> ActionCommandQueue { get; set; } = [];

    /// <summary>
    /// Current round number
    /// </summary>
    public int RoundNum { get; set; } = 1;

    /// <summary>
    /// Character card position
    /// </summary>
    public List<Rect> CharacterCardRects { get; set; } = default!;

    /// <summary>
    /// Number of cards in hand
    /// </summary>
    public int CurrentCardCount { get; set; } = 0;

    /// <summary>
    /// Number of dice
    /// </summary>
    public int CurrentDiceCount { get; set; } = 0;

    private int _keqingECount = 0;

    /// <summary>
    /// The result when the game ends early due to business reasons (the game ends, the instructions are executed, and there are no switchable characters); if not recorded, it is null
    /// </summary>
    public SoloTaskResult? EndResult { get; private set; }

    public async Task RunAsync(CancellationToken ct)
    {
        await Task.Run(() => { Run(ct); }, ct);
    }

    public void Run(CancellationToken ct)
    {
        LogScreenResolution();
        try
        {
            Notify.Event(NotificationEvent.TcgStart).Success("Automatic call of Seven Saints activated");
            
            
            _control.Init(ct);

            // Preparing for the game: Choose your initial hand
            _control.CommonDuelPrepare();

            // Get character area
            try
            {
                CharacterCardRects = NewRetry.Do(() => _control.GetCharacterRects(), TimeSpan.FromSeconds(1.5), 3);
            }
            catch
            {
                // ignored
            }

            if (CharacterCardRects is not { Count: 3 })
            {
                CharacterCardRects = [];
                var defaultCharacterCardRects = _config.AutoGeniusInvokationConfig.DefaultCharacterCardRects;
                var assetScale = _runtime.SystemInfo.AssetScale;
                for (var i = 0; i < defaultCharacterCardRects.Count; i++)
                {
                    CharacterCardRects.Add(defaultCharacterCardRects[i].Multiply(assetScale));
                }

                _logger.LogInformation("Failed to obtain role area, use default area");
            }

            for (var i = 1; i < 4; i++)
            {
                Characters[i].Area = CharacterCardRects[i - 1];
            }

            // Playing role
            CurrentCharacter = ActionCommandQueue[0].Character;
            CurrentCharacter.ChooseFirst(_control);

            // Start execution round
            while (true)
            {
                _logger.LogInformation("---------------Round {RoundNum}-------------", RoundNum);
                ClearCharacterStatus(); // Clear the abnormal status of a single round
                if (RoundNum == 1)
                {
                    CurrentCardCount = 5;
                }
                else
                {
                    CurrentCardCount += 2;
                }

                CurrentDiceCount = 8;

                // Precompute all possible elements in this round // and adjust the order of identifying dice materials
                var elementSet = PredictionDiceType();

                // 0 roll the dice
                _control.ReRollDice([.. elementSet]);

                // Wait until my turn // The dice rolling animation time is uncertain // The opponent may take the lead
                _control.WaitForMyTurn(this, 1000);

                // Start taking action
                while (true)
                {
                    // The action ends when there are no more dice.
                    _logger.LogInformation("行动开始,当前骰子数[{CurrentDiceCount}],当前手牌数[{CurrentCardCount}]", CurrentDiceCount, CurrentCardCount);
                    if (CurrentDiceCount <= 0)
                    {
                        _logger.LogInformation("The dice have been used up");
                        _control.Sleep(2000);
                        break;
                    }

                    // Check the current character before each action
                    CurrentCharacter = _control.WhichCharacterActiveWithRetry(this);

                    // Reconfirm the number of dice before taking action
                    var diceCountFromOcr = _control.GetDiceCountByOcr();
                    if (diceCountFromOcr != -10)
                    {
                        var diceDiff = Math.Abs(CurrentDiceCount - diceCountFromOcr);
                        if (diceDiff is > 0 and <= 4)
                        {
                            _logger.LogInformation("可能存在场地牌影响了骰子数[{CurrentDiceCount}] -> [{DiceCountFromOcr}]", CurrentDiceCount, diceCountFromOcr);
                            CurrentDiceCount = diceCountFromOcr;
                        }
                        else if (diceDiff > 4)
                        {
                            _logger.LogWarning(" OCR识别到的骰子数[{DiceCountFromOcr}]和计算得出的骰子数[{CurrentDiceCount}]差距较大，舍弃结果", diceCountFromOcr, CurrentDiceCount);
                        }
                    }

                    var alreadyExecutedActionIndex = new List<int>();
                    var alreadyExecutedActionCommand = new List<ActionCommand>();
                    var i = 0;
                    for (i = 0; i < ActionCommandQueue.Count; i++)
                    {
                        var actionCommand = ActionCommandQueue[i];
                        // The character in the instruction has not been defeated and the character has an abnormal state. Skip the instruction.
                        if (actionCommand.Character.IsDefeated || actionCommand.Character.StatusList?.Count > 0)
                        {
                            continue;
                        }

                        // If the character currently in battle is in an abnormal state, the instructions of this character will not be executed.
                        if (CurrentCharacter.StatusList?.Count > 0 &&
                            actionCommand.Character.Index == CurrentCharacter.Index)
                        {
                            continue;
                        }

                        // 1. Judgment and cutting of people
                        if (CurrentCharacter.Index != actionCommand.Character.Index)
                        {
                            if (CurrentDiceCount >= 1)
                            {
                                actionCommand.SwitchLater(_control);
                                CurrentDiceCount--;
                                alreadyExecutedActionIndex.Add(-actionCommand.Character.Index); // Mark as executed
                                var switchAction = new ActionCommand
                                {
                                    Character = CurrentCharacter,
                                    Action = ActionEnum.SwitchLater,
                                    TargetIndex = actionCommand.Character.Index
                                };
                                alreadyExecutedActionCommand.Add(switchAction);
                                _logger.LogInformation("→Command execution completed: {Action}", switchAction);
                                break;
                            }
                            else
                            {
                                _logger.LogInformation("Not enough dice to proceed to the next step: switch characters {CharacterIndex}", actionCommand.Character.Index);
                                break;
                            }
                        }

                        // 2. Judge the use of skills
                        if (actionCommand.GetAllDiceUseCount() + actionCommand.DiceDelta > CurrentDiceCount)// Judgment condition plus DiceDelta dice change
                        {
                            _logger.LogInformation("Not enough dice to proceed to the next step: {Action}", actionCommand);
                            break;
                        }
                        else
                        {
                            bool useSkillRes = actionCommand.UseSkill(_control, this);
                            if (useSkillRes)
                            {
                                int realCost = actionCommand.GetAllDiceUseCount() + actionCommand.DiceDelta;
                                realCost = Math.Max(realCost, 0);
                                CurrentDiceCount -= realCost;
                                alreadyExecutedActionIndex.Add(i);
                                alreadyExecutedActionCommand.Add(actionCommand);
                                _logger.LogInformation("→Command execution completed: {Action}", actionCommand);
                                // Keqing's E plus hand
                                if (actionCommand.Character.Name == "Qingqing" && actionCommand.TargetIndex == 2)
                                {
                                    _keqingECount++;
                                    if (_keqingECount % 2 == 0)
                                    {
                                        CurrentCardCount -= 1;
                                    }
                                    else
                                    {
                                        CurrentCardCount += 1;
                                    }
                                }
                            }
                            else
                            {
                                _logger.LogWarning("→Instruction execution failed (maybe not enough cards in hand): {Action}", actionCommand);
                                _control.Sleep(1000);
                                _control.ClickGameWindowCenter();
                            }

                            break;
                        }
                    }

                    if (alreadyExecutedActionIndex.Count != 0)
                    {
                        foreach (var index in alreadyExecutedActionIndex)
                        {
                            if (index >= 0)
                            {
                                ActionCommandQueue.RemoveAt(index);
                            }
                        }

                        alreadyExecutedActionIndex.Clear();
                        // Wait for the opponent's action to complete (wait longer when you open it up)
                        var sleepTime = ComputeWaitForMyTurnTime(alreadyExecutedActionCommand);
                        _control.WaitForMyTurn(this, sleepTime);
                        alreadyExecutedActionCommand.Clear();
                    }
                    else
                    {
                        // If there are no instructions to execute, break out of the loop
                        // TODO It is also possible that the character dies/all characters are frozen, resulting in no instructions to be executed.
                        //if (i >= ActionCommandQueue.Count)
                        //{
                        //    throw new DuelEndException("All instructions in the strategy have been executed, and the automatic playing of cards has ended");
                        //}
                        _control.Sleep(2000);
                        break;
                    }

                    if (ActionCommandQueue.Count == 0)
                    {
                        throw new SoloTaskAbortException(SoloTaskResult.Success("All instructions in the strategy have been executed and automatic card play ends."));
                    }
                }

                // end of round
                _control.Sleep(1000);
                _logger.LogInformation("Our side clicks to end the round");
                _control.RoundEnd();

                // Wait for the opponent's action + round settlement
                _control.WaitOpponentAction(this);

                _runtime.MaskWindowDrawingBoard.ClearAll();
                RoundNum++;
            }
        }
        catch (TaskCanceledException ex)
        {
            throw;
        }
        catch (NormalEndException ex)
        {
            _logger.LogInformation("The game is over");
            // Early termination due to business reasons carries clear results and is recorded and handed over to the task for return; other normal terminations maintain the original engulfing semantics.
            if (ex is SoloTaskAbortException abort)
            {
                EndResult = abort.Result;
            }
            // throw;
        }
        catch (System.Exception ex)
        {
            if (_config.DetailedErrorLogs)
            {
                _logger.LogError(ex.StackTrace);
            }
            throw;
        }
        
        Notify.Event(NotificationEvent.TcgEnd).Success("The automatic summoning of the Seven Saints ends");
    }

    private HashSet<ElementalType> PredictionDiceType()
    {
        var actionUseDiceSum = 0;
        var elementSet = new HashSet<ElementalType>
        {
            ElementalType.Omni
        };
        for (var i = 0; i < ActionCommandQueue.Count; i++)
        {
            var actionCommand = ActionCommandQueue[i];

            // This can only be executed if the character has not been defeated.
            if (actionCommand.Character.IsDefeated)
            {
                continue;
            }

            // Determine whether it can be executed based on the number of dice

            // 1. Judgment and cutting of people
            if (i > 0 && actionCommand.Character.Index != ActionCommandQueue[i - 1].Character.Index)
            {
                actionUseDiceSum++;
                if (actionUseDiceSum > CurrentDiceCount)
                {
                    break;
                }
                else
                {
                    // elementSet.Add(actionCommand.GetDiceUseElementType());
                    //executeActionIndex.Add(-actionCommand.Character.Index);
                }
            }

            // 2. Judge the use of skills
            actionUseDiceSum += Math.Max(actionCommand.GetAllDiceUseCount() + actionCommand.DiceDelta, 0);
            if (actionUseDiceSum > CurrentDiceCount)
            {
                break;
            }
            else
            {
                elementSet.Add(actionCommand.GetDiceUseElementType());
                //executeActionIndex.Add(i);
            }
        }

        // Adjust the order of element dice recognition materials
        _control.SortActionPhaseDiceMats(elementSet);

        return elementSet;
    }

    public void ClearCharacterStatus()
    {
        foreach (var character in Characters)
        {
            character?.StatusList?.Clear();
        }
    }

    /// <summary>
    /// Calculate waiting time based on previously executed commands
    /// Wait for 15 seconds for ultimate move
    /// Quick switch wait 3 seconds
    /// </summary>
    /// <param name="alreadyExecutedActionCommand"></param>
    /// <returns></returns>
    private int ComputeWaitForMyTurnTime(List<ActionCommand> alreadyExecutedActionCommand)
    {
        foreach (var command in alreadyExecutedActionCommand)
        {
            if (command.Action == ActionEnum.UseSkill && command.TargetIndex == 1)
            {
                return 15000;
            }

            // Mona switch wait 3 seconds
            if (command.Character.Name == "Mona" && command.Action == ActionEnum.SwitchLater)
            {
                return 3000;
            }
        }

        return 10000;
    }

    /// <summary>
    /// Get the role switching order
    /// </summary>
    /// <returns></returns>
    public List<int> GetCharacterSwitchOrder()
    {
        List<int> orderList = [];
        for (var i = 0; i < ActionCommandQueue.Count; i++)
        {
            if (!orderList.Contains(ActionCommandQueue[i].Character.Index))
            {
                orderList.Add(ActionCommandQueue[i].Character.Index);
            }
        }

        return orderList;
    }

    ///// <summary>
    ///// Get the number of characters alive
    ///// </summary>
    ///// <returns></returns>
    //public int GetCharacterAliveNum()
    //{
    //    int num = 0;
    //    foreach (var character in Characters)
    //    {
    //        if (character != null && !character.IsDefeated)
    //        {
    //            num++;
    //        }
    //    }

    //    return num;
    //}

    private void LogScreenResolution()
    {
        var gameScreenSize = SystemControl.GetGameScreenRect(_runtime.Window.Handle);
        if (gameScreenSize.Width != 1920 || gameScreenSize.Height != 1080)
        {
            _logger.LogWarning("The game window resolution is not 1920x1080! The current resolution is {Width}x{Height} , games with resolutions other than 1920x1080 may not be able to use the automatic Seven Saints summons properly!", gameScreenSize.Width, gameScreenSize.Height);
            throw new System.Exception("Game window resolution is not 1920x1080");
        }
    }
}
