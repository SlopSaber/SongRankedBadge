using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HMUI;
using IPA.Utilities;
using SongDetailsCache.Structs;
using TMPro;
using UnityEngine;
using UObject = UnityEngine.Object;
using BGLib.Polyglot;
using SongRankedBadge.Configuration;

namespace SongRankedBadge
{
    [HarmonyPatch(typeof(LevelListTableCell), nameof(LevelListTableCell.SetDataFromLevelAsync))]
    public class LevelListTableCellPatch
    {
        private const float OriginalBadgeBottomOffset = 0.5f;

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

#if BEAT_SABER_1453
        private sealed class CellBinding
        {
            internal readonly LevelListTableCell Cell;
            internal readonly BeatmapLevel Level;
            internal readonly bool IsPromoted;
            internal readonly GameObject Badge;
            internal bool Prepared;
            internal bool Pooled;
            internal bool ReadyApplied;

            internal CellBinding(LevelListTableCell cell, BeatmapLevel level, bool isPromoted, GameObject badge)
            {
                Cell = cell;
                Level = level;
                IsPromoted = isPromoted;
                Badge = badge;
            }
        }

        private static ConditionalWeakTable<LevelListTableCell, CellBinding> _bindings = new ConditionalWeakTable<LevelListTableCell, CellBinding>();
        private static readonly List<WeakReference<CellBinding>> TrackedCells = new List<WeakReference<CellBinding>>();
        private static readonly AccessTools.FieldRef<LevelListTableCell, BeatmapLevel> CurrentLevel = AccessTools.FieldRefAccess<LevelListTableCell, BeatmapLevel>("_beatmapLevel");
        private static readonly AccessTools.FieldRef<LevelListTableCell, GameObject> CurrentBadge = AccessTools.FieldRefAccess<LevelListTableCell, GameObject>("_promoBadgeGo");
        private static readonly AccessTools.FieldRef<TableCell, ITableCellOwner> CurrentOwner = AccessTools.FieldRefAccess<TableCell, ITableCellOwner>("_tableCellOwner");

        [HarmonyPrefix]
        private static void Prefix(LevelListTableCell __instance, BeatmapLevel beatmapLevel, bool isPromoted,
            string ____settingDataFromLevelId, GameObject ____promoBadgeGo, out CellBinding? __state)
        {
            __state = null;
            if (RankStatusManager.Instance.IsStopped || beatmapLevel == null || ____settingDataFromLevelId == beatmapLevel.levelID) return;
            _bindings.Remove(__instance);
            PruneBindings();
            __state = new CellBinding(__instance, beatmapLevel, isPromoted, ____promoBadgeGo);
            _bindings.Add(__instance, __state);
            TrackedCells.Add(new WeakReference<CellBinding>(__state));
        }

        [HarmonyPostfix]
        private static void Postfix(LevelListTableCell __instance, CellBinding? __state)
        {
            if (__state != null && IsStored(__state) && ReferenceEquals(CurrentLevel(__instance), __state.Level))
                __state.Prepared = true;
            if (_bindings.TryGetValue(__instance, out var binding))
            {
                if (__state == null && binding.Pooled && binding.Prepared &&
                    ReferenceEquals(CurrentLevel(__instance), binding.Level) && ReferenceEquals(CurrentBadge(__instance), binding.Badge))
                {
                    // A skipped native call retains the previously admitted level and promotion flag.
                    binding = new CellBinding(__instance, binding.Level, binding.IsPromoted, binding.Badge) { Prepared = true };
                    _bindings.Remove(__instance);
                    _bindings.Add(__instance, binding);
                    TrackedCells.Add(new WeakReference<CellBinding>(binding));
                }
                if (IsCurrent(binding, false)) PublishBadge(binding, false);
            }
            PruneBindings();
        }

        private static bool IsStored(CellBinding binding) => binding.Cell != null &&
            _bindings.TryGetValue(binding.Cell, out var current) && ReferenceEquals(current, binding);

        private static bool IsCurrent(CellBinding binding, bool requireVisible)
        {
            if (!binding.Prepared || binding.Pooled || !IsStored(binding) || binding.Badge == null ||
                !ReferenceEquals(CurrentLevel(binding.Cell), binding.Level) ||
                !ReferenceEquals(CurrentBadge(binding.Cell), binding.Badge)) return false;
            if (!requireVisible) return true;
            if (!binding.Cell.isActiveAndEnabled || !binding.Cell.gameObject.activeInHierarchy ||
                !(CurrentOwner(binding.Cell) is TableView table) || table == null || !table.isActiveAndEnabled)
                return false;
            foreach (var cell in table.visibleCells)
                if (ReferenceEquals(cell, binding.Cell)) return true;
            return false;
        }

