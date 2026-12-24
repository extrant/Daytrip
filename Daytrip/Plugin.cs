using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace Daytrip;

public sealed class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface _pi;
    private readonly IFramework _framework;
    private readonly GameCalls _game;
    private readonly Walking _walking;
    private readonly Sky _sky;
    private readonly Hazards _hazards;
    private readonly Seasons _seasons;
    private readonly Music _music;
    private readonly Settings _settings;
    private readonly NetworkGuard _guard;
    private readonly StepLog _log;
    private readonly OfflineSession _session;
    private readonly WindowSystem _windows = new("Daytrip");
    private readonly MainWindow _window;
    private readonly INotificationManager _notifications;
    private bool _wasAtTitle;

    public Plugin(IDalamudPluginInterface pi, IFramework framework, IClientState clientState, ICondition condition, IDataManager data,
        ITextureProvider textures, ITextureReadbackProvider readback, IPluginLog pluginLog, INotificationManager notifications, ISigScanner scanner, IGameInteropProvider interop)
    {
        _pi = pi;
        _framework = framework;
        _notifications = notifications;
        var settings = _settings = Settings.Load(pi);
        _game = new GameCalls(scanner, interop);
        _walking = new Walking(settings, scanner, interop);
        _guard = new NetworkGuard(interop);
        _log = new StepLog(pi.ConfigDirectory.FullName);
        _hazards = new Hazards(scanner, interop);
        var places = new Places(data);
        var travel = new Travel();
        var sky = _sky = new Sky(scanner, interop);
        _seasons = new Seasons(data);
        _music = new Music(pi.AssemblyLocation.DirectoryName!, pluginLog);
        var (scenes, scenery, pets) = (new SceneFiles(data), new Scenery(), new Pets(data, clientState, settings));
        _session = new OfflineSession(_game, _guard, places, travel, _walking, _hazards, sky, _seasons, scenes, scenery, pets, settings, data, clientState, condition, _log);
        _session.Resume();

        Ui.Load(pi.UiBuilder);
        var shots = new Shots(framework, textures, readback, pluginLog, settings, pi.ConfigDirectory.FullName);
        var photos = new Photos(textures, shots);
        var mapPage = new MapPage(_session, travel, data, textures, clientState);
        var mapWindow = new MapWindow(_session, mapPage, settings);
        _window = new MainWindow(_session, places, photos, _guard, travel, clientState, pets,
            new PlacesPage(_session, places, photos, settings, clientState), mapPage, new SpotsPage(_session, travel, places, photos, shots, settings, clientState),
            new MovePage(_session, travel, settings), new SkyPage(_session, sky, _seasons, _music, scenes, places, settings, clientState, data, photos),
            new ScenePage(_session, travel, scenes, scenery, sky, places, clientState), new PetsPage(_session, pets, photos), mapWindow);
        _windows.AddWindow(_window);
        _windows.AddWindow(mapWindow);
        pi.UiBuilder.DisableGposeUiHide = true;
        pi.UiBuilder.Draw += _windows.Draw;
        pi.UiBuilder.OpenMainUi += OpenWindow;
        framework.Update += OnUpdate;
        if (pi.InstalledPlugins.Any(p => p is { InternalName: Settings.FormerName, IsLoaded: true }))
            notifications.AddNotification(new Notification { Title = "一日游", Content = "旧版 OfflineGPose 还开着。请在插件列表里停用它，两个一起开会互相干扰。", Type = NotificationType.Warning });
    }

    private void OpenWindow()
    {
        _window.IsOpen = true;
        if (!_window.DrawConditions()) _notifications.AddNotification(new Notification { Title = "一日游", Content = "只在标题界面能用。正常登录时它是停用的。", Type = NotificationType.Info });
    }

    private void OnUpdate(IFramework framework)
    {
        _session.Tick();
        _music.Tick(_session.CanRetry && _settings.Music && _seasons.Chosen == Seasons.Starlight);
        // 每次来到标题界面都重新打开；开始离线后要靠它关游戏，一直开着
        var atTitle = _session.AtTitle;
        if (_session.Touched || atTitle && !_wasAtTitle) _window.IsOpen = true;
        _wasAtTitle = atTitle;
    }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        _pi.UiBuilder.Draw -= _windows.Draw;
        _pi.UiBuilder.OpenMainUi -= OpenWindow;
        _windows.RemoveAllWindows();
        Ui.Unload();
        // 离线期间不管因为什么卸载，网络都不能松开
        if (_guard.Active) NetworkHold.Install();
        _guard.Dispose();
        _walking.Dispose();
        _hazards.Dispose();
        _music.Dispose();
        _sky.Dispose();
        _game.Dispose();
        _log.Dispose();
    }
}
