using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Setup;
using static ECommons.GenericHelpers;
namespace RelicTracker;

public sealed partial class PluginUI
{
    private string collectCharacterIdInput = string.Empty;
    private bool collectInputInitialized;
    private bool collectIdInvalid;

    private void DrawDisplaySettings()
    {
        BeginPanel("settings_display");
        ImGui.TextColored(HeaderColor, SetupStrings.Display);
        ImGui.Spacing();
        DrawLanguageSelector();
        var hidePhyseos = config.HidePhyseosRelics;
        if (ImGui.Checkbox(SetupStrings.HidePhyseosEurekaWeapons + "##hide_physeos", ref hidePhyseos))
        {
            config.HidePhyseosRelics = hidePhyseos;
            config.OnSettingChanged();
        }

        Tooltip(SetupStrings.PhyseosTooltip);

        DrawGrindDutySelector();
        DrawNovusStats();
        DrawLeveRetries();
        DrawRepairPercent();
        DrawDiscardJunk();
        DrawTomestoneSettings();
        DrawClearManualMarks();
        EndPanel();
    }

    private static void SettingLabel(string label)
    {
        ImGui.TextWrapped(label);
        ImGui.SetNextItemWidth(Math.Min(ImGui.GetFontSize() * 24, ImGui.GetContentRegionAvail().X - PanelPadX));
    }

    private void DrawGrindDutySelector()
    {
        if (catalog.Grind is not { Duties.Count: > 0 } grind)
        {
            return;
        }

        var current = grind.Duties.FirstOrDefault(duty => duty.Content == config.ZodiacGrindContent) ?? grind.Duties[0];
        SettingLabel(SetupStrings.ZodiacGrindDuty);
        using (var combo = ImRaii.Combo("##grind_duty", DutyName(current.Content)))
        {
            if (combo)
            {
                foreach (var duty in grind.Duties)
                {
                    if (ImGui.Selectable(DutyName(duty.Content) + "##" + duty.Content, duty == current))
                    {
                        config.ZodiacGrindContent = duty.Content;
                        config.OnSettingChanged();
                    }
                }
            }
        }

        Tooltip(SetupStrings.ZodiacGrindDutyTooltip);
    }

    private void DrawNovusStats()
    {
        SettingLabel(SetupStrings.NovusStats);
        using (var combo = ImRaii.Combo("##novus_stats", config.NovusStats.Count == 0 ? SetupStrings.NovusStatsCheapest : string.Join(", ", config.NovusStats.Select(StatName))))
        {
            if (combo)
            {
                if (ImGui.Selectable(SetupStrings.NovusStatsCheapest, config.NovusStats.Count == 0))
                {
                    config.NovusStats.Clear();
                    config.OnSettingChanged();
                }

                foreach (var stat in NovusStatChoices())
                {
                    if (ImGui.Selectable(StatName(stat) + "##" + stat, config.NovusStats.Contains(stat), ImGuiSelectableFlags.DontClosePopups))
                    {
                        if (!config.NovusStats.Remove(stat))
                        {
                            config.NovusStats.Add(stat);
                        }

                        config.OnSettingChanged();
                    }
                }
            }
        }

        Tooltip(SetupStrings.NovusStatsTooltip);
    }

    private void DrawLeveRetries()
    {
        var retries = config.LeveRetries;
        SettingLabel(SetupStrings.LeveRetries);
        if (ImGui.SliderInt("##leve_retries", ref retries, 0, 10))
        {
            config.LeveRetries = retries;
            config.OnSettingChanged();
        }

        Tooltip(SetupStrings.LeveRetriesTooltip);
    }

    private void DrawRepairPercent()
    {
        var percent = config.RepairPercent;
        SettingLabel(SetupStrings.RepairPercent);
        if (ImGui.SliderInt("##repair_percent", ref percent, 0, 99, percent == 0 ? SetupStrings.RepairNever : "%d%%", ImGuiSliderFlags.AlwaysClamp))
        {
            config.RepairPercent = percent;
            config.OnSettingChanged();
        }

        Tooltip(SetupStrings.RepairPercentTooltip);
    }

    private void DrawDiscardJunk()
    {
        var discard = config.DiscardJunk;
        if (ImGui.Checkbox(SetupStrings.DiscardJunk + "##discard_junk", ref discard))
        {
            config.DiscardJunk = discard;
            config.OnSettingChanged();
        }

        Tooltip(SetupStrings.DiscardJunkTooltip);
    }

