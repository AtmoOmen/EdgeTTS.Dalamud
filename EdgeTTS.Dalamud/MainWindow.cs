using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using EdgeTTS.Dalamud.ViewModels;

namespace EdgeTTS.Dalamud;

internal sealed class MainWindow : Window
{
    private readonly VoiceExplorerViewModel voiceVM;
    private readonly DashboardViewModel     dashboardVM;
    private readonly SettingsViewModel      settingsVM;

    public MainWindow() : base(Lang.Get("Window.Title"))
    {
        var settings = Plugin.Config.Settings;
        var engine   = Plugin.Engine;
        var save     = Plugin.Save;

        voiceVM     = new(engine, settings, save);
        dashboardVM = new(engine, settings, save);
        settingsVM  = new(engine, settings, save);

        Size          = new(800f, 650f);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        DrawHeader();

        ImGui.Spacing();

        using var tabBar = ImRaii.TabBar("EdgeTTSMainTabBar");
        if (!tabBar)
            return;

        using (var tab = ImRaii.TabItem(Lang.Get("Window.TabDashboard")))
        {
            if (tab)
                DrawDashboard();
        }

        using (var tab = ImRaii.TabItem(Lang.Get("Window.TabVoices")))
        {
            if (tab)
                DrawVoiceExplorer();
        }

        using (var tab = ImRaii.TabItem(Lang.Get("Window.TabSettings")))
        {
            if (tab)
                DrawSettings();
        }
    }

    private void DrawHeader()
    {
        if (DashboardViewModel.IsLvdouEngine)
        {
            var preset = DashboardViewModel.SelectedLvdouPreset;

            ImGui.TextUnformatted($"{Lang.Get("Window.CurrentVoice")}: ");

            ImGui.SameLine();
            ImGui.TextColored(VoiceNameColor, Lang.Get($"Lvdou.Voice.{preset.Id}"));

            ImGui.SameLine();
            ImGui.TextDisabled($"({Lang.Get("Window.LvdouBadge")})");

            ImGui.Spacing();
            ImGui.Separator();
            return;
        }

        var voice = dashboardVM.SelectedVoice;

        if (voice == null)
        {
            ImGui.TextDisabled(Lang.Get("Window.NoVoiceSelected"));
            ImGui.Separator();
            return;
        }

        ImGui.TextUnformatted($"{Lang.Get("Window.CurrentVoice")}: ");

        ImGui.SameLine();
        ImGui.TextColored(VoiceNameColor, VoiceDisplayName.Get(voice));

        ImGui.SameLine();
        ImGui.TextDisabled($"({voice.LocaleInfo.DisplayName} / {Lang.Get($"Gender.{voice.Gender}")})");

        ImGui.Spacing();
        ImGui.Separator();
    }

    private void DrawDashboard()
    {
        dashboardVM.SyncFromSettings();

        using var child = ImRaii.Child("DashboardChild", new(0f, 0f), false, ImGuiWindowFlags.NoScrollbar);
        if (!child)
            return;

        // ── 合成引擎 ──
        ImGui.TextUnformatted(Lang.Get("Window.Engine"));
        ImGui.Separator();

        var isEdge  = dashboardVM.EngineType == SynthesisEngineType.EdgeTTS;
        var isLvdou = dashboardVM.EngineType == SynthesisEngineType.Lvdou;

        if (ImGui.RadioButton(Lang.Get("Window.EngineEdgeTTS"), isEdge))
            dashboardVM.EngineType = SynthesisEngineType.EdgeTTS;

        ImGui.SameLine();

        if (ImGui.RadioButton(Lang.Get("Window.EngineLvdou"), isLvdou))
            dashboardVM.EngineType = SynthesisEngineType.Lvdou;

        ImGui.Spacing();

        // ── 基础参数 ──
        ImGui.TextUnformatted(Lang.Get("Window.VoiceOptions"));
        ImGui.Separator();

        DrawSliderWithDefault(Lang.Get("Window.Speed"),  "##SpeedSlider",  ref dashboardVM.SpeedRef,  1, 200);
        DrawSliderWithDefault(Lang.Get("Window.Pitch"),  "##PitchSlider",  ref dashboardVM.PitchRef,  1, 200);
        DrawSliderWithDefault(Lang.Get("Window.Volume"), "##VolumeSlider", ref dashboardVM.VolumeRef, 0, 100);

        ImGui.Spacing();
        ImGui.Separator();

        // ── 测试文本与播放 ──
        ImGui.TextUnformatted(Lang.Get("Window.TestText"));

        var testText = dashboardVM.TestText;

        if (ImGui.InputTextMultiline
            (
                "##EdgeTTSTestTextInput",
                ref testText,
                2048,
                new Vector2(-1f, 100f) * ImGuiHelpers.GlobalScale
            ))
            dashboardVM.TestText = testText;

        if (ImGui.Button(Lang.Get("Window.ReadTest"), new(ImGui.GetContentRegionAvail().X * 0.5f, 0f)))
            dashboardVM.SpeakTest();

        ImGui.SameLine();

        if (ImGui.Button(Lang.Get("Window.Stop"), new(ImGui.GetContentRegionAvail().X, 0f)))
            DashboardViewModel.Stop();
    }

