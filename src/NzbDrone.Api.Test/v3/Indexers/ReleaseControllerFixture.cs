using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Test.Common;
using Radarr.Api.V3.Indexers;

namespace NzbDrone.Api.Test.v3.Indexers
{
    [TestFixture]
    public class ReleaseControllerFixture : TestBase<ReleaseController>
    {
        private TorrentInfo _release;

        [SetUp]
        public void Setup()
        {
            _release = new TorrentInfo { Title = "Movie.Title.2020.1080p.WEB-DL.H.264-GROUP", Guid = "listing1", IndexerId = 7, DownloadProtocol = DownloadProtocol.Torrent };

            var decision = new DownloadDecision(new RemoteMovie
            {
                Movie = new Movie { Id = 5 },
                Release = _release,
                ParsedMovieInfo = new ParsedMovieInfo { Quality = new QualityModel(Quality.WEBDL1080p) }
            });

            Mocker.SetConstant<ICacheManager>(new CacheManager());
            Mocker.GetMock<IQualityProfileService>().Setup(s => s.GetDefaultProfile(It.IsAny<string>(), null, It.IsAny<Quality[]>())).Returns(new QualityProfile { Items = new List<QualityProfileQualityItem> { new QualityProfileQualityItem { Quality = Quality.WEBDL1080p, Allowed = true } } });
            Mocker.GetMock<IPrioritizeDownloadDecision>()
                  .Setup(s => s.PrioritizeDecisionsForMovies(It.IsAny<List<DownloadDecision>>()))
                  .Returns(new List<DownloadDecision> { decision });
        }

        private async Task<NzbDroneClientException> WhenTheGrabFails(ReleaseDownloadException exception)
        {
            Mocker.GetMock<IDownloadService>()
                  .Setup(s => s.DownloadReport(It.IsAny<RemoteMovie>(), It.IsAny<int?>()))
                  .ThrowsAsync(exception);

            // The list fills the cache that a grab reads
            await Subject.GetReleases(null);

            var thrown = await FluentActions.Awaiting(() => Subject.DownloadRelease(new ReleaseResource { Guid = _release.Guid, IndexerId = _release.IndexerId })).Should().ThrowAsync<NzbDroneClientException>();

            return thrown.Which;
        }

        [Test]
        public async Task should_say_the_download_client_already_has_the_release()
        {
            var answer = await WhenTheGrabFails(new ReleaseAlreadyInDownloadClientException(_release, "hash", "qBittorrent already has this torrent", null));

            answer.StatusCode.Should().Be(HttpStatusCode.Conflict);
            answer.Message.Should().Be("qBittorrent already has this torrent");
        }

        [Test]
        public async Task should_still_blame_the_indexer_for_a_failed_fetch()
        {
            var answer = await WhenTheGrabFails(new ReleaseDownloadException(_release, "Downloading torrent failed"));

            answer.StatusCode.Should().Be(HttpStatusCode.Conflict);
            answer.Message.Should().Be("Getting release from indexer failed");

            ExceptionVerification.ExpectedErrors(1);
        }
    }
}
