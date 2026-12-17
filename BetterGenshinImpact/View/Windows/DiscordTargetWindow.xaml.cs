using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BetterGenshinImpact.Infrastructure.Network;
using BetterGenshinImpact.Helpers.Ui;
using BetterGenshinImpact.Service.I18n;
using BetterGenshinImpact.Service.Notifier;
using Wpf.Ui.Controls;

namespace BetterGenshinImpact.View.Windows;

/// <summary>
/// Discord push node type of target tree
/// </summary>
public enum DiscordTargetNodeKind
{
    Guild,
    ChannelGroup,
    MemberGroup,
    Category,
    Channel,
    Member,
    Info,
    Placeholder,
}

/// <summary>
/// Target tree node. The Target of a group node (server/group/category) is null, and only leaf nodes can be added to the list.
/// </summary>
public sealed class DiscordTargetNode
{
    public string Title { get; init; } = string.Empty;

    public DiscordTargetNodeKind Kind { get; init; }

    public ObservableCollection<DiscordTargetNode> Children { get; } = [];

    public DiscordBotTarget? Target { get; init; }

    public string GuildId { get; init; } = string.Empty;

    public string GuildName { get; init; } = string.Empty;

    /// <summary>
    /// Whether the child node has been loaded, used for lazy loading of TreeView
    /// </summary>
    public bool ChildrenLoaded { get; set; }
}

/// <summary>
/// Discord push target selection dialog.
/// The left side displays the two-level classification according to "Server → Channel/Member", and data is pulled from Discord only when expanded;
/// On the right is a list of targets that can be added or deleted. Press OK and return through <see cref="Result"/>.
/// </summary>
public partial class DiscordTargetWindow : FluentWindow
{
    private readonly DiscordBotApiClient _apiClient;

    public ObservableCollection<DiscordTargetNode> RootNodes { get; } = [];

    public ObservableCollection<DiscordBotTarget> EditingTargets { get; } = [];

    /// <summary>
    /// Target list after pressing OK; empty when canceling
    /// </summary>
    public List<DiscordBotTarget> Result { get; private set; } = [];

    /// <summary>
    /// Create a target selection dialog. The incoming list will be copied for editing, and the original configuration will not be affected when canceled.
    /// </summary>
    public DiscordTargetWindow(string botToken, IEnumerable<DiscordBotTarget>? targets)
    {
        InitializeComponent();

        _apiClient = new DiscordBotApiClient(App.GetService<IHttpClientFactory>()!.CreateClient(HttpClientNames.Notification), botToken);

        foreach (var target in targets ?? [])
        {
            EditingTargets.Add(target.Clone());
        }

        TargetTree.ItemsSource = RootNodes;
        DataContext = this;

        Loaded += OnLoaded;
        SourceInitialized += (_, _) => WindowHelper.TryApplySystemBackdrop(this);
    }