        private static void PruneBindings()
        {
            for (int i = TrackedCells.Count - 1; i >= 0; --i)
                if (!TrackedCells[i].TryGetTarget(out var binding) || !IsStored(binding) || binding.Pooled || binding.ReadyApplied)
                    TrackedCells.RemoveAt(i);
        }

        internal static void RetireCell(LevelListTableCell cell)
        {
            if (_bindings.TryGetValue(cell, out var binding)) binding.Pooled = true;
            PruneBindings();
        }

        private static void PublishBadge(CellBinding binding, bool requireVisible)
        {
            if (ApplyBadge(binding.Level, binding.IsPromoted, binding.Badge, () => IsCurrent(binding, requireVisible)) &&
                RankStatusManager.Instance.IsReady && IsCurrent(binding, requireVisible))
                binding.ReadyApplied = true;
        }

        internal static void RefreshCell(LevelListTableCell cell)
        {
            if (RankStatusManager.Instance.IsReady && _bindings.TryGetValue(cell, out var binding) &&
                !binding.ReadyApplied && IsCurrent(binding, true)) PublishBadge(binding, true);
            PruneBindings();
        }

        internal static void RefreshTable(TableView table) => RefreshBindings(table);

        private static void RefreshBindings(TableView? table)
        {
            PruneBindings();
            if (!RankStatusManager.Instance.IsReady) return;
            foreach (var reference in TrackedCells.ToArray())
            {
                if (reference.TryGetTarget(out var binding) && !binding.ReadyApplied && IsCurrent(binding, true) &&
                    (table == null || ReferenceEquals(CurrentOwner(binding.Cell), table))) PublishBadge(binding, true);
            }
            PruneBindings();
        }
#else
        [HarmonyPostfix]
        private static void Postfix(ref BeatmapLevel beatmapLevel, ref bool isPromoted, GameObject ____promoBadgeGo)
            => ApplyBadge(beatmapLevel, isPromoted, ____promoBadgeGo);
#endif

        internal static void ClearBindings()
        {
#if BEAT_SABER_1453
            _bindings = new ConditionalWeakTable<LevelListTableCell, CellBinding>();
            TrackedCells.Clear();
#endif
        }

        internal static void PruneRetiredBindings()
        {
#if BEAT_SABER_1453
            PruneBindings();
#endif
        }

        internal static void RefreshReadyCells()
        {
#if BEAT_SABER_1453
            RefreshBindings(null);
#endif
        }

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

                var badgeRect = ____promoBadgeGo.GetComponent<RectTransform>();
                var badgePosition = badgeRect.anchoredPosition;
                badgePosition.y = shouldApply ? 0f : OriginalBadgeBottomOffset;
                badgeRect.anchoredPosition = badgePosition;
                if (!CanApply(isCurrent)) return false;

                var promoTextGo = ____promoBadgeGo.transform.Find("PromoText").gameObject;
                var localization = promoTextGo.GetComponent<LocalizedTextMeshProUGUI>();
                var promoTextBg = ____promoBadgeGo.GetComponent<ImageView>();
                // can't simply destroy the script, this cell may be reused.
                localization.enabled = !shouldApply;
                if (!CanApply(isCurrent)) return false;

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

        private static bool CanApply(Func<bool>? isCurrent) => !RankStatusManager.Instance.IsStopped &&
            PluginConfig.Instance.ModEnable && (isCurrent == null || isCurrent());
    }

#if BEAT_SABER_1453
    [HarmonyPatch(typeof(LevelListTableCell), "WasPreparedForReuse")]
    internal static class LevelListTableCellReusePatch
    {
        [HarmonyPrefix]
        private static void Prefix(LevelListTableCell __instance) => LevelListTableCellPatch.RetireCell(__instance);
    }

    [HarmonyPatch(typeof(TableView), "AddCellToReusableCells")]
    internal static class LevelListTableCellPoolPatch
    {
        [HarmonyPrefix]
        private static void Prefix(TableCell cell)
        {
            if (cell is LevelListTableCell levelCell) LevelListTableCellPatch.RetireCell(levelCell);
        }
    }

    [HarmonyPatch(typeof(TableCell), nameof(TableCell.TableViewSetup))]
    internal static class LevelListTableCellOwnerPatch
    {
        [HarmonyPostfix]
        private static void Postfix(TableCell __instance)
        {
            if (__instance is LevelListTableCell cell) LevelListTableCellPatch.RefreshCell(cell);
        }
    }

    [HarmonyPatch(typeof(TableView), nameof(TableView.Show))]
    internal static class LevelListTableShowPatch
    {
        [HarmonyPostfix]
        private static void Postfix(TableView __instance) => LevelListTableCellPatch.RefreshTable(__instance);
    }

    [HarmonyPatch(typeof(TableView), "OnEnable")]
    internal static class LevelListTableEnablePatch
    {
        [HarmonyPostfix]
        private static void Postfix(TableView __instance) => LevelListTableCellPatch.RefreshTable(__instance);
    }
#endif
}
