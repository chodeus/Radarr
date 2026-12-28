using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.Download;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Download
{
    // Real DownloadService, DownloadClientProvider, DuplicateReleaseCache, CacheManager and specification; the rest is mocked
    [TestFixture]
    public class DuplicateReleaseFixture : CoreTest<DownloadService>
    {
        private const string Title = "Movie.Title.2020.REPACK.1080p.WEB-DL.DDP5.1.H.264-GROUP";
        private const string Hash = "CBC2F069FE8BB2F544EAE707D75BCD3DE9DCF951";

        private Mock<IDownloadClient> _downloadClient;
        private List<IDownloadClient> _clients;
        private bool _stillHeld;

        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());
            Mocker.SetConstant<IProvideDownloadClient>(Mocker.Resolve<DownloadClientProvider>());
            Mocker.SetConstant<IDuplicateReleaseCache>(Mocker.Resolve<DuplicateReleaseCache>());

            _stillHeld = true;
            _clients = new List<IDownloadClient>();
            _downloadClient = GivenClient(1, "qBittorrent", () => _stillHeld);

            Mocker.GetMock<IDownloadClientFactory>().Setup(f => f.GetAvailableProviders()).Returns(() => _clients);
            Mocker.GetMock<IDownloadClientStatusService>().Setup(s => s.GetBlockedProviders()).Returns(new List<DownloadClientStatus>());
        }

        private Mock<IDownloadClient> GivenClient(int id, string name, Func<bool> hasTorrent, int priority = 1)
        {
            var client = new Mock<IDownloadClient>();
            client.SetupGet(c => c.Definition).Returns(new DownloadClientDefinition { Id = id, Name = name, Priority = priority });
            client.SetupGet(c => c.Protocol).Returns(DownloadProtocol.Torrent);
            client.As<ITorrentPresenceCheck>().Setup(c => c.HasTorrent(It.IsAny<string>())).Returns(hasTorrent);
            _clients.Add(client.Object);

            return client;
        }

        private static RemoteMovie RemoteMovie(int indexerId, string infoHash, string guid = null)
        {
            return new RemoteMovie
            {
                Movie = new Movie { Id = 5, Tags = new HashSet<int>() },
                ParsedMovieInfo = new ParsedMovieInfo(),
                Release = new TorrentInfo
                {
                    Title = Title,
                    Guid = guid ?? $"indexer{indexerId}-listing1",
                    Indexer = $"Indexer {indexerId}",
                    IndexerId = indexerId,
                    InfoHash = infoHash,
                    DownloadUrl = $"https://indexer{indexerId}.test/download/1",
                    DownloadProtocol = DownloadProtocol.Torrent
                }
            };
        }

        private async Task GivenRefusedByTheClient(Exception refusal, RemoteMovie grabbed = null)
        {
            grabbed ??= RemoteMovie(7, null);

            _downloadClient.Setup(c => c.Download(It.IsAny<RemoteMovie>(), It.IsAny<IIndexer>()))
                           .Callback<RemoteMovie, IIndexer>((r, i) => ((TorrentInfo)r.Release).InfoHash = Hash)
                           .ThrowsAsync(refusal);

            await FluentActions.Awaiting(() => Subject.DownloadReport(grabbed, null)).Should().ThrowAsync<DownloadClientRejectedReleaseException>();
        }

        private Task GivenTheClientAlreadyHasIt()
        {
            return GivenRefusedByTheClient(new ReleaseAlreadyInDownloadClientException(RemoteMovie(7, null).Release, Hash, "qBittorrent already has this torrent", null));
        }

        private DownloadSpecDecision Decide(RemoteMovie remoteMovie)
        {
            return Mocker.Resolve<AlreadyInDownloadClientSpecification>().IsSatisfiedBy(remoteMovie, new ReleaseDecisionInformation(false, null));
        }

        [Test]
        public async Task should_reject_the_same_listing_on_a_later_sync()
        {
            await GivenTheClientAlreadyHasIt();

            var decision = Decide(RemoteMovie(7, null));

            decision.Accepted.Should().BeFalse();
            decision.Reason.Should().Be(DownloadRejectionReason.AlreadyInDownloadClient);
            decision.Message.Should().Be("qBittorrent already has this release");
        }

        [Test]
        public async Task should_name_the_client_as_it_is_now()
        {
            await GivenTheClientAlreadyHasIt();

            _downloadClient.Object.Definition.Name = "qBit 4K";

            Decide(RemoteMovie(7, null)).Message.Should().Be("qBit 4K already has this release");
        }

        [Test]
        public async Task should_reject_a_listing_with_the_same_hash()
        {
            await GivenTheClientAlreadyHasIt();

            Decide(RemoteMovie(9, Hash.ToLowerInvariant())).Accepted.Should().BeFalse();
        }

        [Test]
        public async Task should_accept_the_same_title_from_another_indexer()
        {
            await GivenTheClientAlreadyHasIt();

            Decide(RemoteMovie(9, null)).Accepted.Should().BeTrue();
        }

        [Test]
        public async Task should_accept_the_same_title_and_indexer_with_another_hash()
        {
            await GivenTheClientAlreadyHasIt();

            Decide(RemoteMovie(7, "0000000000000000000000000000000000000000")).Accepted.Should().BeTrue();
        }

        [Test]
        public async Task should_accept_another_listing_with_the_same_title_on_the_same_indexer()
        {
            await GivenTheClientAlreadyHasIt();

            Decide(RemoteMovie(7, null, "indexer7-listing2")).Accepted.Should().BeTrue();
        }

        // A push can name a client that doesn't have the torrent
        [Test]
        public async Task should_accept_a_pushed_release()
        {
            await GivenTheClientAlreadyHasIt();

            var specification = Mocker.Resolve<AlreadyInDownloadClientSpecification>();

            specification.IsSatisfiedBy(RemoteMovie(7, Hash), new ReleaseDecisionInformation(true, null)).Accepted.Should().BeTrue();
            specification.IsSatisfiedBy(RemoteMovie(7, Hash), new ReleaseDecisionInformation(false, null)).Accepted.Should().BeFalse();
        }

        [Test]
        public async Task should_match_a_listing_with_no_guid_by_hash_only()
        {
            var unidentified = RemoteMovie(0, null, string.Empty);
            await GivenRefusedByTheClient(new ReleaseAlreadyInDownloadClientException(unidentified.Release, Hash, "qBittorrent already has this torrent", null), unidentified);

            Decide(RemoteMovie(0, null, string.Empty)).Accepted.Should().BeTrue();
            Decide(RemoteMovie(0, Hash, string.Empty)).Accepted.Should().BeFalse();
        }

        [Test]
        public async Task should_remember_the_hash_the_client_confirmed()
        {
            var grabbed = RemoteMovie(7, null);

            _downloadClient.Setup(c => c.Download(It.IsAny<RemoteMovie>(), It.IsAny<IIndexer>()))
                           .ThrowsAsync(new ReleaseAlreadyInDownloadClientException(grabbed.Release, Hash, "qBittorrent already has this torrent", null));

            await FluentActions.Awaiting(() => Subject.DownloadReport(grabbed, null)).Should().ThrowAsync<DownloadClientRejectedReleaseException>();

            Decide(RemoteMovie(7, null)).Accepted.Should().BeFalse();
            Decide(RemoteMovie(9, Hash)).Accepted.Should().BeFalse();
        }

        [Test]
        public async Task should_ask_the_client_about_the_refused_torrent()
        {
            await GivenTheClientAlreadyHasIt();

            Decide(RemoteMovie(7, null));

            _downloadClient.As<ITorrentPresenceCheck>().Verify(c => c.HasTorrent(Hash), Times.Once());
        }

        [Test]
        public async Task should_accept_once_the_client_no_longer_has_the_torrent()
        {
            await GivenTheClientAlreadyHasIt();

            _stillHeld = false;
            Decide(RemoteMovie(7, null)).Accepted.Should().BeTrue();

            _stillHeld = true;
            Decide(RemoteMovie(7, null)).Accepted.Should().BeTrue();
        }

        [Test]
        public async Task should_keep_a_refusal_made_while_the_client_is_rechecked()
        {
            await GivenTheClientAlreadyHasIt();

            var rechecks = 0;
            _downloadClient.As<ITorrentPresenceCheck>()
                           .Setup(c => c.HasTorrent(It.IsAny<string>()))
                           .Returns(() =>
                           {
                               if (rechecks++ > 0)
                               {
                                   return true;
                               }

                               Assert.ThrowsAsync<ReleaseAlreadyInDownloadClientException>(() => Subject.DownloadReport(RemoteMovie(7, null), null));

                               return false;
                           });

            Decide(RemoteMovie(7, null)).Accepted.Should().BeTrue();
            Decide(RemoteMovie(7, null)).Accepted.Should().BeFalse();
        }

        [Test]
        public async Task should_accept_when_the_client_cannot_be_checked()
        {
            await GivenTheClientAlreadyHasIt();

            Mocker.GetMock<IDownloadClientFactory>()
                  .Setup(f => f.GetAvailableProviders())
                  .Throws(new InvalidOperationException("the download clients can't be read"));

            Decide(RemoteMovie(7, null)).Accepted.Should().BeTrue();
        }

        [Test]
        public async Task should_accept_when_the_client_was_removed()
        {
            await GivenTheClientAlreadyHasIt();

            _clients.Clear();

            Decide(RemoteMovie(7, null)).Accepted.Should().BeTrue();
        }

        [Test]
        public async Task should_accept_when_the_next_client_in_turn_does_not_have_it()
        {
            var second = GivenClient(2, "qBit 2", () => false);

            await GivenTheClientAlreadyHasIt();

            Decide(RemoteMovie(7, null)).Accepted.Should().BeTrue();

            await Subject.DownloadReport(RemoteMovie(7, null), null);

            second.Verify(c => c.Download(It.IsAny<RemoteMovie>(), It.IsAny<IIndexer>()), Times.Once());
        }

        [Test]
        public async Task should_reject_when_all_clients_in_turn_have_it()
        {
            await GivenTheClientAlreadyHasIt();

            GivenClient(2, "qBit 2", () => true);

            Decide(RemoteMovie(7, null)).Message.Should().Be("qBittorrent already has this release");
        }

        [Test]
        public async Task should_reject_when_only_a_lower_priority_client_does_not_have_it()
        {
            await GivenTheClientAlreadyHasIt();

            GivenClient(2, "qBit 2", () => false, priority: 5);

            Decide(RemoteMovie(7, null)).Accepted.Should().BeFalse();
        }

        [Test]
        public async Task should_accept_the_same_guid_from_another_indexer()
        {
            await GivenTheClientAlreadyHasIt();

            Decide(RemoteMovie(9, null, "indexer7-listing1")).Accepted.Should().BeTrue();
        }

        [Test]
        public async Task should_accept_a_usenet_listing_with_the_same_guid()
        {
            await GivenTheClientAlreadyHasIt();

            var nzb = RemoteMovie(7, null);
            nzb.Release = new ReleaseInfo { Title = Title, Guid = "indexer7-listing1", Indexer = "Indexer 7", IndexerId = 7, DownloadProtocol = DownloadProtocol.Usenet, DownloadUrl = "https://indexer7.test/nzb/1" };

            Decide(nzb).Accepted.Should().BeTrue();
        }

        [Test]
        public async Task should_accept_a_usenet_release_with_the_same_title()
        {
            await GivenTheClientAlreadyHasIt();

            var nzb = RemoteMovie(7, null);
            nzb.Release = new ReleaseInfo { Title = Title, Indexer = "Indexer 7", IndexerId = 7, DownloadProtocol = DownloadProtocol.Usenet, DownloadUrl = "https://indexer7.test/nzb/1" };

            Decide(nzb).Accepted.Should().BeTrue();
        }

        [Test]
        public async Task should_not_remember_a_conflict_the_client_did_not_confirm()
        {
            await GivenRefusedByTheClient(new DownloadClientRejectedReleaseException(RemoteMovie(7, null).Release, "QBittorrent rejected the torrent file due to a conflict"));

            Decide(RemoteMovie(7, null)).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_accept_releases_nothing_refused()
        {
            Decide(RemoteMovie(7, Hash)).Accepted.Should().BeTrue();
        }
    }
}
