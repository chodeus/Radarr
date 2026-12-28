using System;
using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.AutoTagging;
using NzbDrone.Core.AutoTagging.Specifications;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Commands;
using NzbDrone.Core.Movies.Credits;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.CustomFormats;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MovieTests
{
    // The real tagging, scan and import behind a refresh; the concurrent changes fixture stubs them
    [TestFixture]
    public class RefreshMovieFlowFixture : DbTest<RefreshMovieService, Movie>
    {
        private Movie _movie;
        private MovieMetadata _movieInfo;
        private MovieService _movieService;
        private string _root;

        [SetUp]
        public void Setup()
        {
            var services = new Mock<IServiceFactory>();
            services.Setup(s => s.BuildAll<IHandle<MovieFileDeletedEvent>>()).Returns(() => new IHandle<MovieFileDeletedEvent>[] { _movieService });
            services.Setup(s => s.BuildAll<IHandle<MovieFileAddedEvent>>()).Returns(() => new IHandle<MovieFileAddedEvent>[] { _movieService });
            services.Setup(s => s.BuildAll<IHandle<MovieScannedEvent>>()).Returns(() => new IHandle<MovieScannedEvent>[] { _movieService });
            Mocker.SetConstant<IEventAggregator>(new EventAggregator(TestLogger, services.Object, new Mock<IRuntimeInfo>().Object));

            Mocker.GetMock<ICustomFormatService>().Setup(s => s.All()).Returns(new List<CustomFormat>());
            Mocker.SetConstant<IQualityProfileRepository>(Mocker.Resolve<QualityProfileRepository>());
            Mocker.SetConstant<IMovieMetadataRepository>(Mocker.Resolve<MovieMetadataRepository>());
            Mocker.SetConstant<IMovieMetadataService>(Mocker.Resolve<MovieMetadataService>());
            Mocker.SetConstant<IMovieRepository>(Mocker.Resolve<MovieRepository>());
            Mocker.SetConstant<ICacheManager>(new CacheManager());
            Mocker.SetConstant<IAutoTaggingRepository>(Mocker.Resolve<AutoTaggingRepository>());
            Mocker.SetConstant<IAutoTaggingService>(Mocker.Resolve<AutoTaggingService>());
            _movieService = Mocker.Resolve<MovieService>();
            Mocker.SetConstant<IMovieService>(_movieService);
            Mocker.SetConstant<IMediaFileRepository>(Mocker.Resolve<MediaFileRepository>());
            Mocker.SetConstant<IMediaFileService>(Mocker.Resolve<MediaFileService>());

            CustomFormatsTestHelpers.GivenCustomFormats();

            Mocker.Resolve<IQualityProfileRepository>().Insert(new QualityProfile
            {
                Items = Qualities.QualityFixture.GetDefaultQualities(Quality.Bluray1080p, Quality.DVD, Quality.HDTV720p),
                FormatItems = CustomFormatsTestHelpers.GetDefaultFormatItems(),
                Cutoff = Quality.Bluray1080p.Id,
                Name = "TestProfile"
            });

            _root = @"C:\Test\Movies".AsOsAgnostic();

            var metadata = Db.Insert(Builder<MovieMetadata>.CreateNew()
                                                           .With(m => m.Id = 0)
                                                           .With(m => m.TmdbId = 1)
                                                           .With(m => m.Year = 2020)
                                                           .With(m => m.Genres = new List<string> { "Comedy" })
                                                           .With(m => m.Status = MovieStatusType.Released)
                                                           .Build());

            _movie = Db.Insert(new Movie
            {
                MovieMetadataId = metadata.Id,
                Path = @"C:\Test\Movies\Movie".AsOsAgnostic(),
                QualityProfileId = 1,
                Monitored = true,
                Tags = new HashSet<int>()
            });

            _movieInfo = Mocker.Resolve<IMovieMetadataRepository>().Get(metadata.Id).JsonClone();

            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetMovieInfo(It.IsAny<int>()))
                  .Returns(() => new Tuple<MovieMetadata, List<Credit>>(_movieInfo.JsonClone(), new List<Credit>()));
        }

        private Movie Stored => AllStoredModels.Single();

        private void Refresh()
        {
            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));
        }

        private void GivenRule(string name, bool remove, int tag, params IAutoTaggingSpecification[] specs)
        {
            Mocker.Resolve<IAutoTaggingService>().Insert(new AutoTag
            {
                Name = name,
                RemoveTagsAutomatically = remove,
                Tags = new HashSet<int> { tag },
                Specifications = specs.ToList()
            });
        }

        private void GivenTwoRulesForOneTag()
        {
            GivenRule("Horror", true, 5, new GenreSpecification { Name = "g", Value = new[] { "Horror" } });
            GivenRule("Recent", true, 5, new Core.AutoTagging.Specifications.YearSpecification { Name = "y", Min = 2015, Max = 2030 });
        }

        [Test]
        public void should_keep_a_tag_that_only_one_of_two_rules_gives()
        {
            GivenTwoRulesForOneTag();

            Refresh();
            Stored.Tags.Should().Equal(5);

            Refresh();
            Stored.Tags.Should().Equal(5);
        }

        [Test]
        public void should_remove_a_tag_when_none_of_its_rules_match_any_more()
        {
            GivenTwoRulesForOneTag();
            Refresh();

            _movieInfo.Year = 2010;
            Refresh();

            Stored.Tags.Should().BeEmpty();
        }

        [Test]
        public void should_apply_a_rule_on_a_tag_another_rule_adds_in_the_same_refresh()
        {
            GivenRule("Recent", false, 5, new Core.AutoTagging.Specifications.YearSpecification { Name = "y", Min = 2015, Max = 2030 });
            GivenRule("Chained", false, 6, new TagSpecification { Name = "t", Value = 5 });

            Refresh();

            Stored.Tags.Should().BeEquivalentTo(new[] { 5, 6 });
        }

        private MovieFile GivenMovieFile(string relativePath)
        {
            var file = Db.Insert(NewFile(relativePath));
            var movie = Stored;
            movie.MovieFileId = file.Id;
            Mocker.Resolve<IMovieRepository>().Update(movie);

            return file;
        }

        private MovieFile NewFile(string relativePath)
        {
            return new MovieFile
            {
                MovieId = _movie.Id,
                RelativePath = relativePath,
                Quality = new QualityModel(Quality.Bluray1080p),
                Languages = new List<Language> { Language.English },
                Size = 10,
                DateAdded = DateTime.UtcNow
            };
        }

        private void GivenRealScan(params string[] onDisk)
        {
            var paths = onDisk.Select(f => System.IO.Path.Combine(_movie.Path, f)).ToArray();

            Mocker.GetMock<IConfigService>().SetupGet(s => s.AutoUnmonitorPreviouslyDownloadedMovies).Returns(true);
            Mocker.GetMock<IRootFolderService>().Setup(s => s.GetBestRootFolderPath(It.IsAny<string>(), null)).Returns(_root);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFiles(It.IsAny<string>(), true)).Returns(paths);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFileSize(It.IsAny<string>())).Returns(10);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderEmpty(_movie.Path)).Returns(paths.Empty());

            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), It.IsAny<Movie>(), false))
                  .Returns<List<string>, Movie, bool>((files, movie, _) => files.Select(f => new ImportDecision(new LocalMovie
                  {
                      Path = f,
                      Movie = movie,
                      Quality = new QualityModel(Quality.Bluray1080p),
                      Languages = new List<Language> { Language.English }
                  })).ToList());

            Mocker.SetConstant<IMediaFileTableCleanupService>(Mocker.Resolve<MediaFileTableCleanupService>());
            Mocker.SetConstant<IImportApprovedMovie>(Mocker.Resolve<ImportApprovedMovie>());
            Mocker.SetConstant<IDiskScanService>(Mocker.Resolve<DiskScanService>());
        }

        [Test]
        public void should_keep_a_movie_monitored_when_the_scan_finds_its_new_file()
        {
            var old = GivenMovieFile("Movie.mkv");
            GivenRealScan("Movie.mp4");

            Refresh();

            Stored.MovieFileId.Should().NotBe(old.Id).And.NotBe(0);
            Stored.Monitored.Should().BeTrue();
        }

        [Test]
        public void should_unmonitor_a_movie_when_the_scan_finds_no_file()
        {
            GivenMovieFile("Movie.mkv");
            GivenRealScan();

            Refresh();

            Stored.MovieFileId.Should().Be(0);
            Stored.Monitored.Should().BeFalse();
        }
    }
}
