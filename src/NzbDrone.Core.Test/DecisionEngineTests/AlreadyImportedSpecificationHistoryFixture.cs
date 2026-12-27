using System;
using System.Collections.Generic;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.Download;
using NzbDrone.Core.History;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.DecisionEngineTests
{
    [TestFixture]
    public class AlreadyImportedSpecificationHistoryFixture : DbTest<AlreadyImportedSpecification, MovieHistory>
    {
        private const string ImportedTitle = "Movie.Title.2018.1080p.WEB.h264-Group";

        private Movie _movie;

        [SetUp]
        public void Setup()
        {
            Mocker.SetConstant<IHistoryRepository>(Mocker.Resolve<HistoryRepository>());
            Mocker.SetConstant<IHistoryService>(Mocker.Resolve<HistoryService>());

            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.EnableCompletedDownloadHandling)
                  .Returns(true);

            var profile = Mocker.Resolve<QualityProfileRepository>().Insert(new QualityProfile
            {
                Name = "Any",
                Items = Qualities.QualityFixture.GetDefaultQualities()
            });

            _movie = Db.Insert(Builder<Movie>.CreateNew()
                                             .With(m => m.Path = "/movies/Movie Title (2018)")
                                             .With(m => m.MovieFileId = 5)
                                             .With(m => m.QualityProfileId = profile.Id)
                                             .BuildNew());
        }

        private void GivenImportedFile(string downloadId = "DOWNLOAD1", string title = ImportedTitle)
        {
            GivenOlderHistory();

            var localMovie = new LocalMovie
            {
                Movie = _movie,
                Path = $"/downloads/{title}.mkv",
                Quality = new QualityModel(Quality.WEBDL1080p),
                Languages = new List<Language> { Language.English }
            };

            var movieFile = new MovieFile
            {
                MovieId = _movie.Id,
                SceneName = title,
                RelativePath = "Movie Title (2018).mkv"
            };

            var downloadItem = new DownloadClientItem { DownloadId = downloadId };

            Mocker.Resolve<HistoryService>().Handle(new MovieFileImportedEvent(localMovie, movieFile, new List<DeletedMovieFile>(), true, downloadItem));
        }

        private void GivenOlderHistory()
        {
            var history = Db.All<MovieHistory>();
            history.ForEach(h => h.Date = h.Date.AddHours(-1));
            Mocker.Resolve<HistoryRepository>().UpdateMany(history);
        }

        private void GivenDeletedFile(DeleteMediaFileReason reason)
        {
            GivenOlderHistory();

            var movieFile = new MovieFile
            {
                MovieId = _movie.Id,
                Path = "/movies/Movie Title (2018)/Movie Title (2018).mkv",
                Quality = new QualityModel(Quality.WEBDL1080p),
                Languages = new List<Language> { Language.English }
            };

            Mocker.Resolve<HistoryService>().Handle(new MovieFileDeletedEvent(movieFile, reason));
        }

        private void GivenHistory(string downloadId, string title, MovieHistoryEventType eventType, DateTime date)
        {
            Mocker.Resolve<HistoryRepository>().Insert(new MovieHistory
            {
                MovieId = _movie.Id,
                SourceTitle = title,
                DownloadId = downloadId,
                EventType = eventType,
                Date = date,
                Quality = new QualityModel(Quality.WEBDL1080p),
                Languages = new List<Language> { Language.English }
            });
        }

        private RemoteMovie GivenRelease(string title)
        {
            return new RemoteMovie
            {
                Movie = _movie,
                Release = new ReleaseInfo { Title = title }
            };
        }

        [Test]
        public void should_reject_the_release_the_file_on_disk_was_imported_from()
        {
            GivenImportedFile();

            Subject.IsSatisfiedBy(GivenRelease("movie.title.2018.1080p.web.h264-group"), new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_reject_the_release_when_only_a_file_extension_was_added_to_its_name()
        {
            GivenImportedFile();

            Subject.IsSatisfiedBy(GivenRelease(ImportedTitle + ".webm"), new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_accept_the_release_once_another_import_replaced_the_file()
        {
            GivenImportedFile();
            GivenImportedFile("DOWNLOAD2", "Movie.Title.2018.1080p.WEB-DL.DDP5.1.H.264-Other");

            Subject.IsSatisfiedBy(GivenRelease("movie.title.2018.1080p.web.h264-group"), new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_accept_the_release_once_its_file_was_deleted_and_another_took_its_place()
        {
            GivenImportedFile();
            GivenDeletedFile(DeleteMediaFileReason.Manual);

            Subject.IsSatisfiedBy(GivenRelease(ImportedTitle), new()).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_reject_the_release_when_it_was_imported_again_after_a_deletion()
        {
            GivenImportedFile();
            GivenDeletedFile(DeleteMediaFileReason.Manual);
            GivenImportedFile();

            Subject.IsSatisfiedBy(GivenRelease(ImportedTitle), new()).Accepted.Should().BeFalse();
        }

        [TestCase(DeleteMediaFileReason.MissingFromDisk, Description = "Renamed or converted outside the app, then found by a rescan")]
        [TestCase(DeleteMediaFileReason.ManualOverride, Description = "Read again in place")]
        public void should_reject_the_release_when_its_file_only_got_a_new_record(DeleteMediaFileReason reason)
        {
            GivenImportedFile();
            GivenDeletedFile(reason);

            Subject.IsSatisfiedBy(GivenRelease(ImportedTitle), new()).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_reject_the_imported_release_after_a_later_grab_failed()
        {
            GivenHistory("DOWNLOAD1", ImportedTitle, MovieHistoryEventType.Grabbed, DateTime.UtcNow.AddHours(-2));
            GivenImportedFile();
            GivenHistory("DOWNLOAD2", "Movie.Title.2018.1080p.WEB-DL.DDP5.1.H.264-Other", MovieHistoryEventType.Grabbed, DateTime.UtcNow.AddHours(1));
            GivenHistory("DOWNLOAD2", "Movie.Title.2018.1080p.WEB-DL.DDP5.1.H.264-Other", MovieHistoryEventType.DownloadFailed, DateTime.UtcNow.AddHours(2));

            Subject.IsSatisfiedBy(GivenRelease("movie.title.2018.1080p.web.h264-group"), new()).Accepted.Should().BeFalse();
        }
    }
}
