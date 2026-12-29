using System;
using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.AutoTagging;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Commands;
using NzbDrone.Core.Movies.Credits;
using NzbDrone.Core.Movies.Events;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.CustomFormats;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MovieTests
{
    [TestFixture]
    public class RefreshMovieConcurrentChangesFixture : DbTest<RefreshMovieService, Movie>
    {
        private Movie _movie;
        private Movie _otherMovie;
        private MovieMetadata _movieInfo;
        private string _oldPath;
        private string _newPath;

        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<ICustomFormatService>()
                  .Setup(s => s.All())
                  .Returns(new List<CustomFormat>());

            Mocker.SetConstant<IQualityProfileRepository>(Mocker.Resolve<QualityProfileRepository>());
            Mocker.SetConstant<IMovieMetadataRepository>(Mocker.Resolve<MovieMetadataRepository>());
            Mocker.SetConstant<IMovieMetadataService>(Mocker.Resolve<MovieMetadataService>());
            Mocker.SetConstant<IMovieRepository>(Mocker.Resolve<MovieRepository>());
            Mocker.SetConstant<IMovieService>(Mocker.Resolve<MovieService>());

            CustomFormatsTestHelpers.GivenCustomFormats();

            Mocker.Resolve<IQualityProfileRepository>().Insert(new QualityProfile
            {
                Items = Qualities.QualityFixture.GetDefaultQualities(Quality.Bluray1080p, Quality.DVD, Quality.HDTV720p),
                FormatItems = CustomFormatsTestHelpers.GetDefaultFormatItems(),
                Cutoff = Quality.Bluray1080p.Id,
                Name = "TestProfile"
            });

            Mocker.GetMock<IAutoTaggingService>()
                  .Setup(s => s.GetTagChanges(It.IsAny<Movie>()))
                  .Returns(new AutoTaggingChanges());

            _oldPath = @"C:\Test\Movies\Old Folder".AsOsAgnostic();
            _newPath = @"C:\Test\Movies\New Folder".AsOsAgnostic();

            _movie = GivenMovie(1);
            _otherMovie = GivenMovie(2);

            _movieInfo = Mocker.Resolve<IMovieMetadataRepository>().Get(_movie.MovieMetadataId).JsonClone();
            _movieInfo.Title = "New Title";
        }

        private Movie GivenMovie(int tmdbId)
        {
            var metadata = Db.Insert(Builder<MovieMetadata>.CreateNew()
                                                           .With(m => m.Id = 0)
                                                           .With(m => m.TmdbId = tmdbId)
                                                           .With(m => m.Title = "Old Title")
                                                           .With(m => m.Status = MovieStatusType.Released)
                                                           .Build());

            return Db.Insert(new Movie
            {
                MovieMetadataId = metadata.Id,
                Path = _oldPath + tmdbId,
                QualityProfileId = 1,
                Monitored = true,
                Tags = new HashSet<int>()
            });
        }

        // Another writer, such as an edit or an import, saving the movie while the refresh is busy
        private void SaveChange(Movie movie, Action<Movie> change)
        {
            var repository = Mocker.Resolve<IMovieRepository>();
            var stored = repository.Get(movie.Id);

            change(stored);
            repository.Update(stored);
        }

        private void MoveTheFolder()
        {
            SaveChange(_movie, m => m.Path = _newPath);
        }

        private void GivenLookup(Action duringLookup = null)
        {
            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetMovieInfo(It.IsAny<int>()))
                  .Returns<int>(tmdbId =>
                  {
                      if (tmdbId == 1)
                      {
                          duringLookup?.Invoke();
                      }

                      _movieInfo.TmdbId = tmdbId;

                      return new Tuple<MovieMetadata, List<Credit>>(_movieInfo.JsonClone(), new List<Credit>());
                  });
        }

        // whileTagging runs on the first call only: a later call repeating it would repair what the refresh broke
        private void GivenAutoTag(int tagId, Action whileTagging = null)
        {
            var pending = whileTagging;

            Mocker.GetMock<IAutoTaggingService>()
                  .Setup(s => s.GetTagChanges(It.IsAny<Movie>()))
                  .Returns(() =>
                  {
                      var run = pending;
                      pending = null;
                      run?.Invoke();

                      return new AutoTaggingChanges { TagsToAdd = new HashSet<int> { tagId } };
                  });
        }

        private void RefreshTheMovie()
        {
            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));
        }

        private void RefreshAllMovies()
        {
            Subject.Execute(new RefreshMovieCommand { Trigger = CommandTrigger.Manual });
        }

        private Movie Stored(Movie movie)
        {
            return AllStoredModels.Single(m => m.Id == movie.Id);
        }

        private void VerifyScannedOnlyAt(string path)
        {
            Mocker.GetMock<IDiskScanService>()
                  .Verify(v => v.Scan(It.Is<Movie>(m => m.Id == _movie.Id && m.Path == path)), Times.Once());
            Mocker.GetMock<IDiskScanService>()
                  .Verify(v => v.Scan(It.Is<Movie>(m => m.Id == _movie.Id && m.Path != path)), Times.Never());
        }

        [Test]
        public void should_keep_a_folder_change_saved_during_the_lookup()
        {
            GivenLookup(MoveTheFolder);
            GivenAutoTag(5);

            RefreshTheMovie();

            Stored(_movie).Path.Should().Be(_newPath);
            Stored(_movie).Tags.Should().BeEquivalentTo(new[] { 5 });
            Mocker.Resolve<IMovieMetadataRepository>().Get(_movie.MovieMetadataId).Title.Should().Be("New Title");
            VerifyScannedOnlyAt(_newPath);
        }

        [Test]
        public void should_keep_the_file_an_import_adds_while_the_auto_tags_are_worked_out()
        {
            GivenLookup();
            GivenAutoTag(5, () => SaveChange(_movie, m => m.MovieFileId = 77));

            RefreshTheMovie();

            Stored(_movie).MovieFileId.Should().Be(77);
            Stored(_movie).Tags.Should().BeEquivalentTo(new[] { 5 });
        }

        [Test]
        public void should_scan_the_folder_saved_while_the_auto_tags_are_worked_out()
        {
            GivenLookup();
            GivenAutoTag(5, MoveTheFolder);

            RefreshTheMovie();

            Stored(_movie).Path.Should().Be(_newPath);
            VerifyScannedOnlyAt(_newPath);
        }

        [Test]
        public void should_keep_a_tag_saved_while_the_auto_tags_are_worked_out()
        {
            GivenLookup();
            GivenAutoTag(5, () => SaveChange(_movie, m => m.Tags.Add(9)));

            RefreshTheMovie();

            Stored(_movie).Tags.Should().BeEquivalentTo(new[] { 5, 9 });
        }

        [Test]
        public void should_remove_the_tags_the_rules_take_off()
        {
            SaveChange(_movie, m => m.Tags = new HashSet<int> { 7, 8 });
            GivenLookup();

            Mocker.GetMock<IAutoTaggingService>()
                  .Setup(s => s.GetTagChanges(It.IsAny<Movie>()))
                  .Returns(new AutoTaggingChanges { TagsToRemove = new HashSet<int> { 7 } });

            RefreshTheMovie();

            Stored(_movie).Tags.Should().BeEquivalentTo(new[] { 8 });
        }

        [Test]
        public void should_tell_the_rest_of_the_app_about_changed_tags()
        {
            GivenLookup();
            GivenAutoTag(5);

            RefreshTheMovie();

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.Is<MovieEditedEvent>(e => e.Movie.Tags.Contains(5) && !e.OldMovie.Tags.Contains(5))), Times.Once());
        }

        [Test]
        public void should_keep_a_change_saved_while_a_full_refresh_is_at_an_earlier_movie()
        {
            GivenLookup(() => SaveChange(_otherMovie, m =>
            {
                m.Path = _newPath;
                m.Monitored = false;
                m.MovieFileId = 77;
            }));
            GivenAutoTag(5);

            RefreshAllMovies();

            Stored(_otherMovie).Path.Should().Be(_newPath);
            Stored(_otherMovie).Monitored.Should().BeFalse();
            Stored(_otherMovie).MovieFileId.Should().Be(77);
            Stored(_otherMovie).Tags.Should().BeEquivalentTo(new[] { 5 });
            Mocker.GetMock<IDiskScanService>()
                  .Verify(v => v.Scan(It.Is<Movie>(m => m.Id == _otherMovie.Id && m.Path != _newPath)), Times.Never());
        }

        [Test]
        public void should_scan_the_new_folder_when_the_lookup_fails()
        {
            GivenLookup(() =>
            {
                MoveTheFolder();
                throw new InvalidOperationException("TMDb is down");
            });
            GivenAutoTag(5);

            Assert.Throws<CommandFailedException>(RefreshTheMovie)
                  .Message.Should().Be("Couldn't refresh the movie, check the log for details");

            Stored(_movie).Path.Should().Be(_newPath);
            VerifyScannedOnlyAt(_newPath);

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_refresh_the_other_movies_when_one_is_deleted_during_a_full_refresh()
        {
            GivenLookup(() => Mocker.Resolve<IMovieRepository>().Delete(_movie.Id));
            GivenAutoTag(5);

            RefreshAllMovies();

            AllStoredModels.Should().ContainSingle();
            Stored(_otherMovie).Tags.Should().BeEquivalentTo(new[] { 5 });
            Mocker.GetMock<IDiskScanService>()
                  .Verify(v => v.Scan(It.Is<Movie>(m => m.Id == _movie.Id)), Times.Never());

            ExceptionVerification.ExpectedErrors(0);
        }

        [Test]
        public void should_keep_an_edit_saved_while_a_file_is_imported()
        {
            var importing = Mocker.Resolve<IMovieRepository>().Get(_movie.Id);

            SaveChange(_movie, m =>
            {
                m.Monitored = false;
                m.Path = _newPath;
            });
            Mocker.Resolve<MovieService>().Handle(new MovieFileAddedEvent(new MovieFile { Id = 77, Movie = importing, RelativePath = "file.mkv" }));

            Stored(_movie).MovieFileId.Should().Be(77);
            Stored(_movie).Monitored.Should().BeFalse();
            Stored(_movie).Path.Should().Be(_newPath);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_tell_the_rest_of_the_app_about_the_stored_movie_after_the_lookup(bool found)
        {
            GivenLookup(() =>
            {
                MoveTheFolder();

                if (!found)
                {
                    throw new MovieNotFoundException(1);
                }
            });

            RefreshTheMovie();

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.Is<MovieUpdatedEvent>(e => e.Movie.Path == _newPath && e.Movie.MovieMetadata.Value.Status == (found ? MovieStatusType.Released : MovieStatusType.Deleted))), Times.Once());

            ExceptionVerification.ExpectedErrors(found ? 0 : 1);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void should_refresh_the_other_selected_movies_when_one_is_deleted(bool duringItsLookup)
        {
            if (duringItsLookup)
            {
                GivenLookup(() => Mocker.Resolve<IMovieRepository>().Delete(_movie.Id));
            }
            else
            {
                GivenLookup();
                Mocker.Resolve<IMovieRepository>().Delete(_movie.Id);
            }

            GivenAutoTag(5);

            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id, _otherMovie.Id }));

            AllStoredModels.Should().ContainSingle();
            Stored(_otherMovie).Tags.Should().BeEquivalentTo(new[] { 5 });
            Mocker.GetMock<IEventAggregator>().Verify(v => v.PublishEvent(It.IsAny<MovieRefreshCompleteEvent>()), Times.Once());
        }

        [Test]
        public void should_refresh_the_other_selected_movies_when_a_lookup_fails()
        {
            GivenLookup(() => throw new InvalidOperationException("lookup failed"));
            GivenAutoTag(5);

            var command = new RefreshMovieCommand(new List<int> { _movie.Id, _otherMovie.Id });

            Subject.Invoking(s => s.Execute(command))
                   .Should().Throw<CommandFailedException>()
                   .WithMessage("Couldn't refresh 1 of 2 movies, check the log for details")
                   .WithInnerException<InvalidOperationException>();

            Stored(_movie).MovieMetadata.Value.Title.Should().Be("Old Title");
            Stored(_movie).Tags.Should().BeEquivalentTo(new[] { 5 });
            Stored(_otherMovie).MovieMetadata.Value.Title.Should().Be("New Title");
            Stored(_otherMovie).Tags.Should().BeEquivalentTo(new[] { 5 });
            Mocker.GetMock<IEventAggregator>().Verify(v => v.PublishEvent(It.IsAny<MovieRefreshCompleteEvent>()), Times.Once());

            ExceptionVerification.ExpectedErrors(1);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_refresh_the_other_movies_when_the_tags_of_one_fail(bool selected)
        {
            GivenLookup();
            GivenAutoTag(5, () => throw new InvalidOperationException("tagging failed"));

            if (selected)
            {
                Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id, _otherMovie.Id }));
            }
            else
            {
                RefreshAllMovies();
            }

            Stored(_movie).Tags.Should().BeEmpty();
            Stored(_otherMovie).Tags.Should().BeEquivalentTo(new[] { 5 });
            Mocker.GetMock<IDiskScanService>().Verify(v => v.Scan(It.Is<Movie>(m => m.Id == _movie.Id)), Times.Once());

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_not_fail_the_refresh_when_a_selected_movie_is_no_longer_on_tmdb()
        {
            GivenLookup(() => throw new MovieNotFoundException(1));

            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id, _otherMovie.Id }));

            Stored(_otherMovie).MovieMetadata.Value.Title.Should().Be("New Title");

            ExceptionVerification.ExpectedErrors(1);
        }

        private void GivenRename(Action duringTheFirst)
        {
            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovie(It.IsAny<int>()))
                  .Returns<int>(id => new List<MovieFile> { new MovieFile { Id = id, MovieId = id, RelativePath = "file.mkv" } });

            Mocker.GetMock<IMoveMovieFiles>()
                  .Setup(s => s.MoveMovieFile(It.IsAny<MovieFile>(), It.Is<Movie>(m => m.Id == _movie.Id)))
                  .Callback(duringTheFirst);
        }

        private void RenameBothMovies()
        {
            Mocker.Resolve<RenameMovieFileService>().Execute(new RenameMovieCommand { MovieIds = new List<int> { _movie.Id, _otherMovie.Id } });
        }

        [Test]
        public void should_rename_with_an_edit_saved_while_an_earlier_movie_is_renamed()
        {
            GivenRename(() => SaveChange(_otherMovie, m =>
            {
                m.Monitored = false;
                m.Path = _newPath;
            }));

            RenameBothMovies();

            Stored(_otherMovie).Monitored.Should().BeFalse();
            Mocker.GetMock<IMoveMovieFiles>()
                  .Verify(v => v.MoveMovieFile(It.IsAny<MovieFile>(), It.Is<Movie>(m => m.Id == _otherMovie.Id && m.Path == _newPath)), Times.Once());
            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.Is<MovieRenamedEvent>(e => e.Movie.Id == _otherMovie.Id && !e.Movie.Monitored)), Times.Once());
        }

        [Test]
        public void should_keep_an_edit_saved_while_its_own_file_is_renamed()
        {
            GivenRename(() => SaveChange(_movie, m => m.Monitored = false));

            RenameBothMovies();

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Update(It.IsAny<MovieFile>()), Times.Exactly(2));
            Stored(_movie).Monitored.Should().BeFalse();
        }

        [Test]
        public void should_finish_a_rename_when_a_later_movie_is_deleted()
        {
            GivenRename(() => Mocker.Resolve<IMovieRepository>().Delete(_otherMovie.Id));

            RenameBothMovies();

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Update(It.IsAny<MovieFile>()), Times.Once());
            Mocker.GetMock<IEventAggregator>().Verify(v => v.PublishEvent(It.IsAny<RenameCompletedEvent>()), Times.Once());
        }
    }
}
