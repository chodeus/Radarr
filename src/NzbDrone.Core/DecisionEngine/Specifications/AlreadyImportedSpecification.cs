using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.History;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.DecisionEngine.Specifications
{
    public class AlreadyImportedSpecification : IDownloadDecisionEngineSpecification
    {
        private readonly IHistoryService _historyService;
        private readonly IConfigService _configService;
        private readonly Logger _logger;

        public AlreadyImportedSpecification(IHistoryService historyService,
                                            IConfigService configService,
                                            Logger logger)
        {
            _historyService = historyService;
            _configService = configService;
            _logger = logger;
        }

        public SpecificationPriority Priority => SpecificationPriority.Database;
        public RejectionType Type => RejectionType.Permanent;

        public DownloadSpecDecision IsSatisfiedBy(RemoteMovie subject, ReleaseDecisionInformation information)
        {
            var cdhEnabled = _configService.EnableCompletedDownloadHandling;

            if (!cdhEnabled)
            {
                _logger.Debug("Skipping already imported check because CDH is disabled");
                return DownloadSpecDecision.Accept();
            }

            var movie = subject.Movie;

            _logger.Debug("Performing already imported check on report");
            if (movie != null)
            {
                if (!movie.HasFile)
                {
                    _logger.Debug("Skipping already imported check for movie without file");
                    return DownloadSpecDecision.Accept();
                }

                var historyForMovie = _historyService.GetByMovieId(movie.Id, null);
                var imported = FindImportOfCurrentFile(historyForMovie);

                if (imported == null)
                {
                    return DownloadSpecDecision.Accept();
                }

                var release = subject.Release;

                if (release is TorrentInfo torrentInfo && IsSameDownload(torrentInfo.InfoHash, imported.DownloadId))
                {
                    _logger.Debug("Has same torrent hash as a grabbed and imported release");
                    return DownloadSpecDecision.Reject(DownloadRejectionReason.AlreadyImportedSameHash, "Has same torrent hash as a grabbed and imported release");
                }

                // Only based on title because a release with the same title on another indexer/released at
                // a different time very likely has the exact same content and we don't need to also try it.
                if (GetReleaseTitles(historyForMovie, imported).Any(title => release.Title.IsSameReleaseTitle(title)))
                {
                    _logger.Debug("Has same release name as a grabbed and imported release");
                    return DownloadSpecDecision.Reject(DownloadRejectionReason.AlreadyImportedSameName, "Has same release name as a grabbed and imported release");
                }
            }

            return DownloadSpecDecision.Accept();
        }

        // Not the last grab's import: that grab may have failed. After a deletion nothing ties the file on disk to an import.
        private static MovieHistory FindImportOfCurrentFile(List<MovieHistory> history)
        {
            return history.TakeWhile(h => !IsFileGone(h))
                          .FirstOrDefault(h => h.EventType == MovieHistoryEventType.DownloadFolderImported);
        }

        // The other reasons keep the import valid: an upgrade logs its own, an override re-reads the same file
        private static bool IsFileGone(MovieHistory history)
        {
            return history.EventType == MovieHistoryEventType.MovieFileDeleted &&
                   Enum.TryParse(history.Data.GetValueOrDefault("reason"), out DeleteMediaFileReason reason) &&
                   reason is DeleteMediaFileReason.Manual or DeleteMediaFileReason.MissingFromDisk;
        }

        private static IEnumerable<string> GetReleaseTitles(List<MovieHistory> history, MovieHistory imported)
        {
            return history.Where(h => h.EventType == MovieHistoryEventType.Grabbed && IsSameDownload(h.DownloadId, imported.DownloadId))
                          .Select(h => h.SourceTitle)
                          .Append(imported.SourceTitle);
        }

        // Without an ID, nothing ties a grab to an import
        private static bool IsSameDownload(string downloadId, string otherDownloadId)
        {
            return downloadId.IsNotNullOrWhiteSpace() && downloadId.Equals(otherDownloadId, StringComparison.OrdinalIgnoreCase);
        }
    }
}
