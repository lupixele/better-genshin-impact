using BetterGenshinImpact.ViewModel.Pages;
using BetterGenshinImpact.ViewModel.Pages;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Violeta.Controls;
using System.Linq; 
using System.Collections.Generic;
using System.Collections.ObjectModel;
using BetterGenshinImpact.Core.Script.Group;
using System;

namespace BetterGenshinImpact.View.Pages;

public partial class OneDragonFlowPage
{
    public OneDragonFlowViewModel ViewModel { get; }
    
    private readonly Dictionary<CheckBox, string> _checkBoxMappings;
    
    public static readonly List<string> SereniteaPotSchedule = new List<string> { "Repeat every day", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };

    public OneDragonFlowPage(OneDragonFlowViewModel viewModel)
    {
        DataContext = ViewModel = viewModel;
        InitializeComponent();
        
        _checkBoxMappings = new Dictionary<CheckBox, string>
        {
            { ClothCheckBox, "Fabric" },
            { MomentResinCheckBox, "Transient Resin" },
            { SereniteapotExpBookCheckBox, "Hero's Wit" },
            { SereniteapotExpBookSmallCheckBox, "Wanderer's Advice" },
            { MagicmineralprecisionCheckBox, "Mystic Enhancement Ore" },
            { MOlaCheckBox, "Mora" },
            { ExpBottleBigCheckBox, "Sanctifying Essence" },
            { ExpBottleSmallCheckBox, "Sanctifying Unction" }
        };
        
        // Monitor property changes of ViewModel
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }
    
    private void ViewModel_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.ShouldShowAddTaskGroupPopup) && ViewModel.ShouldShowAddTaskGroupPopup)
        {
            // Reset properties
            ViewModel.ShouldShowAddTaskGroupPopup = false;
            
            // Show popup
            ShowAddTaskGroupPopup();
        }
    }

    private void ShowAddTaskGroupPopup()
    {
        try
        {
            // Read configuration group
            ViewModel.ReadScriptGroup();
            
            // Check if there are ScriptGroups
            if (ViewModel.ScriptGroups == null || !ViewModel.ScriptGroups.Any())
            {
                Toast.Warning("Configuration group not found");
                return;
            }
            
            // Set the data source of ItemsControl (do not filter existing ones, allow repeated additions)
            ScriptGroupItemsControl.ItemsSource = ViewModel.ScriptGroups;
            
            // Get main window
            var mainWindow = Application.Current.MainWindow;
            if (mainWindow != null)
            {
                // Get the position and size of the main window
                var windowLeft = mainWindow.Left;
                var windowTop = mainWindow.Top;
                var windowWidth = mainWindow.ActualWidth;
                var windowHeight = mainWindow.ActualHeight;
                
                // Estimate popup size
                var popupWidth = 350.0;
                var popupHeight = 300.0;
                
                // Calculate center position (relative to main window)
                AddConfigGroupPopup.HorizontalOffset = windowLeft + (windowWidth - popupWidth) / 2;
                AddConfigGroupPopup.VerticalOffset = windowTop + (windowHeight - popupHeight) / 2;
            }
            
            // Show popup
            AddConfigGroupPopup.IsOpen = true;
        }
        catch (Exception ex)
        {
            Toast.Error($"Error adding task group: {ex.Message}");
        }
    }
    
    private void AddTaskGroupButton_Click(object sender, RoutedEventArgs e)
    {
        ShowAddTaskGroupPopup();
    }
    
    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedGroups = new List<string>();
        
        // Traverse all CheckBoxes and collect selected items
        foreach (var item in ScriptGroupItemsControl.Items)
        {
            var container = ScriptGroupItemsControl.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
            if (container != null)
            {
                var checkBox = FindVisualChild<CheckBox>(container);
                if (checkBox?.IsChecked == true && checkBox.Tag is ScriptGroup scriptGroup)
                {
                    selectedGroups.Add(scriptGroup.Name);
                }
            }
        }
        
        if (selectedGroups.Any())
        {
            // Call the ViewModel method to process the selected configuration group
            ViewModel.ProcessSelectedGroups(selectedGroups);
            
            // Save configuration and reset selections
            ViewModel.SaveConfig();
            ViewModel.SelectedTask = null;
        }
        
        AddConfigGroupPopup.IsOpen = false;
    }
    
    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        AddConfigGroupPopup.IsOpen = false;
    }
    
    // Helper method: Find child controls
    private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T result)
                return result;
            
            var childOfChild = FindVisualChild<T>(child);
            if (childOfChild != null)
                return childOfChild;
        }
        return null;
    }
    
    private void DockPanel_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var dockPanel = sender as DockPanel;
        if (dockPanel == null) return;
        
        var hitTest = System.Windows.Media.VisualTreeHelper.HitTest(dockPanel, System.Windows.Input.Mouse.GetPosition(dockPanel));
        if (hitTest != null)
        {
            var listViewItem = FindVisualParent<ListViewItem>(hitTest.VisualHit);
            if (listViewItem != null)
            {
                listViewItem.IsSelected = true;
            }
        }
    }
    
    private static T FindVisualParent<T>(DependencyObject child) where T : DependencyObject
    {
        var parent = System.Windows.Media.VisualTreeHelper.GetParent(child);
        if (parent == null) return null;
        if (parent is T result) return result;
        return FindVisualParent<T>(parent);
    }
    
    private async void SereniteaPotTpType_Clicked(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedConfig == null)
        {
            return;
        }
        
        if (sender.Equals(PopupCloseButton)) Popup.IsOpen = false; //Close pop-up window
        
        else if (sender.Equals(PopupConfirmButton)) //Confirm selection
        {
            var selectedObjects = new List<string>(SereniteaPotComboBox.SelectedItem.ToString().Split('/'))
                .Concat(_checkBoxMappings.Where(pair => pair.Key.IsChecked == true).Select(pair => pair.Value)).ToList();

            ViewModel.SelectedConfig.SecretTreasureObjects = selectedObjects;
            Popup.IsOpen = false;
        }
        
        else if (sender.Equals(PotButton)) //Initialize to display purchase information
        {
            if (!ViewModel.SelectedConfig.SecretTreasureObjects.Any())
            {
                ViewModel.SelectedConfig.SecretTreasureObjects.Add("Repeat every day"); 
            }
          
            SereniteaPotComboBox.SelectedItem = ViewModel.SelectedConfig.SecretTreasureObjects[0];
            
            foreach (var pair in _checkBoxMappings)
            {
                pair.Key.IsChecked = ViewModel.SelectedConfig.SecretTreasureObjects.Contains(pair.Value);
            }

        }
        
    }
    
}
