using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DynamicIsland.Core;
using DynamicIsland.Providers.Claude;
using DynamicIsland.Providers.Media;
using DynamicIsland.Providers.Notifications;
using DynamicIsland.Providers.Permissions;
using DynamicIsland.Providers.SystemLevels;
using DynamicIsland.Providers.SystemStats;
using DynamicIsland.Providers.Timers;

namespace DynamicIsland.Shell;

public sealed partial class IslandViewModel : ObservableObject
{
    private static readonly TimeSpan AutoCollapse = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan HoverCollapseDelay = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan NotificationShowFor = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ClaudeShowFor = TimeSpan.FromSeconds(4);

    private readonly DispatcherTimer _collapseTimer = new();
    private MediaActivity? _watched;
    private ClaudeActivity? _watchedClaude;
    private bool _hovering;

    public IslandViewModel(ActivityHub hub)
    {
        Hub = hub;
        _collapseTimer.Tick += (_, _) => { _collapseTimer.Stop(); if (!_hovering) IsExpanded = false; };
        hub.SlotChanged += (_, slot) => OnSlotChanged(slot);
        OnMainChanged();
    }

    public ActivityHub Hub { get; }

    [ObservableProperty] private IslandActivity? _current;
    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isVertical; // docked to a side edge: compact content is stacked top to bottom
    [ObservableProperty] private bool _isSuppressed; // e.g. a fullscreen app is in front

    // The small islands beside the main one; compact only.
    [ObservableProperty] private IslandActivity? _left;
    [ObservableProperty] private IslandActivity? _right;

    public bool IsVisible => Current is not null && !IsSuppressed;
    public bool IsLeftVisible => Left is not null && !IsSuppressed;
    public bool IsRightVisible => Right is not null && !IsSuppressed;

    partial void OnCurrentChanged(IslandActivity? value) => OnPropertyChanged(nameof(IsVisible));
    partial void OnLeftChanged(IslandActivity? value) => OnPropertyChanged(nameof(IsLeftVisible));
    partial void OnRightChanged(IslandActivity? value) => OnPropertyChanged(nameof(IsRightVisible));
    partial void OnIsSuppressedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsVisible));
        OnPropertyChanged(nameof(IsLeftVisible));
        OnPropertyChanged(nameof(IsRightVisible));
    }

    private void OnSlotChanged(IslandSlot slot)
    {
        switch (slot)
        {
            case IslandSlot.Main: OnMainChanged(); break;
            case IslandSlot.Left: Left = Hub.Get(IslandSlot.Left); break;
            case IslandSlot.Right: Right = Hub.Get(IslandSlot.Right); break;
        }
    }

    // Notifications with a close button and due reminders wait for the user, so the card stays open for them.
    private static bool KeepsExpanded(IslandActivity? a) =>
        a is NotificationActivity { IsSticky: true } or ReminderActivity or PermissionActivity;

    private void OnMainChanged()
    {
        var wasKeepingOpen = KeepsExpanded(Current);
        if (_watched is not null) _watched.TrackChanged -= OnTrackChanged;
        if (_watchedClaude is not null) _watchedClaude.StateChanged -= OnClaudeStateChanged;
        Current = Hub.Get(IslandSlot.Main);
        _watched = Current as MediaActivity;
        if (_watched is not null) _watched.TrackChanged += OnTrackChanged;
        _watchedClaude = Current as ClaudeActivity;
        if (_watchedClaude is not null) _watchedClaude.StateChanged += OnClaudeStateChanged;

        // Whatever was holding the card open is gone; start from compact unless a branch below opens it again.
        if (wasKeepingOpen && !KeepsExpanded(Current)) IsExpanded = false;

        if (Current is PermissionActivity || (Current is ReminderActivity && !IsSuppressed))
        {
            IsExpanded = true;
            _collapseTimer.Stop();
        }
        else if (Current is NotificationActivity && !IsSuppressed)
        {
            // New notifications pop open briefly, then the hub drops them and the pill falls back.
            IsExpanded = true;
            if (Current is NotificationActivity { IsSticky: true }) _collapseTimer.Stop();
            else RestartCollapseTimer(NotificationShowFor);
        }
        else if (Current is ClaudeActivity { State: not ClaudeState.Running } && !IsSuppressed)
        {
            // Needs attention or just finished: pop open briefly.
            IsExpanded = true;
            RestartCollapseTimer(ClaudeShowFor);
        }
        else if (Current is null or LevelActivity or SystemStatsActivity)
        {
            // A level bar is always the compact pill.
            IsExpanded = false;
            _collapseTimer.Stop();
        }
    }

    private void RestartCollapseTimer(TimeSpan delay)
    {
        _collapseTimer.Interval = delay;
        _collapseTimer.Stop();
        _collapseTimer.Start();
    }

    private void OnClaudeStateChanged(object? sender, EventArgs e)
    {
        if (IsSuppressed || sender is not ClaudeActivity { State: not ClaudeState.Running }) return;
        IsExpanded = true;
        if (!_hovering) RestartCollapseTimer(ClaudeShowFor);
    }

    private void OnTrackChanged(object? sender, EventArgs e)
    {
        if (IsSuppressed) return;
        IsExpanded = true;
        _collapseTimer.Interval = AutoCollapse;
        _collapseTimer.Stop();
        _collapseTimer.Start();
    }

    public void PointerEntered()
    {
        _hovering = true;
        if (Current is LevelActivity or SystemStatsActivity) return;
        _collapseTimer.Stop();
        IsExpanded = true;
    }

    public void PointerLeft()
    {
        _hovering = false;
        if (KeepsExpanded(Current)) return; // keep the buttons reachable
        _collapseTimer.Interval = HoverCollapseDelay;
        _collapseTimer.Stop();
        _collapseTimer.Start();
    }
}
