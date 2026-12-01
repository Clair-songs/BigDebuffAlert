using System;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace BigDebuffAlert;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/bigdebuffalert";
    private const string ShortCommand = "/bdalert";

    [PluginService] public static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] public static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] public static IClientState ClientState { get; private set; } = null!;
    [PluginService] public static IDataManager DataManager { get; private set; } = null!;
    [PluginService] public static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] public static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] public static IPluginLog Log { get; private set; } = null!;

    public Configuration Config { get; }
    public AlertSound Sound { get; } = new();
    public DotWatcher Watcher { get; } = new();

    private readonly IconScaler scaler = new();
    private readonly WindowSystem windows = new("BigDebuffAlert");
    private readonly ConfigWindow configWindow;
    private DateTime nextPluginCheck = DateTime.MinValue;

    /// <summary>True while BigPlayerDebuffs is loaded; then our icon scaling waits so the two don't fight.</summary>
    public bool OtherScalerLoaded { get; private set; }

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Config.Migrate())
            Config.Save();

        configWindow = new ConfigWindow(this);
        windows.AddWindow(configWindow);

        var info = new CommandInfo((_, _) => configWindow.Toggle()) { HelpMessage = "Open the BigDebuffAlert settings." };
        CommandManager.AddHandler(Command, info);
        CommandManager.AddHandler(ShortCommand, new CommandInfo((_, _) => configWindow.Toggle()) { ShowInHelp = false });

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenConfigUi += configWindow.Toggle;
        PluginInterface.UiBuilder.OpenMainUi += configWindow.Toggle;
        Framework.Update += OnUpdate;
    }

    private void OnUpdate(IFramework framework)
    {
        try
        {
            var now = DateTime.UtcNow;
            if (now >= nextPluginCheck)
            {
                OtherScalerLoaded = PluginInterface.InstalledPlugins.Any(p => p.IsLoaded && p.InternalName == "BigPlayerDebuffs");
                nextPluginCheck = now.AddSeconds(5);
            }

            scaler.Update(Config, OtherScalerLoaded);
            Watcher.Update(Config, Sound);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "BigDebuffAlert update failed");
        }
    }

    public void Dispose()
    {
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= configWindow.Toggle;
        PluginInterface.UiBuilder.OpenMainUi -= configWindow.Toggle;
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(ShortCommand);
        windows.RemoveAllWindows();

        // Put the target bar back the way the game had it (unless BigPlayerDebuffs owns it).
        if (!OtherScalerLoaded) scaler.Dispose();
        Sound.Dispose();
    }
}
