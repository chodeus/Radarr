using System.Collections.Generic;
using System.IO;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.History;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Download
{
    [TestFixture]
    public class DownloadProcessingServiceFixture : CoreTest<DownloadProcessingService>
    {
        private TrackedDownload _trackedDownload;

        [SetUp]
        public void Setup()
        {
            _trackedDownload = GivenTrackedDownload("Movie.Title.1998");

            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.EnableCompletedDownloadHandling)
                  .Returns(true);

            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.FindByDownloadId(It.IsAny<string>()))
                  .Returns(new List<MovieHistory>());

            Mocker.GetMock<IProvideImportItemService>()
                  .Setup(s => s.ProvideImportItem(It.IsAny<DownloadClientItem>(), It.IsAny<DownloadClientItem>()))
                  .Returns<DownloadClientItem, DownloadClientItem>((i, p) => i);

            Mocker.SetConstant<ICompletedDownloadService>(Mocker.Resolve<CompletedDownloadService>());

            GivenTrackedDownloads(_trackedDownload);
        }

        private TrackedDownload GivenTrackedDownload(string title)
        {
            var item = Builder<DownloadClientItem>.CreateNew()
                                                  .With(h => h.Status = DownloadItemStatus.Completed)
                                                  .With(h => h.OutputPath = new OsPath(Path.Combine(@"C:\DropFolder".AsOsAgnostic(), title)))
                                                  .With(h => h.Title = title)
                                                  .With(h => h.DownloadId = title)
                                                  .Build();

            return new TrackedDownload
            {
                State = TrackedDownloadState.ImportPending,
                IsTrackable = true,
                DownloadItem = item,
                RemoteMovie = new RemoteMovie { Movie = new Movie { Id = 1 } }
            };
        }

        private void GivenTrackedDownloads(params TrackedDownload[] trackedDownloads)
        {
            Mocker.GetMock<ITrackedDownloadService>()
                  .Setup(s => s.GetTrackedDownloads())
                  .Returns(trackedDownloads.ToList());
        }

        private Moq.Language.Flow.ISetup<IDownloadedMovieImportService, List<ImportResult>> WhenImporting(string title)
        {
            return Mocker.GetMock<IDownloadedMovieImportService>()
                         .Setup(v => v.ProcessPath(It.Is<string>(p => p.EndsWith(title)), It.IsAny<ImportMode>(), It.IsAny<Movie>(), It.IsAny<DownloadClientItem>()));
        }

        private static List<ImportResult> Imported()
        {
            return new List<ImportResult>
            {
                new ImportResult(new ImportDecision(new LocalMovie { Path = @"C:\DropFolder\movie.mkv".AsOsAgnostic(), Movie = new Movie { Id = 1 } }))
            };
        }

        [Test]
        public void should_show_why_an_import_crashed_and_not_leave_it_importing()
        {
            WhenImporting("Movie.Title.1998").Throws(new IOException("Disk {0} is gone"));

            Subject.Execute(new ProcessMonitoredDownloadsCommand());

            _trackedDownload.State.Should().Be(TrackedDownloadState.ImportPending);
            _trackedDownload.Status.Should().Be(TrackedDownloadStatus.Warning);
            _trackedDownload.StatusMessages.SelectMany(m => m.Messages).Should().ContainSingle(m => m.Contains("Disk {0} is gone"));

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_show_why_an_import_crashed_before_it_started()
        {
            Mocker.GetMock<IProvideImportItemService>()
                  .Setup(s => s.ProvideImportItem(It.IsAny<DownloadClientItem>(), It.IsAny<DownloadClientItem>()))
                  .Throws(new IOException("Client is gone"));

            Subject.Execute(new ProcessMonitoredDownloadsCommand());

            _trackedDownload.State.Should().Be(TrackedDownloadState.ImportPending);
            _trackedDownload.StatusMessages.SelectMany(m => m.Messages).Should().ContainSingle(m => m.Contains("Client is gone"));

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_import_a_crashed_import_on_the_next_run()
        {
            WhenImporting("Movie.Title.1998").Throws(new IOException("Disk is gone"));

            Subject.Execute(new ProcessMonitoredDownloadsCommand());

            WhenImporting("Movie.Title.1998").Returns(Imported());

            Subject.Execute(new ProcessMonitoredDownloadsCommand());

            _trackedDownload.State.Should().Be(TrackedDownloadState.Imported);

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_import_the_other_downloads_when_one_import_crashes()
        {
            var other = GivenTrackedDownload("Other.Movie.1999");
            GivenTrackedDownloads(_trackedDownload, other);

            WhenImporting("Movie.Title.1998").Throws(new IOException("Disk is gone"));
            WhenImporting("Other.Movie.1999").Returns(Imported());

            Subject.Execute(new ProcessMonitoredDownloadsCommand());

            other.State.Should().Be(TrackedDownloadState.Imported);

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_log_an_error_and_stay_pending_when_processing_a_failed_download_crashes()
        {
            _trackedDownload.State = TrackedDownloadState.FailedPending;

            Mocker.GetMock<IFailedDownloadService>()
                  .Setup(s => s.ProcessFailed(_trackedDownload))
                  .Throws(new IOException("Database is locked"));

            Subject.Execute(new ProcessMonitoredDownloadsCommand());

            _trackedDownload.State.Should().Be(TrackedDownloadState.FailedPending);

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_log_the_same_crash_once_and_a_new_one_again()
        {
            WhenImporting("Movie.Title.1998").Throws(new IOException("Disk {0} is gone"));

            Subject.Execute(new ProcessMonitoredDownloadsCommand());
            Subject.Execute(new ProcessMonitoredDownloadsCommand());

            ExceptionVerification.ExpectedErrors(1);

            WhenImporting("Movie.Title.1998").Throws(new IOException("Disk is full"));

            Subject.Execute(new ProcessMonitoredDownloadsCommand());

            _trackedDownload.StatusMessages.SelectMany(m => m.Messages).Should().ContainSingle(m => m.Contains("Disk is full"));

            ExceptionVerification.ExpectedErrors(1);
        }
    }
}
