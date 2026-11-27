using System;
using System.Threading;
using System.Threading.Tasks;
using IPA.Utilities.Async;
using SongDetailsCache;
using SongDetailsCache.Structs;
#if LEGATO_EARLY_SCENE_SETUP
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Legato.Beatmaps;
#endif

namespace SongRankedBadge
{
    internal class RankStatusManager
    {
        internal static readonly RankStatusManager Instance = new RankStatusManager();
        
        private SongDetails? _songDetails = null;
        private Task<SongDetails>? _initialization;
        private volatile bool _stopped;
#if LEGATO_EARLY_SCENE_SETUP
        private readonly Dictionary<string, string?> _earlyHashes = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _pendingHashes = new(StringComparer.OrdinalIgnoreCase);
        private bool _readingHashes;
#endif

        internal event Action? Ready;
        internal bool IsReady => !_stopped && _songDetails != null;
        internal bool IsStopped => _stopped;

        internal void Init()
        {
            if (_initialization != null || _stopped) return;
            var ownerScheduler = UnityMainThreadTaskScheduler.Default;
            _initialization = Task.Run(InitializeSongDetails);
            _initialization.ContinueWith(task => CompleteInitialization(task, ownerScheduler),
                CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        private static async Task<SongDetails> InitializeSongDetails()
        {
            Plugin.Log.Debug("Loading song details...");
            return await SongDetails.Init().ConfigureAwait(false);
        }

        private void CompleteInitialization(Task<SongDetails> task, TaskScheduler ownerScheduler)
        {
            if (task.IsFaulted)
            {
                ReportFailure(task.Exception!);
                return;
            }
            if (task.IsCanceled || _stopped) return;
            try
            {
                var publication = Task.Factory.StartNew(() =>
                {
                    if (_stopped) return;
                    _songDetails = task.GetAwaiter().GetResult();
                    Plugin.Log.Debug("Song details loaded.");
                    Ready?.Invoke();
                }, CancellationToken.None, TaskCreationOptions.None, ownerScheduler);
                publication.ContinueWith(completed =>
                {
                    if (completed.IsFaulted) ReportFailure(completed.Exception!);
                }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            }
            catch (Exception error) { ReportFailure(error); }
        }

        private static void ReportFailure(Exception error)
        {
            try { Plugin.Log.Error(error); }
            catch { }
        }

        internal void Stop()
        {
            _stopped = true;
            Ready = null;
            _songDetails = null;
#if LEGATO_EARLY_SCENE_SETUP
            _pendingHashes.Clear();
            _earlyHashes.Clear();
#endif
        }

#if LEGATO_EARLY_SCENE_SETUP
        internal bool TryGetEarlyRank(string levelId, out RankStatus status)
        {
            status = RankStatus.None;
            if (!IsReady) return false;
            if (_earlyHashes.TryGetValue(levelId, out string? hash))
            {
                if (hash != null) status = GetSongRankedStatus(hash);
                return true;
            }

            _pendingHashes.Add(levelId);
            StartHashReader();
            return false;
        }

        private void StartHashReader()
        {
            if (_readingHashes || _stopped || _pendingHashes.Count == 0) return;
            var owner = UnityMainThreadTaskScheduler.Default;
#if LEGATO_EARLY_STANDARD_MAPS
            string root = Path.GetFullPath(EarlyMapFiles.DefaultCustomLevelsDirectory);
#else
            string root = Path.GetFullPath(CustomLevelsModelSO.customLevelsDirectoryPath);
#endif
            string[] ids = _pendingHashes.ToArray();
            _readingHashes = true;
            Task.Run(() => ids.Select(levelId => EarlyMapFiles.FindHash(root, levelId)).ToArray())
                .ContinueWith(task => PublishHashes(ids, task), CancellationToken.None, TaskContinuationOptions.None, owner);
        }

        private void PublishHashes(string[] ids, Task<string?[]> task)
        {
            _readingHashes = false;
            if (task.IsFaulted) ReportFailure(task.Exception!);
            if (_stopped) return;

            string?[]? hashes = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
            for (int index = 0; index < ids.Length; index++)
            {
                _pendingHashes.Remove(ids[index]);
                _earlyHashes[ids[index]] = hashes?[index];
            }
            try { Ready?.Invoke(); }
            catch (Exception error) { ReportFailure(error); }
            StartHashReader();
        }
#endif

        internal RankStatus GetSongRankedStatus(string hash)
        {
            if (_songDetails == null)
            {
                // Data not ready yet
                return RankStatus.None;
            }
            
            hash = hash.ToLower();
            if (_songDetails.songs.FindByHash(hash, out var song))
            {
                var rankedStates = song.rankedStates;
                var uploadFlags = song.uploadFlags;
                
                var ssRank = rankedStates.HasFlag(RankedStates.ScoresaberRanked);
                var blRank = rankedStates.HasFlag(RankedStates.BeatleaderRanked);
                var curated = uploadFlags.HasFlag(UploadFlags.Curated);
                if (ssRank && blRank)
                {
                    return RankStatus.Ranked;
                }

                if (blRank)
                {
                    return RankStatus.BeatLeader;
                }

                if (ssRank)
                {
                    return RankStatus.ScoreSaber;
                }
                
                if (curated)
                {
                    return RankStatus.Curated;
                }
            }

            return RankStatus.None;
        }
    }

    internal enum RankStatus
    {
        None,
        ScoreSaber,
        BeatLeader,
        Ranked, // just ranked, means both
        Curated  // curated comes after ranked status
    }
}
