using Dalamud.Plugin;

namespace EdgeTTS.Dalamud;

internal sealed class PluginIPC : IDisposable
{
    private readonly List<Action> unregisterActions = [];

    public PluginIPC
    (
        IDalamudPluginInterface pluginInterface
    )
    {
        var speak = pluginInterface.GetIpcProvider<string, object>("EdgeTTS.Speak");
        speak.RegisterAction(Plugin.Speak);
        unregisterActions.Add(speak.UnregisterAction);

        var speakWithOptions = pluginInterface.GetIpcProvider<string, object?, object?, object?, object>("EdgeTTS.SpeakWithOptions");
        speakWithOptions.RegisterAction((text, speed, pitch, volume) => Plugin.Speak(text, ToOption(speed), ToOption(pitch), ToOption(volume)));
        unregisterActions.Add(speakWithOptions.UnregisterAction);

        var speakAsync = pluginInterface.GetIpcProvider<string, CancellationToken, Task>("EdgeTTS.SpeakAsync");
        speakAsync.RegisterFunc(Plugin.SpeakAsync);
        unregisterActions.Add(speakAsync.UnregisterFunc);

        var speakWithOptionsAsync = pluginInterface.GetIpcProvider<string, object?, object?, object?, CancellationToken, Task>("EdgeTTS.SpeakWithOptionsAsync");
        speakWithOptionsAsync.RegisterFunc
        ((text, speed, pitch, volume, cancellationToken) =>
             Plugin.SpeakAsync(text, ToOption(speed), ToOption(pitch), ToOption(volume), cancellationToken)
        );
        unregisterActions.Add(speakWithOptionsAsync.UnregisterFunc);

        var synthesize = pluginInterface.GetIpcProvider<string, object>("EdgeTTS.Synthesize");
        synthesize.RegisterAction(Plugin.Synthesize);
        unregisterActions.Add(synthesize.UnregisterAction);

        var synthesizeWithOptions = pluginInterface.GetIpcProvider<string, object?, object?, object?, object>("EdgeTTS.SynthesizeWithOptions");
        synthesizeWithOptions.RegisterAction((text, speed, pitch, volume) => Plugin.Synthesize(text, ToOption(speed), ToOption(pitch), ToOption(volume)));
        unregisterActions.Add(synthesizeWithOptions.UnregisterAction);

        var synthesizeAsync = pluginInterface.GetIpcProvider<string, CancellationToken, Task>("EdgeTTS.SynthesizeAsync");
        synthesizeAsync.RegisterFunc(Plugin.SynthesizeAsync);
        unregisterActions.Add(synthesizeAsync.UnregisterFunc);

        var synthesizeWithOptionsAsync = pluginInterface.GetIpcProvider<string, object?, object?, object?, CancellationToken, Task>
            ("EdgeTTS.SynthesizeWithOptionsAsync");
        synthesizeWithOptionsAsync.RegisterFunc
        ((text, speed, pitch, volume, cancellationToken) =>
             Plugin.SynthesizeAsync(text, ToOption(speed), ToOption(pitch), ToOption(volume), cancellationToken)
        );
        unregisterActions.Add(synthesizeWithOptionsAsync.UnregisterFunc);

        var stop = pluginInterface.GetIpcProvider<object>("EdgeTTS.Stop");
        stop.RegisterAction(Plugin.Stop);
        unregisterActions.Add(stop.UnregisterAction);
    }

    public void Dispose()
    {
        foreach (var unregister in unregisterActions)
        {
            try
            {
                unregister();
            }
            catch
            {
                // ignored
            }
        }

        unregisterActions.Clear();
    }

    private static int? ToOption
    (
        object? value
    ) =>
        value as int?;
}
