using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Http;
using NzbDrone.Core.Blocklisting;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.Clients;
using NzbDrone.Core.Download.Pending;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.History;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Queue;
using NzbDrone.SignalR;
using NzbDrone.Test.Common;
using Radarr.Api.V3.Queue;

namespace NzbDrone.Api.Test.v3.Queue
{
    [TestFixture]
    public class QueueBulkActionFixture : TestBase
    {
        private Mock<IPendingReleaseService> _pendingReleaseService;
        private Mock<IDownloadService> _downloadService;
        private Mock<IQueueService> _queueService;
        private Mock<ITrackedDownloadService> _trackedDownloadService;
        private Mock<IHistoryService> _historyService;
        private Mock<IEventAggregator> _eventAggregator;
        private Mock<IDownloadClient> _downloadClient;

        [SetUp]
        public void Setup()
        {
            _pendingReleaseService = new Mock<IPendingReleaseService>();
            _downloadService = new Mock<IDownloadService>();
            _queueService = new Mock<IQueueService>();
            _trackedDownloadService = new Mock<ITrackedDownloadService>();
            _historyService = new Mock<IHistoryService>();
            _eventAggregator = new Mock<IEventAggregator>();
            _downloadClient = new Mock<IDownloadClient>();

            _historyService.Setup(h => h.Find(It.IsAny<string>(), MovieHistoryEventType.Grabbed)).Returns(new List<MovieHistory>());
            _downloadService.Setup(s => s.DownloadReport(It.IsAny<RemoteMovie>(), null)).Returns(Task.CompletedTask);
        }

