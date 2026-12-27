using System;
using System.Collections.Generic;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.History;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.DecisionEngineTests
{
    [TestFixture]
    public class AlreadyImportedSpecificationFixture : CoreTest<AlreadyImportedSpecification>
    {
        private const int FIRST_MOVIE_ID = 1;
        private const string TITLE = "Movie.Title.2018.720p.HDTV.x264-Radarr";

        private Movie _movie;
        private QualityModel _hdtv720p;
        private QualityModel _hdtv1080p;
        private RemoteMovie _remoteMovie;
        private List<MovieHistory> _history;

        [SetUp]
        public void Setup()
        {
            _movie = Builder<Movie>.CreateNew()
                                    .With(m => m.Id = FIRST_MOVIE_ID)
                                    .With(m => m.MovieFileId = 1)
                                    .Build();

            _hdtv720p = new QualityModel(Quality.HDTV720p, new Revision(version: 1));
            _hdtv1080p = new QualityModel(Quality.HDTV1080p, new Revision(version: 1));

            _remoteMovie = new RemoteMovie
            {
                Movie = _movie,
                ParsedMovieInfo = new ParsedMovieInfo { Quality = _hdtv720p },
                Release = Builder<ReleaseInfo>.CreateNew()
                                              .Build()
            };

            _history = new List<MovieHistory>();

            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.EnableCompletedDownloadHandling)
                  .Returns(true);

            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.GetByMovieId(It.IsAny<int>(), null))
                  .Returns(_history);
        }

        private void GivenCdhDisabled()
        {
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.EnableCompletedDownloadHandling)
                  .Returns(false);
        }

        private void GivenHistoryItem(string downloadId, string sourceTitle, QualityModel quality, MovieHistoryEventType eventType)
        {
            _history.Add(new MovieHistory
                         {
                             DownloadId = downloadId,
                             SourceTitle = sourceTitle,
                             Quality = quality,
                             Date = DateTime.UtcNow,
                             EventType = eventType
                         });
        }

        private void GivenReleaseTitle(string title)
        {
            _remoteMovie.Release = Builder<ReleaseInfo>.CreateNew()
                                                         .With(r => r.Title = title)
                                                         .Build();
        }

        [Test]
        public void should_be_accepted_if_CDH_is_disabled()
        {
            GivenCdhDisabled();

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_be_accepted_if_movie_does_not_have_a_file()
        {
            _remoteMovie.Movie.MovieFileId = 0;

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_be_accepted_if_movie_does_not_have_grabbed_event()
        {
            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_be_accepted_if_movie_does_not_have_imported_event()
        {
            GivenHistoryItem(Guid.NewGuid().ToString().ToUpper(), TITLE, _hdtv720p, MovieHistoryEventType.Grabbed);

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_be_accepted_if_the_release_is_not_the_imported_release()
        {
            var downloadId = Guid.NewGuid().ToString().ToUpper();

            GivenHistoryItem(downloadId, TITLE, _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenHistoryItem(downloadId, TITLE, _hdtv720p, MovieHistoryEventType.DownloadFolderImported);
            GivenReleaseTitle("Movie.Title.2018.720p.HDTV.x264-Other");

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_be_rejected_if_the_same_release_was_imported_with_the_same_quality()
        {
            var downloadId = Guid.NewGuid().ToString().ToUpper();

            GivenHistoryItem(downloadId, TITLE, _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenHistoryItem(downloadId, TITLE, _hdtv720p, MovieHistoryEventType.DownloadFolderImported);
            GivenReleaseTitle("movie.title.2018.720p.hdtv.x264-radarr.mkv");

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_be_rejected_if_a_later_grab_of_the_movie_failed()
        {
            var importedId = Guid.NewGuid().ToString().ToUpper();
            var failedId = Guid.NewGuid().ToString().ToUpper();

            GivenHistoryItem(failedId, "Movie.Title.2018.720p.HDTV.x264-Other", _hdtv720p, MovieHistoryEventType.DownloadFailed);
            GivenHistoryItem(failedId, "Movie.Title.2018.720p.HDTV.x264-Other", _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenHistoryItem(importedId, TITLE, _hdtv720p, MovieHistoryEventType.DownloadFolderImported);
            GivenHistoryItem(importedId, TITLE, _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenReleaseTitle(TITLE);

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_be_rejected_if_release_title_matches_the_imported_name_instead_of_the_grabbed_one()
        {
            var downloadId = Guid.NewGuid().ToString().ToUpper();

            GivenHistoryItem(downloadId, "Movie.Title.2018.720p.HDTV.AAC2.0.x264-Radarr", _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenHistoryItem(downloadId, TITLE, _hdtv720p, MovieHistoryEventType.DownloadFolderImported);
            GivenReleaseTitle(TITLE);

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_be_accepted_if_the_file_on_disk_came_from_another_release()
        {
            var currentId = Guid.NewGuid().ToString().ToUpper();
            var replacedId = Guid.NewGuid().ToString().ToUpper();

            GivenHistoryItem(currentId, "Movie.Title.2018.720p.HDTV.x264-Other", _hdtv720p, MovieHistoryEventType.DownloadFolderImported);
            GivenHistoryItem(currentId, "Movie.Title.2018.720p.HDTV.x264-Other", _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenHistoryItem(replacedId, TITLE, _hdtv720p, MovieHistoryEventType.DownloadFolderImported);
            GivenHistoryItem(replacedId, TITLE, _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenReleaseTitle(TITLE);

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_tie_grabs_to_the_import_whatever_the_download_id_case()
        {
            GivenHistoryItem("abcdef0123456789", "Movie.Title.2018.720p.HDTV.AAC2.0.x264-Radarr", _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenHistoryItem("ABCDEF0123456789", TITLE, _hdtv720p, MovieHistoryEventType.DownloadFolderImported);
            GivenReleaseTitle("Movie.Title.2018.720p.HDTV.AAC2.0.x264-Radarr");

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_be_accepted_if_grabbed_download_id_and_release_torrent_hash_is_unknown()
        {
            var downloadId = Guid.NewGuid().ToString().ToUpper();

            GivenHistoryItem(downloadId, TITLE, _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenHistoryItem(downloadId, TITLE, _hdtv1080p, MovieHistoryEventType.DownloadFolderImported);

            _remoteMovie.Release = Builder<TorrentInfo>.CreateNew()
                                                         .With(t => t.DownloadProtocol = DownloadProtocol.Torrent)
                                                         .With(t => t.InfoHash = null)
                                                         .Build();

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_be_accepted_if_the_import_has_no_download_id_to_tie_it_to_a_grab()
        {
            GivenHistoryItem(null, TITLE, _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenHistoryItem(null, "Movie.Title.2018.720p.HDTV.x264-Other", _hdtv720p, MovieHistoryEventType.DownloadFolderImported);
            GivenReleaseTitle(TITLE);

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_be_rejected_if_grabbed_download_id_matches_release_torrent_hash()
        {
            var downloadId = Guid.NewGuid().ToString().ToUpper();

            GivenHistoryItem(downloadId, TITLE, _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenHistoryItem(downloadId, TITLE, _hdtv1080p, MovieHistoryEventType.DownloadFolderImported);

            _remoteMovie.Release = Builder<TorrentInfo>.CreateNew()
                                                         .With(t => t.DownloadProtocol = DownloadProtocol.Torrent)
                                                         .With(t => t.InfoHash = downloadId)
                                                         .Build();

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_be_rejected_if_release_title_matches_grabbed_event_source_title()
        {
            var downloadId = Guid.NewGuid().ToString().ToUpper();

            GivenHistoryItem(downloadId, TITLE, _hdtv720p, MovieHistoryEventType.Grabbed);
            GivenHistoryItem(downloadId, "Movie.Title.2018.720p.HDTV.x264-Radarr-Renamed", _hdtv1080p, MovieHistoryEventType.DownloadFolderImported);

            _remoteMovie.Release = Builder<TorrentInfo>.CreateNew()
                                                         .With(t => t.DownloadProtocol = DownloadProtocol.Torrent)
                                                         .With(t => t.InfoHash = null)
                                                         .With(t => t.Title = TITLE)
                                                         .Build();

            Subject.IsSatisfiedBy(_remoteMovie, new()).Accepted.Should().BeFalse();
        }
    }
}
