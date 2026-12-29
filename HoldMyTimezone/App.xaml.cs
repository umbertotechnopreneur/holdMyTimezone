// SPDX-License-Identifier: MIT
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using System.Runtime.InteropServices;
using HoldMyTimezone.Application;
using HoldMyTimezone.Controls;
using HoldMyTimezone.Presentation;
using HoldMyTimezone.Runtime;
using HoldMyTimezone.Services;

namespace HoldMyTimezone;

/// <summary>Composes the launcher, independent widgets and their single shared settings runtime.</summary>
public partial class App : Microsoft.UI.Xaml.Application
{
    #region Fields

    private readonly ServiceProvider _services;
    private readonly ILogger<App> _logger;
    private readonly MicaDialogService _dialogs = new();
    private readonly DispatcherQueue _dispatcherQueue;
    private MainWindow? _window;
    private WorldClockWindow? _worldClockWindow;
    private WorldClockOptionsWindow? _worldClockOptionsWindow;
    private Window? _worldClockOptionsOwner;
    private WorldClockSession? _worldClockSession;
    private readonly CancellationTokenSource _worldClockLifetime = new();
    private bool _clockCityPickerOpening;
    private AvailabilityPlannerWindow? _availabilityPlannerWindow;
    private bool _availabilityPlannerOpening;
    private WorldMapWindow? _worldMapWindow;
    private LunarPhaseWindow? _lunarPhaseWindow;
    private readonly Dictionary<string, CelestialWindow> _celestialWindows = new(StringComparer.Ordinal);
    private readonly HashSet<string> _celestialWindowsOpening = new(StringComparer.Ordinal);
    private bool? _requestedCalendarMonthView;
    private RuntimeHost? _runtimeHost;
    private IHoldMyTimezoneApplication? _applicationFacade;
    private bool _worldClockWindowOpening;
    private bool _worldMapWindowOpening;
    private bool _lunarPhaseWindowOpening;
    private bool _uiStarting;
    private bool _workspacePreparing;
    private bool _workspaceRestored;
    private bool _showMainWindowWhenUiReady;
    private string _uiLanguage = "system";
    private AppSettings _committedSettings = new();
    private int _shutdownStarted;

    #endregion

    #region Initialization

    /// <summary>Initializes application logging before any preferences or windows are opened.</summary>
    public App()
    {
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread() ?? throw new InvalidOperationException("The WinUI dispatcher is unavailable.");
        _services = LoggingBootstrapper.CreateServiceProvider();
        _logger = _services.GetRequiredService<ILogger<App>>();
        ApplicationErrorService.Configure(_logger);
        UnhandledException += Application_UnhandledException;
        InitializeComponent();
        WindowPlacementService.PersistenceFailed += WindowPlacementService_PersistenceFailed;
        WindowPlacementService.SnappingFailed += WindowPlacementService_SnappingFailed;
        WindowPlacementService.SystemClockChanged += SystemClockChanged;
    }

    #endregion

    #region Implementation