    private void DrawVoiceExplorer()
    {
        if (VoiceExplorerViewModel.IsLvdouEngine)
        {
            DrawLvdouVoices();
            return;
        }

        voiceVM.PollRefresh();

        // 搜索栏
        var search      = voiceVM.SearchQuery;
        var buttonLabel = Lang.Get("Window.RefreshVoices");
        var buttonWidth = ImGui.CalcTextSize(buttonLabel).X + (ImGui.GetStyle().FramePadding.X * 2f);
        var searchWidth = ImGui.GetContentRegionAvail().X   - buttonWidth - ImGui.GetStyle().ItemSpacing.X;

        ImGui.SetNextItemWidth(MathF.Max(searchWidth, 120f * ImGuiHelpers.GlobalScale));

        if (ImGui.InputTextWithHint("##VoiceSearchInput", Lang.Get("Window.SearchVoice"), ref search, 256))
            voiceVM.SearchQuery = search;

        ImGui.SameLine();

        using (ImRaii.Disabled(voiceVM.IsRefreshing))
        {
            if (ImGui.Button(buttonLabel))
                voiceVM.RefreshVoices();
        }

        if (voiceVM.RefreshStatus is { Length: > 0 } status)
            ImGui.TextDisabled(status);

        ImGui.Spacing();

        // 语音树
        using var child = ImRaii.Child("VoiceTreeChild", new(0f, 0f), true);
        if (!child)
            return;

        var hasSearch = !string.IsNullOrWhiteSpace(voiceVM.SearchQuery.Trim());

        foreach (var (locale, genders) in voiceVM.GetFilteredTree())
        {
            var treeFlags = hasSearch ?
                                ImGuiTreeNodeFlags.DefaultOpen :
                                ImGuiTreeNodeFlags.None;

            using var localeNode = ImRaii.TreeNode(locale, treeFlags);
            if (!localeNode)
                continue;

            foreach (var (gender, voices) in genders)
            {
                using var genderNode = ImRaii.TreeNode($"{Lang.Get($"Gender.{gender}")}###{locale}-{gender}", treeFlags);
                if (!genderNode)
                    continue;

                foreach (var voice in voices)
                {
                    var selected  = voiceVM.IsSelected(voice.ShortName);
                    var voiceName = VoiceDisplayName.Get(voice);

                    if (ImGui.Selectable($"{voiceName}###{voice.ShortName}", selected))
                    {
                        voiceVM.SelectVoice(voice);
                        ImGui.SetScrollHereY();
                    }

                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"{voiceName}\n{voice.ShortName}\n{voice.Gender} / {voice.Locale}");
                }
            }
        }
    }

    private void DrawSettings()
    {
        using var child = ImRaii.Child("SettingsChild", new(0f, 0f), false);
        if (!child)
            return;

        // ── 音素替换 ──
        ImGui.TextUnformatted(Lang.Get("Window.PhonemeReplacements"));
        ImGui.Separator();

        var replacements = settingsVM.Replacements;

        if (replacements.Count == 0)
            ImGui.TextDisabled(Lang.Get("Window.NoReplacements"));
        else
        {
            using var table = ImRaii.Table
            (
                "EdgeTTSPhonemeTable",
                3,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit
            );

            if (table)
            {
                ImGui.TableSetupColumn(Lang.Get("Window.OriginalText"),    ImGuiTableColumnFlags.WidthStretch, 0.4f);
                ImGui.TableSetupColumn(Lang.Get("Window.ReplacementText"), ImGuiTableColumnFlags.WidthStretch, 0.4f);
                ImGui.TableSetupColumn
                (
                    "##Actions",
                    ImGuiTableColumnFlags.WidthFixed,
                    ImGui.CalcTextSize(Lang.Get("Window.Remove")).X + (20f * ImGuiHelpers.GlobalScale)
                );

                ImGui.TableHeadersRow();

                foreach (var pair in replacements.ToArray())
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(pair.Key);
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(pair.Value);
                    ImGui.TableNextColumn();

                    if (ImGui.Button($"{Lang.Get("Window.Remove")}###Remove_{pair.Key}"))
                        settingsVM.RemoveReplacement(pair.Key);
                }
            }
        }

        ImGui.Spacing();

        // 添加表单
        {
            var key   = settingsVM.ReplacementKey;
            var value = settingsVM.ReplacementValue;

            ImGui.InputTextWithHint("##ReplacementKeyInput", Lang.Get("Window.OriginalText"), ref key, 256);
            settingsVM.ReplacementKey = key;

            ImGui.SameLine();
            ImGui.InputTextWithHint("##ReplacementValueInput", Lang.Get("Window.ReplacementText"), ref value, 256);
            settingsVM.ReplacementValue = value;

            ImGui.SameLine();

            if (ImGui.Button(Lang.Get("Window.AddReplacement")))
                settingsVM.AddReplacement();
        }

        ImGui.NewLine();

        // ── 音频设备 ──
        ImGui.TextUnformatted(Lang.Get("Window.AudioDevice"));
        ImGui.Separator();

        var currentDeviceName = settingsVM.GetDeviceDisplayName(settingsVM.SelectedDeviceID);

        var refreshLabel = Lang.Get("Window.RefreshDevices");
        var refreshWidth = ImGui.CalcTextSize(refreshLabel).X + (ImGui.GetStyle().FramePadding.X * 2f);
        ImGui.SetNextItemWidth(MathF.Max(ImGui.GetContentRegionAvail().X - refreshWidth - ImGui.GetStyle().ItemSpacing.X, 120f * ImGuiHelpers.GlobalScale));

        using (var combo = ImRaii.Combo("##AudioDeviceCombo", currentDeviceName))
        {
            if (combo)
            {
                if (ImGui.Selectable(Lang.Get("Window.DefaultDevice"), settingsVM.SelectedDeviceID == -1))
                    settingsVM.SelectDevice(-1);

                foreach (var (id, device) in settingsVM.Devices)
                {
                    var label = $"{id + 1}. {device.Name}";

                    if (ImGui.Selectable(label, id == settingsVM.SelectedDeviceID))
                        settingsVM.SelectDevice(id);
                }
            }
        }

        ImGui.SameLine();

        if (ImGui.Button($"{refreshLabel}###RefreshDevices"))
            settingsVM.RefreshDevices();

        if (!DashboardViewModel.IsLvdouEngine)
        {
            ImGui.NewLine();

            ImGui.TextUnformatted(Lang.Get("Window.NetworkAndSynthesis"));
            ImGui.Separator();

            var timeout = SettingsViewModel.SynthesisTimeoutSeconds;

            if (ImGui.SliderInt($"{Lang.Get("Window.SynthesisTimeout")}###SynthesisTimeout", ref timeout, 1, 60, "%d秒"))
                SettingsViewModel.SynthesisTimeoutSeconds = timeout;

            if (ImGui.IsItemDeactivatedAfterEdit())
                settingsVM.Save();

            var useProxy = settingsVM.UseProxy;

            if (ImGui.Checkbox(Lang.Get("Window.UseProxy"), ref useProxy))
                settingsVM.UseProxy = useProxy;

            var proxyAddress = SettingsViewModel.ProxyAddress;

            using (ImRaii.Disabled(!settingsVM.UseProxy))
            {
                if (ImGui.InputTextWithHint("##ProxyAddressInput", Lang.Get("Window.ProxyAddress"), ref proxyAddress, 256))
                    SettingsViewModel.ProxyAddress = proxyAddress;
            }

            if (ImGui.IsItemDeactivatedAfterEdit())
                settingsVM.Save();

            if (!settingsVM.IsProxyAddressValid)
                ImGui.TextColored(ErrorColor, Lang.Get("Window.ProxyInvalid"));
        }

        ImGui.NewLine();

        ImGui.TextUnformatted(Lang.Get("Window.Language"));
        ImGui.Separator();

        using (var langCombo = ImRaii.Combo("##LanguageCombo", Lang.AvailableLanguages.GetValueOrDefault(Plugin.Config.Language)))
        {
            if (langCombo)
            {
                foreach (var (lang, name) in Lang.AvailableLanguages)
                {
                    if (ImGui.Selectable(name, lang == Plugin.Config.Language))
                        settingsVM.SelectLanguage(lang);
                }
            }
        }
    }

    private void DrawLvdouVoices()
    {
        ImGui.TextDisabled(Lang.Get("Lvdou.PresetHint"));
        ImGui.Spacing();

        using var child = ImRaii.Child("LvdouVoiceListChild", new(0f, 0f), true);
        if (!child)
            return;

        foreach (var preset in VoiceExplorerViewModel.LvdouPresets)
        {
            var selected = VoiceExplorerViewModel.IsLvdouSelected(preset.Id);
            var label    = Lang.Get($"Lvdou.Voice.{preset.Id}");

            if (ImGui.Selectable($"{label}###Lvdou_{preset.Id}", selected))
                voiceVM.SelectLvdouVoice(preset);

            if (ImGui.IsItemHovered())
            {
                var summary =
                    $"Pitch: {preset.PitchSemitones:+0.#;-0.#;0} st | Range: {preset.PitchRange:0.##}x | Tract: {preset.TractScale:0.##}x | Speed: {preset.SpeedScale:0.##}x";

                if (preset.CrowdCount > 1)
                    summary += $" | Crowd: {preset.CrowdCount}";

                if (preset.PlaceEffect != LvdouTTS.LvdouPlaceEffect.None)
                    summary += $" | FX: {preset.PlaceEffect}";

                ImGui.SetTooltip($"{label}\n{summary}");
            }
        }
    }

    /// <summary>
    ///     渲染带默认值标记的滑块, 变更时自动持久化
    /// </summary>
    private void DrawSliderWithDefault
    (
        string  label,
        string  id,
        ref int value,
        int     min,
        int     max
    )
    {
        if (ImGui.SliderInt($"{label}###{id}", ref value, min, max))
            dashboardVM.ApplyValues();

        if (ImGui.IsItemDeactivatedAfterEdit())
            dashboardVM.Save();

        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            dashboardVM.Reset(ref value);

        if (ImGui.IsItemHovered())
            DrawTooltipHover(Lang.Get("Window.Reset"));
    }

    private static void DrawTooltipHover
    (
        string text
    )
    {
        if (!ImGui.IsItemHovered())
            return;

        using var tooltip = ImRaii.Tooltip();
        ImGui.TextUnformatted(text);
    }

    #region 常量

    private static readonly Vector4 VoiceNameColor = new(0.529f, 0.808f, 0.980f, 1f);
    private static readonly Vector4 ErrorColor     = new(0.804f, 0.361f, 0.361f, 1f);

    #endregion
}
