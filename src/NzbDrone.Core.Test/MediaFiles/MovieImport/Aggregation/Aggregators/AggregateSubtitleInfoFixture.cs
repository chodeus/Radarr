using System.Text;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MovieImport.Aggregation.Aggregators;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles.movieImport.Aggregation.Aggregators
{
    [TestFixture]
    public class AggregateSubtitleInfoFixture : CoreTest<AggregateSubtitleInfo>
    {
        [TestCase("Name (2020)/Name (2020) - [AAC 2.0].mkv", "", "Name (2020) - [AAC 2.0].default.eng.forced.ass", null)]
        [TestCase("Name (2020)/Name (2020) - [AAC 2.0].mkv", "", "Name (2020) - [AAC 2.0].eng.default.ass", null)]
        [TestCase("Name (2020)/Name (2020) - [AAC 2.0].mkv", "", "Name (2020) - [AAC 2.0].fra.ass", null)]
        [TestCase("", "Name (2020)/Name (2020) - [AAC 2.0].mkv", "Name (2020) - [AAC 2.0].default.eng.forced.ass", "Name (2020)/Name (2020) - [FLAC 2.0].mkv")]
        [TestCase("", "Name (2020)/Name (2020) - [AAC 2.0].mkv", "Name (2020) - [AAC 2.0].eng.default.ass", null)]
        [TestCase("", "Name (2020)/Name (2020) - [AAC 2.0].mkv", "Name (2020) - [AAC 2.0].fra.ass", null)]
        public void should_do_basic_parse(string relativePath, string originalFilePath, string path, string fileNameBeforeRename)
        {
            var movieFile = new MovieFile
            {
                RelativePath = relativePath,
                OriginalFilePath = originalFilePath
            };

            var subtitleTitleInfo = Subject.CleanSubtitleTitleInfo(movieFile, path, fileNameBeforeRename);

            subtitleTitleInfo.Title.Should().BeNull();
            subtitleTitleInfo.Copy.Should().Be(0);
        }

        [TestCase("White Movie (2020)/White Movie (2020) - [AAC 2.0].mkv", "White Movie (2020) - [AAC 2.0].en.hi.srt", "hi")]
        [TestCase("Name (2020)/Name (2020) - [AAC 2.0][HI+EN].mkv", "Name (2020) - [AAC 2.0][HI+EN].en.hi.srt", "hi")]
        [TestCase("Accused (2020)/Accused (2020) - [AAC 2.0].mkv", "Accused (2020) - [AAC 2.0].en.cc.srt", "cc")]
        public void should_keep_tag_that_does_not_come_from_the_file_name(string relativePath, string path, string tag)
        {
            var subtitleTitleInfo = Subject.CleanSubtitleTitleInfo(new MovieFile { RelativePath = relativePath }, path, null);

            subtitleTitleInfo.Language.Should().Be(Language.English);
            subtitleTitleInfo.LanguageTags.Should().BeEquivalentTo(tag);
        }

        [TestCase("Default_(2020)/Default_(2020)_[AAC_2.0].mkv", "Default_(2020)_[AAC_2.0].eng.default.ass")]
        [TestCase("Default (2020)/Default (2020) - [AAC 2.0].mkv", "Default (2020) - [AAC 2.0].default.eng.forced.ass")]
        [TestCase("Default (2020)/Default (2020) - [AAC 2.0].mkv", "Default (2020) - [AAC 2.0].eng.default.ass")]
        [TestCase("Default (2020)/Default (2020) - [AAC 2.0].mkv", "Default (2020) - [AAC 2.0].default.eng.testtitle.forced.ass")]
        [TestCase("Default (2020)/Default (2020) - [AAC 2.0].mkv", "Default (2020) - [AAC 2.0].testtitle.eng.default.ass")]
        public void should_not_parse_default(string relativePath, string path)
        {
            var movieFile = new MovieFile
            {
                RelativePath = relativePath
            };

            var subtitleTitleInfo = Subject.CleanSubtitleTitleInfo(movieFile, path, null);

            subtitleTitleInfo.LanguageTags.Should().NotContain("default");
        }

        [TestCase("Name (2020)/Name (2020).Hin.Eng.mkv", null, null)]
        [TestCase("", "Name (2020)/Name (2020).Hin.Eng.mkv", null)]
        [TestCase("", null, "Name (2020)/Name (2020).Hin.Eng.mkv")]
        public void should_not_take_the_language_from_the_name_of_the_video(string relativePath, string originalFilePath, string fileNameBeforeRename)
        {
            var file = new MovieFile { RelativePath = relativePath, OriginalFilePath = originalFilePath };

            var subtitleTitleInfo = Subject.CleanSubtitleTitleInfo(file, "Name (2020).Hin.Eng.hi.srt", fileNameBeforeRename);

            subtitleTitleInfo.Language.Should().Be(Language.Hindi);
            subtitleTitleInfo.LanguageTags.Should().BeEmpty();
        }

        [TestCase("Dr.No.1962.1080p.mkv", "Dr.No.hi.srt")]
        [TestCase("Dr.No.HDTV.1962.mkv", "dr.no.hi.srt")]
        [TestCase("Making.It.2020.1080p.mkv", "Making.It.forced.hi.srt")]
        public void should_not_take_the_language_from_a_shortened_video_name(string video, string subtitle)
        {
            Subject.CleanSubtitleTitleInfo(new MovieFile { RelativePath = video }, subtitle, null).Language.Should().Be(Language.Hindi);
        }

        [TestCase("Movie.English.1080p.mkv", "Movie.en.hi.srt")]
        [TestCase("Dr.No.1962.1080p.mkv", "Dr.No.en.hi.srt")]
        [TestCase("Dr.Nora.1962.1080p.mkv", "Dr.no.hi.srt")]
        public void should_keep_a_language_that_is_not_part_of_the_video_name(string video, string subtitle)
        {
            var subtitleTitleInfo = Subject.CleanSubtitleTitleInfo(new MovieFile { RelativePath = video }, subtitle, null);

            subtitleTitleInfo.Language.Should().NotBe(Language.Hindi);
            subtitleTitleInfo.LanguageTags.Should().BeEquivalentTo("hi");
        }

        // A name saved on macOS can spell each accent as its own character
        [TestCase(NormalizationForm.FormD, NormalizationForm.FormC)]
        [TestCase(NormalizationForm.FormC, NormalizationForm.FormD)]
        public void should_parse_hindi_after_a_video_name_with_other_accents(NormalizationForm videoForm, NormalizationForm subtitleForm)
        {
            const string name = "ガンダム ガンダム ガンダム.Eng";
            var file = new MovieFile { RelativePath = name.Normalize(videoForm) + ".mkv" };

            var subtitleTitleInfo = Subject.CleanSubtitleTitleInfo(file, name.Normalize(subtitleForm) + ".hi.srt", null);

            subtitleTitleInfo.Language.Should().Be(Language.Hindi);
        }

        [TestCase("Arrival.en.forced.srt", "forced")]
        [TestCase("Arrival.en.sdh.forced.srt", "sdh forced")]
        [TestCase("Arrival.en.hi.forced.srt", "hi forced")]
        [TestCase("Arrival.en.forced.hi.srt", "forced hi")]
        public void should_not_take_a_tag_for_the_title_after_a_one_word_movie_name(string subtitle, string tags)
        {
            var subtitleTitleInfo = Subject.CleanSubtitleTitleInfo(new MovieFile { RelativePath = "Arrival.mkv" }, subtitle, null);

            subtitleTitleInfo.Language.Should().Be(Language.English);
            subtitleTitleInfo.LanguageTags.Should().BeEquivalentTo(tags.Split(' '));
            subtitleTitleInfo.RawTitle.Should().BeNull();
        }
    }
}
