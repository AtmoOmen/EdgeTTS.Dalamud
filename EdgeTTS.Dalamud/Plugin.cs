using Dalamud.Plugin;
using System.Net;
using System.Text.Json;
using EdgeTTS.Models;
using OmenTools.Dalamud;
using OmenTools.OmenService;

namespace EdgeTTS.Dalamud;

public sealed class Plugin : IAsyncDalamudPlugin
{
    private static IDalamudPluginInterface pluginInterface = null!;

    internal static PluginConfig Config { get; private set; } = null!;

    internal static EdgeTTSEngine Engine { get; private set; } = null!;

    public Plugin
    (
        IDalamudPluginInterface pi
    ) =>
        pluginInterface = pi;

    public async Task LoadAsync
    (
        CancellationToken cancellationToken
    )
    {
        await DService.InitAsync(pluginInterface, cancellationToken: cancellationToken);

        Lang.Initialize(Path.Combine(pluginInterface.AssemblyLocation.DirectoryName, "Assets", "Langs"));

        Config = await LoadConfigAsync(cancellationToken);
        LocalizationManager.Instance().LoadLanguage(Config.Language);

        Engine = new
        (
            Path.Combine(pluginInterface.GetPluginConfigDirectory(), "Cache"),
            pluginInterface.AssemblyLocation.DirectoryName,
            str => DLog.Debug(str)
        );
        ApplyEngineOptions();

        Save();

        var windowManager = WindowManager.Instance();
        windowManager.AddWindow<MainWindow>();
        windowManager.RegDrawScopes(() => FontManager.Instance().UIFont.Push());

        var commandManager = CommandManager.Instance();
        commandManager.MainCommand = new("/edgetts", new(OnCommand) { HelpMessage = Lang.Get("Command.Main.Help") });
        commandManager.AddSubCommand("speak", new(OnSpeakCommand) { HelpMessage = Lang.Get("Command.Speak.Help") });
        commandManager.AddSubCommand("stop",  new(OnStopCommand) { HelpMessage  = Lang.Get("Command.Stop.Help") });

        pluginInterface.UiBuilder.OpenConfigUi += OpenConfigUi;

        IPCAttributeRegistry.RegStaticIPCs(typeof(PluginIPC));
    }

    public async ValueTask DisposeAsync()
    {
        IPCAttributeRegistry.UnregStaticIPCs(typeof(PluginIPC));
        pluginInterface.UiBuilder.OpenConfigUi -= OpenConfigUi;
        Engine.Dispose();
        await DService.UninitAsync();
    }

    internal static void Save()
    {
        var json = JsonSerializer.Serialize(Config, JsonSerializerOptions.GetSharedIndented());
        SecureSaveHelper.Instance().WriteAllText(pluginInterface.ConfigFile.FullName, json);
    }

    private static async Task<PluginConfig> LoadConfigAsync
    (
        CancellationToken cancellationToken
    )
    {
        var configPath = pluginInterface.ConfigFile.FullName;

        if (!File.Exists(configPath))
            return new();

        try
        {
            var json = await File.ReadAllTextAsync(configPath, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<PluginConfig>(json, JsonSerializerOptions.GetShared()) ?? new();
        }
        catch (Exception ex)
        {
            DLog.Error("加载配置文件失败", ex);
            return new();
        }
    }

    internal static void ApplyEngineOptions()
    {
        Engine.SynthesisTimeout = TimeSpan.FromSeconds(Math.Clamp(Config.SynthesisTimeoutSeconds, 1, 120));
        Engine.Proxy = Config.UseProxy && TryCreateProxy(Config.ProxyAddress, out var proxy) ?
                           proxy :
                           null;
    }

    internal static bool TryCreateProxy
    (
        string         address,
        out IWebProxy? proxy
    )
    {
        proxy = null;

        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri))
            return false;

        if (!uri.Scheme.Equals("http",    StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("https",   StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("socks4",  StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("socks4a", StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("socks5",  StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.IsNullOrWhiteSpace(uri.Host))
            return false;

        proxy = new WebProxy(uri);
        return true;
    }

    internal static void Stop() =>
        Engine.Stop();

    internal static void Speak
    (
        string text
    ) =>
        Speak(text, null, null, null);

    internal static void Speak
    (
        string text,
        int?   speed,
        int?   pitch,
        int?   volume
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        Engine.Speak(text, CreateEffectiveSettings(speed, pitch, volume));
    }

    internal static Task SpeakAsync
    (
        string            text,
        CancellationToken cancellationToken
    ) =>
        SpeakAsync(text, null, null, null, cancellationToken);

    internal static async Task SpeakAsync
    (
        string            text,
        int?              speed,
        int?              pitch,
        int?              volume,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        await Engine.SpeakAsync(text, CreateEffectiveSettings(speed, pitch, volume), cancellationToken).ConfigureAwait(false);
    }

    internal static void Synthesize
    (
        string text
    ) =>
        Synthesize(text, null, null, null);

    internal static void Synthesize
    (
        string text,
        int?   speed,
        int?   pitch,
        int?   volume
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        Engine.Synthesize(text, CreateEffectiveSettings(speed, pitch, volume));
    }

    internal static Task SynthesizeAsync
    (
        string            text,
        CancellationToken cancellationToken
    ) =>
        SynthesizeAsync(text, null, null, null, cancellationToken);

    internal static Task SynthesizeAsync
    (
        string            text,
        int?              speed,
        int?              pitch,
        int?              volume,
        CancellationToken cancellationToken
    ) =>
        string.IsNullOrWhiteSpace(text) ?
            Task.CompletedTask :
            Engine.SynthesizeAsync(text, CreateEffectiveSettings(speed, pitch, volume), cancellationToken);

    private static EdgeTTSSettings CreateEffectiveSettings
    (
        int? speed,
        int? pitch,
        int? volume
    )
    {
        var settings = Config.Settings.Clone();
        settings.Speed  = Math.Clamp(speed  ?? settings.Speed,  1, 200);
        settings.Pitch  = Math.Clamp(pitch  ?? settings.Pitch,  1, 200);
        settings.Volume = Math.Clamp(volume ?? settings.Volume, 0, 100);
        return settings;
    }

    private static void OpenConfigUi()
    {
        if (WindowManager.Instance().Get<MainWindow>() is { } window)
            window.IsOpen ^= true;
    }

    private static void OnCommand
    (
        string command,
        string args
    )
    {
        args = args.Trim();

        if (!string.IsNullOrWhiteSpace(args))
        {
            Speak(args);
            return;
        }

        if (WindowManager.Instance().Get<MainWindow>() is { } window)
            window.IsOpen ^= true;
    }

    private static void OnSpeakCommand
    (
        string command,
        string args
    )
    {
        args = args.Trim();

        if (!string.IsNullOrWhiteSpace(args))
            Speak(args);
    }

    private static void OnStopCommand
    (
        string command,
        string args
    ) =>
        Stop();
}
