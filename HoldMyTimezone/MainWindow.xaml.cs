// SPDX-License-Identifier: MIT
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using HoldMyTimezone.Application;
using HoldMyTimezone.Runtime;
using HoldMyTimezone.Services;

namespace HoldMyTimezone;

/// <summary>Launches independent desktop widgets and edits their essential preferences.</summary>
public sealed partial class MainWindow : Window
{
    #region Fields

    private readonly IHoldMyTimezoneApplication _application;
    private readonly TrayIconService _trayIcon;
    private readonly MicaDialogService _dialogs;
    private readonly string _iconPath;
    private readonly AppWindow _appWindow;
    private readonly CustomTitleBarController _titleBar;
    private const int LauncherOpeningWidth = 680;
    private const int LauncherOpeningHeight = 640;
    private readonly WindowPlacementService _placement;
    private readonly Func<long, IReadOnlyList<long>> _getWorkspacePeerHandles;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer _homeCityTimer = new() { Interval = TimeSpan.FromMinutes(15) };
    private LocalizationService _strings;
    private AppSettings _settings;
    private bool _applying;
    private bool _allowClose;
    private bool? _registeredStartup;
    private bool _loaded;
    private bool _saving;
    private bool _closePromptOpen;
    private AboutWindow? _about;
    private WorldClockHomeCity? _homeCity;
    private string? _homeCityAssetPath;
    private int _homeCityRefreshVersion;
    private int _launcherColumns;
    private int _settingsColumns;

    #endregion

    #region Events

    /// <summary>Requests the destination selected from the launcher or notification-area menu.</summary>
    internal event Action<WindowViewDefinition>? ViewRequested;

    /// <summary>Publishes committed widget preferences to the open windows.</summary>
    public event Action<AppSettings>? SettingsApplied;

    /// <summary>Publishes a home-city change whose dependents need refreshing.</summary>
    internal event Action<AppSettings>? HomeCityChanged;

    /// <summary>Requests fresh weather after the shared key has been verified and saved.</summary>
    public event Action? WeatherConfigurationChanged;

    /// <summary>Requests orderly shutdown of every app window.</summary>
    public event EventHandler? ExitRequested;

    #endregion

    #region Initialization

