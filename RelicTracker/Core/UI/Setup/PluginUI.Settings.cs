using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Setup;
using RelicTracker.Runner;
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
        Widgets.Section(SetupStrings.SectionGeneral);
        DrawLanguageSelector();
        var hidePhyseos = config.HidePhyseosRelics;
        if (Widgets.CheckRow(SetupStrings.HidePhyseosEurekaWeapons, ref hidePhyseos, SetupStrings.PhyseosTooltip))
        {
            config.HidePhyseosRelics = hidePhyseos;
            config.OnSettingChanged();
        }

        DrawClearManualMarks();

        Widgets.Section(SetupStrings.SectionRunning);
        DrawRunSettings();

        Widgets.Section(GameText.Name("Zodiac"));
        DrawWorldHopping();
        var withBooks = config.ZodiacWithBooks;
        if (Widgets.CheckRow(SetupStrings.ZodiacWithBooks, ref withBooks, SetupStrings.ZodiacWithBooksTooltip))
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

        Widgets.Section(SetupStrings.RelicStats);
        DrawRelicStat(SetupStrings.RelicFirstStat, 0);
        DrawRelicStat(SetupStrings.RelicSecondStat, 1);
        DrawRelicStat(SetupStrings.RelicThirdStat, 2);

        Widgets.Section(GameText.Name("Phantom Armor"));
        var swapArcanauts = config.SwapArcanauts;
        if (Widgets.CheckRow(SetupStrings.SwapArcanauts, ref swapArcanauts, SetupStrings.SwapArcanautsTooltip))
        {
            config.SwapArcanauts = swapArcanauts;
            config.OnSettingChanged();
        }

        Widgets.Section(GameText.Name("Tomestones"));
        DrawTomestoneSettings();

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

    private void DrawRelicStat(string label, int place)
    {
        static string Name(uint[] stats) => string.Join(" / ", stats.Select(StatName));
        var current = config.RelicStats[place];
        Widgets.ComboRow(label, Name(RelicStats.Groups.First(stats => stats[0] == current)), () =>
        {
            foreach (var stats in RelicStats.Groups)
            {
                if (ImGui.Selectable(Name(stats) + "##" + stats[0], stats[0] == current))
                {
                    config.RelicStats = RelicStats.Swap(config.RelicStats, place, stats[0]);
                    config.OnSettingChanged();
                }
            }
        }, SetupStrings.RelicStatTooltip);
    }

    private void DrawDutyGearset()
    {
        var progress = config.CurrentCharacterProgress();
        var chosen = DutyGearset();
        using var disabled = ImRaii.Disabled(CharacterScope.CurrentContentId == 0);
        Widgets.ComboRow(SetupStrings.DutyGearset, chosen < 0 ? SetupStrings.Automatic : progress.DutyGearsetName, () =>
        {
            if (ImGui.Selectable(SetupStrings.Automatic + "##automatic", chosen < 0))
            {
                progress.DutyGearset = -1;
                config.OnSettingChanged();
            }

            DrawGearsetChoices(0, chosen, (id, name) => (progress.DutyGearset, progress.DutyGearsetName) = (id, name));
        }, SetupStrings.DutyGearsetTooltip);
    }

    private void DrawRunSettings()
    {
        DrawDutyGearset();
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
        var picked = Widgets.LanguageRow(SetupStrings.Language, SetupStrings.Automatic, config.Language, Localization.SupportedLanguages, LanguageSamples);
        if (picked is null)
        {
            return;
        }

        config.Language = picked;
        Localization.Apply();
        config.OnSettingChanged();
    }

    private static IEnumerable<string> LanguageSamples(string code)
    {
        var culture = Localization.CultureFor(code);
        return new[] { nameof(SetupStrings.Language), nameof(SetupStrings.Automatic) }
            .Select(key => SetupStrings.ResourceManager.GetString(key, culture) ?? string.Empty);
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
            if (Widgets.DangerButton(Loc.Format(SetupStrings.ClearOldManualMarks, marks) + "##clear_manual_marks"))
            {
                progress.RelicStepDone.Clear();
                progress.ArmorPieceDone.Clear();
                config.OnSettingChanged();
                config.PersistIfDirty();
                InvalidateOwnershipCache();
            }
        }

        Widgets.TextWrapped(SetupStrings.ManualMarksTooltip, MutedColor);
    }

    private void DrawCollectSettings()
    {
        Widgets.Section(SetupStrings.FfxivCollect);
        if (config.CollectCharacterId != 0)
        {
            DrawStatusChip(ffxivCollect.IsLoading ? SetupStrings.Syncing : SetupStrings.Linked, ffxivCollect.IsLoading ? StatusChipKind.Muted : StatusChipKind.Ok);
        }
        else
        {
            DrawStatusChip(SetupStrings.Off, StatusChipKind.Muted);
        }

        Widgets.TextWrapped(SetupStrings.FfxivCollectDescription, MutedColor);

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

        if (!loggedIn)
        {
            Widgets.Tooltip(SetupStrings.LogInFirstFfxivCollectLinkPerCharacter, ImGuiHoveredFlags.AllowWhenDisabled);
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
            Widgets.TextWrapped(SetupStrings.CharacterIdNumberInProfileLink, WarningColor);
        }

        if (ffxivCollect.IsLoading)
        {
            ImGui.TextColored(MutedColor, SetupStrings.Loading);
        }
        else if (!string.IsNullOrWhiteSpace(ffxivCollect.StatusMessage)
                 && config.CollectCharacterId != 0
                 && ffxivCollect.LastRequestedId == config.CollectCharacterId)
        {
            Widgets.TextWrapped(ffxivCollect.StatusMessage, WarningColor);
        }
        else if (ffxivCollect.LastRefreshUtc is { } refreshed
                 && ffxivCollect.Snapshot.CharacterId == config.CollectCharacterId)
        {
            Widgets.TextWrapped(
                Loc.Format(SetupStrings.RelicsFoundUpdated, ffxivCollect.Snapshot.Owned.Count, refreshed.ToLocalTime()),
                MutedColor);
        }

        if (config.CollectCharacterId == 0)
        {
            ImGui.Spacing();
            ImGui.TextWrapped(SetupStrings.FindCharacterIdUnlink);
        }
    }
}
