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

    private void DrawSettingsTab()
    {
        if (!ImGui.BeginTabBar("##setup_tabs"))
        {
            return;
        }

        if (ImGui.BeginTabItem(SetupStrings.HelpersTab + "###setup_helpers"))
        {
            ImGui.TextColored(HeaderColor, SetupStrings.Inventory);
            DrawIntegration(new("MogVault",
                SetupStrings.MogVaultCountsRelicsAndMaterials,
                Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, "MogVault"),
                false, MogVaultIpc.IsInstalled, MogVaultIpc.IsEnabled, MogVaultIpc.IsReady, null));

            ImGui.Spacing();
            ImGui.TextColored(HeaderColor, SetupStrings.OptionalHelpers);
            DrawOptionalHelpers();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem(SetupStrings.GeneralTab + "###setup_general"))
        {
            DrawDisplaySettings();
            ImGui.Spacing();
            ImGui.TextColored(HeaderColor, SetupStrings.OptionalProgressSource);
            DrawCollectSettings();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawDisplaySettings()
    {
        if (BeginPanel("settings_display"))
        {
            ImGui.TextColored(HeaderColor, SetupStrings.Display);
            ImGui.Spacing();
            DrawLanguageSelector();
            var hidePhyseos = config.HidePhyseosRelics;
            if (ImGui.Checkbox(SetupStrings.HidePhyseosEurekaWeapons + "##hide_physeos", ref hidePhyseos))
            {
                config.HidePhyseosRelics = hidePhyseos;
                config.OnSettingChanged();
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(SetupStrings.PhyseosTooltip);
            }

            DrawGrindDutySelector();
            DrawClearManualMarks();
            EndPanel();
        }
    }

    private void DrawGrindDutySelector()
    {
        if (catalog.Grind is not { Duties.Count: > 0 } grind)
        {
            return;
        }

        var current = grind.Duties.FirstOrDefault(duty => duty.Content == config.ZodiacGrindContent) ?? grind.Duties[0];
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 13);
        using (var combo = ImRaii.Combo(SetupStrings.ZodiacGrindDuty + "##grind_duty", DutyName(current.Content)))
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

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(SetupStrings.ZodiacGrindDutyTooltip);
        }
    }

    private static string DutyName(uint content) => SheetText<Lumina.Excel.Sheets.ContentFinderCondition>(content, row => row.Name);

    private void DrawLanguageSelector()
    {
        var languages = Localization.SupportedLanguages;
        var current = Array.FindIndex(languages, language => language.Code == config.Language);
        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 13);
        using (var combo = ImRaii.Combo(SetupStrings.Language + "##language", current < 0 ? SetupStrings.Automatic : LanguageLabel(languages[current])))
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
                    var drawable = CanDrawLanguage(language.Code);
                    if (ImGui.Selectable(LanguageLabel(language), language.Code == config.Language, drawable ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled))
                    {
                        SetLanguage(language.Code);
                    }

                    if (!drawable && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    {
                        ImGui.SetTooltip(Loc.Format(SetupStrings.SetDalamudLanguageToX, language.EnglishName));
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

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(SetupStrings.ManualMarksTooltip);
        }
    }

    private void DrawCollectSettings()
    {
        if (BeginPanel("settings_collect"))
        {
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
        else if (ffxivCollect.LastRefreshUtc is DateTime refreshed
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

    private readonly record struct Integration(
        string Name,
        string UsedFor,
        string? Setup,
        bool Optional,
        bool Installed,
        bool Enabled,
        bool Ready,
        string? BusyLabel);

    private void DrawOptionalHelpers()
    {
        bool artisanReady = ArtisanIpc.SupportsRelicToolLists;
        DrawIntegration(new("Artisan", SetupStrings.CraftsRelicWeaponTurnIns,
            SetupStrings.UpdateArtisanForRelicLists, true,
            ArtisanIpc.IsInstalled, ArtisanIpc.IsEnabled, artisanReady,
            artisanReady && ArtisanIpc.IsBusy() ? SetupStrings.Crafting : null));

        bool knightshopperReady = KnightshopperIpc.IsReady;
        DrawIntegration(new("Knightshopper",
            SetupStrings.SaveKnightshopperListOrBuyMaterials,
            Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, "Knightshopper"), true,
            KnightshopperIpc.IsInstalled, KnightshopperIpc.IsEnabled, knightshopperReady,
            knightshopperReady && KnightshopperIpc.IsBusy() ? SetupStrings.Shopping : null));

        // Gather & Chill isn't released yet: only list it for people who have a build installed.
        if (GatherChillIpc.IsInstalled)
        {
            bool gatherChillReady = GatherChillIpc.IsReady;
            DrawIntegration(new("Gather & Chill", SetupStrings.GatherMaterialsOrSaveGatherList,
                Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, "Gather & Chill"), true,
                true, GatherChillIpc.IsEnabled, gatherChillReady,
                gatherChillReady && GatherChillIpc.IsBusy() ? SetupStrings.Gathering : null));
        }

        DrawIntegration(new("Questionable", SetupStrings.QuestionableRunsRelicQuests,
            Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, "Questionable"), true,
            IsPluginInstalled("Questionable"), QuestionableIpc.IsEnabled, QuestionableIpc.IsReady, null));
        DrawIntegration(new("MappingTheRealm", SetupStrings.MappingTheRealmWalksToNpcs,
            Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, "MappingTheRealm"), true,
            IsPluginInstalled("MappingTheRealm"), MappingTheRealmIpc.IsEnabled, MappingTheRealmIpc.IsReady, null));
        DrawIntegration(new("TextAdvance", SetupStrings.TextAdvanceFillsHandIns,
            null, true,
            IsPluginInstalled("TextAdvance"), TextAdvanceIpc.IsEnabled, TextAdvanceIpc.IsEnabled, null));
        DrawIntegration(new("Boss Mod", SetupStrings.BossModFightsFates,
            Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, "Boss Mod"), true,
            IsPluginInstalled("BossMod"), BossModIpc.IsEnabled, BossModIpc.IsReady, null));
        DrawIntegration(new("BOCCHI", SetupStrings.BocchiFarmsOccultCrescent,
            Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, "BOCCHI"), true,
            IsPluginInstalled("BOCCHI"), BocchiIpc.IsEnabled, BocchiIpc.IsReady, null));
        DrawIntegration(new("WahTools", SetupStrings.WahToolsCatchesFish,
            Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, "WahTools"), true,
            IsPluginInstalled("WahTools"), WahToolsIpc.IsEnabled, WahToolsIpc.IsReady, null));
        DrawIntegration(new("AutoDuty", SetupStrings.AutoDutyRunsBookDungeons,
            Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, "AutoDuty"), true,
            IsPluginInstalled("AutoDuty"), AutoDutyIpc.IsEnabled, AutoDutyIpc.IsReady, null));
        DrawIntegration(new("Ice's Cosmic Exploration", SetupStrings.IceRunsCosmicTools,
            Loc.Format(SetupStrings.WaitForPluginToFinishLoadingOrUpdate, "Ice's Cosmic Exploration"), true,
            IsPluginInstalled("ICE"), IceIpc.IsEnabled, IceIpc.IsReady, null));
    }

    private static bool IsPluginInstalled(string internalName) =>
        Svc.PluginInterface.InstalledPlugins.Any(plugin => plugin.InternalName == internalName);

    private void DrawIntegration(Integration integration)
    {
        if (!BeginPanel($"settings_{integration.Name}"))
        {
            return;
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(HeaderColor, integration.Name);
        ImGui.SameLine();

        (string label, StatusChipKind kind, string? recovery) = (integration.Installed, integration.Enabled, integration.Ready) switch
        {
            (false, _, _) => (SetupStrings.NotInstalled, integration.Optional ? StatusChipKind.Muted : StatusChipKind.Warn,
                Loc.Format(SetupStrings.InstallPluginInXlplugins, integration.Name)),
            (_, false, _) => (SetupStrings.Disabled, StatusChipKind.Warn, Loc.Format(SetupStrings.EnablePluginInXlplugins, integration.Name)),
            (_, _, false) => (SetupStrings.NotReady, StatusChipKind.Warn, integration.Setup),
            _ => (integration.BusyLabel ?? SetupStrings.Ready, StatusChipKind.Ok, null),
        };
        DrawStatusChip(label, kind);

        using (ImRaii.PushColor(ImGuiCol.Text, MutedColor))
        {
            ImGui.TextWrapped(integration.UsedFor);
        }

        if (recovery is not null)
        {
            ImGui.TextWrapped(recovery);
        }

        EndPanel();
    }
}
