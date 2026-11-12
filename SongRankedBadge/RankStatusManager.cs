using System;
using System.Threading;
using System.Threading.Tasks;
using IPA.Utilities.Async;
using SongDetailsCache;
using SongDetailsCache.Structs;

namespace SongRankedBadge
{
    internal class RankStatusManager
    {
        internal static readonly RankStatusManager Instance = new RankStatusManager();
        
        private SongDetails? _songDetails = null;
        private Task<SongDetails>? _initialization;
        private volatile bool _stopped;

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
        }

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