    private void DrawTomestoneSettings()
    {
        var farm = config.FarmTomestones;
        if (ImGui.Checkbox(SetupStrings.FarmTomestones + "##farm_tomestones", ref farm))
        {
            config.FarmTomestones = farm;
            config.OnSettingChanged();
        }

        Tooltip(SetupStrings.FarmTomestonesTooltip);

        if (!farm || catalog.Tomestones is not { } farming)
        {
            return;
        }

        foreach (var (tomestone, duties) in farming.Duties)
        {
            var chosen = duties.FirstOrDefault(duty => duty.Content == config.TomestoneDuties.GetValueOrDefault(tomestone));
            SettingLabel(TomestoneName(tomestone));
            using var combo = ImRaii.Combo("##tomestone_duty" + tomestone, chosen is null ? SetupStrings.BestDutyYouCanEnter : DutyName(chosen.Content));
            if (!combo)
            {
                continue;
            }

            if (ImGui.Selectable(SetupStrings.BestDutyYouCanEnter, chosen is null))
            {
                config.TomestoneDuties.Remove(tomestone);
                config.OnSettingChanged();
            }

            foreach (var duty in duties)
            {
                if (ImGui.Selectable(Loc.Format(SetupStrings.DutyTomestonesPerRun, DutyName(duty.Content), duty.Reward) + "##" + duty.Content, duty == chosen))
                {
                    config.TomestoneDuties[tomestone] = duty.Content;
                    config.OnSettingChanged();
                }
            }
        }
    }

    private static string DutyName(uint content) => GameText.Sheet<Lumina.Excel.Sheets.ContentFinderCondition>().GetRowOrDefault(content)?.Name.ExtractText() ?? content.ToString();

    private void DrawLanguageSelector()
    {
        var languages = Localization.SupportedLanguages;
        var current = Array.FindIndex(languages, language => language.Code == config.Language);
        SettingLabel(SetupStrings.Language);
        using (var combo = ImRaii.Combo("##language", current < 0 ? SetupStrings.Automatic : LanguageLabel(languages[current])))
        {
            if (combo)
            {
                if (ImGui.Selectable(SetupStrings.Automatic, current < 0))
                {
                    SetLanguage(string.Empty);
                }

                foreach (var language in languages)
                {
                    // Dalamud only loads Korean / Chinese glyphs when Dalamud itself uses that language; without them the whole window is boxes.
                    if (CanDrawLanguage(language.Code) && ImGui.Selectable(LanguageLabel(language), language.Code == config.Language))
                    {
                        SetLanguage(language.Code);
                    }
                }
            }
        }
    }

    private static string LanguageLabel((string Code, string Name, string EnglishName) language) =>
        CanDraw(language.Name) ? language.Name : language.EnglishName;

    private void SetLanguage(string code)
    {
        config.Language = code;
        Localization.Apply();
        config.OnSettingChanged();
    }

    private static bool CanDrawLanguage(string code)
    {
        if (!CanDraw(Localization.SupportedLanguages.First(language => language.Code == code).Name))
        {
            return false;
        }

        var culture = Localization.CultureFor(code);
        foreach (var key in new[] { nameof(SetupStrings.Language), nameof(SetupStrings.Automatic) })
        {
            if (!CanDraw(SetupStrings.ResourceManager.GetString(key, culture) ?? string.Empty))
            {
                return false;
            }
        }

        return true;
    }

    private static unsafe bool CanDraw(string text)
    {
        var font = ImGui.GetFont();
        foreach (var character in text)
        {
            if (character > 0x7F && font.FindGlyphNoFallback(character) == null)
            {
                return false;
            }
        }

        return true;
    }

    // Version 1 let players tick steps by hand. Those marks still count, and this is the only way to remove them.
    private void DrawClearManualMarks()
    {
        CharacterProgress progress = config.CurrentCharacterProgress();
        int marks = progress.RelicStepDone.Count + progress.ArmorPieceDone.Count;
        if (marks == 0)
        {
            return;
        }

        ImGui.Spacing();
        bool ctrl = ImGui.GetIO().KeyCtrl;
        using (ImRaii.Disabled(!ctrl))
        {
            if (ImGui.Button(Loc.Format(SetupStrings.ClearOldManualMarks, marks) + "##clear_manual_marks"))
            {
                progress.RelicStepDone.Clear();
                progress.ArmorPieceDone.Clear();
                config.OnSettingChanged();
                config.PersistIfDirty();
                InvalidateOwnershipCache();
            }
        }

        Tooltip(SetupStrings.ManualMarksTooltip, ImGuiHoveredFlags.AllowWhenDisabled);
    }

