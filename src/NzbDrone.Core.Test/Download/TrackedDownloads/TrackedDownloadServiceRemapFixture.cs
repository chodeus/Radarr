using System;
using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.History;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.History;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Events;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Download.TrackedDownloads
{
    [TestFixture]
    public class TrackedDownloadServiceRemapFixture : DbTest<TrackedDownloadService, Movie>
    {
        private const string DownloadId = "HASH1";

        // Not the movie's title, so only the grab history maps it
        private const string Title = "Working.Title.2018.1080p.WEB-DL-GROUP";

        private const string BlockedReason = "One or more movies expected in this release were not imported or missing";

        private MovieRepository _movieRepository;
        private QualityProfile _profile;
        private Movie _movie;
        private List<MovieHistory> _history;
        private List<CustomFormat> _formats;

        [SetUp]
        public void Setup()
        {
            _formats = new List<CustomFormat> { new("Atmos") { Id = 1 } };

            Mocker.GetMock<ICustomFormatService>().Setup(s => s.All()).Returns(new List<CustomFormat>());
            Mocker.SetConstant<IQualityProfileRepository>(Mocker.Resolve<QualityProfileRepository>());

            _movieRepository = Mocker.Resolve<MovieRepository>();
            Mocker.SetConstant<IMovieRepository>(_movieRepository);
            Mocker.SetConstant<IMovieService>(Mocker.Resolve<MovieService>());
            Mocker.SetConstant<IParsingService>(Mocker.Resolve<ParsingService>());

            Mocker.GetMock<ICustomFormatCalculationService>()
                  .Setup(s => s.ParseCustomFormat(It.IsAny<RemoteMovie>(), It.IsAny<long>()))
                  .Returns(_formats);

            _profile = Mocker.Resolve<QualityProfileRepository>().Insert(new QualityProfile
            {
                Name = "Any",
                Items = Qualities.QualityFixture.GetDefaultQualities()
            });

            _movie = GivenMovie("Movie Title", 2018, 1);
            GivenGrabbed(Title);

            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.FindByDownloadId(DownloadId))
                  .Returns(() => _history.ToList());
        }

        private Movie GivenMovie(string title, int year, int tmdbId)
        {
            var metadata = Db.Insert(Builder<MovieMetadata>.CreateNew()
                                                           .With(m => m.Title = title)
                                                           .With(m => m.CleanTitle = title.CleanMovieTitle())
                                                           .With(m => m.CleanOriginalTitle = title.CleanMovieTitle())
                                                           .With(m => m.Year = year)
                                                           .With(m => m.SecondaryYear = null)
                                                           .With(m => m.TmdbId = tmdbId)
                                                           .With(m => m.OriginalLanguage = Language.English)
                                                           .BuildNew());

            var movie = _movieRepository.Insert(Builder<Movie>.CreateNew()
                                                              .With(m => m.MovieMetadataId = metadata.Id)
                                                              .With(m => m.QualityProfileId = _profile.Id)
                                                              .With(m => m.MovieFileId = 0)
                                                              .With(m => m.Path = $"/movies/{title} ({year})")
                                                              .BuildNew());

            return _movieRepository.Get(movie.Id);
        }

        private void GivenGrabbed(string title)
        {
            _history = new List<MovieHistory>
            {
                new()
                {
                    DownloadId = DownloadId,
                    SourceTitle = title,
                    MovieId = _movie.Id,
                    Quality = new QualityModel(Quality.WEBDL1080p),
                    EventType = MovieHistoryEventType.Grabbed,
                    Data = new Dictionary<string, string> { { "indexerFlags", "G_Freeleech" } }
                }
            };
        }

        private TrackedDownload Track(string title = Title)
        {
            var client = new DownloadClientDefinition { Id = 1, Protocol = DownloadProtocol.Torrent };
            var item = new DownloadClientItem
            {
                Title = title,
                DownloadId = DownloadId,
                Status = DownloadItemStatus.Completed,
                DownloadClientInfo = new DownloadClientItemClientInfo { Protocol = client.Protocol, Id = client.Id, Name = "client" }
            };

            return Subject.TrackDownload(client, item);
        }

        private void TrackBlocked()
        {
            var trackedDownload = Track();
            trackedDownload.State = TrackedDownloadState.ImportBlocked;
            trackedDownload.Warn(BlockedReason);
        }

        [Test]
        public void should_keep_the_grab_history_mapping_when_the_movie_is_edited()
        {
            Track().RemoteMovie.Movie.Id.Should().Be(_movie.Id);

            Subject.Handle(new MovieEditedEvent(_movie, _movie));

            var remoteMovie = Subject.Find(DownloadId).RemoteMovie;
            remoteMovie.Movie.Id.Should().Be(_movie.Id);
            remoteMovie.CustomFormats.Should().Equal(_formats);
            remoteMovie.Release.IndexerFlags.Should().Be(IndexerFlags.G_Freeleech);
        }

        [Test]
        public void should_keep_the_mapping_and_blocked_reason_when_a_remap_fails()
        {
            TrackBlocked();

            // Fails after the title mapping is built, so applying a failed remap would show
            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.FindByDownloadId(DownloadId))
                  .Throws(new InvalidOperationException("database is locked"));

            Subject.Handle(new MovieEditedEvent(_movie, _movie));

            var trackedDownload = Subject.Find(DownloadId);
            trackedDownload.RemoteMovie.Movie.Id.Should().Be(_movie.Id);
            trackedDownload.StatusMessages.SelectMany(m => m.Messages).Should().Equal(BlockedReason);
        }

        [Test]
        public void should_warn_when_a_new_download_cannot_be_mapped()
        {
            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.FindByDownloadId(DownloadId))
                  .Throws(new InvalidOperationException("database is locked"));

            var trackedDownload = Track();

            trackedDownload.Status.Should().Be(TrackedDownloadStatus.Warning);
            trackedDownload.StatusMessages.SelectMany(m => m.Messages).Should().Equal("Unable to parse movie from title");
        }

        [Test]
        public void should_name_the_movies_when_a_download_title_fits_several()
        {
            GivenMovie("Movie Title", 1990, 2);

            var trackedDownload = Track("Movie.Title.German.1080p.WEB-DL.h264-GROUP");

            trackedDownload.Status.Should().Be(TrackedDownloadStatus.Warning);
            trackedDownload.StatusMessages.SelectMany(m => m.Messages).Should().ContainSingle()
                           .Which.Should().StartWith("Unable to import automatically, found multiple movies: ")
                           .And.Contain("Movie Title (2018)")
                           .And.Contain("Movie Title (1990)");
        }

        [TestCase(DownloadHistoryEventType.DownloadGrabbed)]
        [TestCase(DownloadHistoryEventType.DownloadImported)]
        public void should_unmap_a_download_whose_movie_was_deleted(DownloadHistoryEventType lastEvent)
        {
            Mocker.GetMock<IDownloadHistoryService>()
                  .Setup(s => s.GetLatestDownloadHistoryItem(DownloadId))
                  .Returns(new DownloadHistory { DownloadId = DownloadId, MovieId = _movie.Id, EventType = lastEvent });

            Track().RemoteMovie.Movie.Id.Should().Be(_movie.Id);

            _movieRepository.Delete(_movie.Id);
            Subject.Handle(new MoviesDeletedEvent(new List<Movie> { _movie }, false, false));

            Subject.Find(DownloadId).RemoteMovie.Movie.Should().BeNull();
        }

        [Test]
        public void should_remap_a_blocked_download_once_it_is_renamed()
        {
            TrackBlocked();

            Track("Movie.Title.2018.2160p.WEB-DL-GROUP");

            var trackedDownload = Subject.Find(DownloadId);
            trackedDownload.RemoteMovie.ParsedMovieInfo.Quality.Quality.Should().Be(Quality.WEBDL2160p);
            trackedDownload.State.Should().Be(TrackedDownloadState.ImportBlocked);
            trackedDownload.StatusMessages.SelectMany(m => m.Messages).Should().Equal(BlockedReason);
        }

        [Test]
        public void should_not_remap_a_blocked_download_that_kept_its_name()
        {
            TrackBlocked();
            var remoteMovie = Subject.Find(DownloadId).RemoteMovie;

            Track();

            Subject.Find(DownloadId).RemoteMovie.Should().BeSameAs(remoteMovie);
        }

        [Test]
        public void should_keep_the_mapping_of_an_importing_download_when_it_is_renamed()
        {
            Track().State = TrackedDownloadState.Importing;
            var remoteMovie = Subject.Find(DownloadId).RemoteMovie;

            Track("Movie.Title.2018.2160p.WEB-DL-GROUP");

            Subject.Find(DownloadId).RemoteMovie.Should().BeSameAs(remoteMovie);
        }

        [Test]
        public void should_show_the_previous_mapping_until_a_remap_finishes()
        {
            Track();

            var readsDuringRemap = new List<Movie>();

            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.FindByDownloadId(DownloadId))
                  .Callback(() => readsDuringRemap.Add(Subject.Find(DownloadId).RemoteMovie?.Movie))
                  .Returns(() => _history.ToList());

            Subject.Handle(new MovieEditedEvent(_movie, _movie));

            readsDuringRemap.Should().NotBeEmpty();
            readsDuringRemap.Should().OnlyContain(m => m != null && m.Id == _movie.Id);
        }

        [TestCase("Movie.Title.2018.2160p.WEB-DL-GROUP", 1)]
        [TestCase("Movie.Title.German.2160p.WEB-DL.h265-GROUP", 0)]
        [TestCase("Working.Title.2018.2160p.WEB-DL-GROUP", 0)]
        public void should_only_rename_to_a_grabbed_title_that_still_finds_the_movie(string grabbedTitle, int renames)
        {
            GivenMovie("Movie Title", 1990, 2);
            GivenGrabbed(grabbedTitle);

            var downloadClient = new Mock<IDownloadClient>();
            downloadClient.Setup(c => c.CanRenameItem).Returns(true);
            downloadClient.Setup(c => c.Definition).Returns(new DownloadClientDefinition { Id = 1 });
            Mocker.GetMock<IProvideDownloadClient>().Setup(s => s.GetDownloadClients(It.IsAny<bool>())).Returns(new[] { downloadClient.Object });
            Mocker.SetConstant<ICacheManager>(Mocker.Resolve<CacheManager>());

            var trackedDownload = Track("Movie.Title.2018.1080p.WEB-DL-GROUP");
            trackedDownload.RemoteMovie.Movie.Id.Should().Be(_movie.Id);

            Mocker.Resolve<GrabbedTitleRenameService>().HandleAsync(new TrackedDownloadRefreshedEvent(new List<TrackedDownload> { trackedDownload }));

            downloadClient.Verify(c => c.RenameItem(trackedDownload.DownloadItem, grabbedTitle), Times.Exactly(renames));
        }
    }
}
