using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using EdgeTTS.Dalamud.Audio;
using EdgeTTS.Dalamud.Text;
using EdgeTTS.Dalamud.ViewModels;
using LvdouTTS;

namespace EdgeTTS.Dalamud;

internal sealed class MainWindow : Window
{
    private readonly VoiceExplorerViewModel voiceVM;
    private readonly DashboardViewModel     dashboardVM;
    private readonly SettingsViewModel      settingsVM;

    public MainWindow() : base(Lang.Get("Window.Title"))
    {
        var speech = Plugin.Speech;
        var config = Plugin.Config;
        var save   = Plugin.Save;

        dashboardVM = new(speech, config, save);
        voiceVM     = new(speech, config, save);
        settingsVM  = new(speech, config, save, dashboardVM.InvalidatePreview);

        Size          = new(820f, 700f);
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
        if (dashboardVM.IsLvdouEngine)
        {
            var preset = dashboardVM.SelectedLvdouPreset;

            ImGui.TextUnformatted($"{Lang.Get("Window.CurrentVoice")}: ");

            ImGui.SameLine();
            ImGui.TextColored(VoiceNameColor, Lang.Get($"Lvdou.Voice.{preset.ID}"));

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
        dashboardVM.SyncFromConfig();

        using var child = ImRaii.Child("DashboardChild", new(0f, 0f), false);
        if (!child)
            return;

        // ── 合成引擎 ──
        ImGui.TextUnformatted(Lang.Get("Window.Engine"));
        ImGui.Separator();

        if (ImGui.RadioButton(Lang.Get("Window.EngineEdgeTTS"), dashboardVM.EngineType == SynthesisEngineType.EdgeTTS))
            dashboardVM.EngineType = SynthesisEngineType.EdgeTTS;

        ImGui.SameLine();

        if (ImGui.RadioButton(Lang.Get("Window.EngineLvdou"), dashboardVM.EngineType == SynthesisEngineType.Lvdou))
            dashboardVM.EngineType = SynthesisEngineType.Lvdou;

        ImGui.Spacing();

        // ── 播报模式 ──
        ImGui.TextUnformatted(Lang.Get("Window.PlaybackMode"));
        ImGui.Separator();

        if (ImGui.RadioButton(Lang.Get("Window.PlaybackInterrupt"), dashboardVM.PlaybackMode == PlaybackMode.Interrupt))
            dashboardVM.PlaybackMode = PlaybackMode.Interrupt;

        ImGui.SameLine();

        if (ImGui.RadioButton(Lang.Get("Window.PlaybackQueue"), dashboardVM.PlaybackMode == PlaybackMode.Queue))
            dashboardVM.PlaybackMode = PlaybackMode.Queue;

        ImGui.SameLine();

        if (ImGui.RadioButton(Lang.Get("Window.PlaybackOverlay"), dashboardVM.PlaybackMode == PlaybackMode.Overlay))
            dashboardVM.PlaybackMode = PlaybackMode.Overlay;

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
                new Vector2(-1f, 96f) * ImGuiHelpers.GlobalScale
            ))
            dashboardVM.TestText = testText;

        if (ImGui.Button(Lang.Get("Window.ReadTest"), new(ImGui.GetContentRegionAvail().X * 0.5f, 0f)))
            dashboardVM.SpeakTest();

        ImGui.SameLine();

        if (ImGui.Button(Lang.Get("Window.Stop"), new(ImGui.GetContentRegionAvail().X, 0f)))
            dashboardVM.Stop();