    /// <summary>Reports an unhandled UI exception through the durable application error service.</summary>
    private void Application_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs args)
    {
        // The window state is unknown after an exception escapes an event handler.
        ApplicationErrorService.ReportFatal(args.Exception, "WinUI", _uiLanguage);
    }

    /// <summary>Starts the desktop workspace after parsing launch or Windows sign-in activation.</summary>
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var kind = ReadActivationKind();
            if (kind == ExtendedActivationKind.Protocol)
            {
                throw new ArgumentException("Protocol activation is not supported.");
            }
            var options = StartupActivationPolicy.Apply(LaunchOptions.Parse(Environment.GetCommandLineArgs().Skip(1).ToArray()), kind);
            StartUi(options);
        }
        catch (Exception exception)
        {
            ApplicationErrorService.Report(exception, "Launch", _uiLanguage);
        }
    }

    /// <summary>Restores the existing launcher after Windows redirects another activation.</summary>
    internal void HandleRedirectedActivation(RedirectedActivationRequest activation)
    {
        if (!_dispatcherQueue.TryEnqueue(() => StartUi(activation.Options)))
        {
            _logger.LogWarning("Activation arrived while the widget dispatcher was shutting down.");
        }
    }

    /// <summary>Creates the main UI surfaces after application startup has resolved their dependencies.</summary>
    private async void StartUi(LaunchOptions options)
    {
        if (_window is not null)
        {
            if (!options.StartWithWindows && options.Mode != LaunchMode.Background)
            {
                _window.ShowLauncher();
                await PrepareWorkspaceAsync(_window);
            }
            return;
        }
        if (_uiStarting)
        {
            _showMainWindowWhenUiReady |= !options.StartWithWindows && options.Mode != LaunchMode.Background;
            return;
        }
        _uiStarting = true;
        try
        {
            var application = StartOrConnectRuntime();
            var result = await application.GetSettingsAsync(CancellationToken.None);
            if (!result.Succeeded || result.Value is null)
            {
                throw new InvalidOperationException($"Widget preferences could not be loaded ({result.Code}).");
            }
            var settings = result.Value;
            _committedSettings = settings;
            ApplyTitleBarSettings(settings);
            var tray = new TrayIconService(_services.GetRequiredService<ILoggerFactory>().CreateLogger<TrayIconService>());
            _window = new MainWindow(application, options, settings, _dialogs, tray,
                Path.Combine(AppContext.BaseDirectory, "Assets", "HoldMyTimezoneIcon.ico"), WindowPlacementService.GetOpenPeerWindowHandles);
            _window.SettingsApplied += ApplyCommittedSettings;
            _window.WeatherConfigurationChanged += RefreshWeatherWindows;
            _window.ViewRequested += destination => OpenWorkspaceView(destination, _window);
            _window.ExitRequested += MainWindow_ExitRequested;
            _window.Activated += Launcher_Activated;
            try
            {
                _window.EnsureNotificationAreaIcon();
                if ((!options.StartWithWindows && options.Mode != LaunchMode.Background) || _showMainWindowWhenUiReady)
                {
                    _window.ShowLauncher();
                }
            }
            catch (Exception exception)
            {
                _window.Activate();
                ApplicationErrorService.Report(exception, "LauncherTray", _uiLanguage);
            }
        }
        catch (Exception exception)
        {
            ApplicationErrorService.Report(exception, "WidgetStartup", _uiLanguage);
        }
        finally
        {
            _showMainWindowWhenUiReady = false;
            _uiStarting = false;
        }
    }

    /// <summary>Completes onboarding and restores the session after the launcher receives focus.</summary>
    private async void Launcher_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated && sender is MainWindow launcher)
        {
            await PrepareWorkspaceAsync(launcher);
        }
    }

    private async Task PrepareWorkspaceAsync(MainWindow launcher)
    {
        if (_workspacePreparing || _workspaceRestored || Volatile.Read(ref _shutdownStarted) != 0 ||
            _applicationFacade is not { } application)
        {
            return;
        }

        _workspacePreparing = true;
        var cancellationToken = _worldClockLifetime.Token;
        try
        {
            await launcher.WaitForWorkspaceReadyAsync();
            cancellationToken.ThrowIfCancellationRequested();
            var settings = (await application.GetSettingsAsync(cancellationToken)).Value
                ?? throw new InvalidOperationException("Workspace preferences are unavailable.");
            if (!settings.WelcomeCompleted)
            {
                var catalog = await application.GetWorldClockCityCatalogAsync(cancellationToken);
                if (!catalog.Succeeded || catalog.Value is null)
                {
                    throw new InvalidOperationException("The offline city catalog is unavailable for welcome.");
                }
                if (!await _dialogs.ShowWelcomeAsync(application, launcher, catalog.Value, new LocalizationService(_uiLanguage)))
                {
                    return;
                }
                settings = (await application.GetSettingsAsync(cancellationToken)).Value
                    ?? throw new InvalidOperationException("Home-city preferences could not be loaded.");
                await launcher.ApplyExternalSettingsAsync(settings);
            }
            _workspaceRestored = true;
            var restoreKeys = WorkspaceWindowState.GetWindowsToRestore(settings.WindowOpenStates);
            foreach (var key in restoreKeys)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (key == WindowStateKeys.About)
                {
                    launcher.ShowAbout(activate: false, showLicenses: restoreKeys.Contains(WindowStateKeys.Licenses));
                }
                else if (key is not (WindowStateKeys.Main or WindowStateKeys.Licenses))
                {
                    await RouteWorkspaceViewAsync(WindowViewCatalog.Get(key) with { CalendarMode = CalendarViewMode.Default },
                        launcher, activate: false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || Volatile.Read(ref _shutdownStarted) != 0)
        {
        }
        catch (Exception exception)
        {
            ApplicationErrorService.Report(exception, "WorkspaceRestore", _uiLanguage);
        }
        finally
        {
            _workspacePreparing = false;
        }
    }

    /// <summary>Propagates the saved caption visibility preference to window controllers.</summary>
    private void ApplyTitleBarSettings(AppSettings settings)
    {
        _uiLanguage = settings.UiLanguage;
        CustomTitleBarController.ApplyAutoHideSetting(settings.AutoHideTitleBar);
        _applicationFacade?.ConfigureWindowSnapping(settings.WindowSnappingEnabled);
    }

    /// <summary>Starts or connects to the shared application runtime for this launch.</summary>
    private IHoldMyTimezoneApplication StartOrConnectRuntime()
    {
        if (_applicationFacade is not null)
        {
            return _applicationFacade;
        }
        var factory = _services.GetRequiredService<ILoggerFactory>();
        var installation = HoldMyTimezoneApplicationFactory.LoadInstallationId();
        var host = new RuntimeHost(() => HoldMyTimezoneApplicationFactory.Create(factory, _services.GetRequiredService<ObservabilityHealth>()),
            installation, factory.CreateLogger<RuntimeHost>());
        if (host.TryStart())
        {
            _runtimeHost = host;
            return _applicationFacade = host.Application;
        }
        // A host that did not acquire the lease has no server or application to drain.
        host.DisposeAsync().GetAwaiter().GetResult();
        return _applicationFacade = new RuntimeClient(installation, TimeSpan.FromSeconds(5), factory.CreateLogger<RuntimeClient>());
    }

    /// <summary>Starts orderly shutdown when the process memory watchdog requests it.</summary>
    internal void RequestMemoryShutdown() => MainWindow_ExitRequested(this, EventArgs.Empty);

    private bool _clockRefreshPending;

    private async void SystemClockChanged()
    {
        if (_clockRefreshPending || Volatile.Read(ref _shutdownStarted) != 0 || _applicationFacade is not { } application) return;

        _clockRefreshPending = true;
        try
        {
            var session = GetWorldClockSession(application);
            if (session.CanRefreshLive) await session.RefreshAsync(_worldClockLifetime.Token);
            if (_availabilityPlannerWindow is { } planner) await planner.RefreshProjectionAsync();
        }
        catch (OperationCanceledException) when (_worldClockLifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            ApplicationErrorService.Report(error, "SystemClockRefresh", _uiLanguage);
        }
        finally
        {
            _clockRefreshPending = false;
        }
    }

    /// <summary>Starts orderly shutdown after the launcher requests application exit.</summary>
    private async void MainWindow_ExitRequested(object? sender, EventArgs args)
    {
        if (Interlocked.Exchange(ref _shutdownStarted, 1) != 0)
        {
            return;
        }
        try
        {
            await WindowPlacementService.PrepareForShutdownAsync();
        }
        catch (Exception exception)
        {
            Interlocked.Exchange(ref _shutdownStarted, 0);
            ApplicationErrorService.Report(exception, "WidgetShutdownPreparation", _uiLanguage);
            return;
        }

        Exception? firstFailure = null;
        void RunCleanup(Action cleanup)
        {
            try
            {
                cleanup();
            }
            catch (Exception exception)
            {
                firstFailure ??= exception;
            }
        }

        RunCleanup(() => _worldClockLifetime.Cancel());
        RunCleanup(_dialogs.CloseActive);
        RunCleanup(() => _worldClockOptionsWindow?.Close());
        foreach (var window in _celestialWindows.Values.ToArray())
        {
            RunCleanup(window.CloseForShutdown);
        }

        RunCleanup(() => _worldMapWindow?.CloseForShutdown());
        RunCleanup(() => _lunarPhaseWindow?.CloseForShutdown());
        RunCleanup(() => _worldClockWindow?.CloseForShutdown());
        RunCleanup(() => _availabilityPlannerWindow?.CloseForShutdown());
        RunCleanup(() => _window?.CloseForShutdown());
        try
        {
            if (_runtimeHost is not null)
            {
                await _runtimeHost.DisposeAsync();
            }
            else if (_applicationFacade is not null)
            {
                await _applicationFacade.DisposeAsync();
            }
        }
        catch (Exception exception)
        {
            firstFailure ??= exception;
        }

        WindowPlacementService.PersistenceFailed -= WindowPlacementService_PersistenceFailed;
        WindowPlacementService.SnappingFailed -= WindowPlacementService_SnappingFailed;
        WindowPlacementService.SystemClockChanged -= SystemClockChanged;
        try
        {
            await LoggingBootstrapper.ShutdownAsync(_services);
        }
        catch (Exception exception)
        {
            firstFailure ??= exception;
        }

        if (firstFailure is not null)
        {
            ApplicationErrorService.Report(firstFailure, "WidgetShutdown", _uiLanguage);
        }

        Exit();
    }


    /// <summary>Classifies the activation payload used to select the requested application surface.</summary>
    private static ExtendedActivationKind ReadActivationKind()
    {
        try
        {
            return AppInstance.GetCurrent().GetActivatedEventArgs()?.Kind ?? ExtendedActivationKind.Launch;
        }
        catch (Exception exception) when (exception is InvalidOperationException or COMException)
        {
            // Plain command-line launches still have complete bootstrap arguments when rich activation is unavailable.
            return ExtendedActivationKind.Launch;
        }
    }





    /// <summary>Shows a restored widget without taking foreground focus from the launcher.</summary>
    private static void PresentWorkspaceWindow(Window window, bool activate)
    {
        if (activate)
        {
            window.Activate();
            return;
        }

        window.AppWindow.Show(activateWindow: false);
    }

    /// <summary>Creates or activates the clock window while coordinating its opening state.</summary>
    private async Task ShowWorldClockWindowAsync(IHoldMyTimezoneApplication application, bool activate = true, Window? owner = null)
    {
        if (_worldClockWindow is not null)
        {
            if (activate)
            {
                WindowPlacementService.ActivateExisting(_worldClockWindow);
            }
            return;
        }

        if (_worldClockWindowOpening)
        {
            return;
        }

        _worldClockWindowOpening = true;
        WorldClockWindow? created = null;
        try
        {
            var settings = await application.GetSettingsAsync(CancellationToken.None);
            if (_window is null || Volatile.Read(ref _shutdownStarted) != 0)
            {
                return;
            }

            if (!settings.Succeeded || settings.Value is null)
            {
                _logger.LogWarning("World-clock window settings could not be loaded. Code={Code}", settings.Code);
                await ShowWindowOpenFailureAsync(owner, "Launcher.Clocks");
                return;
            }

            created = new WorldClockWindow(application, _dialogs, settings.Value,
                GetWorldClockSession(application), _worldClockLifetime.Token);
            _worldClockWindow = created;
            _worldClockWindow.ConfigurationRequested += ShowWorldClockOptions;
            _worldClockWindow.AddCityRequested += ShowClockCityPicker;
            _worldClockWindow.CelestialWindowRequested += WorldClockWindow_CelestialWindowRequested;
            _worldClockWindow.Closed += WorldClockWindow_Closed;
            AttachAstronomyContextMenu(_worldClockWindow, WindowStateKeys.WorldClocks);
            PresentWorkspaceWindow(_worldClockWindow, activate);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "World-clock window could not be opened.");
            if (created is not null)
            {
                _worldClockWindow = null;
                CloseFailedWindow(created.CloseAfterFailedOpening);
            }
            if (_window is not null && Volatile.Read(ref _shutdownStarted) == 0)
            {
                await ShowWindowOpenFailureAsync(owner, "Launcher.Clocks");
            }
        }
        finally
        {
            _worldClockWindowOpening = false;
        }
    }


    /// <summary>Applies one committed settings snapshot to all open widget surfaces.</summary>
    private void ApplyCommittedSettings(AppSettings settings)
    {
        _committedSettings = settings;
        ApplyTitleBarSettings(settings);
        _worldClockWindow?.ApplySettings(settings);
        _worldClockOptionsWindow?.ApplySettings(settings);
        ApplyAstronomyWindowSettings(settings);
    }

    /// <summary>Publishes a committed snapshot through the launcher and its existing widget broadcast.</summary>
    private async Task PublishCommittedSettingsAsync(AppSettings settings)
    {
        if (_window is not null)
        {
            await _window.ApplyExternalSettingsAsync(settings);
        }
        else
        {
            ApplyCommittedSettings(settings);
        }
    }

    /// <summary>Forwards a view's saved preferences to every open settings surface.</summary>
    private async void SettingsSaved(AppSettings settings)
    {
        try
        {
            var homeCityChanged = _committedSettings.HomeCityId != settings.HomeCityId;
            await PublishCommittedSettingsAsync(settings);
            if (homeCityChanged)
            {
                await RefreshHomeCityDependentsAsync();
            }
        }
        catch (OperationCanceledException) when (_worldClockLifetime.IsCancellationRequested) { }
        catch (Exception exception)
        {
            ApplicationErrorService.Report(exception, "SettingsPublication", _uiLanguage);
        }
    }

    /// <summary>Refreshes the shared clock order and planner home column after a home-city change.</summary>
    private async Task RefreshHomeCityDependentsAsync()
    {
        if (_worldClockSession is { } session)
        {
            var result = await session.RefreshCitiesAsync(_worldClockLifetime.Token);
            if (result is { Succeeded: false } or { Value: null })
            {
                _worldClockOptionsWindow?.ShowFailure(result.MessageKey);
            }
        }
        if (_availabilityPlannerWindow is { } planner)
        {
            await planner.RefreshProjectionAsync();
        }
    }


    /// <summary>Propagates committed preferences to open astronomy windows.</summary>
    private void ApplyAstronomyWindowSettings(AppSettings settings)
    {
        _availabilityPlannerWindow?.ApplySettings(settings);
        _worldMapWindow?.ApplySettings(settings);
        _lunarPhaseWindow?.ApplySettings(settings);
        foreach (var window in _celestialWindows.Values)
        {
            window.ApplySettings(settings);
        }
    }


    /// <summary>Reports a native window-snapping failure through the application error surface.</summary>
    private async Task WindowPlacementService_SnappingFailed(Window owner, Exception exception)
    {
        _logger.LogError(exception, "Window snapping failed; native free movement remains available for this operation.");
        if (Volatile.Read(ref _shutdownStarted) != 0 || owner.Content is not FrameworkElement { IsLoaded: true })
        {
            return;
        }
        var strings = new LocalizationService(_uiLanguage);
        await _dialogs.ShowInformativeAsync(owner, DialogRequest.Informative(
            strings.Translate("Operations.Status.Failed.Title"),
            strings.Translate("Options.Window.Snapping.Failed"),
            strings.Translate("Dialog.Ok")));
    }


    /// <summary>Reports a failed window-state save while retaining the running workspace.</summary>
    private async Task WindowPlacementService_PersistenceFailed(Window owner, string windowKey, Exception exception)
    {
        _logger.LogError(exception, "Window placement persistence failed. WindowKey={WindowKey}", windowKey);
        if (Volatile.Read(ref _shutdownStarted) != 0 || owner.Content is not FrameworkElement { IsLoaded: true })
        {
            return;
        }

        var strings = new LocalizationService(_uiLanguage);
        await _dialogs.ShowInformativeAsync(owner, DialogRequest.Informative(
            strings.Translate("Operations.Status.Failed.Title"),
            strings.Translate("WorldClock.PlacementFailed"),
            strings.Translate("Dialog.Ok")));
    }



    /// <summary>Creates the process-wide clock session independently of its windows.</summary>
    private WorldClockSession GetWorldClockSession(IHoldMyTimezoneApplication application)
    {
        if (_worldClockSession is null)
        {
            _worldClockSession = new WorldClockSession(application);
            _worldClockSession.ProjectionChanged += ApplyClockProjection;
            _worldClockSession.CitiesChanged += RefreshPlannerCities;
        }

        return _worldClockSession;
    }

    /// <summary>Shares the session's reference instant with open astronomy surfaces.</summary>
    private void ApplyClockProjection(WorldClockSnapshot snapshot, bool updateSettings)
    {
        var isLive = _worldClockSession!.IsLive;
        _worldMapWindow?.ApplySnapshot(snapshot, isLive);
        _lunarPhaseWindow?.ApplySnapshot(snapshot, isLive);
        foreach (var window in _celestialWindows.Values)
        {
            window.ApplySnapshot(snapshot, isLive);
        }
    }


    /// <summary>Opens the requested astronomy surface from the clock window.</summary>
    private void WorldClockWindow_CelestialWindowRequested(WindowViewDefinition destination) => OpenWorkspaceView(destination, _worldClockWindow);


    /// <summary>Attaches the shared astronomy menu to a window and binds it to that window's settings key.</summary>
    /// <param name="window">The window that owns the context menu.</param>
    /// <param name="windowKey">The persisted state key for the owning window.</param>
    private void AttachAstronomyContextMenu(Window window, string windowKey)
    {
        var menu = AstronomyWindowMenu.Create(
            () => new LocalizationService(_uiLanguage),
            destination => OpenWorkspaceView(destination, window),
            windowKey,
            () => _window?.ShowLauncher(),
            () => WindowAppearanceSettings.Get(_committedSettings, windowKey),
            (previous, appearance) => SetWindowAppearanceAsync(window, windowKey, previous, appearance),
            () => _window?.ShowApplicationSettings(),
            async () => await WindowPlacementService.RequestCloseAsync(window));
        window.Content.ContextFlyout = menu;
        switch (window)
        {
            case WorldClockWindow clocks: clocks.SetWindowMenu(menu); break;
            case CelestialWindow celestial: celestial.SetWindowMenu(menu); break;
            case AvailabilityPlannerWindow planner: planner.SetWindowMenu(menu); break;
            case WorldMapWindow map: map.SetWindowMenu(menu); break;
            case LunarPhaseWindow moon: moon.SetWindowMenu(menu); break;
        }
    }


    /// <summary>Persists the owning widget's presentation and publishes the committed result.</summary>
    private async Task<bool> SetWindowAppearanceAsync(Window owner, string windowKey, WindowAppearance previous, WindowAppearance appearance)
    {
        try
        {
            var result = await StartOrConnectRuntime().PatchSettingsAsync(
                WindowAppearanceSettings.CreatePatch(windowKey, appearance, previous), CancellationToken.None);
            if (!result.Succeeded || result.Value is null)
            {
                _logger.LogWarning("Widget appearance could not be saved. WindowKey={WindowKey} Code={Code}", windowKey, result.Code);
                if (owner.Content is FrameworkElement { IsLoaded: true })
                {
                    var strings = new LocalizationService(_uiLanguage);
                    await _dialogs.ShowInformativeAsync(owner, DialogRequest.Informative(
                        strings.Translate("WorldClock.ErrorTitle"), strings.TranslateOperationMessage(result.MessageKey), strings.Translate("Dialog.Ok")));
                }
                return false;
            }
            await PublishCommittedSettingsAsync(result.Value);
            return true;
        }
        catch (Exception exception)
        {
            ApplicationErrorService.Report(exception, "WidgetAppearance", _uiLanguage);
            return false;
        }
    }

    /// <summary>Routes launcher, tray and widget requests through the same destination contract.</summary>
    private async void OpenWorkspaceView(WindowViewDefinition destination, Window? owner)
    {
        try
        {
            await RouteWorkspaceViewAsync(destination, owner, activate: true);
        }
        catch (Exception exception)
        {
            ApplicationErrorService.Record(exception, "WorkspaceNavigation");
            await ShowWindowOpenFailureAsync(owner, destination.LabelKey);
        }
    }

    private Task RouteWorkspaceViewAsync(WindowViewDefinition destination, Window? owner, bool activate)
    {
        if (destination.CalendarMode != CalendarViewMode.Default)
        {
            _requestedCalendarMonthView = destination.CalendarMode == CalendarViewMode.Month;
        }

        return destination.WindowKey switch
        {
            WindowStateKeys.WorldClocks => ShowWorldClockWindowAsync(StartOrConnectRuntime(), activate, owner),
            WindowStateKeys.WorldMap => ShowAstronomyWindowAsync(false, activate, owner),
            WindowStateKeys.LunarPhase => ShowAstronomyWindowAsync(true, activate, owner),
            WindowStateKeys.AvailabilityPlanner => ShowAvailabilityPlannerAsync(activate, owner),
            _ => ShowCelestialWindowAsync(destination.WindowKey, activate, owner)
        };
    }


    private async Task ShowWindowOpenFailureAsync(Window? owner, string labelKey)
    {
        var strings = new LocalizationService(_uiLanguage);
        var title = strings.Translate(labelKey);
        var message = strings.Translate("Operations.Status.Failed.Title");
        if (owner is not null && !ReferenceEquals(owner, _window) && owner.Content is FrameworkElement { IsLoaded: true })
        {
            try
            {
                await _dialogs.ShowInformativeAsync(owner, DialogRequest.Informative(title, message, strings.Translate("Dialog.Ok")));
            }
            catch (Exception exception)
            {
                ApplicationErrorService.Record(exception, "WindowOpeningFeedback");
                _window?.ShowWindowOpenFailure(title, message);
            }
        }
        else
        {
            _window?.ShowWindowOpenFailure(title, message);
        }
    }

    private static void CloseFailedWindow(Action close)
    {
        try
        {
            close();
        }
        catch (Exception exception)
        {
            ApplicationErrorService.Record(exception, "FailedWindowClose");
        }
    }

    /// <summary>Opens one reusable planner surface through the shared runtime.</summary>
    private async Task ShowAvailabilityPlannerAsync(bool activate = true, Window? owner = null)
    {
        if (_availabilityPlannerWindow is not null)
        {
            if (activate)
            {
                WindowPlacementService.ActivateExisting(_availabilityPlannerWindow);
            }
            return;
        }
        if (_availabilityPlannerOpening) return;
        _availabilityPlannerOpening = true;
        AvailabilityPlannerWindow? created = null;
        try
        {
            var application = StartOrConnectRuntime();
            var settings = await application.GetSettingsAsync(CancellationToken.None);
            if (Volatile.Read(ref _shutdownStarted) != 0) return;
            if (!settings.Succeeded || settings.Value is null) throw new InvalidOperationException("Planner settings are unavailable.");
            created = new AvailabilityPlannerWindow(application, settings.Value, _dialogs);
            created.WeatherSettingsRequested += ShowWeatherSettings;
            created.OpenClocksRequested += ShowWorldClockOptions;
            created.SettingsSaved += SettingsSaved;
            AttachAstronomyContextMenu(created, WindowStateKeys.AvailabilityPlanner);
            _availabilityPlannerWindow = created;
            created.Closed += (sender, _) =>
            {
                created.WeatherSettingsRequested -= ShowWeatherSettings;
                created.OpenClocksRequested -= ShowWorldClockOptions;
                created.SettingsSaved -= SettingsSaved;
                if (ReferenceEquals(sender, _availabilityPlannerWindow)) _availabilityPlannerWindow = null;
            };
            PresentWorkspaceWindow(created, activate);
        }
        catch (Exception error)
        {
            ApplicationErrorService.Record(error, "AvailabilityPlannerOpening");
            if (created is not null)
            {
                _availabilityPlannerWindow = null;
                CloseFailedWindow(created.CloseAfterFailedOpening);
            }

            await ShowWindowOpenFailureAsync(owner, "Planner.Title");
        }
        finally { _availabilityPlannerOpening = false; }
    }

    /// <summary>Routes weather configuration to the launcher settings.</summary>
    private void ShowWeatherSettings() => _window?.ShowWeatherSettings();

    /// <summary>Opens the same settings window from either widget without opening another surface.</summary>
    private async void ShowWorldClockOptions(Window openingWindow)
    {
        if (Volatile.Read(ref _shutdownStarted) != 0)
        {
            return;
        }

        WorldClockOptionsWindow? created = null;
        try
        {
            if (_worldClockOptionsWindow is not null)
            {
                BindClockOptionsOwner(_worldClockOptionsWindow, openingWindow);
                _worldClockOptionsWindow.ActivateFrom(openingWindow);
                return;
            }

            var application = StartOrConnectRuntime();
            created = new WorldClockOptionsWindow(application, GetWorldClockSession(application), _dialogs,
                _committedSettings, _worldClockLifetime.Token);
            created.AddCityRequested += ShowClockCityPicker;
            created.SettingsSaved += SettingsSaved;
            created.WeatherSettingsRequested += ShowWeatherSettings;
            created.Closed += (_, _) =>
            {
                if (_worldClockOptionsOwner is { } owner)
                {
                    owner.Closed -= ClockOptionsOwner_Closed;
                    _worldClockOptionsOwner = null;
                }
                _worldClockOptionsWindow = null;
            };
            _worldClockOptionsWindow = created;
            BindClockOptionsOwner(created, openingWindow);
            created.ShowCentered(openingWindow);
            await created.RefreshAsync();
        }
        catch (Exception error)
        {
            created?.Close();
            ApplicationErrorService.Report(error, "WorldClockOptionsOpening", _uiLanguage);
        }
    }

    /// <summary>Attaches the shared options window to the widget that requested it.</summary>
    private void BindClockOptionsOwner(WorldClockOptionsWindow options, Window openingWindow)
    {
        if (ReferenceEquals(_worldClockOptionsOwner, openingWindow))
        {
            return;
        }

        WindowInteropService.SetOwner(WinRT.Interop.WindowNative.GetWindowHandle(options),
            WinRT.Interop.WindowNative.GetWindowHandle(openingWindow));
        if (_worldClockOptionsOwner is { } previous)
        {
            previous.Closed -= ClockOptionsOwner_Closed;
        }
        _worldClockOptionsOwner = openingWindow;
        openingWindow.Closed += ClockOptionsOwner_Closed;
    }

    /// <summary>Closes the owned settings while the invoking widget is still alive.</summary>
    private void ClockOptionsOwner_Closed(object sender, WindowEventArgs args) => _worldClockOptionsWindow?.Close();

    /// <summary>Uses the same modal picker and clock session from either clock entry point.</summary>
    private async void ShowClockCityPicker(Window owner)
    {
        if (_clockCityPickerOpening || Volatile.Read(ref _shutdownStarted) != 0)
        {
            return;
        }

        _clockCityPickerOpening = true;
        var ownerClosed = false;
        void OwnerClosed(object sender, WindowEventArgs args) => ownerClosed = true;
        owner.Closed += OwnerClosed;

        try
        {
            var application = StartOrConnectRuntime();
            var session = GetWorldClockSession(application);
            var cancellationToken = _worldClockLifetime.Token;
            var result = await session.GetAvailableCitiesAsync(cancellationToken);
            if (ownerClosed || cancellationToken.IsCancellationRequested)
            {
                return;
            }
            if (!result.Succeeded || result.Value is not { } catalog)
            {
                ShowClockCityFailure(owner, result.MessageKey);
                return;
            }
            if (catalog.Cities.Count == 0)
            {
                return;
            }

            var theme = (owner.Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default;
            if (await _dialogs.ShowWorldClockCityPickerAsync(application, owner, catalog.Cities, theme, new LocalizationService(_uiLanguage)))
            {
                var projection = await session.RefreshCitiesAsync(cancellationToken);
                if (!ownerClosed && (projection is { Succeeded: false } or { Value: null }))
                {
                    ShowClockCityFailure(owner, projection.MessageKey);
                }
            }
        }
        catch (OperationCanceledException) when (_worldClockLifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            ApplicationErrorService.Record(error, "WorldClockCityPicker");
            if (!ownerClosed)
            {
                ShowClockCityFailure(owner, "WorldClock.CatalogUnavailable");
            }
        }
        finally
        {
            owner.Closed -= OwnerClosed;
            _clockCityPickerOpening = false;
        }
    }

    /// <summary>Reports a catalog or picker failure in its initiating window.</summary>
    private static void ShowClockCityFailure(Window owner, string messageKey)
    {
        if (owner is WorldClockOptionsWindow settings)
        {
            settings.ShowFailure(messageKey);
        }
        else if (owner is WorldClockWindow clocks)
        {
            clocks.ShowCityPickerFailure(messageKey);
        }
    }

    /// <summary>Refreshes the planner after the shared city selection changes.</summary>
    private async void RefreshPlannerCities(WorldClockSnapshot snapshot)
    {
        try
        {
            if (_availabilityPlannerWindow is { } planner)
            {
                await planner.RefreshCitiesAsync(snapshot);
            }
        }
        catch (OperationCanceledException) when (_worldClockLifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ApplicationErrorService.Report(exception, "PlannerCityRefresh", _uiLanguage);
        }
    }

    /// <summary>Refreshes open weather consumers after a verified credential change.</summary>
    private async void RefreshWeatherWindows()
    {
        try
        {
            var plannerRefresh = _availabilityPlannerWindow?.RefreshProjectionAsync() ?? Task.CompletedTask;
            if (_worldClockOptionsWindow is { } options)
            {
                await Task.WhenAll(options.RefreshAsync(), plannerRefresh);
            }
            else if (_worldClockSession is { } session)
            {
                var clockRefresh = session.RefreshAsync(_worldClockLifetime.Token);
                await Task.WhenAll(clockRefresh, plannerRefresh);
                var result = await clockRefresh;
                if (result is { Succeeded: false } or { Value: null })
                {
                    _worldClockWindow?.ShowCityPickerFailure(result.MessageKey);
                }
            }
            else
            {
                await plannerRefresh;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { ApplicationErrorService.Report(error, "WeatherRefresh", _uiLanguage); }
    }


    /// <summary>Creates or activates the requested celestial surface.</summary>
    private async Task ShowCelestialWindowAsync(string key, bool activate = true, Window? owner = null)
    {
        if (key == WindowStateKeys.AvailabilityPlanner)
        {
            await ShowAvailabilityPlannerAsync(activate, owner);
            return;
        }
        if (!_celestialWindowsOpening.Add(key))
        {
            return;
        }
        CelestialWindow? created = null;
        try
        {
            if (_celestialWindows.TryGetValue(key, out var existing))
            {
                SelectRequestedCalendarView(existing);
                if (activate)
                {
                    WindowPlacementService.ActivateExisting(existing);
                }
                return;
            }

            var application = StartOrConnectRuntime();
            var settings = await application.GetSettingsAsync(CancellationToken.None);
            if (_window is null || Volatile.Read(ref _shutdownStarted) != 0)
            {
                return;
            }
            if (!settings.Succeeded || settings.Value is null)
            {
                throw new InvalidOperationException($"Celestial window settings are unavailable ({settings.Code}).");
            }
            created = new CelestialWindow(application, _dialogs, settings.Value, key);
            SelectRequestedCalendarView(created);
            created.SettingsSaved += SettingsSaved;
            AttachAstronomyContextMenu(created, key);

            _celestialWindows.Add(key, created);
            created.Closed += (sender, _) =>
            {
                if (sender is CelestialWindow closed) closed.SettingsSaved -= SettingsSaved;
                if (_celestialWindows.TryGetValue(key, out var current) && ReferenceEquals(current, sender))
                {
                    _celestialWindows.Remove(key);
                }
            };
            if (_worldClockSession?.Snapshot is { } snapshot)
            {
                created.ApplySnapshot(snapshot, _worldClockSession.IsLive);
            }
            PresentWorkspaceWindow(created, activate);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Celestial window could not be opened. WindowKey={WindowKey}", key);
            // Only the failed new instance is removed; activation failure must retain an existing surface.
            if (created is not null)
            {
                _celestialWindows.Remove(key);
                try
                {
                    created.CloseAfterFailedOpening();
                }
                catch (Exception cleanupException)
                {
                    _logger.LogError(cleanupException, "Failed celestial opening could not release its window.");
                }
            }
            if (_window is not null && Volatile.Read(ref _shutdownStarted) == 0)
            {
                await ShowWindowOpenFailureAsync(owner, WindowViewCatalog.Get(key).LabelKey);
            }
        }
        finally
        {
            _celestialWindowsOpening.Remove(key);
            if (key == WindowStateKeys.AstronomyAgenda)
            {
                _requestedCalendarMonthView = null;
            }
        }

        void SelectRequestedCalendarView(CelestialWindow window)
        {
            if (key == WindowStateKeys.AstronomyAgenda && _requestedCalendarMonthView is { } showMonth)
            {
                window.SelectCalendarView(showMonth);
            }
        }
    }


    /// <summary>Coordinates an astronomy window's opening and handles initialization failure.</summary>
    private async Task ShowAstronomyWindowAsync(bool isLunarPhase, bool activate = true, Window? owner = null)
    {
        Window? existing = isLunarPhase ? _lunarPhaseWindow : _worldMapWindow;
        if (isLunarPhase ? _lunarPhaseWindowOpening : _worldMapWindowOpening)
        {
            return;
        }

        if (isLunarPhase)
        {
            _lunarPhaseWindowOpening = true;
        }
        else
        {
            _worldMapWindowOpening = true;
        }
        Window? createdWindow = null;
        try
        {
            if (existing is not null)
            {
                if (activate)
                {
                    WindowPlacementService.ActivateExisting(existing);
                }
                return;
            }

            var application = StartOrConnectRuntime();
            var settings = await application.GetSettingsAsync(CancellationToken.None);
            if (_window is null || Volatile.Read(ref _shutdownStarted) != 0)
            {
                return;
            }

            if (!settings.Succeeded || settings.Value is null)
            {
                throw new InvalidOperationException($"Astronomy window settings are unavailable ({settings.Code}).");
            }

            if (isLunarPhase)
            {
                _lunarPhaseWindow = new LunarPhaseWindow(application, _dialogs, settings.Value);
                createdWindow = _lunarPhaseWindow;
                AttachAstronomyContextMenu(_lunarPhaseWindow, WindowStateKeys.LunarPhase);
                _lunarPhaseWindow.Closed += (sender, _) =>
                {
                    if (ReferenceEquals(_lunarPhaseWindow, sender))
                    {
                        _lunarPhaseWindow = null;
                    }
                };
                if (_worldClockSession?.Snapshot is { } snapshot)
                {
                    _lunarPhaseWindow.ApplySnapshot(snapshot, _worldClockSession.IsLive);
                }

                PresentWorkspaceWindow(_lunarPhaseWindow, activate);
            }
            else
            {
                _worldMapWindow = new WorldMapWindow(application, _dialogs, settings.Value);
                createdWindow = _worldMapWindow;
                AttachAstronomyContextMenu(_worldMapWindow, WindowStateKeys.WorldMap);
                _worldMapWindow.Closed += (sender, _) =>
                {
                    if (ReferenceEquals(_worldMapWindow, sender))
                    {
                        _worldMapWindow = null;
                    }
                };
                if (_worldClockSession?.Snapshot is { } snapshot)
                {
                    _worldMapWindow.ApplySnapshot(snapshot, _worldClockSession.IsLive);
                }

                PresentWorkspaceWindow(_worldMapWindow, activate);
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Astronomy window could not be opened. IsLunarPhase={IsLunarPhase}", isLunarPhase);
            // Only discard a window created by this attempt; a failed activation must retain an existing surface.
            try
            {
                switch (createdWindow)
                {
                    case LunarPhaseWindow lunarWindow:
                        _lunarPhaseWindow = null;
                        lunarWindow.CloseAfterFailedOpening();
                        break;
                    case WorldMapWindow mapWindow:
                        _worldMapWindow = null;
                        mapWindow.CloseAfterFailedOpening();
                        break;
                }
            }
            catch (Exception cleanupException)
            {
                _logger.LogError(cleanupException, "Failed astronomy opening could not release its window.");
            }

            if (_window is not null && Volatile.Read(ref _shutdownStarted) == 0)
            {
                await ShowWindowOpenFailureAsync(owner, isLunarPhase ? "Launcher.Moon" : "Launcher.Map");
            }
        }
        finally
        {
            if (isLunarPhase)
            {
                _lunarPhaseWindowOpening = false;
            }
            else
            {
                _worldMapWindowOpening = false;
            }
        }
    }


    /// <summary>Releases the closed clock instance and its event subscriptions.</summary>
    private void WorldClockWindow_Closed(object sender, WindowEventArgs args)
    {
        if (_worldClockWindow is not null)
        {
            _worldClockWindow.Closed -= WorldClockWindow_Closed;
            _worldClockWindow.ConfigurationRequested -= ShowWorldClockOptions;
            _worldClockWindow.AddCityRequested -= ShowClockCityPicker;
            _worldClockWindow.CelestialWindowRequested -= WorldClockWindow_CelestialWindowRequested;
            _worldClockWindow = null;
        }
    }

    #endregion
}

/// <summary>Maps Windows sign-in activation to the hidden launcher.</summary>
internal static class StartupActivationPolicy
{

    /// <summary>Marks sign-in activation for a hidden launcher while preserving other launch options.</summary>
    internal static LaunchOptions Apply(LaunchOptions options, ExtendedActivationKind kind) =>
        kind == ExtendedActivationKind.StartupTask ? options with { StartWithWindows = true } : options;
}
