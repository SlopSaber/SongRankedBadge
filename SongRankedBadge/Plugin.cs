using IPA;
using IPA.Config.Stores;
using System.Reflection;
using HarmonyLib;
using BeatSaberMarkupLanguage.Settings;
using Legato.Presentation;
using System;
using SongRankedBadge.Configuration;
using SongRankedBadge.UI;
using IPALogger = IPA.Logging.Logger;
using Conf = IPA.Config.Config;

namespace SongRankedBadge
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    [NoEnableDisable]
    public class Plugin
    {
        internal static Plugin Instance { get; private set; } = null!;
        internal static IPALogger Log { get; private set; } = null!;

        private readonly Harmony _harmony = new Harmony("com.github.qe201020335.SongRankedBadge");

        private readonly ModSettings _modSettings;
        private readonly IDisposable _menuSubscription;

        [Init]
        public Plugin(IPALogger logger, Conf conf)
        {
            Instance = this;
            Log = logger;
            RankStatusManager.Instance.Ready += LevelListTableCellPatch.RefreshReadyCells;
            RankStatusManager.Instance.Init();
            PluginConfig.Instance = conf.Generated<PluginConfig>();
            _modSettings = new ModSettings();
            Log.Debug("Config loaded");
            LevelListTableCellPatch.Initialize();
            _harmony.PatchAll(Assembly.GetExecutingAssembly());
            _menuSubscription = MainMenuEvents.Subscribe(OnMenuLoad);
            Log.Info("SongRankedBadge initialized.");
        }

        private void OnMenuLoad()
        {
            LevelListTableCellPatch.PruneRetiredBindings();
            BSMLSettings.Instance.AddSettingsMenu("Ranked Badge", "SongRankedBadge.UI.configMenu.bsml", _modSettings);
        }

        [OnExit]
        public void OnExit()
        {
            _menuSubscription.Dispose();
            RankStatusManager.Instance.Stop();
            LevelListTableCellPatch.ClearBindings();
        }
    }
}