        ImGui.Spacing();
        DrawPreview();
    }

    private void DrawPreview()
    {
        var preview = dashboardVM.GetPreview();

        ImGui.TextUnformatted(Lang.Get("Window.Preview"));
        ImGui.Separator();

        var engineLabel = preview.EffectiveEngine == SynthesisEngineType.Lvdou ?
                              Lang.Get("Window.EngineLvdou") :
                              Lang.Get("Window.EngineEdgeTTS");

        ImGui.TextDisabled($"{Lang.Get("Window.PreviewEngine")}: ");
        ImGui.SameLine();
        ImGui.TextUnformatted(engineLabel);

        if (preview.UsedFallback)
        {
            ImGui.SameLine();
            ImGui.TextColored(WarningColor, $"({Lang.Get("Window.PreviewFallback")})");
        }

        if (!string.IsNullOrEmpty(preview.PreprocessedText))
        {
            ImGui.TextDisabled($"{Lang.Get("Window.PreviewText")}:");
            ImGui.TextWrapped(preview.PreprocessedText);
        }

        if (preview.PinyinSentences.Count > 0)
        {
            ImGui.TextDisabled($"{Lang.Get("Window.PreviewPinyin")}:");

            using var box = ImRaii.Child("PreviewPinyinChild", new Vector2(-1f, 110f) * ImGuiHelpers.GlobalScale, true);

            if (box)
            {
                foreach (var line in preview.PinyinSentences)
                    ImGui.TextWrapped(line);
            }
        }

        if (preview.Warnings.Count > 0)
        {
            ImGui.TextColored(WarningColor, $"{Lang.Get("Window.PreviewWarnings")}:");

            foreach (var warning in preview.Warnings)
                ImGui.TextColored(WarningColor, $"• {warning}");
        }
    }

    private void DrawVoiceExplorer()
    {
        if (voiceVM.IsLvdouEngine)
        {
            DrawLvdouVoices();
            return;
        }

        voiceVM.PollRefresh();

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

        // ── 发音规则 ──
        ImGui.TextUnformatted(Lang.Get("Window.PhonemeReplacements"));
        ImGui.Separator();

        var builtInEnabled = settingsVM.EnableBuiltInFF14Lexicon;

        if (ImGui.Checkbox(Lang.Get("Window.BuiltInFF14Lexicon"), ref builtInEnabled))
            settingsVM.EnableBuiltInFF14Lexicon = builtInEnabled;

        ImGui.Spacing();

        var rules = settingsVM.CustomRules;

        if (rules.Count == 0)
            ImGui.TextDisabled(Lang.Get("Window.NoReplacements"));
        else
        {
            using var table = ImRaii.Table
            (
                "EdgeTTSPhonemeTable",
                5,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit
            );

            if (table)
            {
                ImGui.TableSetupColumn("##Enabled",                        ImGuiTableColumnFlags.WidthFixed,   34f * ImGuiHelpers.GlobalScale);
                ImGui.TableSetupColumn(Lang.Get("Window.RuleKind"),        ImGuiTableColumnFlags.WidthFixed,   90f * ImGuiHelpers.GlobalScale);
                ImGui.TableSetupColumn(Lang.Get("Window.OriginalText"),    ImGuiTableColumnFlags.WidthStretch, 0.4f);
                ImGui.TableSetupColumn(Lang.Get("Window.ReplacementText"), ImGuiTableColumnFlags.WidthStretch, 0.45f);
                ImGui.TableSetupColumn
                (
                    "##Actions",
                    ImGuiTableColumnFlags.WidthFixed,
                    ImGui.CalcTextSize(Lang.Get("Window.Remove")).X + (20f * ImGuiHelpers.GlobalScale)
                );

                ImGui.TableHeadersRow();

                var removeIndex = -1;

                for (var i = 0; i < rules.Count; i++)
                {
                    var rule = rules[i];
                    ImGui.PushID(i);

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();

                    var enabled = rule.Enabled;

                    if (ImGui.Checkbox("##RuleEnabled", ref enabled))
                    {
                        rule.Enabled = enabled;
                        settingsVM.NotifyRuleChanged();
                    }

                    ImGui.TableNextColumn();
                    DrawRuleKindCombo
                    (
                        "##RuleKind",
                        rule.Kind,
                        selected =>
                        {
                            rule.Kind = selected;
                            settingsVM.NotifyRuleChanged();
                        }
                    );

                    ImGui.TableNextColumn();
                    var pattern = rule.Pattern;
                    ImGui.SetNextItemWidth(-1f);

                    if (ImGui.InputText("##RulePattern", ref pattern, 256))
                        rule.Pattern = pattern;

                    if (ImGui.IsItemDeactivatedAfterEdit())
                        settingsVM.NotifyRuleChanged();

                    ImGui.TableNextColumn();
                    var replacement = rule.Replacement;
                    ImGui.SetNextItemWidth(-1f);

                    if (ImGui.InputText("##RuleReplacement", ref replacement, 256))
                        rule.Replacement = replacement;

                    if (ImGui.IsItemDeactivatedAfterEdit())
                        settingsVM.NotifyRuleChanged();

                    ImGui.TableNextColumn();

                    if (ImGui.Button(Lang.Get("Window.Remove")))
                        removeIndex = i;

                    ImGui.PopID();
                }

                if (removeIndex >= 0)
                    settingsVM.RemoveReplacementAt(removeIndex);
            }
        }

        ImGui.Spacing();

        // 新增表单
        {
            var kind  = settingsVM.ReplacementKind;
            var key   = settingsVM.ReplacementKey;
            var value = settingsVM.ReplacementValue;

            ImGui.SetNextItemWidth(90f * ImGuiHelpers.GlobalScale);
            DrawRuleKindCombo("##NewRuleKind", kind, selected => settingsVM.ReplacementKind = selected);

            ImGui.SameLine();
            ImGui.SetNextItemWidth(160f * ImGuiHelpers.GlobalScale);
            ImGui.InputTextWithHint("##ReplacementKeyInput", Lang.Get("Window.OriginalText"), ref key, 256);
            settingsVM.ReplacementKey = key;

            ImGui.SameLine();
            var valueHint = kind == ReplacementRuleKind.Pinyin ?
                                Lang.Get("Window.PinyinHint") :
                                Lang.Get("Window.ReplacementText");
            var addLabel = Lang.Get("Window.AddReplacement");
            var addWidth = ImGui.CalcTextSize(addLabel).X + (ImGui.GetStyle().FramePadding.X * 2f);
            ImGui.SetNextItemWidth(MathF.Max(ImGui.GetContentRegionAvail().X - addWidth - ImGui.GetStyle().ItemSpacing.X, 140f * ImGuiHelpers.GlobalScale));
            ImGui.InputTextWithHint("##ReplacementValueInput", valueHint, ref value, 256);
            settingsVM.ReplacementValue = value;

            ImGui.SameLine();

            using (ImRaii.Disabled(!settingsVM.CanAddReplacement))
            {
                if (ImGui.Button(addLabel))
                    settingsVM.AddReplacement();
            }

            if (settingsVM.IsPinyinInputInvalid)
                ImGui.TextColored(ErrorColor, Lang.Get("Window.PinyinInvalid"));
        }

        ImGui.NewLine();

        // ── 音频设备 ──
        ImGui.TextUnformatted(Lang.Get("Window.AudioDevice"));
        ImGui.Separator();

        var currentDeviceName = settingsVM.GetDeviceDisplayName(settingsVM.SelectedDeviceID);
        var refreshLabel      = Lang.Get("Window.RefreshDevices");
        var refreshWidth      = ImGui.CalcTextSize(refreshLabel).X + (ImGui.GetStyle().FramePadding.X * 2f);
        ImGui.SetNextItemWidth(MathF.Max(ImGui.GetContentRegionAvail().X - refreshWidth - ImGui.GetStyle().ItemSpacing.X, 120f * ImGuiHelpers.GlobalScale));

        using (var combo = ImRaii.Combo("##AudioDeviceCombo", currentDeviceName))
        {
            if (combo)
            {
                if (ImGui.Selectable(Lang.Get("Window.DefaultDevice"), string.IsNullOrEmpty(settingsVM.SelectedDeviceID)))
                    settingsVM.SelectDevice(string.Empty);

                foreach (var device in settingsVM.Devices)
                {
                    var selected = string.Equals(device.ID, settingsVM.SelectedDeviceID, StringComparison.OrdinalIgnoreCase);

                    if (ImGui.Selectable($"{device.Name}###Dev_{device.ID}", selected))
                        settingsVM.SelectDevice(device.ID);
                }
            }
        }

        ImGui.SameLine();

        if (ImGui.Button($"{refreshLabel}###RefreshDevices"))
            settingsVM.RefreshDevices();

        ImGui.NewLine();

        // ── 绿豆本地设置 ──
        ImGui.TextUnformatted(Lang.Get("Window.EngineLvdou"));
        ImGui.Separator();

        var fallback = settingsVM.LvdouFallbackToEdgeTTS;

        if (ImGui.Checkbox(Lang.Get("Window.LvdouFallback"), ref fallback))
            settingsVM.LvdouFallbackToEdgeTTS = fallback;

        if (ImGui.Button(Lang.Get("Window.ClearLvdouCache")))
            settingsVM.ClearLvdouCache();

        ImGui.NewLine();

        // ── 网络与缓存（EdgeTTS） ──
        ImGui.TextUnformatted(Lang.Get("Window.NetworkAndSynthesis"));
        ImGui.Separator();

        var timeout = settingsVM.SynthesisTimeoutSeconds;

        if (ImGui.SliderInt($"{Lang.Get("Window.SynthesisTimeout")}###SynthesisTimeout", ref timeout, 1, 60, "%d秒"))
            settingsVM.SynthesisTimeoutSeconds = timeout;

        if (ImGui.IsItemDeactivatedAfterEdit())
            settingsVM.Save();

        var maxCache = settingsVM.MaxCacheSizeMB;

        if (ImGui.SliderInt
            (
                $"{Lang.Get("Window.MaxCacheSize")}###MaxCacheSize",
                ref maxCache,
                0,
                1024,
                maxCache == 0 ?
                    Lang.Get("Window.Unlimited") :
                    "%d MB"
            ))
            settingsVM.MaxCacheSizeMB = maxCache;

        if (ImGui.IsItemDeactivatedAfterEdit())
            settingsVM.Save();

        if (ImGui.Button(Lang.Get("Window.ClearEdgeCache")))
            settingsVM.ClearEdgeCache();

        if (settingsVM.CacheStatus is { Length: > 0 } cacheStatus)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(cacheStatus);
        }

        var useProxy = settingsVM.UseProxy;

        if (ImGui.Checkbox(Lang.Get("Window.UseProxy"), ref useProxy))
            settingsVM.UseProxy = useProxy;

        var proxyAddress = settingsVM.ProxyAddress;

        using (ImRaii.Disabled(!settingsVM.UseProxy))
        {
            if (ImGui.InputTextWithHint("##ProxyAddressInput", Lang.Get("Window.ProxyAddress"), ref proxyAddress, 256))
                settingsVM.ProxyAddress = proxyAddress;
        }

        if (ImGui.IsItemDeactivatedAfterEdit())
            settingsVM.Save();

        if (!settingsVM.IsProxyAddressValid)
            ImGui.TextColored(ErrorColor, Lang.Get("Window.ProxyInvalid"));

        ImGui.NewLine();

        ImGui.TextUnformatted(Lang.Get("Window.Language"));
        ImGui.Separator();

        using (var langCombo = ImRaii.Combo("##LanguageCombo", Lang.AvailableLanguages.GetValueOrDefault(settingsVM.SelectedLanguage)))
        {
            if (langCombo)
            {
                foreach (var (lang, name) in Lang.AvailableLanguages)
                {
                    if (ImGui.Selectable(name, lang == settingsVM.SelectedLanguage))
                        settingsVM.SelectLanguage(lang);
                }
            }
        }
    }

    private static void DrawRuleKindCombo
    (
        string                      id,
        ReplacementRuleKind         current,
        Action<ReplacementRuleKind> onSelected
    )
    {
        var label = current == ReplacementRuleKind.Pinyin ?
                        Lang.Get("Window.RuleKindPinyin") :
                        Lang.Get("Window.RuleKindText");

        using var combo = ImRaii.Combo(id, label);
        if (!combo)
            return;

        if (ImGui.Selectable(Lang.Get("Window.RuleKindText"), current == ReplacementRuleKind.Text))
            onSelected(ReplacementRuleKind.Text);

        if (ImGui.Selectable(Lang.Get("Window.RuleKindPinyin"), current == ReplacementRuleKind.Pinyin))
            onSelected(ReplacementRuleKind.Pinyin);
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
            var selected = voiceVM.IsLvdouSelected(preset.ID);
            var label    = Lang.Get($"Lvdou.Voice.{preset.ID}");

            if (ImGui.Selectable($"{label}###Lvdou_{preset.ID}", selected))
                voiceVM.SelectLvdouVoice(preset);

            if (ImGui.IsItemHovered())
            {
                var summary =
                    $"Pitch: {preset.PitchSemitones:+0.#;-0.#;0} st | Range: {preset.PitchRange:0.##}x | Tract: {preset.TractScale:0.##}x | Speed: {preset.SpeedScale:0.##}x";

                if (preset.CrowdCount > 1)
                    summary += $" | Crowd: {preset.CrowdCount}";

                if (preset.PlaceEffect != LvdouPlaceEffect.None)
                    summary += $" | FX: {preset.PlaceEffect}";

                ImGui.SetTooltip($"{label}\n{summary}");
            }
        }
    }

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
    private static readonly Vector4 WarningColor   = new(0.957f, 0.761f, 0.275f, 1f);
    private static readonly Vector4 ErrorColor     = new(0.804f, 0.361f, 0.361f, 1f);

    #endregion
}
