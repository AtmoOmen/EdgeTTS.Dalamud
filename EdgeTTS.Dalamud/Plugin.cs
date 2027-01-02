using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dalamud.Game;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using EdgeTTS.Models;
using Lumina.Data;
using LvdouTTS;

namespace EdgeTTS.Dalamud;

public sealed class Plugin
(
    IDalamudPluginInterface pluginInterface,
    ICommandManager         commandManager,
    IClientState            clientState,
    IPluginLog              pluginLog
) : IAsyncDalamudPlugin
{
    private static readonly Lock SaveLock = new();

    private static IDalamudPluginInterface? ActivePluginInterface;
    private static IPluginLog?              ActivePluginLog;

    private readonly WindowSystem windowSystem = new("EdgeTTS.Dalamud");

    private MainWindow? mainWindow;
    private PluginIPC?  ipc;

    internal static PluginConfig Config { get; private set; } = null!;

    internal static EdgeTTSEngine Engine { get; private set; } = null!;

    internal static LvdouTTSEngine LvdouEngine { get; private set; } = null!;

    public async Task LoadAsync
    (
        CancellationToken cancellationToken
    )
    {
        ActivePluginInterface = pluginInterface;
        ActivePluginLog       = pluginLog;

        var assemblyDir = pluginInterface.AssemblyLocation.DirectoryName ?? AppContext.BaseDirectory;

        Lang.Initialize(Path.Combine(assemblyDir, "Assets", "Langs"), pluginLog);

        Config = await LoadConfigAsync(cancellationToken).ConfigureAwait(false);
        Lang.LoadLanguage(Config.Language);

        Engine = new
        (
            Path.Combine(pluginInterface.GetPluginConfigDirectory(), "Cache"),
            assemblyDir,
            str => pluginLog.Debug(str)
        );
        ApplyEngineOptions();

        LvdouEngine = new(str => pluginLog.Debug(str));

        if (Config.EngineType == SynthesisEngineType.Lvdou)
            _ = Task.Run(() => LvdouEngine.WarmUp(), cancellationToken);

        Save();

        mainWindow = new();
        windowSystem.AddWindow(mainWindow);

        pluginInterface.UiBuilder.Draw         += windowSystem.Draw;
        pluginInterface.UiBuilder.OpenConfigUi += OpenConfigUi;

        commandManager.AddHandler(MAIN_COMMAND, new(OnCommand) { HelpMessage = Lang.Get("Command.Main.Help") });

        ipc = new(pluginInterface);
    }

    public ValueTask DisposeAsync()
    {
        ipc?.Dispose();
        ipc = null;

        commandManager.RemoveHandler(MAIN_COMMAND);

        pluginInterface.UiBuilder.OpenConfigUi -= OpenConfigUi;
        pluginInterface.UiBuilder.Draw         -= windowSystem.Draw;

        windowSystem.RemoveAllWindows();
        mainWindow = null;

        Engine.Dispose();
        LvdouEngine.Dispose();

        ActivePluginInterface = null;
        ActivePluginLog       = null;

        return ValueTask.CompletedTask;
    }

    internal static void Save()
    {
        if (ActivePluginInterface == null)
            return;

        var configPath = ActivePluginInterface.ConfigFile.FullName;
        var json       = JsonSerializer.Serialize(Config, JSONOptions);

        lock (SaveLock)
        {
            try
            {
                var directory = Path.GetDirectoryName(configPath);

                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                var tempPath = $"{configPath}.tmp";
                File.WriteAllText(tempPath, json, UTF8NoBOM);
                File.Move(tempPath, configPath, true);
            }
            catch (Exception ex)
            {
                ActivePluginLog?.Error(ex, "保存配置文件失败");
            }
        }
    }

    private async Task<PluginConfig> LoadConfigAsync
    (
        CancellationToken cancellationToken
    )
    {
        var configPath = pluginInterface.ConfigFile.FullName;

        if (!File.Exists(configPath))
            return CreateDefaultConfig();

        try
        {
            var json = await File.ReadAllTextAsync(configPath, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<PluginConfig>(json, JSONOptions) ?? CreateDefaultConfig();
        }
        catch (Exception ex)
        {
            pluginLog.Error(ex, "加载配置文件失败");
            return CreateDefaultConfig();
        }
    }

    private PluginConfig CreateDefaultConfig() =>
        new()
        {
            Language = MapClientLanguage(clientState.ClientLanguage)
        };

    private static Language MapClientLanguage
    (
        ClientLanguage clientLanguage
    ) =>
        clientLanguage switch
        {
            ClientLanguage.Japanese => Language.Japanese,
            ClientLanguage.English  => Language.English,
            ClientLanguage.German   => Language.German,
            ClientLanguage.French   => Language.French,
            _                       => Language.ChineseSimplified
        };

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

    internal static void Stop()
    {
        Engine.Stop();
        LvdouEngine.Stop();
    }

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

        var settings = CreateEffectiveSettings(speed, pitch, volume);

        if (Config.EngineType == SynthesisEngineType.Lvdou)
        {
            LvdouEngine.Speak
            (
                text,
                Config.LvdouVoice,
                settings.Speed,
                settings.Pitch,
                settings.Volume,
                settings.DeviceID,
                settings.PhonemeReplacements
            );
            return;
        }

        Engine.Speak(text, settings);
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

        var settings = CreateEffectiveSettings(speed, pitch, volume);

        if (Config.EngineType == SynthesisEngineType.Lvdou)
        {
            await LvdouEngine.SpeakAsync
            (
                text,
                Config.LvdouVoice,
                settings.Speed,
                settings.Pitch,
                settings.Volume,
                settings.DeviceID,
                settings.PhonemeReplacements,
                cancellationToken
            ).ConfigureAwait(false);
            return;
        }

        await Engine.SpeakAsync(text, settings, cancellationToken).ConfigureAwait(false);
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

        if (Config.EngineType == SynthesisEngineType.Lvdou)
        {
            _ = Task.Run(() => LvdouEngine.WarmUp());
            return;
        }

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
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return Task.CompletedTask;

        return Config.EngineType == SynthesisEngineType.Lvdou ?
                   Task.Run(() => LvdouEngine.WarmUp(), cancellationToken) :
                   Engine.SynthesizeAsync(text, CreateEffectiveSettings(speed, pitch, volume), cancellationToken);
    }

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

    private void OpenConfigUi() =>
        mainWindow?.IsOpen ^= true;

    private void OnCommand
    (
        string command,
        string args
    )
    {
        args = args.Trim();

        if (string.IsNullOrWhiteSpace(args))
        {
            OpenConfigUi();
            return;
        }

        var separatorIndex = args.IndexOf(' ');
        var subCommand = separatorIndex < 0 ?
                             args :
                             args[..separatorIndex];
        var remainder = separatorIndex < 0 ?
                            string.Empty :
                            args[(separatorIndex + 1)..].Trim();

        if (subCommand.Equals("stop", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(remainder))
        {
            Stop();
            return;
        }

        if (subCommand.Equals("speak", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(remainder))
                Speak(remainder);

            return;
        }

        Speak(args);
    }

    #region 常量

    private const string MAIN_COMMAND = "/edgetts";

    private static readonly UTF8Encoding UTF8NoBOM = new(false);

    private static readonly JsonSerializerOptions JSONOptions = new()
    {
        IncludeFields               = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas         = true,
        ReadCommentHandling         = JsonCommentHandling.Skip,
        Encoder                     = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NumberHandling              = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        WriteIndented               = true
    };

    #endregion
}
