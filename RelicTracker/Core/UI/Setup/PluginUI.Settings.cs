using Genesis;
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
        DrawHelpers();
        using (Widgets.Card(SetupStrings.SectionGeneral))
        {
            DrawLanguageSelector();
            var hidePhyseos = config.HidePhyseosRelics;
            if (Widgets.SwitchRow(SetupStrings.HidePhyseosEurekaWeapons, ref hidePhyseos, SetupStrings.PhyseosTooltip))
            {
                config.HidePhyseosRelics = hidePhyseos;
                config.OnSettingChanged();
            }

            var dalamudTheme = config.UseDalamudTheme;
            if (Widgets.SwitchRow(SetupStrings.UseDalamudTheme, ref dalamudTheme, SetupStrings.UseDalamudThemeTooltip))
            {
                Theme.UseDalamudTheme = config.UseDalamudTheme = dalamudTheme;
                config.OnSettingChanged();
            }

            DrawClearManualMarks();
        }

        using (Widgets.Card(SetupStrings.SectionRunning))
        {
            DrawRunSettings();
        }

        using (Widgets.Card(GameText.Name("Zodiac")))
        {
            DrawWorldHopping();
            var withBooks = config.ZodiacWithBooks;
            if (Widgets.SwitchRow(SetupStrings.ZodiacWithBooks, ref withBooks, SetupStrings.ZodiacWithBooksTooltip))
            {
                config.ZodiacWithBooks = withBooks;
                config.OnSettingChanged();
            }

            DrawGrindDutySelector();
            DrawNovusStats();
            var agedGil = config.AgedPartsGil;
            if (Widgets.NumberRow(SetupStrings.AgedPartsGil, ref agedGil, 0, 3_000_000, 30_000, agedGil == 0 ? SetupStrings.RepairNever : "%d", SetupStrings.AgedPartsGilTooltip))
            {
                config.AgedPartsGil = agedGil;
                config.OnSettingChanged();
            }
        }

        using (Widgets.Card(GameText.Name("Tomestones")))
        {
            DrawTomestoneSettings();
        }

        DrawCollectSettings();
    }

    private void DrawWorldHopping()
    {
        var hop = config.HopWorldsForFates;
        if (Widgets.SwitchRow(SetupStrings.HopWorldsForFates, ref hop, SetupStrings.HopWorldsForFatesTooltip))
        {
            config.HopWorldsForFates = hop;
            config.OnSettingChanged();
        }
    }

    private void DrawGrindDutySelector()
    {
        if (catalog.Grind is not { Duties.Count: > 0 } grind)
        {
            return;
        }

        var current = grind.Duties.FirstOrDefault(duty => duty.Content == config.ZodiacGrindContent);
        Widgets.ComboRow(SetupStrings.ZodiacGrindDuty, current is null ? SetupStrings.Automatic : DutyName(current.Content), () =>
        {
            if (ImGui.Selectable(SetupStrings.Automatic + "##automatic", current is null))
            {
                config.ZodiacGrindContent = 0;
                config.OnSettingChanged();
            }

            foreach (var duty in grind.Duties)
            {
                if (ImGui.Selectable(DutyName(duty.Content) + "##" + duty.Content, duty == current))
                {
                    config.ZodiacGrindContent = duty.Content;
                    config.OnSettingChanged();
                }
            }
        }, SetupStrings.ZodiacGrindDutyTooltip);
    }

    private void DrawNovusStats()
    {
        var picked = config.NovusStats.Count == 0 ? SetupStrings.NovusStatsCheapest : string.Join(", ", config.NovusStats.Select(StatName));
        Widgets.ComboRow(SetupStrings.NovusStats, picked, () =>
        {
            if (ImGui.Selectable(SetupStrings.NovusStatsCheapest, config.NovusStats.Count == 0))
            {
                config.NovusStats.Clear();
                ForgetNovusPlans();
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

                    ForgetNovusPlans();
                    config.OnSettingChanged();
                }
            }
        }, SetupStrings.NovusStatsTooltip);
    }

    private void DrawRunSettings()
    {
        var retries = config.LeveRetries;
        if (Widgets.NumberRow(SetupStrings.LeveRetries, ref retries, 0, 10, help: SetupStrings.LeveRetriesTooltip))
        {
            config.LeveRetries = retries;
            config.OnSettingChanged();
        }

        var percent = config.RepairPercent;
        if (Widgets.NumberRow(SetupStrings.RepairPercent, ref percent, 0, 99, 5, percent == 0 ? SetupStrings.RepairNever : "%d%%", SetupStrings.RepairPercentTooltip))
        {
            config.RepairPercent = percent;
            config.OnSettingChanged();
        }

        var discard = config.DiscardJunk;
        if (Widgets.SwitchRow(SetupStrings.DiscardJunk, ref discard, SetupStrings.DiscardJunkTooltip, SetupStrings.DiscardJunkWarning))
        {
            config.DiscardJunk = discard;
            config.OnSettingChanged();
        }
    }

    private void DrawTomestoneSettings()
    {
        var farm = config.FarmTomestones;
        if (Widgets.SwitchRow(SetupStrings.FarmTomestones, ref farm, SetupStrings.FarmTomestonesTooltip))
        {
            config.FarmTomestones = farm;
            config.OnSettingChanged();
        }

        if (!farm || catalog.Tomestones is not { } farming)
        {
            return;
        }

        foreach (var (tomestone, duties) in farming.Duties)
        {
            var chosen = duties.FirstOrDefault(duty => duty.Content == config.TomestoneDuties.GetValueOrDefault(tomestone));
            Widgets.ComboRow(TomestoneName(tomestone), chosen is null ? SetupStrings.BestDutyYouCanEnter : DutyName(chosen.Content), () =>
            {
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
            });
        }
    }

    private static string DutyName(uint content) => GameText.Sheet<Lumina.Excel.Sheets.ContentFinderCondition>().GetRowOrDefault(content)?.Name.ExtractText() ?? content.ToString();

    private void DrawLanguageSelector()
    {
        var languages = Localization.SupportedLanguages;
        var current = Array.FindIndex(languages, language => language.Code == config.Language);
        Widgets.ComboRow(SetupStrings.Language, current < 0 ? SetupStrings.Automatic : LanguageLabel(languages[current]), () =>
        {
            if (ImGui.Selectable(SetupStrings.Automatic, current < 0))
            {
                SetLanguage(string.Empty);
            }

            foreach (var language in languages)
            {
                // Dalamud only loads Korean / Chinese glyphs when it uses that language itself; otherwise the window is all boxes.
                if (CanDrawLanguage(language.Code) && ImGui.Selectable(LanguageLabel(language), language.Code == config.Language))
                {
                    SetLanguage(language.Code);
                }
            }
        });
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

        DrawWrapped(MutedColor, SetupStrings.ManualMarksTooltip);
    }

    private void DrawCollectSettings()
    {
        using var card = Widgets.Card(SetupStrings.FfxivCollect);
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

        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 10f);
        ImGui.InputTextWithHint("##collectCharacterId", SetupStrings.CharacterId, ref collectCharacterIdInput, 32);

        NextButton(SetupStrings.SaveId);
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

        NextButton(SetupStrings.Recheck);
        using (ImRaii.Disabled(config.CollectCharacterId == 0 && !MogVaultIpc.IsReady))
        {
            if (ImGui.Button(SetupStrings.Recheck + "##recheck"))
            {
                TriggerProgressRecheck();
            }
        }

        if (config.CollectCharacterId > 0)
        {
            NextButton(SetupStrings.OpenProfile);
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
