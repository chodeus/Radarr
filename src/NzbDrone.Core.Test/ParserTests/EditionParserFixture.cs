using System;
using System.Diagnostics;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.ParserTests
{
    [TestFixture]
    public class EditionParserFixture : CoreTest
    {
        [TestCase("Movie Title 2012 Directors Cut", "Directors Cut")]
        [TestCase("Movie Title 1999 (Despecialized).mkv", "Despecialized")]
        [TestCase("Movie Title.2012.(Special.Edition.Remastered).[Bluray-1080p].mkv", "Special Edition Remastered")]
        [TestCase("Movie Title 2012 Extended", "Extended")]
        [TestCase("Movie Title 2012 Extended Directors Cut Fan Edit", "Extended Directors Cut Fan Edit")]
        [TestCase("Movie Title 2012 Director's Cut", "Director's Cut")]
        [TestCase("Movie Title 2012 Directors Cut", "Directors Cut")]
        [TestCase("Movie Title.2012.(Extended.Theatrical.Version.IMAX).BluRay.1080p.2012.asdf", "Extended Theatrical Version IMAX")]
        [TestCase("2021 A Movie (1968) Director's Cut .mkv", "Director's Cut")]
        [TestCase("2021 A Movie 1968 (Extended Directors Cut FanEdit)", "Extended Directors Cut FanEdit")]
        [TestCase("A Fake Movie 2035 2012 Directors.mkv", "Directors")]
        [TestCase("Movie 2049 Director's Cut.mkv", "Director's Cut")]
        [TestCase("Movie Title 2012 50th Anniversary Edition.mkv", "50th Anniversary Edition")]
        [TestCase("Movie 2012 2in1.mkv", "2in1")]
        [TestCase("Movie 2012 IMAX.mkv", "IMAX")]
        [TestCase("Movie 2012 Restored.mkv", "Restored")]
        [TestCase("Movie Title.Special.Edition.Fan Edit.2012..BRRip.x264.AAC-m2g", "Special Edition Fan Edit")]
        [TestCase("Movie Title (Despecialized) 1999.mkv", "Despecialized")]
        [TestCase("Movie Title.(Special.Edition.Remastered).2012.[Bluray-1080p].mkv", "Special Edition Remastered")]
        [TestCase("Movie Title Extended 2012", "Extended")]
        [TestCase("Movie Title Extended Directors Cut Fan Edit 2012", "Extended Directors Cut Fan Edit")]
        [TestCase("Movie Title Director's Cut 2012", "Director's Cut")]
        [TestCase("Movie Title Directors Cut 2012", "Directors Cut")]
        [TestCase("Movie Title.(Extended.Theatrical.Version.IMAX).2012.BluRay.1080p.asdf", "Extended Theatrical Version IMAX")]
        [TestCase("Movie Director's Cut (1968).mkv", "Director's Cut")]
        [TestCase("2021 A Movie (Extended Directors Cut FanEdit) 1968 Bluray 1080p", "Extended Directors Cut FanEdit")]
        [TestCase("A Fake Movie 2035 Directors 2012.mkv", "Directors")]
        [TestCase("Movie Director's Cut 2049.mkv", "Director's Cut")]
        [TestCase("Movie Title 50th Anniversary Edition 2012.mkv", "50th Anniversary Edition")]
        [TestCase("Movie 2in1 2012.mkv", "2in1")]
        [TestCase("Movie IMAX 2012.mkv", "IMAX")]
        [TestCase("Fake Movie Final Cut 2016", "Final Cut")]
        [TestCase("Fake Movie 2016 Final Cut ", "Final Cut")]
        [TestCase("My Movie GERMAN Extended Cut 2016", "Extended Cut")]
        [TestCase("My.Movie.GERMAN.Extended.Cut.2016", "Extended Cut")]
        [TestCase("My.Movie.GERMAN.Extended.Cut", "Extended Cut")]
        [TestCase("My.Movie.Assembly.Cut.1992.REPACK.1080p.BluRay.DD5.1.x264-Group", "Assembly Cut")]
        [TestCase("Movie.1987.Ultimate.Hunter.Edition.DTS-HD.DTS.MULTISUBS.1080p.BluRay.x264.HQ-TUSAHD", "Ultimate Hunter Edition")]
        [TestCase("Movie.1950.Diamond.Edition.1080p.BluRay.x264-nikt0", "Diamond Edition")]
        [TestCase("Movie.Title.1990.Ultimate.Rekall.Edition.NORDiC.REMUX.1080p.BluRay.AVC.DTS-HD.MA5.1-TWA", "Ultimate Rekall Edition")]
        [TestCase("Movie.Title.1971.Signature.Edition.1080p.BluRay.FLAC.2.0.x264-TDD", "Signature Edition")]
        [TestCase("Movie.1979.The.Imperial.Edition.BluRay.720p.DTS.x264-CtrlHD", "Imperial Edition")]
        [TestCase("Movie.1997.Open.Matte.1080p.BluRay.x264.DTS-FGT", "Open Matte")]
        [TestCase("Movie.Title.2019.Encore.2160p.WEB-DL.DDP5.1.Atmos.H.265-GROUP", "Encore")]
        [TestCase("Movie: Title 2019 Encore 2160p WEB-DL DD+5.1 HEVC-GROUP", "Encore")]
        [TestCase("Movie.Title.1979.Redux.1080p.BluRay.DTS.x264-GROUP", "Redux")]
        [TestCase("Movie Title 1979 Redux 1080p BluRay DTS x264-GROUP", "Redux")]
        [TestCase("Movie Title 2009 Unrated Director's Cut 1080p BluRay REMUX AVC DTS-HD MA 5.1-GROUP", "Unrated Director's Cut")]
        [TestCase("Movie.Title.2010.Unrated.Directors.Cut.BluRay.1080p.DTS-HD.MA.5.1.AVC.REMUX-GROUP", "Unrated Directors Cut")]
        [TestCase("Movie.Title.2012.UNRATED.EXTENDED.BluRay.1080p.DTS-HD.MA.5.1.AVC.REMUX-GROUP", "UNRATED EXTENDED")]
        [TestCase("Movie.Title.2000.UNRATED.Extended.Edition.EUR.1080p.Blu-ray.Remux.AVC.DTS-X.7.1-GROUP", "UNRATED Extended Edition")]
        [TestCase("Movie Title 2000 1080p Remastered Edition Extended Cut Blu-ray Remux AVC DTS-HD MA 5 1-GROUP", "Remastered Edition Extended Cut")]
        [TestCase("Movie Title 2009 Remastered Theatrical Cut BluRay 1080p TrueHD Atmos 7 1 AVC-GROUP", "Remastered Theatrical Cut")]
        [TestCase("Movie Title 2003 (Remastered Extended Edition) 1080p BluRay REMUX AVC TrueHD Atmos 7.1-GROUP", "Remastered Extended Edition")]
        [TestCase("Movie Title 1973 40th Anniversary Edition Extended Directors Cut 1080p BluRay REMUX VC-1-GROUP", "40th Anniversary Edition Extended Directors Cut")]
        [TestCase("Movie.Title.1984.Extended.Cut.Remastered.Open.Matte.1080p.BluRay.x264-GROUP", "Extended Cut Remastered Open Matte")]
        [TestCase("Movie.Title.Unrated.Directors.Cut.2010.1080p.BluRay.x264-GROUP", "Unrated Directors Cut")]
        public void should_parse_edition(string postTitle, string edition)
        {
            var parsed = Parser.Parser.ParseMovieTitle(postTitle);
            parsed.Edition.Should().Be(edition);
        }

        [TestCase("Movie.Title.Unrated.Directors.Cut.2010.1080p.BluRay.x264-GROUP", "Movie Title")]
        [TestCase("Movie Title Extended Directors Cut Fan Edit 2012", "Movie Title")]
        public void should_not_keep_part_of_the_edition_in_the_movie_title(string postTitle, string movieTitle)
        {
            Parser.Parser.ParseMovieTitle(postTitle).PrimaryMovieTitle.Should().Be(movieTitle);
        }

        [TestCase("Movie.Title.2019.Remastered.Edition.1080p.BluRay.x264-GROUP", "Remastered")]
        [TestCase("Movie.Title.2019.IMAX.1080p.BluRay.Extended.x264-GROUP", "IMAX")]
        public void should_only_join_editions_that_follow_each_other(string postTitle, string edition)
        {
            Parser.Parser.ParseMovieTitle(postTitle).Edition.Should().Be(edition);
        }

        [TestCase("Movie.{0}zz")]
        [TestCase("Movie.{0}2012x")]
        [TestCase("Movie.{0}German.zz")]
        public void should_not_hang_on_a_title_that_repeats_editions(string postTitle)
        {
            var title = string.Format(postTitle, string.Concat(Enumerable.Repeat("Extended.Uncut.", 24)));

            var stopwatch = Stopwatch.StartNew();
            Parser.Parser.ParseMovieTitle(title);

            stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
        }

        [TestCase("Movie.Holiday.Special.1978.DVD.REMUX.DD.2.0-ViETNAM")]
        [TestCase("Directors.Cut.German.2006.COMPLETE.PAL.DVDR-LoD")]
        [TestCase("Movie Impossible: Rogue Movie 2012 Bluray")]
        [TestCase("Loving.Movie.2018.TS.FRENCH.MD.x264-DROGUERiE")]
        [TestCase("Uncut.Movie.2019.720p.BluRay.x264-YOL0W")]
        [TestCase("The.Christmas.Edition.1941.720p.HDTV.x264-CRiMSON")]
        public void should_not_parse_edition(string postTitle)
        {
            var parsed = Parser.Parser.ParseMovieTitle(postTitle);
            parsed.Edition.Should().Be("");
        }
    }
}
