using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using AuroraRgb.Profiles.CSGO.GSI;
using AuroraRgb.Profiles.CSGO.GSI.Nodes;
using AuroraRgb.Utils.Steam;
using System.Windows.Threading;

namespace AuroraRgb.Profiles.CSGO;

/// <summary>
/// Interaction logic for Control_CSGO.xaml
/// </summary>
public partial class ControlCsgo
{
    private readonly CSGO _profileManager;

    private readonly DispatcherTimer _previewBombTimer;
    private readonly DispatcherTimer _previewBombRemoveEffectTimer;

    private int _previewKills;
    private int _previewKillshs;
    private int _killPreviewVersion;
    private int _respawnVersion;
    private bool _settingControls = true;
    private GameStateCsgo? _previewState;
    private GameStateCsgo? _bombState;

    public ControlCsgo(Application profile)
    {
        _profileManager = (CSGO)profile;
        _previewBombTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        _previewBombTimer.Tick += preview_bomb_timer_Tick;
        _previewBombRemoveEffectTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _previewBombRemoveEffectTimer.Tick += preview_bomb_remove_effect_timer_Tick;
        InitializeComponent();
        SetSettings();
        Loaded += (_, _) =>
        {
            _profileManager.ProfileChanged -= Profile_manager_ProfileChanged;
            _profileManager.ProfileChanged += Profile_manager_ProfileChanged;
        };
        Unloaded += (_, _) =>
        {
            _profileManager.ProfileChanged -= Profile_manager_ProfileChanged;
            CancelPreview();
        };
    }

    private void Profile_manager_ProfileChanged(object? sender, EventArgs e)
    {
        CancelPreview();
        SetSettings();
    }

    private void CancelPreview()
    {
        ++_killPreviewVersion;
        ++_respawnVersion;
        _previewBombTimer.Stop();
        _previewBombRemoveEffectTimer.Stop();
        _bombState = null;
        var old = _previewState;
        _previewState = null;
        if (old != null && !_profileManager.Disposed &&
            ReferenceEquals(old, _profileManager.Config.Event.GameState))
            _profileManager.ResetGameState();
    }

    private void SetSettings()
    {
        _settingControls = true;
        try
        {
            preview_team.Items.Clear();
            preview_team.Items.Add(PlayerTeam.Undefined);
            preview_team.Items.Add(PlayerTeam.CT);
            preview_team.Items.Add(PlayerTeam.T);
            preview_team.SelectedItem = PlayerTeam.Undefined;
            _previewKills = _previewKillshs = 0;
            preview_kills_label.Text = "Kills: 0 Headshots: 0";
            preview_bomb_start.IsEnabled = true;
            preview_bomb_defused.IsEnabled = false;
        }
        finally { _settingControls = false; }
    }

    // Simulated state is independently owned. A new live GSI packet or
    // reset supersedes it; delayed actions must never mutate that packet.
    private GameStateCsgo? GetPreviewState()
    {
        if (_settingControls || _profileManager.Disposed) return null;
        if (_previewState != null && ReferenceEquals(_previewState, _profileManager.Config.Event.GameState))
            return _previewState;
        CancelPreview();
        _previewKills = _previewKillshs = 0;
        preview_kills_label.Text = "Kills: 0 Headshots: 0";
        preview_bomb_start.IsEnabled = true;
        preview_bomb_defused.IsEnabled = false;
        var s = new GameStateCsgo();
        s.Provider.SteamID = s.Player.SteamID = "aurora-preview";
        s.Player.Team = preview_team.SelectedItem is PlayerTeam team ? team : PlayerTeam.Undefined;
        s.Round.Phase = RoundPhase.Live;
        s.Player.State.Health = (int)preview_health_slider.Value;
        s.Player.State.Armor = (int)preview_armor_slider.Value;
        s.Player.State.RoundKills = s.Previously.Player.State.RoundKills = 0;
        s.Player.State.RoundKillHS = s.Previously.Player.State.RoundKillHS = 0;
        s.Player.State.Flashed = (int)(preview_flash_slider.Value * 255 / 100);
        s.Player.State.Smoked = 0;
        s.Player.State.Burning = (int)(preview_burning_slider.Value * 255 / 100);
        s.Player.WeaponsDictionary = new()
        {
            ["preview"] = new WeaponNode
            {
                State = WeaponState.Active, Type = WeaponTypeCs.Rifle,
                AmmoClip = (int)preview_ammo_slider.Value, AmmoClipMax = 100
            }
        };
        _previewState = s;
        _profileManager.SetGameState(s);
        return s;
    }

