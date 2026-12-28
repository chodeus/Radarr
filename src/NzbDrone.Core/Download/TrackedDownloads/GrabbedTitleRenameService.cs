using System;
using System.Linq;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Download.Aggregation;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.Download.TrackedDownloads
{
    public class GrabbedTitleRenameService : IHandleAsync<TrackedDownloadRefreshedEvent>
    {
        private static readonly TimeSpan RenameRetryDelay = TimeSpan.FromMinutes(15);

        private readonly IProvideDownloadClient _downloadClientProvider;
        private readonly ICustomFormatCalculationService _formatCalculator;
        private readonly IParsingService _parsingService;
        private readonly IRemoteMovieAggregationService _aggregationService;
        private readonly ICached<bool> _renameAttempts;
        private readonly Logger _logger;

        public GrabbedTitleRenameService(IProvideDownloadClient downloadClientProvider,
                                         ICustomFormatCalculationService formatCalculator,
                                         IParsingService parsingService,
                                         IRemoteMovieAggregationService aggregationService,
                                         ICacheManager cacheManager,
                                         Logger logger)
        {
            _downloadClientProvider = downloadClientProvider;
            _formatCalculator = formatCalculator;
            _parsingService = parsingService;
            _aggregationService = aggregationService;
            _renameAttempts = cacheManager.GetCache<bool>(GetType());
            _logger = logger;
        }

        public void HandleAsync(TrackedDownloadRefreshedEvent message)
        {
            var clients = _downloadClientProvider.GetDownloadClients().ToDictionary(c => c.Definition.Id);

            // The last refresh marked the downloads of a client it couldn't reach untrackable, which spares that client a request here
            foreach (var trackedDownload in message.TrackedDownloads.Where(IsWaitingForImport))
            {
                var downloadItem = trackedDownload.DownloadItem;

                try
                {
                    if (!clients.TryGetValue(trackedDownload.DownloadClient, out var client) ||
                        !client.CanRenameItem ||
                        !ShouldRename(trackedDownload))
                    {
                        continue;
                    }

                    // Republished events still carry the old name until the next refresh, so one attempt covers them
                    _renameAttempts.Set(AttemptKey(trackedDownload), true, RenameRetryDelay);
                    client.RenameItem(downloadItem, trackedDownload.GrabbedEvent.SourceTitle);
                }
                catch (Exception e)
                {
                    _logger.Warn(e, "Couldn't rename {0} to its grabbed release title", downloadItem.Title);
                }
            }
        }

        private static bool IsWaitingForImport(TrackedDownload trackedDownload)
        {
            return trackedDownload.IsTrackable &&
                   trackedDownload.State is TrackedDownloadState.Downloading or TrackedDownloadState.ImportBlocked;
        }

        private bool ShouldRename(TrackedDownload trackedDownload)
        {
            var downloadItem = trackedDownload.DownloadItem;
            var grabbedTitle = trackedDownload.GrabbedEvent?.SourceTitle;

            if (grabbedTitle == null || trackedDownload.RemoteMovie?.Movie == null)
            {
                return false;
            }

            // A magnet is named by its hash until its metadata arrives; a rename would hide its real name
            if (downloadItem.Title.EqualsIgnoreCase(downloadItem.DownloadId) ||
                downloadItem.Title.IsSameReleaseTitle(grabbedTitle) ||
                _renameAttempts.Find(AttemptKey(trackedDownload)))
            {
                return false;
            }

            var grabbedMovieInfo = Parser.Parser.ParseMovieTitle(grabbedTitle);

            if (grabbedMovieInfo == null)
            {
                return false;
            }

            // Not RemoteMovie's: that one is mapped from the grabbed title when the client name leads to no movie
            var clientMovieInfo = Parser.Parser.ParseMovieTitle(downloadItem.Title);

            if (clientMovieInfo != null && !IsBetter(grabbedMovieInfo, clientMovieInfo, trackedDownload))
            {
                return false;
            }

            if (!IsForSameMovie(grabbedMovieInfo, trackedDownload.RemoteMovie.Movie))
            {
                _logger.Debug("Not renaming {0}, its grabbed release title alone doesn't lead to {1}", downloadItem.Title, trackedDownload.RemoteMovie.Movie);
                return false;
            }

            return true;
        }

        private bool IsBetter(ParsedMovieInfo grabbedMovieInfo, ParsedMovieInfo clientMovieInfo, TrackedDownload trackedDownload)
        {
            var qualityProfile = trackedDownload.RemoteMovie.Movie.QualityProfile;
            var qualityComparison = new QualityModelComparer(qualityProfile).Compare(grabbedMovieInfo.Quality, clientMovieInfo.Quality);

            if (qualityComparison != 0)
            {
                return qualityComparison > 0;
            }

            return Score(grabbedMovieInfo, trackedDownload) > Score(clientMovieInfo, trackedDownload);
        }

        // Only the names may decide, so both get the client's size and the same release; mirrors TrackedDownloadService's mapping
        private int Score(ParsedMovieInfo movieInfo, TrackedDownload trackedDownload)
        {
            var release = trackedDownload.RemoteMovie.Release;
            var remoteMovie = new RemoteMovie
            {
                ParsedMovieInfo = movieInfo,
                Movie = trackedDownload.RemoteMovie.Movie,
                Languages = movieInfo.Languages,
                Release = new ReleaseInfo
                {
                    Title = movieInfo.ReleaseTitle,
                    Indexer = release?.Indexer,
                    IndexerId = release?.IndexerId ?? 0,
                    IndexerFlags = release?.IndexerFlags ?? 0
                }
            };

            _aggregationService.Augment(remoteMovie);

            var formats = _formatCalculator.ParseCustomFormat(remoteMovie, trackedDownload.DownloadItem.TotalSize);

            return remoteMovie.Movie.QualityProfile.CalculateCustomFormatScore(formats);
        }

        // Tracking and import find the movie by the client name, so a rename must not lead them to another or to none
        private bool IsForSameMovie(ParsedMovieInfo grabbedMovieInfo, Movie movie)
        {
            try
            {
                return _parsingService.Map(grabbedMovieInfo, "", 0, null)?.Movie?.Id == movie.Id;
            }
            catch (MultipleMoviesFoundException)
            {
                return false;
            }
        }

        private static string AttemptKey(TrackedDownload trackedDownload)
        {
            return $"{trackedDownload.DownloadClient}_{trackedDownload.DownloadItem.DownloadId}";
        }
    }
}
