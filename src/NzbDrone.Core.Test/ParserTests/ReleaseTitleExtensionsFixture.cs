using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.ParserTests
{
    [TestFixture]
    public class ReleaseTitleExtensionsFixture : CoreTest
    {
        [TestCase("Movie.Title.2018.1080p.AMZN.WEB-DL.DDPA5.1.H.264-Group", "Movie Title 2018 1080p AMZN WEB-DL DDPA5 1 H 264-Group")]
        [TestCase("Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group", "Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group.mkv")]
        [TestCase("Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group", "Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group.webm")]
        [TestCase("Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group", "Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group.mov")]
        [TestCase("Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group", "Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group.vob")]
        [TestCase("Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group", "Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group.NZB")]
        [TestCase("Movie Title 2018 1080p WEB-DL DDP 5.1 Atmos H.264-Group", "movie_title_2018_1080p_web-dl_ddp_5_1_atmos_h_264-group")]
        [TestCase("Movie.Title.2018.2160p.WEB-DL.DV.HDR10+.H.265-Group", "Movie.Title.2018.2160p.WEB-DL.DV.HDR10Plus.H.265-Group")]
        [TestCase("Amélie.2001.1080p.WEB-DL.H.264-Group", "Amélie.2001.1080p.WEB-DL.H.264-Group")]
        public void should_treat_titles_that_differ_only_in_case_separators_or_extension_as_the_same(string title, string otherTitle)
        {
            title.IsSameReleaseTitle(otherTitle).Should().BeTrue();
        }

        [TestCase("Movie.Title.2018.1080p.AMZN.WEB-DL.DDPA5.1.H.264-Group", "Movie.Title.2018.1080p.AMZN.WEB-DL.DDP5.1.H.264-Group")]
        [TestCase("Movie.Title.2018.1080p.WEB-DL.AAC2.0.H.264-Group", "Movie.Title.2018.REPACK.1080p.WEB-DL.AAC2.0.H.264-Group")]
        [TestCase("Movie.Title.2018.2160p.WEB-DL.DV.HDR10.H.265-Group", "Movie.Title.2018.2160p.WEB-DL.DV.HDR10+.H.265-Group")]
        [TestCase("Movie.Title.2018.1080p.WEB-DL.DD2.0.H.264-Group", "Movie.Title.2018.1080p.WEB-DL.DD+2.0.H.264-Group")]
        [TestCase("Movie.and.Title.2018.1080p.WEB-DL.H.264-Group", "Movie.Title.2018.1080p.WEB-DL.H.264-Group")]
        [TestCase("Movie.Title.2018.2160p.WEB-DL", "Movie.Title.2018.2160p.WEB-DL.DV")]
        [TestCase("Movie.Title.2018.1080p.Blu-ray", "Movie.Title.2018.1080p.Blu-ray.AVC")]
        [TestCase("Movie.Title.2018.1080p", "Movie.Title.2018.1080p.TS")]
        [TestCase("Movie.Title.2018.DVDRip", "Movie.Title.2018.DVDRip.XviD")]
        [TestCase("Movie.Title.2018.DVDRip", "Movie.Title.2018.DVDRip.DivX")]
        public void should_treat_titles_with_different_tokens_as_different(string title, string otherTitle)
        {
            title.IsSameReleaseTitle(otherTitle).Should().BeFalse();
        }

        [Test]
        public void should_compare_a_title_with_invalid_unicode_without_throwing()
        {
            const string title = "Movie\uD800.Title.2018.1080p.WEB-DL.H.264-Group";

            title.IsSameReleaseTitle(title).Should().BeTrue();
        }

        [TestCase(null, null)]
        [TestCase("", "")]
        [TestCase("   ", "   ")]
        [TestCase("---", "...")]
        public void should_not_match_titles_with_nothing_left_to_compare(string title, string otherTitle)
        {
            title.IsSameReleaseTitle(otherTitle).Should().BeFalse();
        }
    }
}