    private void preview_bomb_timer_Tick(object? sender, EventArgs e)
    {
        _previewBombTimer.Stop();
        if (_bombState is not { } s || !ReferenceEquals(s, _profileManager.Config.Event.GameState))
            return;
        preview_bomb_defused.IsEnabled = false;
        preview_bomb_start.IsEnabled = true;
        s.Round.Bomb = BombState.Exploded;
        _previewBombRemoveEffectTimer.Start();
    }

    private void preview_bomb_remove_effect_timer_Tick(object? sender, EventArgs e)
    {
        _previewBombRemoveEffectTimer.Stop();
        if (_bombState is { } s && ReferenceEquals(s, _profileManager.Config.Event.GameState))
            s.Round.Bomb = BombState.Undefined;
        _bombState = null;
    }

    //Overview

    private async void patch_button_Click(object? sender, RoutedEventArgs e)
    {
        var result = await _profileManager.InstallGsi();
        if (result)
            MessageBox.Show("Aurora GSI Config file installed successfully.");
        else
            MessageBox.Show("Aurora GSI Config file could not be installed.\r\nGame is not installed.");
    }

    private void unpatch_button_Click(object? sender, RoutedEventArgs e)
    {
        if (UninstallGsi())
            MessageBox.Show("Aurora GSI Config file uninstalled successfully.");
        else
            MessageBox.Show("Aurora GSI Config file could not be uninstalled.\r\nGame is not installed.");
    }

    ////Preview

