using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterGenshinImpact.ViewModel.Controls;

/// <summary>Maintenance of random prompts for Komagaya empty content screen. </summary>
public partial class AccountRecordsEmptyStateViewModel : ObservableObject
{
    /// <summary>The placeholder statement library used during development will be translated after the name is finalized. </summary>
    // You can also add easy-to-use prompts
    private static readonly string[] _messages =
    [
        "...Meow?",
        "Is there any express delivery you want to send?",
        "Thank you for choosing 'Komagaya'!",
        "Let me see the order...",
        "Please sign for it, meow~",
        "Hey!",
        "≽^•⩊•^≼",
        "ฅ^•ㅅ•^ฅ"
    ];

    /// <summary>The currently displayed prompt statement. </summary>
    [ObservableProperty]
    private string _message = _messages[0];

    /// <summary>A sentence is randomly selected each time the placeholder control is loaded, allowing the same sentence to be drawn continuously. </summary>
    [RelayCommand]
    private void RefreshMessage()
    {
        Message = _messages[Random.Shared.Next(_messages.Length)];
    }
}
