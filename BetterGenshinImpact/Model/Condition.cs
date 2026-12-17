using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace BetterGenshinImpact.Model;

public partial class Condition : ObservableObject
{
    [ObservableProperty]
    private string? _subject;// main body

    [ObservableProperty]
    private string _predicate = "Include"; // predicate

    [ObservableProperty]
    private ObservableCollection<string> _object = []; // object

    [ObservableProperty]
    private string? _result; // condition result

    [JsonIgnore]
    public ConditionDefinition Definition => string.IsNullOrEmpty(Subject) ? new ConditionDefinition() : ConditionDefinitions.Definitions[Subject];

    partial void OnSubjectChanged(string? value)
    {
        Object?.Clear();
        // Notify changes to Definition properties
        OnPropertyChanged(nameof(Definition));
    }
}
