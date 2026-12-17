using System.Windows;
using BetterGenshinImpact.GameTask.SoloTask;

namespace BetterGenshinImpact.ViewModel.SoloTaskSettings;

/// <summary>Register a global implicit DataTemplate for independent tasks that declare a dedicated interface, and the ContentControl automatically matches the view according to the VM type. </summary>
public static class SoloTaskSettingsTemplates
{
    /// <summary>
    /// Register an implicit template keyed by the VM type for each descriptor that declares a settings interface. Must be called on the UI thread.
    /// </summary>
    /// <param name="resources">A dictionary of target resources, usually application resources. </param>
    /// <param name="registry">Independent task registry. </param>
    public static void Register(ResourceDictionary resources, SoloTaskRegistry registry)
    {
        foreach (var descriptor in registry.All)
        {
            if (descriptor.SettingsViewType is not { } viewType || descriptor.SettingsViewModelType is not { } vmType)
            {
                continue;
            }

            // The template only describes "VM type → view type", and the view's DataContext is set to VM by ContentControl
            var template = new DataTemplate(vmType) { VisualTree = new FrameworkElementFactory(viewType) };
            template.Seal();
            resources[new DataTemplateKey(vmType)] = template;
        }
    }
}
