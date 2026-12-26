using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using JetBrains.Annotations;
using ServerSync;

namespace DataForge;

[BepInPlugin(ModGUID, ModName, ModVersion)]
[BepInDependency("blacks7ar.MagicPlugin", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(AzuCraftyBoxesFuelGuard.PluginGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(CuisineConversionCompatibility.PluginGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(VneiUiCompatibility.PluginGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(SearsCatalogCompatibility.PluginGuid, BepInDependency.DependencyFlags.SoftDependency)]
public class DataForgePlugin : BaseUnityPlugin
{
    internal const string ModName = "DataForge";
    internal const string ModVersion = "1.4.8";
    internal const string Author = "sighsorry";
    internal const string ModGUID = $"{Author}.{ModName}";

    private static readonly string ConfigFileName = $"{ModGUID}.cfg";
    private static readonly string ConfigFileFullPath = Path.Combine(Paths.ConfigPath, ConfigFileName);
    private static readonly ConfigSync ConfigSync = new(ModGUID)
    {
        DisplayName = ModName,
        CurrentVersion = ModVersion,
        MinimumRequiredVersion = ModVersion,
        ModRequired = true
    };

    private readonly Harmony _harmony = new(ModGUID);
    private readonly object _reloadLock = new();
    private FileSystemWatcher? _watcher;
    private DataForgeFileWatcher.DebouncedAction? _configReloadDebouncer;
    private string? _lastConfigFileText;
    private bool _configReloadInProgress;
    private static bool _sourceOfTruthFileModeReady;

    internal static readonly ManualLogSource Log = BepInEx.Logging.Logger.CreateLogSource(ModName);

    private const long ReloadDelayTicks = TimeSpan.TicksPerSecond;
    private const int FireplaceFuelMultiplierLimit = 9999;
    private const string GeneralSection = "1 - General";
    private const string GameplaySection = "2 - Gameplay";
    private const string PanelSection = "3 - Build Panel";

    private static ConfigEntry<Toggle> _serverConfigLocked = null!;
    private static ConfigEntry<Toggle> _enableItemOverrides = null!;
    private static ConfigEntry<Toggle> _enableRecipeOverrides = null!;
    private static ConfigEntry<Toggle> _enableStatusEffectOverrides = null!;
    private static ConfigEntry<Toggle> _enablePieceOverrides = null!;
    private static ConfigEntry<Toggle> _autoMergeHammers = null!;
    private static ConfigEntry<int> _stackableStackMultiplier = null!;
    private static ConfigEntry<float> _itemWeightMultiplier = null!;
    private static ConfigEntry<UpgradeMaterialScalingMode> _upgradeMaterialScaling = null!;
    private static ConfigEntry<Toggle> _ignoreStationExtensionSpacing = null!;
    private static ConfigEntry<int> _fireplaceFuelMultiplier = null!;

    private static ConfigEntry<Toggle> _showPieceComfortInHammer = null!;
    private static ConfigEntry<ComfortTabPosition> _comfortTab = null!;
    internal static ConfigEntry<ComfortPanelPosition> ComfortPanel = null!;
    private static ConfigEntry<Toggle> _highlightStationExtensionsInHammer = null!;
    internal static ConfigEntry<Toggle> MovePanel = null!;
    internal static ConfigEntry<PanelButtonMode> PanelButtons = null!;
    internal static ConfigEntry<Toggle> PanelLocked = null!;
    internal static ConfigEntry<int> PieceColumns = null!;
    internal static ConfigEntry<int> InsideComfortColumns = null!;
    internal static ConfigEntry<PieceScrollMode> PieceScroll = null!;
    internal static ConfigEntry<UnityEngine.Vector2> PanelPosition = null!;
    internal static ConfigEntry<UnityEngine.Vector2> PanelSizeOffset = null!;

    public enum Toggle
    {
        On = 1,
        Off = 0
    }

    public enum UpgradeMaterialScalingMode
    {
        Vanilla,
        Flat,
        Reduced
    }

    internal enum PieceScrollMode { Row, Page, Vanilla }
    internal enum ComfortTabPosition { Top, Bottom, Off }
    internal enum ComfortPanelPosition { Inside, Outside }
    internal enum PanelButtonMode { Off = 0, On = 1, Auto = 2 }

    internal static bool IsSourceOfTruth => ConfigSync.IsSourceOfTruth;
    internal static bool UsesLocalAuthorityFiles => IsSourceOfTruth && !IsRemoteServerClient;
    internal static bool IsRemoteServerClient
    {
        get
        {
            try
            {
                return ZNet.HasServerHost() && (ZNet.instance == null || !ZNet.instance.IsServer());
            }
            catch
            {
                return false;
            }
        }
    }
    internal static bool ItemOverridesEnabled => _enableItemOverrides.Value.IsOn();
    internal static bool RecipeOverridesEnabled => _enableRecipeOverrides.Value.IsOn();
    internal static bool StatusEffectOverridesEnabled => _enableStatusEffectOverrides.Value.IsOn();
    internal static bool PieceOverridesEnabled => _enablePieceOverrides.Value.IsOn();
    internal static bool AutoMergeHammers => _autoMergeHammers.Value.IsOn();
    internal static int StackableStackMultiplier => Math.Min(10, Math.Max(1, _stackableStackMultiplier.Value));
    internal static float ItemWeightMultiplier => Math.Min(2f, Math.Max(0f, _itemWeightMultiplier.Value));
    internal static UpgradeMaterialScalingMode UpgradeMaterialScaling => _upgradeMaterialScaling.Value;
    internal static bool ShowPieceComfortInHammer => _showPieceComfortInHammer.Value.IsOn();
    internal static ComfortTabPosition ComfortTab => _comfortTab.Value switch
    {
        ComfortTabPosition.Top => ComfortTabPosition.Top,
        ComfortTabPosition.Bottom => ComfortTabPosition.Bottom,
        _ => ComfortTabPosition.Off
    };
    internal static bool HighlightStationExtensionsInHammer => _highlightStationExtensionsInHammer.Value.IsOn();
    internal static bool IgnoreStationExtensionSpacing => _ignoreStationExtensionSpacing.Value.IsOn();
    internal static int ConfiguredFireplaceFuelMultiplier => Math.Min(FireplaceFuelMultiplierLimit, Math.Max(1, _fireplaceFuelMultiplier.Value));

    public void Awake()
    {
        DataForgeApi.SetWarningSink(message => Log.LogWarning(message));
        bool saveOnSet = Config.SaveOnConfigSet;
        Config.SaveOnConfigSet = false;

        _serverConfigLocked = ConfigEntry(
            GeneralSection,
            "Lock Configuration",
            Toggle.On,
            "If on, the configuration is locked and can be changed by server admins only.",
            order: 1000);
        _ = ConfigSync.AddLockingConfigEntry(_serverConfigLocked);

        _enableItemOverrides = ConfigEntry(
            GeneralSection,
            "Enable Item Overrides",
            Toggle.On,
            "If on, item YAML overrides are applied to matching ObjectDB item prefabs.",
            order: 900);
        _enableItemOverrides.SettingChanged += (_, _) =>
        {
            ApplyConfigChange(ItemOverrideManager.ApplyCurrentConfiguration);
            DataForgeIconSync.ScheduleManifestRefresh();
        };

        _enableRecipeOverrides = ConfigEntry(
            GeneralSection,
            "Enable Recipe Overrides",
            Toggle.On,
            "If on, recipe YAML overrides are applied to ObjectDB recipes.",
            order: 800);
        _enableRecipeOverrides.SettingChanged += (_, _) => ApplyConfigChange(RecipeOverrideManager.ApplyCurrentConfiguration);

        _enableStatusEffectOverrides = ConfigEntry(
            GeneralSection,
            "Enable Status Effect Overrides",
            Toggle.On,
            "If on, status effect YAML overrides are applied to ObjectDB status effects.",
            order: 700);
        _enableStatusEffectOverrides.SettingChanged += (_, _) =>
        {
            ApplyConfigChange(StatusEffectOverrideManager.ApplyCurrentConfiguration);
            DataForgeIconSync.ScheduleManifestRefresh();
        };

        _enablePieceOverrides = ConfigEntry(
            GeneralSection,
            "Enable Piece Overrides",
            Toggle.On,
            "If on, piece YAML overrides are applied to matching prefabs and loaded pieces.",
            order: 600);
        _enablePieceOverrides.SettingChanged += (_, _) =>
        {
            ApplyConfigChange(PieceOverrideManager.ApplyCurrentConfiguration);
            DataForgeIconSync.ScheduleManifestRefresh();
        };

        _autoMergeHammers = ConfigEntry(
            GeneralSection,
            "Auto Merge Mod Hammers",
            Toggle.On,
            "If On, merge registered craftable mod build hammers into Hammer and apply hammerLayout.on.yml. If Off, apply hammerLayout.off.yml to the original tools.",
            order: 590);
        _autoMergeHammers.SettingChanged += OnAutoMergeHammersChanged;

        _stackableStackMultiplier = ConfigEntry(
            GameplaySection,
            "Stackable Stack Multiplier",
            1,
            new ConfigDescription(
                "Integer multiplier applied to baseline max stack size for stackable items unless maxStackSize is explicitly set in item YAML. 1 disables this feature.",
                new AcceptableValueRange<int>(1, 10)),
            order: 500);
        _stackableStackMultiplier.SettingChanged += (_, _) => ApplyConfigChange(ItemOverrideManager.ApplyCurrentConfiguration);

        _itemWeightMultiplier = ConfigEntry(
            GameplaySection,
            "Item Weight Multiplier",
            1f,
            new ConfigDescription(
                "Multiplier applied to baseline item weight for all items unless weight is explicitly set in item YAML. 1 disables this feature; 0 makes affected items weightless.",
                new AcceptableValueRange<float>(0f, 2f)),
            order: 400);
        _itemWeightMultiplier.SettingChanged += (_, _) => ApplyConfigChange(ItemOverrideManager.ApplyCurrentConfiguration);

        _upgradeMaterialScaling = ConfigEntry(
            GameplaySection,
            "Upgrade Material Scaling",
            UpgradeMaterialScalingMode.Vanilla,
            "Controls ordinary upgrade material costs. Vanilla follows the game's curve (1x, 2x, 4x at qualities 2, 3, 4). Flat uses the base upgrade amount at every quality. Reduced uses half the target quality times the base amount, rounded up. Exact-quality and Upgrader-only materials keep their own costs.",
            order: 350);
        _upgradeMaterialScaling.SettingChanged += (_, _) => ApplyConfigChange(RecipeOverrideManager.RefreshComputedRequirementState);

        _ignoreStationExtensionSpacing = ConfigEntry(
            GameplaySection,
            "Ignore Station Extension Spacing",
            Toggle.On,
            "If on, station extensions ignore the vanilla spacing check against other station extensions, allowing close or overlapping extension placement. Other placement restrictions remain unchanged.",
            order: 200);

        _fireplaceFuelMultiplier = ConfigEntry(
            GameplaySection,
            "Fireplace Fuel Multiplier",
            10,
            $"Multiply the original fuel capacity of every finite, refillable fireplace, including its displayed maximum. 1 restores each fireplace's original capacity. Whole-number values are clamped to 1-{FireplaceFuelMultiplierLimit}. Existing fuel, starting fuel and burn speed are unchanged; excess stored fuel must burn down before more can be added.",
            order: 100);
        _fireplaceFuelMultiplier.SettingChanged += OnFireplaceFuelSettingChanged;
        ClampFireplaceFuelMultiplier();

        PanelButtons = ConfigEntry(PanelSection, "Panel Buttons", PanelButtonMode.On,
            "Show the reset, lock, column and resize controls. Auto reveals the pair near the pointer. Off hides both pairs.",
            synchronizedSetting: false, order: 400);
        PieceScroll = ConfigEntry(PanelSection, "Piece Scroll Mode", PieceScrollMode.Row,
            "Mouse wheel distance in the build piece list per notch. Row moves one icon row, Page moves one viewport height, and Vanilla uses the original sensitivity.",
            synchronizedSetting: false, order: 350);

        _showPieceComfortInHammer = ConfigEntry(
            PanelSection,
            "Show Comfort In Hammer",
            Toggle.On,
            "Show comfort values, estimated gains and group highlights on build icons. Does not change the Comfort tab.",
            synchronizedSetting: false,
            order: 300);
        _showPieceComfortInHammer.SettingChanged += (_, _) => PieceComfortHudBadges.RefreshVisibleHud();

        _comfortTab = ConfigEntry(
            PanelSection,
            "Comfort Tab",
            ComfortTabPosition.Top,
            "Place Comfort below Show All (Top) or at the end of Categories (Bottom). Off hides only the tab and its panel. Independent of Show Comfort In Hammer.",
            synchronizedSetting: false,
            order: 275);
        _comfortTab.SettingChanged += (_, _) => HammerLayoutView.RefreshOpenMenu();

        ComfortPanel = ConfigEntry(
            PanelSection,
            "Comfort Panel",
            ComfortPanelPosition.Inside,
            "Inside shares the build menu with the piece grid. Outside shows the comfort breakdown to the right of the menu and keeps the icons at their usual size.",
            synchronizedSetting: false,
            order: 270);

        _highlightStationExtensionsInHammer = ConfigEntry(
            PanelSection,
            "Highlight Station Extensions In Hammer",
            Toggle.On,
            "If on, hovering a crafting station or station extension in the hammer tab highlights related station/extension pieces in pale cyan. This setting is client-side only.",
            synchronizedSetting: false,
            order: 250);
        _highlightStationExtensionsInHammer.SettingChanged += (_, _) => PieceComfortHudBadges.RefreshVisibleHud();

        MovePanel = HiddenPanelSetting("Move Panel", Toggle.On, "Allow dragging empty space to move the unlocked build panel.");
        PanelLocked = HiddenPanelSetting("Panel Locked", Toggle.Off, "Keep the panel position and size fixed.");
        PieceColumns = HiddenPanelSetting("Piece Columns", 12, "Number of pieces per row.",
            new AcceptableValueRange<int>(BuildPanel.MinColumns, BuildPanel.MaxColumns));
        InsideComfortColumns = HiddenPanelSetting("Inside Comfort Columns", 0,
            "Columns with the Comfort panel inside the grid. 0 follows Piece Columns until adjusted with the wheel.",
            new AcceptableValueRange<int>(0, BuildPanel.MaxColumns));
        PanelPosition = HiddenPanelSetting("Panel Position", UnityEngine.Vector2.zero, "Local offset from the original panel position.");
        PanelSizeOffset = HiddenPanelSetting("Panel Size Offset", UnityEngine.Vector2.zero, "Local offset from the original panel size.");

        LocalizationOverrideManager.Initialize(ConfigSync);
        DataForgeIconSync.Initialize(ConfigSync);
        StatusEffectOverrideManager.Initialize(ConfigSync);
        ItemOverrideManager.Initialize(ConfigSync);
        RecipeOverrideManager.Initialize(ConfigSync);
        PieceOverrideManager.Initialize(ConfigSync);
        VneiRefreshManager.Initialize();
        ConfigSync.SourceOfTruthChanged += OnSourceOfTruthChanged;
        DataForgeConsoleCommands.Register();

        Assembly assembly = Assembly.GetExecutingAssembly();
        _harmony.PatchAll(assembly);
        AzuCraftyBoxesFuelGuard.Initialize(_harmony);
        CuisineConversionCompatibility.Initialize(_harmony);
        VneiUiCompatibility.Initialize(_harmony);
        SearsCatalogCompatibility.Initialize();
        SetupWatcher();

        Config.Save();
        _lastConfigFileText = ReadFileTextIfExists(ConfigFileFullPath);
        if (saveOnSet)
        {
            Config.SaveOnConfigSet = saveOnSet;
        }
    }

    private void OnDestroy()
    {
        if (_autoMergeHammers != null) _autoMergeHammers.SettingChanged -= OnAutoMergeHammersChanged;
        if (_fireplaceFuelMultiplier != null)
            _fireplaceFuelMultiplier.SettingChanged -= OnFireplaceFuelSettingChanged;
        DataForgeLifecycleStep.Run(
            "file watcher recovery cleanup",
            DataForgeFileWatcher.CancelPendingRecreates);
        DataForgeLifecycleStep.Run("configuration save", () => SaveWithRespectToConfigSet());
        DataForgeLifecycleStep.Run(
            "configuration watcher cleanup",
            () =>
            {
                try
                {
                    _watcher?.Dispose();
                }
                finally
                {
                    _watcher = null;
                }
            });
        DataForgeLifecycleStep.Run(
            "configuration reload cleanup",
            () =>
            {
                try
                {
                    _configReloadDebouncer?.Dispose();
                }
                finally
                {
                    _configReloadDebouncer = null;
                }
            });
        DataForgeLifecycleStep.Run("runtime cleanup", () => DataForgeRuntimeCleanup.RunOnce());
        DataForgeLifecycleStep.Run("icon sync dispose", DataForgeIconSync.Dispose);
        DataForgeLifecycleStep.Run("localization dispose", LocalizationOverrideManager.Dispose);
        DataForgeLifecycleStep.Run("status-effect dispose", StatusEffectOverrideManager.Dispose);
        DataForgeLifecycleStep.Run("item dispose", ItemOverrideManager.Dispose);
        DataForgeLifecycleStep.Run("recipe dispose", RecipeOverrideManager.Dispose);
        DataForgeLifecycleStep.Run("piece dispose", PieceOverrideManager.Dispose);
        DataForgeLifecycleStep.Run("VNEI refresh dispose", VneiRefreshManager.Dispose);
        DataForgeLifecycleStep.Run("Cuisine compatibility dispose", CuisineConversionCompatibility.Dispose);
        DataForgeLifecycleStep.Run(
            "source-of-truth event cleanup",
            () => ConfigSync.SourceOfTruthChanged -= OnSourceOfTruthChanged);
        DataForgeLifecycleStep.Run("build panel cleanup", BuildPanel.Dispose);
        DataForgeLifecycleStep.Run("Harmony cleanup", _harmony.UnpatchSelf);
        DataForgeApi.Shutdown();
    }

    private static void OnSourceOfTruthChanged(bool isSourceOfTruth)
    {
        CuisineConversionCompatibility.OnAuthorityChanged();
        FireplaceFuelCapacity.RequestRefresh();
        DataForgeIconSync.OnSourceOfTruthChanged();
        _sourceOfTruthFileModeReady = false;
        if (isSourceOfTruth)
        {
            EnsureSourceOfTruthFileMode();
            return;
        }

        CancelDomainWatcherRecovery();
        DataForgeLifecycleStep.Run(
            "status-effect local-file cleanup",
            StatusEffectOverrideManager.SetupFileWatcher);
        DataForgeLifecycleStep.Run(
            "item local-file cleanup",
            ItemOverrideManager.SetupFileWatcher);
        DataForgeLifecycleStep.Run(
            "recipe local-file cleanup",
            RecipeOverrideManager.SetupFileWatcher);
        DataForgeLifecycleStep.Run(
            "piece local-file cleanup",
            PieceOverrideManager.SetupFileWatcher);
    }

    internal static void EnsureSourceOfTruthFileMode()
    {
        if (!UsesLocalAuthorityFiles)
        {
            return;
        }

        DataForgeLifecycleStep.Run(
            "localization source-of-truth setup",
            () => _ = LocalizationOverrideManager.EnsureSourceOfTruthFileMode());
        if (_sourceOfTruthFileModeReady)
        {
            return;
        }

        bool ready = true;
        bool statusEffectWatcherReady = DataForgeLifecycleStep.Run(
            "status-effect source-of-truth watcher setup",
            StatusEffectOverrideManager.SetupFileWatcher);
        ready &= statusEffectWatcherReady;
        if (statusEffectWatcherReady)
        {
            DataForgeFileWatcher.CancelPendingRecreate("status-effect");
        }
        ready &= DataForgeLifecycleStep.Run(
            "status-effect source-of-truth reload",
            StatusEffectOverrideManager.ReloadFromDiskAndSync);
        bool itemWatcherReady = DataForgeLifecycleStep.Run(
            "item source-of-truth watcher setup",
            ItemOverrideManager.SetupFileWatcher);
        ready &= itemWatcherReady;
        if (itemWatcherReady)
        {
            DataForgeFileWatcher.CancelPendingRecreate("item");
        }
        ready &= DataForgeLifecycleStep.Run(
            "item source-of-truth reload",
            ItemOverrideManager.ReloadFromDiskAndSync);
        bool recipeWatcherReady = DataForgeLifecycleStep.Run(
            "recipe source-of-truth watcher setup",
            RecipeOverrideManager.SetupFileWatcher);
        ready &= recipeWatcherReady;
        if (recipeWatcherReady)
        {
            DataForgeFileWatcher.CancelPendingRecreate("recipe");
        }
        ready &= DataForgeLifecycleStep.Run(
            "recipe source-of-truth reload",
            RecipeOverrideManager.ReloadFromDiskAndSync);
        bool pieceWatcherReady = DataForgeLifecycleStep.Run(
            "piece source-of-truth watcher setup",
            PieceOverrideManager.SetupFileWatcher);
        ready &= pieceWatcherReady;
        if (pieceWatcherReady)
        {
            DataForgeFileWatcher.CancelPendingRecreate("piece");
        }
        ready &= DataForgeLifecycleStep.Run(
            "piece source-of-truth reload",
            PieceOverrideManager.ReloadFromDiskAndSync);
        _sourceOfTruthFileModeReady = ready;
    }

    private static void CancelDomainWatcherRecovery()
    {
        DataForgeFileWatcher.CancelPendingRecreate("localization");
        DataForgeFileWatcher.CancelPendingRecreate("status-effect");
        DataForgeFileWatcher.CancelPendingRecreate("item");
        DataForgeFileWatcher.CancelPendingRecreate("recipe");
        DataForgeFileWatcher.CancelPendingRecreate("piece");
    }

    private bool pendingHammerModeReload;

    private void Update()
    {
        if (pendingHammerModeReload)
        {
            pendingHammerModeReload = false;
            if (!DataForgeWorldLifecycle.IsShuttingDown) PieceOverrideManager.ReloadSelectedHammerLayout();
        }
        PieceOverrideManager.ApplyPendingSyncedLayout();
        FireplaceFuelCapacity.Update();
        DataForgeIconSync.Update();
        VneiPrefabCleanupGuard.TryPatchVneiIndexAll(_harmony);
        DataForgeApi.DispatchPending();
    }

    private static void OnFireplaceFuelSettingChanged(object sender, EventArgs args)
    {
        ClampFireplaceFuelMultiplier();
        FireplaceFuelCapacity.RequestRefresh();
    }

    private static void ClampFireplaceFuelMultiplier()
    {
        int clamped = Math.Min(FireplaceFuelMultiplierLimit, Math.Max(1, _fireplaceFuelMultiplier.Value));
        if (_fireplaceFuelMultiplier.Value != clamped)
        {
            _fireplaceFuelMultiplier.Value = clamped;
        }
    }

    private void SetupWatcher()
    {
        _watcher?.Dispose();
        _configReloadDebouncer?.Dispose();
        _configReloadDebouncer = DataForgeFileWatcher.CreateDebouncedAction(ReloadDelayTicks, ReloadConfigValues);
        _watcher = DataForgeFileWatcher.Create(
            Paths.ConfigPath,
            ConfigFileName,
            includeSubdirectories: false,
            ReadConfigValues,
            OnConfigWatcherError);
    }

    private void ReadConfigValues(object sender, FileSystemEventArgs e)
    {
        _configReloadDebouncer?.Schedule();
    }

    private void OnConfigWatcherError(object sender, ErrorEventArgs e)
    {
        Log.LogWarning($"Configuration file watcher lost events; scheduling a full reload: {e.GetException().Message}");
        if (!DataForgeFileWatcher.TryRecreate(
                "configuration",
                () =>
                {
                    SetupWatcher();
                    _configReloadDebouncer?.Schedule();
                }))
        {
            ReloadConfigValues();
        }
    }

    private void ReloadConfigValues()
    {
        lock (_reloadLock)
        {
            if (!File.Exists(ConfigFileFullPath))
            {
                Log.LogWarning("Config file does not exist. Skipping reload.");
                return;
            }

            try
            {
                string? configText = ReadFileTextIfExists(ConfigFileFullPath);
                if (string.Equals(_lastConfigFileText, configText, StringComparison.Ordinal))
                {
                    Log.LogDebug("Skipping configuration reload because the config file content did not change.");
                    return;
                }

                Log.LogDebug("Reloading configuration...");
                bool itemOverridesEnabled = ItemOverridesEnabled;
                bool recipeOverridesEnabled = RecipeOverridesEnabled;
                bool statusEffectOverridesEnabled = StatusEffectOverridesEnabled;
                bool pieceOverridesEnabled = PieceOverridesEnabled;
                bool autoMergeHammers = AutoMergeHammers;
                int stackMultiplier = StackableStackMultiplier;
                float weightMultiplier = ItemWeightMultiplier;
                UpgradeMaterialScalingMode upgradeMaterialScaling = UpgradeMaterialScaling;

                _configReloadInProgress = true;
                try
                {
                    SaveWithRespectToConfigSet(reload: true);
                }
                finally
                {
                    _configReloadInProgress = false;
                }

                _lastConfigFileText = ReadFileTextIfExists(ConfigFileFullPath);
                if (statusEffectOverridesEnabled != StatusEffectOverridesEnabled)
                {
                    StatusEffectOverrideManager.ApplyCurrentConfiguration();
                }

                if (itemOverridesEnabled != ItemOverridesEnabled ||
                    stackMultiplier != StackableStackMultiplier ||
                    Math.Abs(weightMultiplier - ItemWeightMultiplier) > 0.0001f)
                {
                    ItemOverrideManager.ApplyCurrentConfiguration();
                }

                if (recipeOverridesEnabled != RecipeOverridesEnabled)
                {
                    RecipeOverrideManager.ApplyCurrentConfiguration();
                }
                else if (upgradeMaterialScaling != UpgradeMaterialScaling)
                {
                    RecipeOverrideManager.RefreshComputedRequirementState();
                }

                if (autoMergeHammers != AutoMergeHammers)
                    PieceOverrideManager.ReloadSelectedHammerLayout();
                if (pieceOverridesEnabled != PieceOverridesEnabled)
                {
                    PieceOverrideManager.ApplyCurrentConfiguration();
                }

                Log.LogInfo("Configuration reload complete.");
            }
            catch (Exception ex)
            {
                Log.LogError($"Error reloading configuration: {ex}");
            }
        }
    }

    private void OnAutoMergeHammersChanged(object sender, EventArgs args)
    {
        if (_configReloadInProgress) return;
        // A configuration UI can change the live value and an external edit can restore
        // the previous disk text before the debounced file watcher sees either write.
        _lastConfigFileText = null;
        if (!UsesLocalAuthorityFiles) return;
        // ServerSync suppresses outbound custom values while processing an admin config update.
        if (ConfigSync.ProcessingServerUpdate) pendingHammerModeReload = true;
        else PieceOverrideManager.ReloadSelectedHammerLayout();
    }

    private void ApplyConfigChange(Action apply)
    {
        if (!_configReloadInProgress)
        {
            apply();
        }
    }

    private void SaveWithRespectToConfigSet(bool reload = false)
    {
        bool originalSaveOnSet = Config.SaveOnConfigSet;
        Config.SaveOnConfigSet = false;
        try
        {
            if (reload)
            {
                Config.Reload();
            }
            else
            {
                Config.Save();
            }
        }
        finally
        {
            Config.SaveOnConfigSet = originalSaveOnSet;
        }
    }

    private static string? ReadFileTextIfExists(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private ConfigEntry<T> HiddenPanelSetting<T>(string name, T value, string description, AcceptableValueBase? range = null) =>
        ConfigEntry(PanelSection, name, value,
            new ConfigDescription(description, range, new ConfigurationManagerAttributes { Browsable = false }), synchronizedSetting: false);

    private ConfigEntry<T> ConfigEntry<T>(
        string group,
        string name,
        T value,
        ConfigDescription description,
        bool synchronizedSetting = true,
        int? order = null)
    {
        object[] tags = description.Tags ?? Array.Empty<object>();
        if (order is not null)
        {
            object[] orderedTags = new object[tags.Length + 1];
            Array.Copy(tags, orderedTags, tags.Length);
            orderedTags[tags.Length] = new ConfigurationManagerAttributes { Order = order.Value };
            tags = orderedTags;
        }

        ConfigDescription extendedDescription = new(
            description.Description + (synchronizedSetting ? " [Synced with Server]" : " [Not Synced with Server]"),
            description.AcceptableValues,
            tags);
        ConfigEntry<T> configEntry = Config.Bind(group, name, value, extendedDescription);
        SyncedConfigEntry<T> syncedConfigEntry = ConfigSync.AddConfigEntry(configEntry);
        syncedConfigEntry.SynchronizedConfig = synchronizedSetting;

        return configEntry;
    }

    private ConfigEntry<T> ConfigEntry<T>(
        string group,
        string name,
        T value,
        string description,
        bool synchronizedSetting = true,
        int? order = null)
    {
        return ConfigEntry(group, name, value, new ConfigDescription(description), synchronizedSetting, order);
    }

    private sealed class ConfigurationManagerAttributes
    {
        [UsedImplicitly] public int? Order = null!;
        [UsedImplicitly] public bool? Browsable = null!;
        [UsedImplicitly] public string? Category = null!;
        [UsedImplicitly] public Action<ConfigEntryBase>? CustomDrawer = null!;
    }
}

public static class ToggleExtensions
{
    public static bool IsOn(this DataForgePlugin.Toggle value)
    {
        return value == DataForgePlugin.Toggle.On;
    }

    public static bool IsOff(this DataForgePlugin.Toggle value)
    {
        return value == DataForgePlugin.Toggle.Off;
    }
}
