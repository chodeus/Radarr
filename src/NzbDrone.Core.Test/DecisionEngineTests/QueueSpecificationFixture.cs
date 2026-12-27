using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Queue;
using NzbDrone.Core.Test.CustomFormats;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.DecisionEngineTests
{
    [TestFixture]
    public class QueueSpecificationFixture : CoreTest<QueueSpecification>
    {
        private Movie _movie;
        private RemoteMovie _remoteMovie;

        private Movie _otherMovie;

        private ReleaseInfo _releaseInfo;

        [SetUp]
        public void Setup()
        {
            Mocker.Resolve<UpgradableSpecification>();

            CustomFormatsTestHelpers.GivenCustomFormats();

            _movie = Builder<Movie>.CreateNew()
                                     .With(e => e.QualityProfile = new QualityProfile
                                     {
                                         Items = Qualities.QualityFixture.GetDefaultQualities(),
                                         FormatItems = CustomFormatsTestHelpers.GetSampleFormatItems(),
                                         MinFormatScore = 0,
                                         UpgradeAllowed = true
                                     })
                                     .Build();

            _otherMovie = Builder<Movie>.CreateNew()
                                          .With(s => s.Id = 2)
                                          .Build();

            _releaseInfo = Builder<ReleaseInfo>.CreateNew()
                                   .Build();

            _remoteMovie = Builder<RemoteMovie>.CreateNew()
                .With(r => r.Movie = _movie)
                .With(r => r.ParsedMovieInfo = new ParsedMovieInfo { Quality = new QualityModel(Quality.DVD) })
                .With(x => x.CustomFormats = new List<CustomFormat>())
                .Build();

            Mocker.GetMock<ICustomFormatCalculationService>()
                .Setup(x => x.ParseCustomFormat(It.IsAny<RemoteMovie>(), It.IsAny<long>()))
                .Returns(new List<CustomFormat>());
        }

        private void GivenEmptyQueue()
        {
            Mocker.GetMock<IQueueService>()
                .Setup(s => s.GetQueue())
                .Returns(new List<Queue.Queue>());
        }

        private void GivenLowerQualityQueueItem(string title, string grabbedTitle, string downloadId = "QUEUEDHASH")
        {
            GivenQueueItem(GivenLowerQualityQueuedMovie(), title, grabbedTitle, downloadId);
        }

        private void GivenQueueItem(RemoteMovie remoteMovie, string title, string grabbedTitle, string downloadId = "QUEUEDHASH")
        {
            Mocker.GetMock<IQueueService>()
                .Setup(s => s.GetQueue())
                .Returns(new List<Queue.Queue>
                {
                    new()
                    {
                        RemoteMovie = remoteMovie,
                        Title = title,
                        GrabbedTitle = grabbedTitle,
                        DownloadId = downloadId,
                        TrackedDownloadState = TrackedDownloadState.Downloading
                    }
                });
        }

        private RemoteMovie GivenLowerQualityQueuedMovie()
        {
            _movie.QualityProfile.Cutoff = Quality.Bluray1080p.Id;

            return Builder<RemoteMovie>.CreateNew()
                                       .With(r => r.Movie = _movie)
                                       .With(r => r.ParsedMovieInfo = new ParsedMovieInfo
                                                                      {
                                                                          Quality = new QualityModel(Quality.SDTV),
                                                                          Languages = new List<Language> { Language.Spanish }
                                                                      })
                                       .With(r => r.CustomFormats = new List<CustomFormat>())
                                       .Build();
        }

        private void GivenQueue(IEnumerable<RemoteMovie> remoteMovies, TrackedDownloadState trackedDownloadState = TrackedDownloadState.Downloading)
        {
            var queue = remoteMovies.Select(remoteMovie => new Queue.Queue
            {
                RemoteMovie = remoteMovie,
                TrackedDownloadState = trackedDownloadState
            });

            Mocker.GetMock<IQueueService>()
                .Setup(s => s.GetQueue())
                .Returns(queue.ToList());
        }

        [Test]
        public void should_return_true_when_queue_is_empty()
        {
            GivenEmptyQueue();
            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_return_true_when_movie_doesnt_match()
        {
            var remoteMovie = Builder<RemoteMovie>.CreateNew()
                                                       .With(r => r.Movie = _otherMovie)
                                                       .Build();

            GivenQueue(new List<RemoteMovie> { remoteMovie });
            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_return_true_when_quality_in_queue_is_lower()
        {
            _movie.QualityProfile.Cutoff = Quality.Bluray1080p.Id;

            var remoteMovie = Builder<RemoteMovie>.CreateNew()
                .With(r => r.Movie = _movie)
                .With(r => r.ParsedMovieInfo = new ParsedMovieInfo
                {
                    Quality = new QualityModel(Quality.SDTV)
                })
                .With(x => x.CustomFormats = new List<CustomFormat>())
                .Build();

            GivenQueue(new List<RemoteMovie> { remoteMovie });
            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_return_false_when_qualities_are_the_same()
        {
            var remoteMovie = Builder<RemoteMovie>.CreateNew()
                                                      .With(r => r.Movie = _movie)
                                                      .With(r => r.ParsedMovieInfo = new ParsedMovieInfo
                                                      {
                                                          Quality = new QualityModel(Quality.DVD)
                                                      })
                                                      .Build();

            GivenQueue(new List<RemoteMovie> { remoteMovie });
            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_return_false_when_quality_in_queue_is_better()
        {
            _movie.QualityProfile.Cutoff = Quality.Bluray1080p.Id;

            var remoteMovie = Builder<RemoteMovie>.CreateNew()
                                                      .With(r => r.Movie = _movie)
                                                      .With(r => r.ParsedMovieInfo = new ParsedMovieInfo
                                                      {
                                                          Quality = new QualityModel(Quality.HDTV720p)
                                                      })
                                                      .Build();

            GivenQueue(new List<RemoteMovie> { remoteMovie });
            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_return_false_if_quality_in_queue_meets_cutoff()
        {
            _movie.QualityProfile.Cutoff = _remoteMovie.ParsedMovieInfo.Quality.Quality.Id;

            var remoteMovie = Builder<RemoteMovie>.CreateNew()
                                                      .With(r => r.Movie = _movie)
                                                      .With(r => r.ParsedMovieInfo = new ParsedMovieInfo
                                                      {
                                                          Quality = new QualityModel(Quality.HDTV720p)
                                                      })
                                                      .Build();

            GivenQueue(new List<RemoteMovie> { remoteMovie });

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_return_false_when_quality_is_better_and_upgrade_allowed_is_false_for_quality_profile()
        {
            _movie.QualityProfile.Cutoff = Quality.Bluray1080p.Id;
            _movie.QualityProfile.UpgradeAllowed = false;

            var remoteMovie = Builder<RemoteMovie>.CreateNew()
                .With(r => r.Movie = _movie)
                .With(r => r.ParsedMovieInfo = new ParsedMovieInfo
                {
                    Quality = new QualityModel(Quality.Bluray1080p)
                })
                .Build();

            GivenQueue(new List<RemoteMovie> { remoteMovie });
            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_return_true_if_everything_is_the_same_for_failed_pending()
        {
            _movie.QualityProfile.Cutoff = Quality.Bluray1080p.Id;

            var remoteMovie = Builder<RemoteMovie>.CreateNew()
                .With(r => r.Movie = _movie)
                .With(r => r.ParsedMovieInfo = new ParsedMovieInfo
                {
                    Quality = new QualityModel(Quality.DVD)
                })
                .With(r => r.Release = _releaseInfo)
                .Build();

            GivenQueue(new List<RemoteMovie> { remoteMovie }, TrackedDownloadState.FailedPending);

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_return_false_if_same_quality_non_proper_in_queue_and_download_propers_is_do_not_upgrade()
        {
            _remoteMovie.ParsedMovieInfo.Quality = new QualityModel(Quality.HDTV720p, new Revision(2));
            _movie.QualityProfile.Cutoff = _remoteMovie.ParsedMovieInfo.Quality.Quality.Id;

            Mocker.GetMock<IConfigService>()
                .Setup(s => s.DownloadPropersAndRepacks)
                .Returns(ProperDownloadTypes.DoNotUpgrade);

            var remoteMovie = Builder<RemoteMovie>.CreateNew()
                .With(r => r.Movie = _movie)
                .With(r => r.ParsedMovieInfo = new ParsedMovieInfo
                {
                    Quality = new QualityModel(Quality.HDTV720p),
                    Languages = new List<Language> { Language.English }
                })
                .With(r => r.Release = _releaseInfo)
                .With(r => r.CustomFormats = new List<CustomFormat>())
                .Build();

            GivenQueue(new List<RemoteMovie> { remoteMovie });

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_return_false_when_the_same_torrent_is_in_queue()
        {
            GivenLowerQualityQueueItem("Movie.Title.2018.SDTV-Other", "Movie.Title.2018.SDTV-Other", "CBC2F069FE8BB2F544EAE707D75BCD3DE9DCF951");
            _remoteMovie.Release = new TorrentInfo { Title = "Movie.Title.2018.DVD-Group", InfoHash = "cbc2f069fe8bb2f544eae707d75bcd3de9dcf951" };

            var decision = Subject.IsSatisfiedBy(_remoteMovie, new());

            decision.Accepted.Should().BeFalse();
            decision.Reason.Should().Be(DownloadRejectionReason.QueueSameRelease);
        }

        [TestCase("Movie.Title.2018.DVD.DDP5.1-Group")]
        [TestCase("Movie Title 2018 DVD DDP5 1-Group")]
        [TestCase("Movie.Title.2018.DVD.DDP5.1-Group.mkv")]
        [TestCase("movie_title_2018_dvd_ddp5_1-group")]
        public void should_return_false_when_release_title_matches_the_queued_download_name(string releaseTitle)
        {
            GivenLowerQualityQueueItem("Movie.Title.2018.DVD.DDP5.1-Group", "Movie.Title.2018.DVD.DDPA5.1-Group");
            _remoteMovie.Release = new ReleaseInfo { Title = releaseTitle };

            var decision = Subject.IsSatisfiedBy(_remoteMovie, new());

            decision.Accepted.Should().BeFalse();
            decision.Reason.Should().Be(DownloadRejectionReason.QueueSameRelease);
        }

        [Test]
        public void should_return_false_when_release_title_matches_the_grabbed_title_of_the_queued_download()
        {
            GivenLowerQualityQueueItem("Movie.Title.2018.DVD.DDP5.1-Group", "Movie.Title.2018.DVD.DDPA5.1-Group");
            _remoteMovie.Release = new ReleaseInfo { Title = "Movie Title 2018 DVD DDPA5 1-Group" };

            var decision = Subject.IsSatisfiedBy(_remoteMovie, new());

            decision.Accepted.Should().BeFalse();
            decision.Reason.Should().Be(DownloadRejectionReason.QueueSameRelease);
        }

        [Test]
        public void should_return_true_when_a_different_release_is_better_than_the_queued_one()
        {
            GivenLowerQualityQueueItem("Movie.Title.2018.SDTV-Group", "Movie.Title.2018.SDTV-Group");
            _remoteMovie.Release = new TorrentInfo { Title = "Movie.Title.2018.DVD-Group", InfoHash = "1111111111111111111111111111111111111111" };

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [TestCase(TrackedDownloadState.Downloading, false)]
        [TestCase(TrackedDownloadState.FailedPending, true)]
        public void should_check_the_torrent_hash_against_queued_downloads_without_a_mapped_movie(TrackedDownloadState state, bool accepted)
        {
            Mocker.GetMock<IQueueService>()
                  .Setup(s => s.GetQueue())
                  .Returns(new List<Queue.Queue>
                  {
                      new() { Title = "Unparsed torrent name", DownloadId = "CBC2F069FE8BB2F544EAE707D75BCD3DE9DCF951", TrackedDownloadState = state }
                  });

            _remoteMovie.Release = new TorrentInfo { Title = "Movie.Title.2018.DVD-Group", InfoHash = "cbc2f069fe8bb2f544eae707d75bcd3de9dcf951" };

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().Be(accepted);
        }

        [Test]
        public void should_compare_titles_when_the_torrent_has_no_hash()
        {
            GivenLowerQualityQueueItem("Movie.Title.2018.DVD.DDP5.1-Group", "Movie.Title.2018.DVD.DDPA5.1-Group");
            _remoteMovie.Release = new TorrentInfo { Title = "Movie.Title.2018.DVD.DDP5.1-Group", InfoHash = null };

            var decision = Subject.IsSatisfiedBy(_remoteMovie, new());

            decision.Accepted.Should().BeFalse();
            decision.Reason.Should().Be(DownloadRejectionReason.QueueSameRelease);
        }

        [Test]
        public void should_return_true_when_the_same_title_is_queued_for_another_movie()
        {
            var queuedMovie = GivenLowerQualityQueuedMovie();
            queuedMovie.Movie = _otherMovie;

            GivenQueueItem(queuedMovie, "Movie.Title.2018.DVD-Group", "Movie.Title.2018.DVD-Group");
            _remoteMovie.Release = new ReleaseInfo { Title = "Movie.Title.2018.DVD-Group" };

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_not_treat_missing_titles_as_the_same_release()
        {
            GivenLowerQualityQueueItem(null, null);
            _remoteMovie.Release = new ReleaseInfo { Title = "" };

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }
    }
}
