using System;
using System.Globalization;
using System.Windows.Data;
using BetterGenshinImpact.GameTask.AutoDomain;

namespace BetterGenshinImpact.View.Converters;

/// <summary>
/// The secret realm name and the "Secret realm source" option are interchangeable: when the secret realm name is <see cref="AutoDomainTask.TrainingGuideOption"/>, it means following the training plan.
/// For use by pages that directly bind configuration (old one-stop), the configuration format remains unchanged; when switching back to the specified secret realm, the secret realm name is empty, and the previous secret realm will not be restored.
/// </summary>
[ValueConversion(typeof(string), typeof(bool))]
public sealed class TrainingGuideDomainSourceConverter : IValueConverter
{
    /// When <summary> is true, it corresponds to the "Specify Secret Realm" option: when following the training plan, it is false. When selected, an empty secret realm name is written. </summary>
    public bool IsManualOption { get; set; }

    /// <summary>
    /// Whether to write back the empty secret realm name when deselected. Use true for checkboxes; false for radio buttons.
    /// The radio button will write back false when another item in the same group is selected. Ignore it to avoid overwriting the secret name written by another item.
    /// </summary>
    public bool ClearWhenUnchecked { get; set; }

    /// <summary> Whether the secret realm name conversion option is selected. </summary>
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var isTrainingPlan = value as string == AutoDomainTask.TrainingGuideOption;
        return IsManualOption ? !isTrainingPlan : isTrainingPlan;
    }

    /// When the <summary> option is selected, write the corresponding secret realm name; when unchecked, press <see cref="ClearWhenUnchecked"/>. </summary>
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not bool isChecked)
            return Binding.DoNothing;
        if (!isChecked)
            return ClearWhenUnchecked ? string.Empty : Binding.DoNothing;
        return IsManualOption ? string.Empty : AutoDomainTask.TrainingGuideOption;
    }
}
