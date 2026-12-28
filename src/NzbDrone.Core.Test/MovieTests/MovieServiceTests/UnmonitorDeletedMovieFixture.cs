using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.AutoTagging;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.CustomFormats;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MovieTests.MovieServiceTests
{
    [TestFixture]
    public class UnmonitorDeletedMovieFixture : DbTest<MovieService, Movie>
    {
        private Movie _scanned;
        private MovieFile _oldFile;

        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<ICustomFormatService>()
                  .Setup(s => s.All())
                  .Returns(new List<CustomFormat>());

            Mocker.SetConstant<IQualityProfileRepository>(Mocker.Resolve<QualityProfileRepository>());
            Mocker.SetConstant<IMovieRepository>(Mocker.Resolve<MovieRepository>());

            CustomFormatsTestHelpers.GivenCustomFormats();

            Mocker.Resolve<IQualityProfileRepository>().Insert(new QualityProfile
            {
                Items = Qualities.QualityFixture.GetDefaultQualities(Quality.Bluray1080p),
                FormatItems = CustomFormatsTestHelpers.GetDefaultFormatItems(),
                Cutoff = Quality.Bluray1080p.Id,
                Name = "TestProfile"
            });

            Mocker.GetMock<IAutoTaggingService>()
                  .Setup(s => s.GetTagChanges(It.IsAny<Movie>()))
                  .Returns(new AutoTaggingChanges());

            GivenUnmonitorDeletedMovies(true);

            var metadata = Db.Insert(Builder<MovieMetadata>.CreateNew().With(m => m.Id = 0).Build());

            _scanned = Db.Insert(new Movie
            {
                MovieMetadataId = metadata.Id,
                Path = "/movies/Movie",
                QualityProfileId = 1,
                Monitored = true,
                MovieFileId = 5,
                Tags = new HashSet<int>()
            });

            _oldFile = new MovieFile { Id = 5, MovieId = _scanned.Id, RelativePath = "Movie.mkv" };
        }

        private void GivenUnmonitorDeletedMovies(bool enabled)
        {
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AutoUnmonitorPreviouslyDownloadedMovies)
                  .Returns(enabled);
        }

        private void WhenDeleted(DeleteMediaFileReason reason)
        {
            Subject.Handle(new MovieFileDeletedEvent(_oldFile, reason));
        }

        private void WhenANewFileIsAdded()
        {
            Subject.Handle(new MovieFileAddedEvent(new MovieFile { Id = 6, Movie = _scanned, RelativePath = "Movie.mp4" }));
        }

        private void WhenTheScanEnds()
        {
            Subject.Handle(new MovieScannedEvent(_scanned, new List<string>()));
        }

        private Movie Stored => AllStoredModels.Single();

        [Test]
        public void should_stay_monitored_when_a_scan_finds_the_file_replaced()
        {
            WhenDeleted(DeleteMediaFileReason.MissingFromDisk);
            WhenANewFileIsAdded();
            WhenTheScanEnds();

            Stored.MovieFileId.Should().Be(6);
            Stored.Monitored.Should().BeTrue();
        }

        [Test]
        public void should_stay_monitored_when_an_import_overrides_the_file()
        {
            WhenDeleted(DeleteMediaFileReason.ManualOverride);
            WhenANewFileIsAdded();

            Stored.MovieFileId.Should().Be(6);
            Stored.Monitored.Should().BeTrue();
        }

        [Test]
        public void should_be_unmonitored_after_a_scan_that_finds_no_file()
        {
            WhenDeleted(DeleteMediaFileReason.MissingFromDisk);
            WhenTheScanEnds();

            Stored.MovieFileId.Should().Be(0);
            Stored.Monitored.Should().BeFalse();
        }

        [Test]
        public void should_only_be_unmonitored_by_the_scan_that_lost_the_file()
        {
            WhenDeleted(DeleteMediaFileReason.MissingFromDisk);
            WhenTheScanEnds();

            var monitoredAgain = Stored;
            monitoredAgain.Monitored = true;
            Mocker.Resolve<IMovieRepository>().Update(monitoredAgain);

            WhenTheScanEnds();

            Stored.Monitored.Should().BeTrue();
        }

        [Test]
        public void should_be_unmonitored_when_the_file_is_deleted_in_the_app()
        {
            WhenDeleted(DeleteMediaFileReason.Manual);

            Stored.MovieFileId.Should().Be(0);
            Stored.Monitored.Should().BeFalse();
        }

        [TestCase(DeleteMediaFileReason.MissingFromDisk)]
        [TestCase(DeleteMediaFileReason.Manual)]
        public void should_stay_monitored_when_the_setting_is_off(DeleteMediaFileReason reason)
        {
            GivenUnmonitorDeletedMovies(false);

            WhenDeleted(reason);
            WhenTheScanEnds();

            Stored.MovieFileId.Should().Be(0);
            Stored.Monitored.Should().BeTrue();
        }

        [Test]
        public void should_ignore_a_movie_deleted_during_its_scan()
        {
            WhenDeleted(DeleteMediaFileReason.MissingFromDisk);
            Mocker.Resolve<IMovieRepository>().Delete(_scanned.Id);

            WhenTheScanEnds();

            AllStoredModels.Should().BeEmpty();
        }
    }
}
