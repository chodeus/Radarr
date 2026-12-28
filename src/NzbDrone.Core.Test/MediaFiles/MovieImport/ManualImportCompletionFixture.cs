using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Aggregation;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport
{
    [TestFixture]
    public class ManualImportCompletionFixture : CoreTest<ManualImportService>
    {
        private List<DownloadCompletedEvent> _completedEvents;

        [SetUp]
        public void Setup()
        {
            _completedEvents = new List<DownloadCompletedEvent>();

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(It.IsAny<int>()))
                  .Returns<int>(id => new Movie { Id = id, Path = @"C:\Test\Movies\Movie ".AsOsAgnostic() + id });

            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((localMovie, _) => localMovie);

            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((decisions, _, _, _) =>
                      decisions.Select(d => new ImportResult(d)).ToList());

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(It.IsAny<string>()))
                  .Returns(true);

            Mocker.GetMock<IEventAggregator>()
                  .Setup(s => s.PublishEvent(It.IsAny<DownloadCompletedEvent>()))
                  .Callback<DownloadCompletedEvent>(e => _completedEvents.Add(e));

            Mocker.SetConstant<IDownloadedMovieImportService>(Mocker.Resolve<DownloadedMovieImportService>());
        }

        private ManualImportFile GivenTrackedFile(int movieId, string downloadId)
        {
            var outputPath = @"C:\Test\Downloads\".AsOsAgnostic() + downloadId;

            var downloadItem = new DownloadClientItem
            {
                DownloadId = downloadId,
                Title = downloadId,
                CanMoveFiles = true,
                OutputPath = new OsPath(outputPath)
            };

            Mocker.GetMock<ITrackedDownloadService>()
                  .Setup(s => s.Find(downloadId))
                  .Returns(new TrackedDownload { DownloadItem = downloadItem, ImportItem = downloadItem });

            return new ManualImportFile
            {
                Path = outputPath + "/Movie.Title.2022.720p.HDTV-Radarr.mkv",
                MovieId = movieId,
                Quality = new QualityModel(Quality.HDTV720p),
                DownloadId = downloadId
            };
        }

        [Test]
        public void should_delete_the_download_folder_of_an_imported_movie()
        {
            var file = GivenTrackedFile(1, "download1");

            Subject.Execute(new ManualImportCommand { Files = new List<ManualImportFile> { file }, ImportMode = ImportMode.Auto });

            Mocker.GetMock<IDiskProvider>()
                  .Verify(v => v.DeleteFolder(@"C:\Test\Downloads\download1".AsOsAgnostic(), true), Times.Once());
        }

        [Test]
        public void should_complete_every_download_when_a_download_folder_cannot_be_deleted()
        {
            var files = new List<ManualImportFile> { GivenTrackedFile(1, "download1"), GivenTrackedFile(2, "download2") };

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.DeleteFolder(It.IsAny<string>(), true))
                  .Throws(new UnauthorizedAccessException("Access to the path is denied."));

            Subject.Execute(new ManualImportCommand { Files = files, ImportMode = ImportMode.Auto });

            _completedEvents.Select(e => e.TrackedDownload.DownloadItem.DownloadId).Should().Equal("download1", "download2");
            ExceptionVerification.ExpectedWarns(2);
        }
    }
}
