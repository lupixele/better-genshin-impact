using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild;

/// <summary>
/// Automatic combo configuration
/// </summary>
public partial class AutoComboBuildConfig : ObservableObject
{
    /// <summary>
    /// Set up the LLM service provider used. See <see cref="AutoComboLlmProvider"/> for the value.
    /// The old configuration does not have this field, and keeps the default value after deserialization, and is still processed as an OpenAI compatible endpoint.
    /// </summary>
    [ObservableProperty]
    private string _provider = AutoComboLlmProvider.Default;

    /// <summary>
    /// The service address of the decision model.
    /// OpenAI compatible endpoint is required; Anthropic can be left blank, in which case the official address (excluding /v1) will be used.
    /// </summary>
    [ObservableProperty]
    private string _planningLlmEndpoint = "";

    /// <summary>
    /// The model name requested from the service
    /// To learn more about the available models, see https://platform.openai.com/docs/models.
    /// </summary>
    [ObservableProperty]
    private string _modelName = "";

    /// <summary>
    /// llm service key
    /// </summary>
    [ObservableProperty]
    private string _apiKey = "";

    /// <summary>
    /// Additional prompt words injected into the tree-building LLM (appended at the end of the system command). Leave blank to not inject.
    /// </summary>
    [ObservableProperty]
    private string _extraPrompt = "";

    /// <summary>
    /// The text of the main tree system command. Leave it blank to use the built-in default text.
    /// The sections "Current Team", "Element Response" and "User-defined Requirements" are fixed and spliced ​​after the main text by the program and do not need to be filled in.
    /// </summary>
    [ObservableProperty]
    private string _mainPrompt = "";

    /// <summary>
    /// Set the text of the system command. Leave it blank to use the built-in default text.
    /// The "Current Team" section is fixed and spliced ​​after the main text by the program and does not need to be filled in.
    /// </summary>
    [ObservableProperty]
    private string _fallbackPrompt = "";

    /// <summary>
    /// Role tactical description override: only use the Name/Description field, Tags are determined by the built-in profile (ignored)
    /// Uncovered roles use built-in descriptions. Delete the row to restore the built-in descriptions.
    /// </summary>
    [ObservableProperty]
    private ObservableCollection<AvatarProfile> _avatarDescriptionOverrides = [];
}