    private void DrawCollectSettings()
    {
        BeginPanel("settings_collect");
        ImGui.TextColored(HeaderColor, SetupStrings.FfxivCollect);
        ImGui.SameLine();
        if (config.CollectCharacterId != 0)
        {
            DrawStatusChip(ffxivCollect.IsLoading ? SetupStrings.Syncing : SetupStrings.Linked, ffxivCollect.IsLoading ? StatusChipKind.Warn : StatusChipKind.Ok);
        }
        else
        {
            DrawStatusChip(SetupStrings.Off, StatusChipKind.Muted);
        }

        using (ImRaii.PushColor(ImGuiCol.Text, MutedColor))
        {
            ImGui.TextWrapped(SetupStrings.FfxivCollectDescription);
        }

        ImGui.Spacing();
        DrawCollectSection();
        EndPanel();
    }

    private void DrawCollectSection()
    {
        if (!collectInputInitialized)
        {
            collectCharacterIdInput = config.CollectCharacterId == 0
                ? string.Empty
                : config.CollectCharacterId.ToString();
            collectInputInitialized = true;
        }

        RefreshCollectIfStale();

        ImGui.SetNextItemWidth(180);
        ImGui.InputTextWithHint("##collectCharacterId", SetupStrings.CharacterId, ref collectCharacterIdInput, 32);

        ImGui.SameLine();
        bool loggedIn = CharacterScope.CurrentContentId != 0;
        using (ImRaii.Disabled(!loggedIn))
        {
            if (ImGui.Button(SetupStrings.SaveId + "##save_id"))
            {
                var input = collectCharacterIdInput.Trim();
                ulong parsed = 0;
                collectIdInvalid = input.Length > 0 && !(ulong.TryParse(input, out parsed) && parsed > 0);
                if (!collectIdInvalid)
                {
                    config.CollectCharacterId = parsed;
                    config.OnSettingChanged();
                    InvalidateOwnershipCache();
                    if (parsed != 0)
                    {
                        ffxivCollect.ForceRefresh(parsed);
                    }

                    config.PersistIfDirty();
                }
            }
        }

        if (!loggedIn && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(SetupStrings.LogInFirstFfxivCollectLinkPerCharacter);
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(config.CollectCharacterId == 0 && !MogVaultIpc.IsReady))
        {
            if (ImGui.Button(SetupStrings.Recheck + "##recheck"))
            {
                TriggerProgressRecheck();
            }
        }

        if (config.CollectCharacterId > 0)
        {
            ImGui.SameLine();
            if (ImGui.Button(SetupStrings.OpenProfile + "##open_profile"))
            {
                ShellStart($"https://ffxivcollect.com/characters/{config.CollectCharacterId}");
            }
        }

        if (collectIdInvalid)
        {
            ImGui.TextColored(WarningColor, SetupStrings.CharacterIdNumberInProfileLink);
        }

        if (ffxivCollect.IsLoading)
        {
            ImGui.TextColored(MutedColor, SetupStrings.Loading);
        }
        else if (!string.IsNullOrWhiteSpace(ffxivCollect.StatusMessage)
                 && config.CollectCharacterId != 0
                 && ffxivCollect.LastRequestedId == config.CollectCharacterId)
        {
            ImGui.TextColored(WarningColor, ffxivCollect.StatusMessage);
        }
        else if (ffxivCollect.LastRefreshUtc is { } refreshed
                 && ffxivCollect.Snapshot.CharacterId == config.CollectCharacterId)
        {
            ImGui.TextColored(
                GoodColor,
                Loc.Format(SetupStrings.RelicsFoundUpdated, ffxivCollect.Snapshot.Owned.Count, refreshed.ToLocalTime()));
        }

        if (config.CollectCharacterId == 0)
        {
            ImGui.Spacing();
            ImGui.TextWrapped(SetupStrings.FindCharacterIdUnlink);
        }
    }
}