        [Test]
        public async Task should_grab_every_release_it_can_and_name_each_failure()
        {
            var failing = GivenPending(101, "Movie.One.2020.1080p");
            var last = GivenPending(102, "Movie.Two.2021.1080p");
            _downloadService.Setup(s => s.DownloadReport(failing, null))
                            .ThrowsAsync(new DownloadClientUnavailableException("Torrent download client is not available"));

            var (status, message) = await Answer(() => Grab(101, 999, 102, 102));

            _downloadService.Verify(s => s.DownloadReport(last, null), Times.Once());
            status.Should().Be(HttpStatusCode.Conflict);
            message.Should().Be("Couldn't grab:\nMovie.One.2020.1080p: Torrent download client is not available\nQueue item 999: not a pending release");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task should_remove_every_item_it_can_and_name_each_failure()
        {
            GivenPending(101, "Movie.One.2020.1080p");
            var failing = GivenTrackedDownload(11, "Movie.Two.2021.1080p");
            var last = GivenTrackedDownload(12, "Movie.Three.2022.1080p");
            _downloadClient.Setup(c => c.RemoveItem(failing.DownloadItem, true))
                           .Throws(new DownloadClientException("Failed to remove torrent from qBittorrent"));

            var (status, message) = await Answer(() => Remove([999, 101, 11, 12]));

            _pendingReleaseService.Verify(s => s.RemovePendingQueueItems(101), Times.Once());
            _downloadClient.Verify(c => c.RemoveItem(last.DownloadItem, true), Times.Once());
            VerifyStoppedTracking("hash-12");
            status.Should().Be(HttpStatusCode.Conflict);
            message.Should().Be("Couldn't remove:\nQueue item 999: not in the queue\nMovie.Two.2021.1080p: Failed to remove torrent from qBittorrent");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task should_not_answer_with_the_key_in_a_download_client_url()
        {
            const string apiKey = "0123456789abcdef0123456789abcdef";
            var request = new HttpRequest($"http://sabnzbd:8080/api?mode=queue&name=delete&apikey={apiKey}&output=json");
            var refused = new HttpException(request, new HttpResponse(request, new HttpHeader(), "", HttpStatusCode.BadGateway));
            var failing = GivenTrackedDownload(11, "Movie.One.2020.1080p");
            var alsoFailing = GivenTrackedDownload(12, "Movie.Two.2021.1080p");
            _downloadClient.Setup(c => c.RemoveItem(It.IsIn(failing.DownloadItem, alsoFailing.DownloadItem), true))
                           .Throws(new DownloadClientException("Unable to connect to SABnzbd, {0}", refused, refused.Message));

            var (_, message) = await Answer(() => Remove([11, 12]));

            const string reason = "Unable to connect to SABnzbd, HTTP request failed: [502:BadGateway] [GET] at [http://sabnzbd:8080/api?mode=queue&name=delete&apikey=(removed)&output=json]";
            message.Should().Be($"Couldn't remove:\nMovie.One.2020.1080p: {reason}\nMovie.Two.2021.1080p: {reason}");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task should_change_every_category_it_can_and_name_each_failure()
        {
            var failing = GivenTrackedDownload(11, "Movie.One.2020.1080p");
            var last = GivenTrackedDownload(12, "Movie.Two.2021.1080p");
            _downloadClient.Setup(c => c.MarkItemAsImported(failing.DownloadItem))
                           .Throws(new DownloadClientException("Failed to set the category"));

            var (status, message) = await Answer(() => Remove([11, 12], removeFromClient: false, changeCategory: true));

            _downloadClient.Verify(c => c.MarkItemAsImported(last.DownloadItem), Times.Once());
            VerifyStoppedTracking("hash-12");
            status.Should().Be(HttpStatusCode.Conflict);
            message.Should().Be("Couldn't remove:\nMovie.One.2020.1080p: Failed to set the category");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task should_name_a_download_whose_client_is_not_available()
        {
            GivenTrackedDownload(11, "Movie.One.2020.1080p", downloadClient: 2);
            var last = GivenTrackedDownload(12, "Movie.Two.2021.1080p");

            var (status, message) = await Answer(() => Remove([11, 12]));

            _downloadClient.Verify(c => c.RemoveItem(last.DownloadItem, true), Times.Once());
            VerifyStoppedTracking("hash-12");
            status.Should().Be(HttpStatusCode.Conflict);
            message.Should().Be("Couldn't remove:\nMovie.One.2020.1080p: Download client qBittorrent is disabled, deleted or has invalid settings");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task should_not_remove_a_download_it_cannot_blocklist_and_remove_and_blocklist_the_others()
        {
            var unknown = GivenTrackedDownload(11, "Movie.One.2020.1080p");
            var grabbed = GivenTrackedDownload(12, "Movie.Two.2021.1080p");
            GivenGrabbed(grabbed);

            var (status, message) = await Answer(() => Remove([11, 12], blocklist: true));

            _downloadClient.Verify(c => c.RemoveItem(unknown.DownloadItem, true), Times.Never());
            _downloadClient.Verify(c => c.RemoveItem(grabbed.DownloadItem, true), Times.Once());
            _eventAggregator.Verify(e => e.PublishEvent(It.Is<DownloadFailedEvent>(f => f.DownloadId == "hash-12")), Times.Once());
            VerifyStoppedTracking("hash-12");
            status.Should().Be(HttpStatusCode.Conflict);
            message.Should().Be("Couldn't remove:\nMovie.One.2020.1080p: Can't blocklist a download Radarr has no record of grabbing");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task should_name_a_download_it_cannot_ignore_and_ignore_the_others()
        {
            GivenTrackedDownload(11, "Movie.One.2020.1080p");
            var known = GivenTrackedDownload(12, "Movie.Two.2021.1080p");
            known.RemoteMovie = new RemoteMovie { Movie = new Movie { Id = 1 }, ParsedMovieInfo = new ParsedMovieInfo() };

            var (status, message) = await Answer(() => Remove([11, 12], removeFromClient: false));

            _eventAggregator.Verify(e => e.PublishEvent(It.Is<DownloadIgnoredEvent>(i => i.DownloadId == "hash-12")), Times.Once());
            VerifyStoppedTracking("hash-12");
            status.Should().Be(HttpStatusCode.Conflict);
            message.Should().Be("Couldn't remove:\nMovie.One.2020.1080p: Can't ignore a download for an unknown movie");
            ExceptionVerification.ExpectedWarns(2);
        }

        [Test]
        public async Task should_refuse_to_ignore_a_single_download_for_an_unknown_movie_and_keep_tracking_it()
        {
            GivenTrackedDownload(11, "Movie.One.2020.1080p");

            var (status, message) = await Answer(() =>
            {
                QueueController().RemoveAction(11, removeFromClient: false);

                return Task.CompletedTask;
            });

            _trackedDownloadService.Verify(s => s.StopTracking(It.IsAny<string>()), Times.Never());
            status.Should().Be(HttpStatusCode.BadRequest);
            message.Should().Be("BadRequest: Can't ignore a download for an unknown movie");
            ExceptionVerification.ExpectedWarns(2);
        }

        [Test]
        public async Task should_answer_ok_when_every_item_was_removed()
        {
            GivenTrackedDownload(11, "Movie.One.2020.1080p");
            GivenTrackedDownload(12, "Movie.Two.2021.1080p");

            await Remove([11, 12, 11]);

            _downloadClient.Verify(c => c.RemoveItem(It.IsAny<DownloadClientItem>(), true), Times.Exactly(2));
            VerifyStoppedTracking("hash-11", "hash-12");
        }

        private RemoteMovie GivenPending(int queueId, string title)
        {
            var remoteMovie = new RemoteMovie { Release = new ReleaseInfo { Title = title } };

            _pendingReleaseService.Setup(s => s.FindPendingQueueItem(queueId))
                                  .Returns(new NzbDrone.Core.Queue.Queue { Id = queueId, Title = title, RemoteMovie = remoteMovie });

            return remoteMovie;
        }

        private TrackedDownload GivenTrackedDownload(int queueId, string title, int downloadClient = 1)
        {
            var download = new TrackedDownload
            {
                DownloadClient = downloadClient,
                DownloadItem = new DownloadClientItem
                {
                    DownloadId = $"hash-{queueId}",
                    Title = title,
                    DownloadClientInfo = new DownloadClientItemClientInfo { Id = downloadClient, Name = "qBittorrent" }
                }
            };

            _queueService.Setup(s => s.Find(queueId)).Returns(new NzbDrone.Core.Queue.Queue { Id = queueId, DownloadId = download.DownloadItem.DownloadId });
            _trackedDownloadService.Setup(s => s.Find(download.DownloadItem.DownloadId)).Returns(download);

            return download;
        }

        private void GivenGrabbed(TrackedDownload download)
        {
            _historyService.Setup(h => h.Find(download.DownloadItem.DownloadId, MovieHistoryEventType.Grabbed))
                           .Returns(new List<MovieHistory> { new MovieHistory { DownloadId = download.DownloadItem.DownloadId, SourceTitle = download.DownloadItem.Title } });
        }

        private void VerifyStoppedTracking(params string[] downloadIds)
        {
            _trackedDownloadService.Verify(s => s.StopTracking(It.Is<List<string>>(ids => ids.SequenceEqual(downloadIds))), Times.Once());
        }

        private static async Task<(HttpStatusCode Status, string Message)> Answer(Func<Task> request)
        {
            try
            {
                await request();
            }
            catch (Exception exception)
            {
                return await ErrorAnswer.For(exception);
            }

            throw new AssertionException("The request succeeded");
        }

        private Task Grab(params int[] ids)
        {
            return new QueueActionController(_pendingReleaseService.Object, _downloadService.Object).Grab(new QueueBulkResource { Ids = [.. ids] });
        }

        private Task Remove(List<int> ids, bool removeFromClient = true, bool blocklist = false, bool changeCategory = false)
        {
            QueueController().RemoveMany(new QueueBulkResource { Ids = ids }, removeFromClient, blocklist, false, changeCategory);

            return Task.CompletedTask;
        }

        private QueueController QueueController()
        {
            var downloadClientFactory = new Mock<IDownloadClientFactory>();
            _downloadClient.Setup(c => c.Definition).Returns(new DownloadClientDefinition { Id = 1 });
            downloadClientFactory.Setup(f => f.GetAvailableProviders()).Returns([_downloadClient.Object]);

            var customFormatService = new Mock<ICustomFormatService>();
            customFormatService.Setup(s => s.All()).Returns(new List<CustomFormat>());

            return new QueueController(Mock.Of<IBroadcastSignalRMessage>(),
                                       _queueService.Object,
                                       _pendingReleaseService.Object,
                                       new QualityProfileService(null, customFormatService.Object, null, null, null, TestLogger),
                                       _trackedDownloadService.Object,
                                       new FailedDownloadService(_historyService.Object, _eventAggregator.Object),
                                       new IgnoredDownloadService(_eventAggregator.Object, TestLogger),
                                       new DownloadClientProvider(null, downloadClientFactory.Object, null, new CacheManager(), TestLogger),
                                       Mock.Of<IBlocklistService>());
        }
    }
}
