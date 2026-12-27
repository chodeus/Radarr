using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Download.Aggregation;
using NzbDrone.Core.Download.History;
using NzbDrone.Core.History;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Events;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Download.TrackedDownloads
{
    public interface ITrackedDownloadService
    {
        TrackedDownload Find(string downloadId);
        void StopTracking(string downloadId);
        void StopTracking(List<string> downloadIds);
        TrackedDownload TrackDownload(DownloadClientDefinition downloadClient, DownloadClientItem downloadItem);
        List<TrackedDownload> GetTrackedDownloads();
        void UpdateTrackable(List<TrackedDownload> trackedDownloads);
        void StopTrackingMissing(int downloadClientId, List<string> downloadIds);
    }

    public class TrackedDownloadService : ITrackedDownloadService,
                                          IHandle<MovieGrabbedEvent>,
                                          IHandle<MovieAddedEvent>,
                                          IHandle<MovieEditedEvent>,
                                          IHandle<MoviesBulkEditedEvent>,
                                          IHandle<MoviesDeletedEvent>
    {
        private readonly IParsingService _parsingService;
        private readonly IHistoryService _historyService;
        private readonly IDownloadHistoryService _downloadHistoryService;
        private readonly IRemoteMovieAggregationService _aggregationService;
        private readonly ICustomFormatCalculationService _formatCalculator;
        private readonly IEventAggregator _eventAggregator;
        private readonly Logger _logger;

        private readonly ICached<TrackedDownload> _cache;

        public TrackedDownloadService(IParsingService parsingService,
                                      IHistoryService historyService,
                                      IDownloadHistoryService downloadHistoryService,
                                      IRemoteMovieAggregationService aggregationService,
                                      ICustomFormatCalculationService formatCalculator,
                                      IEventAggregator eventAggregator,
                                      ICacheManager cacheManager,
                                      Logger logger)
        {
            _parsingService = parsingService;
            _historyService = historyService;
            _downloadHistoryService = downloadHistoryService;
            _aggregationService = aggregationService;
            _formatCalculator = formatCalculator;
            _eventAggregator = eventAggregator;
            _logger = logger;

            _cache = cacheManager.GetCache<TrackedDownload>(GetType());
        }

        public TrackedDownload Find(string downloadId)
        {
            return _cache.Find(downloadId);
        }

        public void StopTracking(string downloadId)
        {
            var trackedDownload = _cache.Find(downloadId);

            _cache.Remove(downloadId);
            _eventAggregator.PublishEvent(new TrackedDownloadsRemovedEvent(new List<TrackedDownload> { trackedDownload }));
        }

        public void StopTracking(List<string> downloadIds)
        {
            var trackedDownloads = new List<TrackedDownload>();

            foreach (var downloadId in downloadIds)
            {
                var trackedDownload = _cache.Find(downloadId);

                _cache.Remove(downloadId);
                trackedDownloads.Add(trackedDownload);
            }

            _eventAggregator.PublishEvent(new TrackedDownloadsRemovedEvent(trackedDownloads));
        }

        public TrackedDownload TrackDownload(DownloadClientDefinition downloadClient, DownloadClientItem downloadItem)
        {
            var existingItem = Find(downloadItem.DownloadId);

            if (existingItem != null && existingItem.State != TrackedDownloadState.Downloading)
            {
                LogItemChange(existingItem, existingItem.DownloadItem, downloadItem);

                var isRenamed = existingItem.DownloadItem.Title != downloadItem.Title;

                existingItem.DownloadItem = downloadItem;
                existingItem.IsTrackable = true;

                // The queue and manual import score a blocked download by this mapping
                if (isRenamed && existingItem.State == TrackedDownloadState.ImportBlocked)
                {
                    UpdateCachedItem(existingItem);
                }

                return existingItem;
            }

            var trackedDownload = new TrackedDownload
            {
                DownloadClient = downloadClient.Id,
                DownloadItem = downloadItem,
                Protocol = downloadClient.Protocol,
                IsTrackable = true,
                HasNotifiedManualInteractionRequired = existingItem?.HasNotifiedManualInteractionRequired ?? false
            };

            var mapping = MapRemoteMovie(trackedDownload);
            mapping.ApplyTo(trackedDownload);

            if (mapping.Failure != null)
            {
                trackedDownload.Warn(new TrackedDownloadStatusMessage(trackedDownload.DownloadItem.Title, mapping.Failure));
            }

            if (mapping.DownloadHistory != null)
            {
                trackedDownload.State = GetStateFromHistory(mapping.DownloadHistory.EventType);
            }

            LogItemChange(trackedDownload, existingItem?.DownloadItem, trackedDownload.DownloadItem);

            _cache.Set(trackedDownload.DownloadItem.DownloadId, trackedDownload);
            return trackedDownload;
        }

        public List<TrackedDownload> GetTrackedDownloads()
        {
            return _cache.Values.ToList();
        }

        public void UpdateTrackable(List<TrackedDownload> trackedDownloads)
        {
            var untrackable = GetTrackedDownloads().ExceptBy(t => t.DownloadItem.DownloadId, trackedDownloads, t => t.DownloadItem.DownloadId, StringComparer.CurrentCulture).ToList();

            foreach (var trackedDownload in untrackable)
            {
                trackedDownload.IsTrackable = false;
            }
        }

        public void StopTrackingMissing(int downloadClientId, List<string> downloadIds)
        {
            var present = downloadIds.ToHashSet();
            var missing = GetTrackedDownloads().Where(t => t.DownloadClient == downloadClientId && !present.Contains(t.DownloadItem.DownloadId));

            foreach (var trackedDownload in missing)
            {
                _cache.Remove(trackedDownload.DownloadItem.DownloadId);
            }
        }

        // Builds the mapping on its own objects and never throws, so callers can drop a failed one
        private DownloadMapping MapRemoteMovie(TrackedDownload trackedDownload)
        {
            var downloadItem = trackedDownload.DownloadItem;
            var mapping = new DownloadMapping
            {
                RemoteMovie = trackedDownload.RemoteMovie,
                Indexer = trackedDownload.Indexer,
                Added = trackedDownload.Added,
                GrabbedEvent = trackedDownload.GrabbedEvent
            };

            try
            {
                mapping.DownloadHistory = _downloadHistoryService.GetLatestDownloadHistoryItem(downloadItem.DownloadId);

                var parsedMovieInfo = Parser.Parser.ParseMovieTitle(downloadItem.Title);

                if (parsedMovieInfo != null)
                {
                    var importedMovie = mapping.DownloadHistory is { EventType: DownloadHistoryEventType.DownloadImported }
                        ? MapToMovie(parsedMovieInfo, mapping.DownloadHistory.MovieId)
                        : null;

                    mapping.RemoteMovie = importedMovie ?? _parsingService.Map(parsedMovieInfo, "", 0, null);
                }
                else
                {
                    mapping.RemoteMovie = null;
                }

                var historyItems = _historyService.FindByDownloadId(downloadItem.DownloadId)
                    .OrderByDescending(h => h.Date)
                    .ToList();

                if (historyItems.Any())
                {
                    var firstHistoryItem = historyItems.First();
                    var grabbedEvent = historyItems.FirstOrDefault(v => v.EventType == MovieHistoryEventType.Grabbed);

                    mapping.Indexer = grabbedEvent?.Data?.GetValueOrDefault("indexer");
                    mapping.Added = grabbedEvent?.Date;
                    mapping.GrabbedEvent = grabbedEvent;

                    if (parsedMovieInfo == null ||
                        mapping.RemoteMovie?.Movie == null)
                    {
                        parsedMovieInfo = Parser.Parser.ParseMovieTitle(firstHistoryItem.SourceTitle);

                        if (parsedMovieInfo != null)
                        {
                            mapping.RemoteMovie = MapToMovie(parsedMovieInfo, firstHistoryItem.MovieId) ?? mapping.RemoteMovie;
                        }
                    }

                    if (mapping.RemoteMovie != null)
                    {
                        mapping.RemoteMovie.Release ??= new ReleaseInfo();
                        mapping.RemoteMovie.Release.Indexer = mapping.Indexer;
                        mapping.RemoteMovie.Release.Title = mapping.RemoteMovie.ParsedMovieInfo?.ReleaseTitle;

                        if (Enum.TryParse(grabbedEvent?.Data?.GetValueOrDefault("indexerFlags"), true, out IndexerFlags flags))
                        {
                            mapping.RemoteMovie.Release.IndexerFlags = flags;
                        }

                        if (mapping.DownloadHistory != null)
                        {
                            mapping.RemoteMovie.Release.IndexerId = mapping.DownloadHistory.IndexerId;
                        }
                    }
                }

                if (mapping.RemoteMovie != null)
                {
                    _aggregationService.Augment(mapping.RemoteMovie);

                    // Calculate custom formats
                    mapping.RemoteMovie.CustomFormats = _formatCalculator.ParseCustomFormat(mapping.RemoteMovie, downloadItem.TotalSize);
                }

                // Track it so it can be displayed in the queue even though we can't determine which movie it is for
                if (mapping.RemoteMovie == null)
                {
                    _logger.Trace("No Movie found for download '{0}'", downloadItem.Title);
                }
            }
            catch (MultipleMoviesFoundException e)
            {
                _logger.Debug(e, "Found multiple movies for " + downloadItem.Title);

                mapping.Failure = string.Format("Unable to import automatically, found multiple movies: {0}", string.Join(", ", e.Movies));
            }
            catch (Exception e)
            {
                _logger.Debug(e, "Failed to find movie for " + downloadItem.Title);

                mapping.Failure = "Unable to parse movie from title";
            }

            return mapping;
        }

        // Null when the movie was deleted: its download can outlive it
        private RemoteMovie MapToMovie(ParsedMovieInfo parsedMovieInfo, int movieId)
        {
            try
            {
                return _parsingService.Map(parsedMovieInfo, movieId);
            }
            catch (ModelNotFoundException)
            {
                return null;
            }
        }

        private void LogItemChange(TrackedDownload trackedDownload, DownloadClientItem existingItem, DownloadClientItem downloadItem)
        {
            if (existingItem == null ||
                existingItem.Status != downloadItem.Status ||
                existingItem.CanBeRemoved != downloadItem.CanBeRemoved ||
                existingItem.CanMoveFiles != downloadItem.CanMoveFiles)
            {
                _logger.Debug("Tracking '{0}:{1}': ClientState={2}{3} RadarrStage={4} Movie='{5}' OutputPath={6}.",
                    downloadItem.DownloadClientInfo.Name,
                    downloadItem.Title,
                    downloadItem.Status,
                    downloadItem.CanBeRemoved ? "" : downloadItem.CanMoveFiles ? " (busy)" : " (readonly)",
                    trackedDownload.State,
                    trackedDownload.RemoteMovie?.ParsedMovieInfo,
                    downloadItem.OutputPath);
            }
        }

        // A failed remap keeps the previous mapping and status: the queue keeps its movie and the reason it's blocked
        private void UpdateCachedItem(TrackedDownload trackedDownload)
        {
            var mapping = MapRemoteMovie(trackedDownload);

            if (mapping.Failure == null)
            {
                mapping.ApplyTo(trackedDownload);
            }
        }

        private static TrackedDownloadState GetStateFromHistory(DownloadHistoryEventType eventType)
        {
            switch (eventType)
            {
                case DownloadHistoryEventType.DownloadImported:
                    return TrackedDownloadState.Imported;
                case DownloadHistoryEventType.DownloadFailed:
                    return TrackedDownloadState.Failed;
                case DownloadHistoryEventType.DownloadIgnored:
                    return TrackedDownloadState.Ignored;
                default:
                    return TrackedDownloadState.Downloading;
            }
        }

        public void Handle(MovieGrabbedEvent message)
        {
            if (message.DownloadId.IsNullOrWhiteSpace())
            {
                return;
            }

            var trackedDownload = _cache.Find(message.DownloadId);

            if (trackedDownload is { State: TrackedDownloadState.Imported or
                                            TrackedDownloadState.Failed or
                                            TrackedDownloadState.Ignored })
            {
                _cache.Remove(message.DownloadId);
            }
        }

        public void Handle(MovieAddedEvent message)
        {
            var cachedItems = _cache.Values
                .Where(t =>
                    t.RemoteMovie?.Movie == null ||
                    message.Movie?.TmdbId == t.RemoteMovie.Movie.TmdbId)
                .ToList();

            if (cachedItems.Any())
            {
                cachedItems.ForEach(UpdateCachedItem);

                _eventAggregator.PublishEvent(new TrackedDownloadRefreshedEvent(GetTrackedDownloads()));
            }
        }

        public void Handle(MovieEditedEvent message)
        {
            var cachedItems = _cache.Values
                .Where(t =>
                    t.RemoteMovie?.Movie != null &&
                    (t.RemoteMovie.Movie.Id == message.Movie?.Id || t.RemoteMovie.Movie.TmdbId == message.Movie?.TmdbId))
                .ToList();

            if (cachedItems.Any())
            {
                cachedItems.ForEach(UpdateCachedItem);

                _eventAggregator.PublishEvent(new TrackedDownloadRefreshedEvent(GetTrackedDownloads()));
            }
        }

        public void Handle(MoviesBulkEditedEvent message)
        {
            var cachedItems = _cache.Values
                .Where(t =>
                    t.RemoteMovie?.Movie != null &&
                    message.Movies.Any(m => m.Id == t.RemoteMovie.Movie.Id || m.TmdbId == t.RemoteMovie.Movie.TmdbId))
                .ToList();

            if (cachedItems.Any())
            {
                cachedItems.ForEach(UpdateCachedItem);

                _eventAggregator.PublishEvent(new TrackedDownloadRefreshedEvent(GetTrackedDownloads()));
            }
        }

        public void Handle(MoviesDeletedEvent message)
        {
            var cachedItems = _cache.Values
                .Where(t =>
                    t.RemoteMovie?.Movie != null &&
                    message.Movies.Any(m => m.Id == t.RemoteMovie.Movie.Id || m.TmdbId == t.RemoteMovie.Movie.TmdbId))
                .ToList();

            if (cachedItems.Any())
            {
                cachedItems.ForEach(UpdateCachedItem);

                _eventAggregator.PublishEvent(new TrackedDownloadRefreshedEvent(GetTrackedDownloads()));
            }
        }

        private class DownloadMapping
        {
            public DownloadHistory DownloadHistory { get; set; }
            public RemoteMovie RemoteMovie { get; set; }
            public string Indexer { get; set; }
            public DateTime? Added { get; set; }
            public MovieHistory GrabbedEvent { get; set; }
            public string Failure { get; set; }

            public void ApplyTo(TrackedDownload trackedDownload)
            {
                trackedDownload.RemoteMovie = RemoteMovie;
                trackedDownload.Indexer = Indexer;
                trackedDownload.Added = Added;
                trackedDownload.GrabbedEvent = GrabbedEvent;
            }
        }
    }
}
