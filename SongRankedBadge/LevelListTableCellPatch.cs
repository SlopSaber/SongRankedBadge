using System;
using System.Collections.Generic;
using HMUI;
using TMPro;
using UnityEngine;
using UObject = UnityEngine.Object;
using SongRankedBadge.Configuration;

namespace SongRankedBadge
{
    public class LevelListTableCellPatch
    {
#if !BEAT_SABER_1_11_1 && !LEGATO_EARLY_SCENE_SETUP
        private const float OriginalBadgeBottomOffset = 0.5f;
#endif

        // DF166FFF
        private static readonly Color c_promoOG = new Color32(0xDF, 0x16, 0x6F, 0xFF);
        private static readonly Color c_curated = new Color32(0x00,0xBC,0x8C, 0xFF);
        private static readonly Color c_ranked = c_promoOG; // same as the og promo 
        private static readonly Color c_blranked = new Color32(0x8B, 0x63, 0xBB, 0xFF);
        private static readonly Color c_ssranked = new Color32(0xED, 0xCC, 0x08, 0xFF);

        private static readonly Dictionary<RankStatus, Color> Colors = new Dictionary<RankStatus, Color>
        {
            [RankStatus.None] = c_promoOG,
            [RankStatus.Curated] = c_curated,
            [RankStatus.Ranked] = c_ranked,
            [RankStatus.BeatLeader] = c_blranked,
            [RankStatus.ScoreSaber] = c_ssranked
        };

        private static readonly Dictionary<RankStatus, string> Texts = new Dictionary<RankStatus, string>
        {
            [RankStatus.None] = "",
            [RankStatus.Curated] = "Curated",
            [RankStatus.Ranked] = "Ranked",
            [RankStatus.BeatLeader] = "BL Ranked",
            [RankStatus.ScoreSaber] = "SS Ranked"
        };

        internal static void Initialize() => Legato.Presentation.LevelListBadgeBindings.Initialize(
            () => RankStatusManager.Instance.IsStopped, () => RankStatusManager.Instance.IsReady, ApplyBadge);
        internal static void ClearBindings() => Legato.Presentation.LevelListBadgeBindings.ClearBindings();
        internal static void PruneRetiredBindings() => Legato.Presentation.LevelListBadgeBindings.PruneRetiredBindings();
        internal static void RefreshReadyCells() => Legato.Presentation.LevelListBadgeBindings.RefreshReadyCells();

#if LEGATO_EARLY_SCENE_SETUP
        private static bool ApplyBadge(string levelId, GameObject badge, Func<bool> isCurrent)
        {
            if (!CanApply(isCurrent) || !RankStatusManager.Instance.TryGetEarlyRank(levelId, out RankStatus status)) return false;

            bool show = status != RankStatus.None && (status != RankStatus.Curated || PluginConfig.Instance.ShowCurated);
            badge.SetActive(show);
            if (show && CanApply(isCurrent))
            {
                badge.GetComponent<UnityEngine.UI.Image>().color = PluginConfig.Instance.DifferentColor ? Colors[status] : c_promoOG;
                badge.transform.Find("PromoText").GetComponent<TMP_Text>().text = status == RankStatus.Curated || PluginConfig.Instance.DifferentText
                    ? Texts[status]
                    : Texts[RankStatus.Ranked];
            }
            return CanApply(isCurrent);
        }
#else
        private static bool ApplyBadge(BeatmapLevel beatmapLevel, bool isPromoted, GameObject ____promoBadgeGo, Func<bool>? isCurrent = null)
        {
            if (!CanApply(isCurrent)) return false;
            
            RankStatus rankedStatus = RankStatus.None;
            try
            {
                var hash = SongCore.Collections.GetCustomLevelHash(beatmapLevel.levelID);
                rankedStatus = RankStatusManager.Instance.GetSongRankedStatus(hash);
            }
            catch (Exception e)
            {
                Plugin.Log.Warn($"Cannot get rank status: {e.Message}");
                Plugin.Log.Debug(e);
                return false;
            }

#if DEBUG
            Plugin.Log.Debug($"{beatmapLevel.songName}: {rankedStatus}");
#endif
            
            try
            {
                if (rankedStatus == RankStatus.Curated && !PluginConfig.Instance.ShowCurated)
                {
                    rankedStatus = RankStatus.None;
                }
                
                var shouldApply = rankedStatus != RankStatus.None;

                if (!CanApply(isCurrent)) return false;
                ____promoBadgeGo.SetActive(isPromoted || shouldApply);
                if (!CanApply(isCurrent)) return false;

#if !BEAT_SABER_1_11_1
                var badgeRect = ____promoBadgeGo.GetComponent<RectTransform>();
                var badgePosition = badgeRect.anchoredPosition;
                badgePosition.y = shouldApply ? 0f : OriginalBadgeBottomOffset;
                badgeRect.anchoredPosition = badgePosition;
                if (!CanApply(isCurrent)) return false;
#endif

                var promoTextGo = ____promoBadgeGo.transform.Find("PromoText").gameObject;
                var promoTextBg = ____promoBadgeGo.GetComponent<ImageView>();
#if !BEAT_SABER_1_11_1
                var localization = promoTextGo.GetComponent<LocalizedTextMeshProUGUI>();
                // can't simply destroy the script, this cell may be reused.
                localization.enabled = !shouldApply;
                if (!CanApply(isCurrent)) return false;
#endif

                if (shouldApply)
                {
                    // change the text and badge color
                    var promoText = promoTextGo.GetComponent<TMP_Text>();

                    promoTextBg.color = PluginConfig.Instance.DifferentColor ? Colors[rankedStatus] : c_promoOG;
                    if (!CanApply(isCurrent)) return false;

                    promoText.text = rankedStatus == RankStatus.Curated || PluginConfig.Instance.DifferentText ? Texts[rankedStatus] : Texts[RankStatus.Ranked];
                }
                else
                {
                    // the original text will be restored by the localization script
                    promoTextBg.color = c_promoOG;
                }
                return CanApply(isCurrent);
            }
            catch (NullReferenceException e)
            {
                Plugin.Log.Debug(e);
            }
            catch (Exception e)
            {
                Plugin.Log.Warn($"Cannot change badge text: {e.Message}");
                Plugin.Log.Debug(e);
            }
            return false;
        }
#endif

        private static bool CanApply(Func<bool>? isCurrent) => !RankStatusManager.Instance.IsStopped &&
            PluginConfig.Instance.ModEnable && (isCurrent == null || isCurrent());
    }

}