    private void preview_team_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: PlayerTeam team })
            return;
        if (GetPreviewState() is not { } eventGameState) return;
        eventGameState.Player.Team = team;
        eventGameState.Round.Phase = team == PlayerTeam.Undefined ? RoundPhase.Undefined : RoundPhase.Live;
    }

    private void preview_health_slider_ValueChanged(object? sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (GetPreviewState() is not { } gameState) return;
        ++_respawnVersion;
        var hpVal = (int)e.NewValue;
        if (preview_health_amount != null)
        {
            preview_health_amount.Content = hpVal + "%";
            gameState.Round.Phase = RoundPhase.Live;
            gameState.Previously.Player.State.Health = gameState.Player.State.Health;
            gameState.Player.State.Health = hpVal;
        }
    }

    private void preview_armor_slider_ValueChanged(object? sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (GetPreviewState() is not { } gameState) return;
        var armor = (int)e.NewValue;
        preview_armor_amount.Content = armor + "%";
        gameState.Round.Phase = RoundPhase.Live;
        gameState.Player.State.Armor = armor;
    }

    private void preview_ammo_slider_ValueChanged(object? sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (GetPreviewState() is not { } gameState) return;
        var ammoVal = (int)preview_ammo_slider.Value;
        if (preview_ammo_amount != null)
        {
            preview_ammo_amount.Content = ammoVal + "%";
            gameState.Round.Phase = RoundPhase.Live;
            gameState.Player.Weapons.ActiveWeapon.AmmoClip = ammoVal;
            gameState.Player.Weapons.ActiveWeapon.AmmoClipMax = 100;
        }
    }

    private void preview_flash_slider_ValueChanged(object? sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (GetPreviewState() is not { } gameState) return;

        var flashVal = (int)e.NewValue;
        if (preview_flash_amount != null)
        {
            preview_flash_amount.Content = flashVal + "%";
            gameState.Player.State.Flashed = (int)(flashVal / 100.0 * 255.0);
        }
    }

    private void preview_burning_slider_ValueChanged(object? sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (GetPreviewState() is not { } gameState) return;

        var burningVal = (int)e.NewValue;
        if (preview_burning_amount != null)
        {
            preview_burning_amount.Content = burningVal + "%";
            gameState.Player.State.Burning = (int)(burningVal / 100.0 * 255.0);
        }
    }

    private void preview_bomb_start_Click(object? sender, RoutedEventArgs e)
    {
        if (GetPreviewState() is not { } gameState) return;

        preview_bomb_defused.IsEnabled = true;
        preview_bomb_start.IsEnabled = false;

        _bombState = gameState;
        gameState.Round.Bomb = BombState.Planted;
        _previewBombTimer.Start();
        _previewBombRemoveEffectTimer.Stop();
    }

    private void preview_bomb_defused_Click(object? sender, RoutedEventArgs e)
    {
        if (GetPreviewState() is not { } gameState) return;

        preview_bomb_defused.IsEnabled = false;
        preview_bomb_start.IsEnabled = true;

        _bombState = gameState;
        gameState.Round.Bomb = BombState.Defused;
        _previewBombTimer.Stop();
        _previewBombRemoveEffectTimer.Start();
    }

    private void preview_typing_enabled_Checked(object? sender, RoutedEventArgs e)
    {
        if (GetPreviewState() is not { } gameState) return;
        gameState.Player.Activity = preview_typing_enabled.IsChecked.HasValue &&
                                    preview_typing_enabled.IsChecked.Value ? PlayerActivity.TextInput : PlayerActivity.Undefined;
    }

    private async void preview_respawn_Click(object? sender, RoutedEventArgs e)
    {
        if (GetPreviewState() is not { } gameState) return;
        gameState.Provider.SteamID = gameState.Player.SteamID;

        gameState.Player.State.Health = 100;
        gameState.Previously.Player.State.Health = 99;

        var version = ++_respawnVersion;
        gameState.Round.Phase = RoundPhase.Live;
        await Task.Delay(500);
        if (version != _respawnVersion || !ReferenceEquals(gameState, _profileManager.Config.Event.GameState)) return;
        gameState.Player.State.Health = (int)preview_health_slider.Value;
        gameState.Previously.Player.State.Health = 100;
    }

    private async void preview_addkill_hs_Click(object? sender, RoutedEventArgs e)
    {
        if (GetPreviewState() is not { } gameState) return;
        gameState.Provider.SteamID = gameState.Player.SteamID;

        gameState.Previously.Player.State.RoundKills = _previewKills;
        gameState.Player.State.RoundKills = ++_previewKills;
        gameState.Previously.Player.State.RoundKillHS = _previewKillshs;
        gameState.Player.State.RoundKillHS = ++_previewKillshs;

        await SettleKillPreview(gameState);
    }

    private async void preview_addkill_Click(object? sender, RoutedEventArgs e)
    {
        if (GetPreviewState() is not { } gameState) return;
        gameState.Provider.SteamID = gameState.Player.SteamID;

        gameState.Previously.Player.State.RoundKills = _previewKills;
        gameState.Player.State.RoundKills = ++_previewKills;

        await SettleKillPreview(gameState);
    }

    private async void preview_kills_reset_Click(object? sender, RoutedEventArgs e)
    {
        if (GetPreviewState() is not { } gameState) return;
        gameState.Provider.SteamID = gameState.Player.SteamID;

        gameState.Previously.Player.State.RoundKills = _previewKills;
        gameState.Player.State.RoundKills = 0;
        gameState.Previously.Player.State.RoundKillHS = _previewKillshs;
        gameState.Player.State.RoundKillHS = 0;

        _previewKills = 0;
        _previewKillshs = 0;

        await SettleKillPreview(gameState);
    }

    private async Task SettleKillPreview(GameStateCsgo gameState)
    {
        preview_kills_label.Text = $"Kills: {_previewKills} Headshots: {_previewKillshs}";

        var version = ++_killPreviewVersion;
        await Task.Delay(500);
        if (version != _killPreviewVersion || !ReferenceEquals(gameState, _profileManager.Config.Event.GameState)) return;

        gameState.Previously.Player.State.RoundKills = _previewKills;
        gameState.Player.State.RoundKills = _previewKills;
        gameState.Previously.Player.State.RoundKillHS = _previewKillshs;
        gameState.Player.State.RoundKillHS = _previewKillshs;
    }

    private bool UninstallGsi()
    {
        var installPath = SteamUtils.GetGamePath(730);
        if (string.IsNullOrWhiteSpace(installPath)) return false;
        var path = Path.Combine(installPath, "game", "csgo", "cfg", "gamestate_integration_aurora.cfg");

        if (File.Exists(path))
            File.Delete(path);

        return true;
    }
}