    /// <summary>
    /// Immediately after the window loads, pull the list of servers where the robot is located.
    /// </summary>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await LoadGuildsAsync();
    }

    /// <summary>
    /// Update the status text at the bottom of the dialog box.
    /// </summary>
    private void SetStatus(string message)
    {
        StatusText.Text = message;
    }

    /// <summary>
    /// Create a "Loading" placeholder child node so that nodes that have not yet been loaded can be expanded.
    /// </summary>
    private static DiscordTargetNode CreatePlaceholder()
    {
        return new DiscordTargetNode { Title = I18nService.Instance.Translate("Loading…"), Kind = DiscordTargetNodeKind.Placeholder };
    }

    /// <summary>
    /// Load the list of servers where the bot is located. Channels and members are only fetched when they are expanded to avoid calling too many APIs at once.
    /// </summary>
    private async Task LoadGuildsAsync()
    {
        RootNodes.Clear();
        SetStatus(I18nService.Instance.Translate("Loading servers…"));

        try
        {
            var guilds = await _apiClient.GetGuildsAsync();
            foreach (var guild in guilds.OrderBy(item => item.Name, StringComparer.CurrentCulture))
            {
                var node = new DiscordTargetNode
                {
                    Title = guild.Name,
                    Kind = DiscordTargetNodeKind.Guild,
                    GuildId = guild.Id,
                    GuildName = guild.Name,
                };
                node.Children.Add(CreatePlaceholder());
                RootNodes.Add(node);
            }

            SetStatus(guilds.Count == 0
                ? I18nService.Instance.Translate("The bot has not joined any server yet; invite it first")
                : string.Format(I18nService.Instance.Translate("{0} server(s); expand to load channels and members"), guilds.Count));
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
        }
    }

    /// <summary>
    /// Child nodes are only pulled when the node is expanded for the first time (lazy loading). When it fails, the loading flag is reset and a prompt is given to facilitate the user to try again.
    /// </summary>
    private async void OnTreeItemExpanded(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not System.Windows.Controls.TreeViewItem { DataContext: DiscordTargetNode node } || node.ChildrenLoaded)
        {
            return;
        }

        node.ChildrenLoaded = true;
        try
        {
            switch (node.Kind)
            {
                case DiscordTargetNodeKind.Guild:
                    BuildGuildGroups(node);
                    break;
                case DiscordTargetNodeKind.ChannelGroup:
                    await LoadChannelsAsync(node);
                    break;
                case DiscordTargetNodeKind.MemberGroup:
                    await LoadMembersAsync(node);
                    break;
            }
        }
        catch (Exception ex)
        {
            // Reset flag, otherwise the user will be returned directly when expanding the node again, and can only refresh the entire tree and try again.
            node.ChildrenLoaded = false;
            node.Children.Clear();
            node.Children.Add(new DiscordTargetNode { Title = ex.Message, Kind = DiscordTargetNodeKind.Info });
            SetStatus(string.Empty);
        }
    }

    /// <summary>
    /// Create two groups "channel" and "member" for the server node.
    /// </summary>
    private static void BuildGuildGroups(DiscordTargetNode guildNode)
    {
        guildNode.Children.Clear();
        AddGroup(guildNode, I18nService.Instance.Translate("Channels"), DiscordTargetNodeKind.ChannelGroup);
        AddGroup(guildNode, I18nService.Instance.Translate("Members (DM targets)"), DiscordTargetNodeKind.MemberGroup);
    }

    /// <summary>
    /// Append a group node to the parent node and attach a placeholder child node to it.
    /// </summary>
    private static void AddGroup(DiscordTargetNode parent, string title, DiscordTargetNodeKind kind)
    {
        var group = new DiscordTargetNode
        {
            Title = title,
            Kind = kind,
            GuildId = parent.GuildId,
            GuildName = parent.GuildName,
        };
        group.Children.Add(CreatePlaceholder());
        parent.Children.Add(group);
    }

    /// <summary>
    /// Load the channel and do secondary classification by category (Discord's channel grouping). Uncategorized channels are placed at the end.
    /// </summary>
    private async Task LoadChannelsAsync(DiscordTargetNode groupNode)
    {
        SetStatus(I18nService.Instance.Translate("Loading channels…"));
        var channels = await _apiClient.GetGuildChannelsAsync(groupNode.GuildId);

        groupNode.Children.Clear();

        var sendable = channels
            .Where(channel => DiscordChannelTypes.CanSendMessage(channel.Type))
            .OrderBy(channel => channel.Position)
            .ToList();

        if (sendable.Count == 0)
        {
            groupNode.Children.Add(new DiscordTargetNode
            {
                Title = I18nService.Instance.Translate("No channel available for sending messages"),
                Kind = DiscordTargetNodeKind.Info,
            });
            SetStatus(string.Empty);
            return;
        }

        var categories = channels
            .Where(channel => channel.Type == DiscordChannelTypes.GuildCategory)
            .OrderBy(channel => channel.Position)
            .ToList();

        var categorizedChannelIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var category in categories)
        {
            var children = sendable
                .Where(channel => string.Equals(channel.ParentId, category.Id, StringComparison.Ordinal))
                .ToList();
            if (children.Count == 0)
            {
                continue;
            }

            var categoryNode = new DiscordTargetNode
            {
                Title = category.Name,
                Kind = DiscordTargetNodeKind.Category,
                GuildId = groupNode.GuildId,
                GuildName = groupNode.GuildName,
            };
            foreach (var channel in children)
            {
                categorizedChannelIds.Add(channel.Id);
                categoryNode.Children.Add(CreateChannelNode(channel, groupNode));
            }

            groupNode.Children.Add(categoryNode);
        }

        foreach (var channel in sendable.Where(channel => !categorizedChannelIds.Contains(channel.Id)))
        {
            groupNode.Children.Add(CreateChannelNode(channel, groupNode));
        }

        SetStatus(string.Empty);
    }

    /// <summary>
    /// Convert channel information into leaf nodes that can be added to the list.
    /// </summary>
    private static DiscordTargetNode CreateChannelNode(DiscordChannelInfo channel, DiscordTargetNode context)
    {
        return new DiscordTargetNode
        {
            Title = $"# {channel.Name}",
            Kind = DiscordTargetNodeKind.Channel,
            GuildId = context.GuildId,
            GuildName = context.GuildName,
            Target = new DiscordBotTarget(
                DiscordBotTargetTypes.Channel,
                channel.Id,
                $"#{channel.Name}（{context.GuildName}）"),
        };
    }

    /// <summary>
    /// Load server members as private message objects. The robot needs to turn on SERVER MEMBERS INTENT, otherwise the error returned by Discord will be displayed.
    /// </summary>
    private async Task LoadMembersAsync(DiscordTargetNode groupNode)
    {
        SetStatus(I18nService.Instance.Translate("Loading members…"));
        var members = await _apiClient.GetGuildMembersAsync(groupNode.GuildId);

        groupNode.Children.Clear();
        if (members.Count == 0)
        {
            groupNode.Children.Add(new DiscordTargetNode
            {
                Title = I18nService.Instance.Translate("No member available for direct messages"),
                Kind = DiscordTargetNodeKind.Info,
            });
            SetStatus(string.Empty);
            return;
        }

        foreach (var member in members.OrderBy(item => item.DisplayName, StringComparer.CurrentCulture))
        {
            groupNode.Children.Add(new DiscordTargetNode
            {
                Title = $"@ {member.DisplayName}",
                Kind = DiscordTargetNodeKind.Member,
                GuildId = groupNode.GuildId,
                GuildName = groupNode.GuildName,
                Target = new DiscordBotTarget(
                    DiscordBotTargetTypes.DirectMessage,
                    member.Id,
                    $"@{member.DisplayName}（{groupNode.GuildName}）"),
            });
        }

        SetStatus(string.Format(I18nService.Instance.Translate("{0} member(s)"), members.Count));
    }

    /// <summary>
    /// "Refresh" button: Redraw the server list.
    /// </summary>
    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        _ = LoadGuildsAsync();
    }

    /// <summary>
    /// "Add" button: Add the channel or member selected on the left to the list on the right, and give a prompt when it already exists.
    /// </summary>
    private void OnAddSelectedClick(object sender, RoutedEventArgs e)
    {
        if (TargetTree.SelectedItem is not DiscordTargetNode { Target: { } target })
        {
            SetStatus(I18nService.Instance.Translate("Select a channel or member on the left first"));
            return;
        }

        if (EditingTargets.Any(item => item.Type == target.Type && item.Id == target.Id))
        {
            SetStatus(I18nService.Instance.Translate("This target is already in the list"));
            return;
        }

        EditingTargets.Add(target.Clone());
        SetStatus(string.Empty);
    }

    /// <summary>
    /// "Remove" button: Remove the selected item from the list on the right.
    /// </summary>
    private void OnRemoveSelectedClick(object sender, RoutedEventArgs e)
    {
        if (TargetList.SelectedItem is DiscordBotTarget target)
        {
            EditingTargets.Remove(target);
        }
    }

    /// <summary>
    /// The "Manually enter channel ID" button is used in scenarios where the robot is not on the server and cannot be selected from the list.
    /// </summary>
    private void OnManualChannelClick(object sender, RoutedEventArgs e)
    {
        AddManualTarget(DiscordBotTargetTypes.Channel, I18nService.Instance.Translate("Channel ID"));
    }

    /// <summary>
    /// The "Manually enter user ID" button is used in scenarios where it is impossible to select from the member list.
    /// </summary>
    private void OnManualUserClick(object sender, RoutedEventArgs e)
    {
        AddManualTarget(DiscordBotTargetTypes.DirectMessage, I18nService.Instance.Translate("User ID"));
    }

    /// <summary>
    /// Manually enter the ID to add a new target, which is used when the member intent is not enabled or is not in the server.
    /// </summary>
    private void AddManualTarget(string type, string label)
    {
        var id = PromptDialog.Prompt(I18nService.Instance.Translate("Enter the ID; leave empty to cancel"), label).Trim();
        if (string.IsNullOrEmpty(id))
        {
            return;
        }

        if (EditingTargets.Any(item => item.Type == type && item.Id == id))
        {
            SetStatus(I18nService.Instance.Translate("This target is already in the list"));
            return;
        }

        EditingTargets.Add(new DiscordBotTarget(type, id, $"{label}：{id}"));
        SetStatus(string.Empty);
    }

    /// <summary>
    /// "OK" button: Write <see cref="Result"/> to the list being edited and close the dialog box successfully.
    /// </summary>
    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        Result = EditingTargets.ToList();
        DialogResult = true;
        Close();
    }

    /// <summary>
    /// "Cancel" button: Close the dialog box directly, leaving <see cref="Result"/> empty.
    /// </summary>
    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
