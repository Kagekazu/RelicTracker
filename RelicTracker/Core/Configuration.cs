using Dalamud.Configuration;
using Dalamud.Plugin;
using Genesis;

namespace RelicTracker;

[Serializable]
public sealed class CharacterProgress
{
    public HashSet<string> RelicStepDone { get; set; } = new(StringComparer.Ordinal);

    public HashSet<string> ArmorPieceDone { get; set; } = new(StringComparer.Ordinal);

    public HashSet<string> InventoryStepDone { get; set; } = new(StringComparer.Ordinal);

    public HashSet<string> InventoryArmorPieceDone { get; set; } = new(StringComparer.Ordinal);

    public HashSet<string> AchievementStepDone { get; set; } = new(StringComparer.Ordinal);

    public ulong FfxivCollectCharacterId { get; set; }

    public Dictionary<uint, int[]> NovusPlans { get; set; } = new();

    public int ZoneFarmGearset { get; set; } = -1;

    public string ZoneFarmGearsetName { get; set; } = string.Empty;

    public int DutyGearset { get; set; } = -1;

    public string DutyGearsetName { get; set; } = string.Empty;
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    private static readonly CharacterProgress EmptyProgress = new();

    [NonSerialized] private bool pendingPersist;

    [NonSerialized] private IDalamudPluginInterface? pluginInterface;

    public string SelectedExpansionId { get; set; } = "ARR";

    // Legacy account-wide link; moved to the first character that logs in.
    public ulong FfxivCollectCharacterId { get; set; }

    [Newtonsoft.Json.JsonIgnore]
    public ulong CollectCharacterId
    {
        get => CurrentCharacterProgress().FfxivCollectCharacterId;
        set
        {
            if (CharacterScope.CurrentContentId != 0)
            {
                CurrentCharacterProgress().FfxivCollectCharacterId = value;
            }
        }
    }

    public Dictionary<ulong, CharacterProgress> ProgressByCharacter { get; set; } = new();

    public string DetailExpansionId { get; set; } = "ARR";

    public string DetailCollectType { get; set; } = string.Empty;

    public string DetailJob { get; set; } = string.Empty;

    public bool HideCompleteMaterials { get; set; } = true;

    public bool HidePhyseosRelics { get; set; }

    public bool HideOtherJobs { get; set; }

    public bool ShowRunnerTargets { get; set; }

    public ThemeChoice? SelectedTheme { get; set; }

    // Only read, for users who never picked a theme since there are three.
    public bool UseDalamudTheme { get; set; }

    public uint ZodiacGrindContent { get; set; }

    public bool ZodiacWithBooks { get; set; }

    public int AgedPartsGil { get; set; }

    public HashSet<uint> NovusStats { get; set; } = [];

    public uint[] RelicStats { get; set; } =
    [
        27, // Critical Hit
        44, // Determination
        22, // Direct Hit Rate
    ];

    public int LeveRetries { get; set; } = 3;

    public int RepairPercent { get; set; } = 50;

    public bool DiscardJunk { get; set; }

    public bool FarmTomestones { get; set; } = true;

    public bool HopWorldsForFates { get; set; }

    public bool SwapArcanauts { get; set; }

    public Dictionary<uint, uint> TomestoneDuties { get; set; } = new();

    public string Language { get; set; } = string.Empty;

    public string TrackerLineFilter { get; set; } = string.Empty;

    public Dictionary<string, string> LucisFirstJob { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, bool> ExpandedMaterialSections { get; set; } = new(StringComparer.Ordinal);

    private const int CurrentVersion = 7;

    public int Version { get; set; } = CurrentVersion;

    public HashSet<string> RelicStepDone { get; set; } = new(StringComparer.Ordinal);

    public HashSet<string> ArmorPieceDone { get; set; } = new(StringComparer.Ordinal);

    public void Initialize(IDalamudPluginInterface pi)
    {
        pluginInterface = pi;
        MigrateLegacyProgressIfNeeded();
    }

    public CharacterProgress CurrentCharacterProgress()
    {
        ulong contentId = CharacterScope.CurrentContentId;
        if (contentId == 0)
        {
            return EmptyProgress;
        }

        if (!ProgressByCharacter.TryGetValue(contentId, out CharacterProgress? progress))
        {
            progress = new CharacterProgress();
            ProgressByCharacter[contentId] = progress;
        }

        return progress;
    }

    public void SaveInventorySnapshot(IEnumerable<string> stepKeys, IEnumerable<string> armorPieceKeys)
    {
        if (CharacterScope.CurrentContentId == 0)
        {
            return;
        }

        CharacterProgress progress = CurrentCharacterProgress();
        int saved = progress.InventoryStepDone.Count + progress.InventoryArmorPieceDone.Count;
        progress.InventoryStepDone.UnionWith(stepKeys);
        progress.InventoryArmorPieceDone.UnionWith(armorPieceKeys);
        if (progress.InventoryStepDone.Count + progress.InventoryArmorPieceDone.Count != saved)
        {
            OnSettingChanged();
        }
    }

    public void OnSettingChanged() => pendingPersist = true;

    public void PersistIfDirty()
    {
        if (!pendingPersist)
        {
            return;
        }

        WriteToDisk();
        pendingPersist = false;
    }

    public void MigrateLegacyProgressIfNeeded()
    {
        if (FfxivCollectCharacterId != 0 && CharacterScope.CurrentContentId != 0)
        {
            if (CollectCharacterId == 0)
            {
                CollectCharacterId = FfxivCollectCharacterId;
            }

            FfxivCollectCharacterId = 0;
            OnSettingChanged();
        }

        if (Version >= CurrentVersion)
        {
            return;
        }

        if (Version == 6 || (RelicStepDone.Count == 0 && ArmorPieceDone.Count == 0))
        {
            ForgetCosmicStages();
            Version = CurrentVersion;
            WriteToDisk();
            return;
        }

        ulong contentId = CharacterScope.CurrentContentId;
        if (contentId == 0)
        {
            return;
        }

        CharacterProgress progress = CurrentCharacterProgress();
        foreach (string key in RelicStepDone)
        {
            progress.RelicStepDone.Add(key);
        }

        foreach (string key in ArmorPieceDone)
        {
            progress.ArmorPieceDone.Add(key);
        }

        RelicStepDone = new HashSet<string>(StringComparer.Ordinal);
        ArmorPieceDone = new HashSet<string>(StringComparer.Ordinal);
        ForgetCosmicStages();
        Version = CurrentVersion;
        WriteToDisk();
    }

    public void ForgetCosmicStages()
    {
        foreach (CharacterProgress progress in ProgressByCharacter.Values)
        {
            progress.InventoryStepDone.RemoveWhere(key => key.StartsWith(WksCosmicTools.CollectType + "|", StringComparison.Ordinal));
        }
    }

    private void WriteToDisk() => pluginInterface!.SavePluginConfig(this);
}

internal static class CharacterScope
{
    public static ulong CurrentContentId =>
        Svc.PlayerState.IsLoaded ? Svc.PlayerState.ContentId : 0;
}
