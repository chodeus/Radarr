using System;
using System.Linq;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Download
{
    public interface IDuplicateReleaseCache
    {
        void Remember(ReleaseInfo release, string infoHash);
        string Find(RemoteMovie remoteMovie);
    }

    public class DuplicateReleaseCache : IDuplicateReleaseCache
    {
        // HistorySpecification's window for a recent grab
        private static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

        private readonly IProvideDownloadClient _downloadClientProvider;
        private readonly ICached<DuplicateRelease> _cache;
        private readonly Logger _logger;

        // Remember's writes and Find's removal; never held across the client check
        private readonly object _lock = new object();

        public DuplicateReleaseCache(IProvideDownloadClient downloadClientProvider, ICacheManager cacheManager, Logger logger)
        {
            _downloadClientProvider = downloadClientProvider;
            _cache = cacheManager.GetCache<DuplicateRelease>(GetType());
            _logger = logger;
        }

        public void Remember(ReleaseInfo release, string infoHash)
        {
            var duplicate = new DuplicateRelease(infoHash);
            var listingKey = ListingKey(release);

            lock (_lock)
            {
                if (infoHash.IsNotNullOrWhiteSpace())
                {
                    _cache.Set(HashKey(infoHash), duplicate, Lifetime);
                }

                if (listingKey != null)
                {
                    _cache.Set(listingKey, duplicate, Lifetime);
                }
            }
        }

        // A known hash decides; otherwise only the same listing matches, never another one sharing its title
        public string Find(RemoteMovie remoteMovie)
        {
            var release = remoteMovie.Release;
            var key = release is TorrentInfo torrentInfo && torrentInfo.InfoHash.IsNotNullOrWhiteSpace()
                ? HashKey(torrentInfo.InfoHash)
                : ListingKey(release);

            var duplicate = key == null ? null : _cache.Find(key);

            if (duplicate == null)
            {
                return null;
            }

            var heldBy = HeldBy(duplicate, remoteMovie);

            if (heldBy != null)
            {
                return heldBy;
            }

            // A refusal remembered during the check replaced this entry, and it stays
            lock (_lock)
            {
                if (ReferenceEquals(_cache.Find(key), duplicate))
                {
                    _cache.Remove(key);
                }
            }

            return null;
        }

        // Only when every client the grab could go to has it. A check that can't be made lets the grab through.
        private string HeldBy(DuplicateRelease duplicate, RemoteMovie remoteMovie)
        {
            try
            {
                if (duplicate.InfoHash.IsNullOrWhiteSpace())
                {
                    return null;
                }

                var clients = _downloadClientProvider.GetClientsForGrab(remoteMovie.Release.DownloadProtocol, remoteMovie.Release.IndexerId, tags: remoteMovie.Movie?.Tags);

                return clients.All(c => c is ITorrentPresenceCheck presence && presence.HasTorrent(duplicate.InfoHash)) ? clients.FirstOrDefault()?.Definition.Name : null;
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Unable to check whether a download client still has {0}", duplicate.InfoHash);

                return null;
            }
        }

        private static string HashKey(string infoHash)
        {
            return $"hash:{infoHash.ToLowerInvariant()}";
        }

        private static string ListingKey(ReleaseInfo release)
        {
            return release.Guid.IsNullOrWhiteSpace() ? null : $"guid:{release.DownloadProtocol}:{release.IndexerId}:{release.Guid}";
        }

        private class DuplicateRelease
        {
            public DuplicateRelease(string infoHash)
            {
                InfoHash = infoHash;
            }

            public string InfoHash { get; }
        }
    }
}