    /// <summary>Connects launcher controls, window placement, and tray commands to the application facade.</summary>
    internal MainWindow(IHoldMyTimezoneApplication application, LaunchOptions options, AppSettings settings,
        MicaDialogService dialogs, TrayIconService trayIcon, string iconPath, Func<long, IReadOnlyList<long>> getWorkspacePeerHandles)
    {
        _application = application;
        _dialogs = dialogs;
        _trayIcon = trayIcon;
        _iconPath = iconPath;
        _getWorkspacePeerHandles = getWorkspacePeerHandles;
        _settings = settings;
        _strings = new LocalizationService(options.Language ?? settings.UiLanguage);
        InitializeComponent();
        Title = "HoldMyTimezone";
        SystemBackdrop = new GlassBackdrop();
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(handle));
        _titleBar = new CustomTitleBarController(this, _appWindow, RootGrid, TitleBarDragRegion,
            TitleBarLeftInsetColumn, TitleBarRightInsetColumn, () => []);
        _placement = new WindowPlacementService(application, this, _appWindow, WindowStateKeys.Main,
            LauncherOpeningWidth, LauncherOpeningHeight, 24, deferNativeClose: false);
        _placement.ApplyDefaultBounds(RootGrid);
        _appWindow.Closing += AppWindow_Closing;
        RootGrid.Loaded += Root_Loaded;
        _homeCityTimer.Tick += HomeCityTimer_Tick;
        Closed += Window_Closed;
        WindowPlacementService.WorkspaceWindowsChanged += RefreshWindowInventory;
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated) RefreshWindowInventory();
        };
        _trayIcon.ExitRequested += Tray_ExitRequested;
        _trayIcon.CommandRequested += Tray_CommandRequested;
        _trayIcon.ViewRequested += Tray_ViewRequested;
        _trayIcon.LauncherRequested += Tray_LauncherRequested;
        _trayIcon.MenuStateProvider = CreateTrayMenuState;
        ApplySettings(settings with { UiLanguage = options.Language ?? settings.UiLanguage, Theme = options.Theme ?? settings.Theme });
    }

    #endregion

    #region Implementation

    /// <summary>Translates a resource key using the current UI language.</summary>
    private string T(string key) => _strings.Translate(key);

    /// <summary>Restores full artwork saturation while the pointer is over a launcher tile.</summary>
    private void LauncherTile_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args) =>
        SetArtworkHighlighted(sender, true);

    /// <summary>Returns the tile artwork to its resting saturation.</summary>
    private void LauncherTile_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args) =>
        SetArtworkHighlighted(sender, false);

    /// <summary>Updates the composition brush belonging to the hovered tile.</summary>
    private static void SetArtworkHighlighted(object sender, bool highlighted)
    {
        if (sender is Button { Content: Grid tile })
        {
            foreach (var artwork in tile.Children.OfType<Microsoft.UI.Xaml.Shapes.Rectangle>())
            {
                if (artwork.Fill is Controls.LauncherArtworkBrush brush)
                {
                    brush.SetHighlighted(highlighted);
                }
            }
        }
    }

    /// <summary>Initializes placement and presentation after the root enters the visual tree.</summary>
    private async void Root_Loaded(object sender, RoutedEventArgs args)
    {
        if (_loaded)
        {
            return;
        }
        _loaded = true;
        try
        {
            if (!await _placement.RestoreAsync(RootGrid, _lifetime.Token))
            {
                _placement.ApplyDefaultBounds(RootGrid);
                _placement.CenterOnCursorDisplay(RootGrid);
            }
            var startup = await _application.GetStartupStatusAsync(_lifetime.Token);
            if (!startup.Succeeded)
            {
                ShowFailure(startup.MessageKey);
            }
            else
            {
                _applying = true;
                _registeredStartup = startup.Value;
                StartupToggle.IsOn = startup.Value;
                _applying = false;
            }
            await RefreshHomeCityAsync();
            if (_lifetime.IsCancellationRequested)
            {
                return;
            }
            _homeCityTimer.Start();
            _ready.TrySetResult();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            _ready.TrySetCanceled();
        }
        catch (Exception exception)
        {
            _ready.TrySetException(exception);
        }
    }

    /// <summary>Returns the startup task used before restoring dependent workspace windows.</summary>
    internal Task WaitForWorkspaceReadyAsync() => _ready.Task;

    /// <summary>Fits shortcuts and settings to the current width independently.</summary>
    private void LauncherContent_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var columns = args.NewSize.Width >= 420d ? 2 : 1;
        if (_launcherColumns != columns)
        {
            _launcherColumns = columns;
            ArrangeCommands(LauncherTiles,
                [.. WindowViewCatalog.All.Select(view => GetDestinationButton(view.LabelKey)), ShowAllButton], columns);
        }
        var settingsColumns = args.NewSize.Width >= 560d ? 2 : 1;
        if (_settingsColumns != settingsColumns)
        {
            _settingsColumns = settingsColumns;
            ArrangeCommands(SettingsGrid, [StartupCard, SnappingCard, TitleBarCard, MainTaskbarToggle, ThemeCombo, LanguageCombo, WeatherCard], settingsColumns);
        }
    }

    /// <summary>Rebuilds equal-width columns and places commands in row-major order.</summary>
    private Button GetDestinationButton(string labelKey) => labelKey switch
    {
        "Launcher.Clocks" => ClocksButton,
        "Planner.Title" => PlannerButton,
        "Launcher.Map" => MapButton,
        "Launcher.Globe" => GlobeButton,
        "Launcher.Calendar" => CalendarButton,
        "Launcher.Sky" => SkyButton,
        "Launcher.Moon" => MoonButton,
        _ => throw new ArgumentOutOfRangeException(nameof(labelKey))
    };

    private static void ArrangeCommands(Grid grid, FrameworkElement[] commands, int columns)
    {
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        for (var column = 0; column < columns; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        var rowCount = (commands.Length + columns - 1) / columns;
        for (var row = 0; row < rowCount; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        for (var index = 0; index < commands.Length; index++)
        {
            var command = commands[index];
            var row = index / columns;
            var column = index % columns;

            Grid.SetRow(command, row);
            Grid.SetColumn(command, column);
        }
    }

    /// <summary>Refreshes launcher controls and publishes committed preferences to open widgets.</summary>
    internal async Task ApplyExternalSettingsAsync(AppSettings settings)
    {
        ApplySettings(settings);
        SettingsApplied?.Invoke(settings);
        if (_loaded)
        {
            await RefreshHomeCityAsync();
        }
    }

    /// <summary>Updates localized controls and window presentation from the supplied preferences.</summary>
    private void ApplySettings(AppSettings settings)
    {
        _applying = true;
        try
        {
            _settings = settings;
            _strings = new LocalizationService(settings.UiLanguage);
            RootGrid.RequestedTheme = settings.Theme switch { "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => ElementTheme.Default };
            GlassBackdrop.ApplySurfaceOpacity(this, settings.MainWindowOpacityPercent);
            UiLocalization.Apply(RootGrid, _strings);
            SetLauncherHint(ClocksButton, "Launcher.ClocksDescription");
            SetLauncherHint(PlannerButton, "Launcher.PlannerDescription");
            SetLauncherHint(MapButton, "Launcher.MapDescription");
            SetLauncherHint(GlobeButton, "Launcher.GlobeDescription");
            SetLauncherHint(CalendarButton, "Launcher.CalendarDescription");
            SetLauncherHint(SkyButton, "Launcher.SkyDescription");
            SetLauncherHint(MoonButton, "Launcher.MoonDescription");
            SetLauncherHint(ShowAllButton, "Launcher.ShowAllDescription");
            SetLauncherHint(HideButton, "Launcher.HideDescription");
            ChangeHomeCityButton.Content = T("Launcher.ChangeHomeCity");
            RememberPlacementButton.Content = T("Window.RememberPlacement");
            (WeatherSettingsHost.Content as Controls.WeatherKeySetupControl)?.ApplyLanguage(_strings);
            ApplyHomeCity(_homeCity);
            StartupToggle.Header = T("Launcher.Startup");
            SnappingToggle.Header = T("Launcher.Snapping");
            TitleBarToggle.Header = T("Launcher.AutoHide");
            MainTaskbarToggle.Header = T("Options.Window.ShowInTaskbar.Header");
            ThemeCombo.Header = T("Launcher.Theme");
            LanguageCombo.Header = T("Launcher.Language");
            StartupToggle.IsOn = _registeredStartup ?? settings.StartWithWindows;
            SnappingToggle.IsOn = settings.WindowSnappingEnabled;
            TitleBarToggle.IsOn = settings.AutoHideTitleBar;
            MainTaskbarToggle.IsOn = settings.MainWindowShowInTaskbar;
            WeatherToggle.IsOn = settings.WorldClockWeatherEnabled;
            ThemeCombo.ItemsSource = new[] { T("Launcher.System"), T("Launcher.Light"), T("Launcher.Dark") };
            ThemeCombo.SelectedIndex = settings.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
            LanguageCombo.Apply(settings.UiLanguage, T("Launcher.System"));
            _placement.ApplyTaskbarVisibility(settings.MainWindowShowInTaskbar);
            _trayIcon.MenuStateProvider = CreateTrayMenuState;
            RefreshWindowInventory();
        }
        finally
        {
            _applying = false;
        }
    }

    /// <summary>Opens the catalog at the current home city and publishes the committed change.</summary>
    private async void ChangeHomeCity_Click(object sender, RoutedEventArgs args)
    {
        if (!ChangeHomeCityButton.IsEnabled) return;
        ChangeHomeCityButton.IsEnabled = false;
        try
        {
            var catalog = await _application.GetWorldClockCityCatalogAsync(_lifetime.Token);
            if (!catalog.Succeeded || catalog.Value is null)
            {
                ShowFailure(catalog.MessageKey);
                return;
            }
            if (await _dialogs.ShowHomeCityAsync(_application, this, catalog.Value, _strings, _settings.HomeCityId))
            {
                var updated = await _application.GetSettingsAsync(_lifetime.Token);
                if (updated.Succeeded && updated.Value is { } settings) HomeCityChanged?.Invoke(settings);
                else ShowFailure(updated.MessageKey);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception exception)
        {
            ApplicationErrorService.Report(exception, "LauncherHomeCitySelection", _settings.UiLanguage);
        }
        finally
        {
            if (!_lifetime.IsCancellationRequested) ChangeHomeCityButton.IsEnabled = true;
        }
    }

    /// <summary>Provides the description on demand and through the control's accessible help.</summary>
    private void SetLauncherHint(Button button, string key)
    {
        var hint = T(key);
        ToolTipService.SetToolTip(button, new ToolTip
        {
            Content = new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, MaxWidth = 280 }
        });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(button, hint);
    }

    private string GetWindowLabel(WindowViewDefinition view)
    {
        var label = T(view.LabelKey);
        return WindowPlacementService.GetWindowState(view.WindowKey) switch
        {
            OverlappedPresenterState.Minimized => $"{label} · {T("Window.Status.Minimized")}",
            OverlappedPresenterState.Maximized => $"{label} · {T("Window.Status.Maximized")}",
            not null => $"{label} · {T("Window.Status.Open")}",
            _ => label
        };
    }

    /// <summary>Refreshes the reference-city presentation on the launcher timer.</summary>
    private async void HomeCityTimer_Tick(object? sender, object args) => await RefreshHomeCityAsync();

    /// <summary>Loads the reference city and ignores results superseded by a newer refresh or shutdown.</summary>
    private async Task RefreshHomeCityAsync()
    {
        var version = ++_homeCityRefreshVersion;
        try
        {
            var result = await _application.GetCelestialReferenceAsync(_lifetime.Token);
            if (_lifetime.IsCancellationRequested || version != _homeCityRefreshVersion)
            {
                return;
            }
            if (!result.Succeeded || result.Value is null)
            {
                ApplyHomeCity(null);
                ShowFailure(result.MessageKey);
                return;
            }
            ApplyHomeCity(result.Value.HomeCity);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (_lifetime.IsCancellationRequested || version != _homeCityRefreshVersion)
            {
                return;
            }
            ApplyHomeCity(null);
            ApplicationErrorService.Report(exception, "LauncherHomeCity", _settings.UiLanguage);
        }
    }

    /// <summary>Updates the city heading and changes the packaged skyline only when its asset changes.</summary>
    private void ApplyHomeCity(WorldClockHomeCity? city)
    {
        _homeCity = city;
        HomeCityHeader.Visibility = Visibility.Visible;
        HomeCityLabel.Text = T(city is not null && string.IsNullOrWhiteSpace(_settings.HomeCityId)
            ? "Launcher.SuggestedHomeCity" : "WorldClock.HomeCity");
        if (city is null)
        {
            HomeCityImage.Source = null;
            HomeCityImage.Visibility = Visibility.Collapsed;
            _homeCityAssetPath = null;
            HomeCityNameText.Text = string.Empty;
            HomeCityPositionText.Text = string.Empty;
            return;
        }

        var latitudeHemisphere = city.Latitude < 0 ? "S" : "N";
        var longitudeHemisphere = city.Longitude < 0 ? "W" : "E";

        HomeCityNameText.Text = city.CityName;
        HomeCityPositionText.Text = string.Format(_strings.Culture, "{4} · {0:0.####}° {1} · {2:0.####}° {3}",
            Math.Abs(city.Latitude), latitudeHemisphere,
            Math.Abs(city.Longitude), longitudeHemisphere, city.CountryCode);
        if (string.Equals(_homeCityAssetPath, city.SkylineAssetPath, StringComparison.Ordinal))
        {
            return;
        }
        HomeCityImage.Source = string.IsNullOrWhiteSpace(city.SkylineAssetPath)
            ? null
            : new BitmapImage(new Uri($"ms-appx:///{city.SkylineAssetPath}")) { DecodePixelWidth = 480 };
        HomeCityImage.Visibility = HomeCityImage.Source is null ? Visibility.Collapsed : Visibility.Visible;
        _homeCityAssetPath = city.SkylineAssetPath;
    }

    /// <summary>Clears failed skyline artwork and reports the packaged-image failure.</summary>
    private void HomeCityImage_Failed(object sender, ExceptionRoutedEventArgs args)
    {
        if (_lifetime.IsCancellationRequested)
        {
            return;
        }
        HomeCityImage.Source = null;
        HomeCityImage.Visibility = Visibility.Collapsed;
        _homeCityAssetPath = null;
        ApplicationErrorService.Report(new InvalidOperationException(args.ErrorMessage), "LauncherHomeCityImage", _settings.UiLanguage);
    }

    /// <summary>Requests the saved world-clock window.</summary>
    private void Clocks_Click(object sender, RoutedEventArgs args) => ViewRequested?.Invoke(WindowViewCatalog.Get(WindowStateKeys.WorldClocks));

    /// <summary>Opens the availability planner directly from the launcher.</summary>
    private void Planner_Click(object sender, RoutedEventArgs args) => ViewRequested?.Invoke(WindowViewCatalog.Get(WindowStateKeys.AvailabilityPlanner));

    /// <summary>Requests the astronomical agenda window.</summary>
    private void Calendar_Click(object sender, RoutedEventArgs args) => ViewRequested?.Invoke(WindowViewCatalog.Get(WindowStateKeys.AstronomyAgenda));

    /// <summary>Requests the local sky window.</summary>
    private void Sky_Click(object sender, RoutedEventArgs args) => ViewRequested?.Invoke(WindowViewCatalog.Get(WindowStateKeys.LocalSky));

    /// <summary>Requests the lunar phase window.</summary>
    private void Moon_Click(object sender, RoutedEventArgs args) => ViewRequested?.Invoke(WindowViewCatalog.Get(WindowStateKeys.LunarPhase));

    /// <summary>Requests the day-and-night map window.</summary>
    private void Map_Click(object sender, RoutedEventArgs args) => ViewRequested?.Invoke(WindowViewCatalog.Get(WindowStateKeys.WorldMap));

    /// <summary>Requests the globe window.</summary>
    private void Globe_Click(object sender, RoutedEventArgs args) => ViewRequested?.Invoke(WindowViewCatalog.Get(WindowStateKeys.CelestialMap));

    /// <summary>Moves the launcher into the notification area.</summary>
    private void Hide_Click(object sender, RoutedEventArgs args) => HideLauncher();

    /// <summary>Lets the owner retain geometry chosen through either native or app snapping.</summary>
    private async void RememberPlacement_Click(object sender, RoutedEventArgs args) =>
        await WindowPlacementService.RememberPlacementAsync(this);

    /// <summary>Requests orderly application shutdown.</summary>
    private async void Exit_Click(object sender, RoutedEventArgs args) => await ConfirmExitAsync();

    /// <summary>Confirms explicit exit requests from both the launcher and the notification area.</summary>
    private async Task ConfirmExitAsync()
    {
        if (_closePromptOpen || _allowClose) return;
        _closePromptOpen = true;
        try
        {
            var wasHidden = !_appWindow.IsVisible;
            ShowLauncher();
            var confirmed = await _dialogs.ConfirmAsync(this, DialogRequest.Confirmation(T("Launcher.CloseTitle"),
                T("Launcher.ExitMessage"), T("Launcher.Exit"), T("Dialog.Cancel")));
            if (_lifetime.IsCancellationRequested)
            {
                return;
            }
            if (confirmed)
            {
                ExitRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (wasHidden)
            {
                HideLauncher();
            }
        }
        catch (Exception error) { ApplicationErrorService.Report(error, "LauncherExit", _settings.UiLanguage); }
        finally { _closePromptOpen = false; }
    }

    /// <summary>Brings the open workspace windows to the foreground.</summary>
    private async void ShowAll_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            await RevealOpenWindowsAsync();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ApplicationErrorService.Record(exception, "WorkspaceReveal");
            ShowFailure("Window.RevealFailed");
        }
    }

    /// <summary>Opens or activates the application information window.</summary>
    private void About_Click(object sender, RoutedEventArgs args) => ShowAbout();

    /// <summary>Persists a user toggle while ignoring programmatic changes and an active save.</summary>
    private async void Preference_Toggled(object sender, RoutedEventArgs args)
    {
        if (_applying || _saving)
        {
            return;
        }
        var toggle = (ToggleSwitch)sender;
        var key = toggle.Name switch
        {
            nameof(WeatherToggle) => "world_clocks.weather.enabled",
            nameof(SnappingToggle) => "window.snapping.enabled",
            nameof(TitleBarToggle) => "window.titlebar.auto_hide",
            nameof(MainTaskbarToggle) => "window.main.show_in_taskbar",
            _ => throw new InvalidOperationException("Unknown launcher preference.")
        };
        var value = toggle.IsOn ? "true" : "false";
        await SavePreferenceAsync(key, value);
    }

    /// <summary>Reveals the common weather configuration inside global settings.</summary>
    private void WeatherKey_Click(object sender, RoutedEventArgs args) => ShowWeatherSettings();

    /// <summary>Activates global settings without replacing any clock or timesheet surface.</summary>
    internal async void ShowWeatherSettings()
    {
        if (_closePromptOpen || _allowClose) return;
        ShowLauncher();
        SettingsExpander.IsExpanded = true;
        try
        {
            if (WeatherSettingsHost.Content is not Controls.WeatherKeySetupControl setup)
            {
                setup = new Controls.WeatherKeySetupControl();
                await setup.InitializeAsync(_application, _strings, _lifetime.Token);
                setup.Saved += () => WeatherConfigurationChanged?.Invoke();
                setup.Dismissed += _ =>
                {
                    WeatherSettingsHost.Content = null;
                    WeatherSettingsHost.Visibility = Visibility.Collapsed;
                };
                WeatherSettingsHost.Content = setup;
                WeatherSettingsHost.Visibility = Visibility.Visible;
            }
            DispatcherQueue.TryEnqueue(() => WeatherSettingsHost.StartBringIntoView());
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { ApplicationErrorService.Report(error, "LauncherWeatherKey", _settings.UiLanguage); }
    }

    /// <summary>Persists the selected theme after control initialization has completed.</summary>
    private async void Theme_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (_applying || _saving || ThemeCombo.SelectedIndex < 0)
        {
            return;
        }
        await SavePreferenceAsync("theme", new[] { "system", "light", "dark" }[ThemeCombo.SelectedIndex]);
    }

    /// <summary>Persists the selected interface language after control initialization has completed.</summary>
    private async void Language_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (_applying || _saving || LanguageCombo.SelectedValue is not string language)
        {
            return;
        }
        await SavePreferenceAsync("language", language);
    }

    /// <summary>Saves one preference and restores the last committed UI state on failure.</summary>
    private async Task SavePreferenceAsync(string key, string value)
    {
        _saving = true;
        SettingsExpander.IsEnabled = false;
        try
        {
            var changedPreferences = new Dictionary<string, string?> { [key] = value };
            var patch = new SettingsPatch(changedPreferences);
            var result = await _application.PatchSettingsAsync(patch, _lifetime.Token);
            if (!result.Succeeded || result.Value is null)
            {
                ShowFailure(result.MessageKey);
                ApplySettings(_settings);
                return;
            }
            await ApplyExternalSettingsAsync(result.Value);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ApplySettings(_settings);
            ApplicationErrorService.Report(exception, "LauncherSettings", _settings.UiLanguage);
        }
        finally
        {
            _saving = false;
            SettingsExpander.IsEnabled = true;
        }
    }

    /// <summary>Persists Windows startup integration and reloads the committed settings.</summary>
    private async void Startup_Toggled(object sender, RoutedEventArgs args)
    {
        if (_applying || _saving)
        {
            return;
        }
        _saving = true;
        SettingsExpander.IsEnabled = false;
        try
        {
            var result = await _application.SetStartupEnabledAsync(StartupToggle.IsOn, _lifetime.Token);
            if (!result.Succeeded)
            {
                ShowFailure(result.MessageKey);
                ApplySettings(_settings);
                return;
            }
            _registeredStartup = result.Value;
            var settings = await _application.GetSettingsAsync(_lifetime.Token);
            if (!settings.Succeeded || settings.Value is null)
            {
                throw new InvalidOperationException("Saved startup preference is unavailable.");
            }
            await ApplyExternalSettingsAsync(settings.Value);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ApplySettings(_settings);
            ApplicationErrorService.Report(exception, "LauncherStartupSetting", _settings.UiLanguage);
        }
        finally
        {
            _saving = false;
            SettingsExpander.IsEnabled = true;
        }
    }

    /// <summary>Builds localized notification-area commands from the current launcher state.</summary>
    private TrayIconMenuState CreateTrayMenuState() => new(T("Tray.ShowAllWindows"),
        WindowViewCatalog.All.ToDictionary(view => view.LabelKey, GetWindowLabel, StringComparer.Ordinal),
        T("Window.AppSettings"), T("MenuTitleAbout"), !_allowClose && GetOpenPeerHandles().Count != 0);

    /// <summary>Gets the existing windows eligible for the explicit foreground command.</summary>
    private IReadOnlyList<long> GetOpenPeerHandles() => _getWorkspacePeerHandles(WinRT.Interop.WindowNative.GetWindowHandle(this).ToInt64());

    /// <summary>Reveals application settings from any navigation surface.</summary>
    internal void ShowApplicationSettings()
    {
        ShowLauncher();
        SettingsExpander.IsExpanded = true;
        DispatcherQueue.TryEnqueue(() => SettingsExpander.StartBringIntoView());
    }

    /// <summary>Opens a canonical view after the native notification-area callback returns.</summary>
    private void Tray_ViewRequested(WindowViewDefinition destination) => DispatcherQueue.TryEnqueue(() => ViewRequested?.Invoke(destination));

    private void Tray_LauncherRequested() => DispatcherQueue.TryEnqueue(ShowLauncher);

    /// <summary>Marshals a notification-area exit request onto the UI dispatcher.</summary>
    private void Tray_ExitRequested(object? sender, EventArgs args) => DispatcherQueue.TryEnqueue(async () => await ConfirmExitAsync());

    /// <summary>Dispatches a notification-area command and reports failures on the UI thread.</summary>
    private void Tray_CommandRequested(TrayIconMenuCommand command) => DispatcherQueue.TryEnqueue(async () =>
    {
        try
        {
            switch (command)
            {
                case TrayIconMenuCommand.ShowAllWindows: await RevealOpenWindowsAsync(); break;
                case TrayIconMenuCommand.Settings: ShowApplicationSettings(); break;
                case TrayIconMenuCommand.About: ShowLauncher(); ShowAbout(); break;
            }
        }
        catch (Exception exception)
        {
            ApplicationErrorService.Report(exception, "LauncherTray", _settings.UiLanguage);
        }
    });

    /// <summary>Asks the application facade to reveal the launcher and its peer windows.</summary>
    private async Task RevealOpenWindowsAsync()
    {
        ShowLauncher();
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this).ToInt64();
        var request = new WindowRevealRequest(handle, _getWorkspacePeerHandles(handle));
        var result = await _application.RevealOpenWindowsAsync(request, _lifetime.Token);
        if (!result.Succeeded)
        {
            ShowFailure(result.MessageKey);
        }
    }

    /// <summary>Creates the information window once and activates the existing instance thereafter.</summary>
    internal void ShowAbout(bool activate = true, bool showLicenses = false)
    {
        if (_about is null)
        {
            _about = new AboutWindow(_application, _settings.Theme, _settings.UiLanguage, _appWindow, WinRT.Interop.WindowNative.GetWindowHandle(this));
            _about.Closed += About_Closed;
        }
        if (activate) WindowPlacementService.ActivateExisting(_about);
        else if (!_about.AppWindow.IsVisible) WindowPlacementService.ShowWorkspaceWindow(_about, activate: false);
        if (showLicenses) _about.ShowLicenses(activate);
    }

    /// <summary>Detaches the closed information window so the next request creates a new instance.</summary>
    private void About_Closed(object sender, WindowEventArgs args)
    {
        if (_about is not null)
        {
            _about.Closed -= About_Closed;
        }
        _about = null;
    }

    /// <summary>Presents a localized failure in the window's existing notification surface.</summary>
    private void ShowFailure(string key)
    {
        if (_lifetime.IsCancellationRequested || key == "OperationCancelled")
        {
            return;
        }

        StatusBar.Severity = InfoBarSeverity.Error;
        StatusBar.Title = "";
        StatusBar.Message = _strings.TranslateOperationMessage(key);
        StatusBar.IsOpen = true;
    }

    /// <summary>Identifies a failed destination without activating the launcher.</summary>
    internal void ShowWindowOpenFailure(string title, string message)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = InfoBarSeverity.Error;
        StatusBar.IsOpen = true;
    }

    /// <summary>Registers the launcher handle and localized commands with the tray service.</summary>
    internal void EnsureNotificationAreaIcon() => _trayIcon.ShowInNotificationArea(WinRT.Interop.WindowNative.GetWindowHandle(this), _iconPath, "HoldMyTimezone", TrayLabels());

    /// <summary>Creates localized labels for the notification-area visibility commands.</summary>
    private TrayIconMenuLabels TrayLabels() => new(T("Tray.ShowMainWindow"), T("Tray.HideMainWindow"), T("Tray.CloseApplication"));

    /// <summary>Restores and activates the launcher at its current position.</summary>
    internal void ShowLauncher()
    {
        RefreshWindowInventory();
        _trayIcon.ShowMainWindow();
        Activate();
    }

    /// <summary>Updates visible and accessible launcher captions using current window handles.</summary>
    private void RefreshWindowInventory()
    {
        foreach (var view in WindowViewCatalog.All)
        {
            var button = GetDestinationButton(view.LabelKey);
            var label = GetWindowLabel(view);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
            if (button.Content is Panel panel)
            {
                var caption = panel.Children.OfType<TextBlock>().FirstOrDefault(child => (string?)child.Tag == view.LabelKey);
                if (caption is not null) caption.Text = label;
            }
        }
        ShowAllButton.IsEnabled = GetOpenPeerHandles().Count != 0;
    }

    private void HideLauncher()
    {
        try
        {
            _trayIcon.HideToNotificationArea(WinRT.Interop.WindowNative.GetWindowHandle(this), _iconPath, "HoldMyTimezone", TrayLabels());
        }
        catch (Exception exception)
        {
            Activate();
            ApplicationErrorService.Report(exception, "LauncherTray", _settings.UiLanguage);
        }
    }

    /// <summary>Intercepts native closure while the window's close policy completes.</summary>
    private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose)
        {
            return;
        }
        args.Cancel = true;
        if (_closePromptOpen)
        {
            return;
        }
        _closePromptOpen = true;
        try
        {
            var choice = await _dialogs.ChooseLauncherCloseAsync(this, T);
            if (_allowClose || _lifetime.IsCancellationRequested)
            {
                return;
            }
            if (choice == ContentDialogResult.Primary)
            {
                HideLauncher();
            }
            else if (choice == ContentDialogResult.Secondary)
            {
                ExitRequested?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception exception)
        {
            ApplicationErrorService.Report(exception, "LauncherClose", _settings.UiLanguage);
        }
        finally
        {
            _closePromptOpen = false;
        }
    }

    /// <summary>Closes the window through the application's orderly shutdown path.</summary>
    internal void CloseForShutdown()
    {
        _allowClose = true;
        _about?.Close();
        Close();
    }

    /// <summary>Stops pending presentation work and releases window event subscriptions and resources.</summary>
    private void Window_Closed(object sender, WindowEventArgs args)
    {
        WindowPlacementService.WorkspaceWindowsChanged -= RefreshWindowInventory;
        _homeCityTimer.Stop();
        _homeCityTimer.Tick -= HomeCityTimer_Tick;
        _lifetime.Cancel();
        _ready.TrySetCanceled();
        _trayIcon.ExitRequested -= Tray_ExitRequested;
        _trayIcon.CommandRequested -= Tray_CommandRequested;
        _trayIcon.ViewRequested -= Tray_ViewRequested;
        _trayIcon.LauncherRequested -= Tray_LauncherRequested;
        _trayIcon.MenuStateProvider = null;
        _trayIcon.Dispose();
        _titleBar.Dispose();
        _placement.Dispose();
        _lifetime.Dispose();
    }

    #endregion
}
