using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using FluentValidation;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Download.Clients;
using NzbDrone.Core.Download.Clients.QBittorrent;
using NzbDrone.Core.Validation;
using NzbDrone.Test.Common;
using Radarr.Http.REST;

namespace NzbDrone.Api.Test.Http.ErrorManagement
{
    [TestFixture]
    public class RadarrErrorPipelineFixture : TestBase
    {
        private const string ApiKey = "0123456789abcdef0123456789abcdef";

        private class IndexerUrl
        {
            public string BaseUrl { get; set; }
            public int Priority { get; set; }
        }

        private static HttpException Refused(string url, HttpStatusCode status)
        {
            var request = new HttpRequest(url);

            return new HttpException(request, new HttpResponse(request, new HttpHeader(), "", status));
        }

        [Test]
        public async Task should_remove_a_key_from_the_answer_to_a_failed_download_client_call()
        {
            var refused = Refused($"http://sabnzbd:8080/api?mode=queue&name=delete&apikey={ApiKey}&output=json", HttpStatusCode.BadGateway);

            var (status, body) = await ErrorAnswer.BodyFor(new DownloadClientException("Unable to connect to SABnzbd, {0}", refused, refused.Message));

            status.Should().Be(HttpStatusCode.InternalServerError);
            body.GetProperty("message").GetString().Should().Be("Unable to connect to SABnzbd, HTTP request failed: [502:BadGateway] [GET] at [http://sabnzbd:8080/api?mode=queue&name=delete&apikey=(removed)&output=json]");
            body.GetProperty("description").GetString().Should().Contain("Unable to connect to SABnzbd").And.NotContain(ApiKey);
            ExceptionVerification.ExpectedFatals(1);
        }

        [Test]
        public async Task should_remove_a_key_from_an_api_error_answer()
        {
            var (status, body) = await ErrorAnswer.BodyFor(new BadRequestException($"Indexer refused https://indexer.example/api?t=search&apikey={ApiKey}"));

            status.Should().Be(HttpStatusCode.BadRequest);
            body.GetProperty("message").GetString().Should().Be("BadRequest: Indexer refused https://indexer.example/api?t=search&apikey=(removed)");
            body.GetProperty("content").GetString().Should().Be("Indexer refused https://indexer.example/api?t=search&apikey=(removed)");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task should_remove_a_key_from_a_download_client_test_answer_and_keep_its_other_fields()
        {
            var refused = Refused($"http://sabnzbd:8080/api?mode=version&apikey={ApiKey}&output=json", HttpStatusCode.Forbidden);
            var failure = new NzbDroneValidationFailure("Host", $"Unable to connect to SABnzbd. {refused.Message}") { DetailedDescription = refused.Message, InfoLink = "https://wiki.servarr.com/radarr/settings#download-clients", IsWarning = true };

            var (status, body) = await ErrorAnswer.BodyFor(new ValidationException(new List<NzbDroneValidationFailure> { failure }));

            const string cleansed = "HTTP request failed: [403:Forbidden] [GET] at [http://sabnzbd:8080/api?mode=version&apikey=(removed)&output=json]";
            status.Should().Be(HttpStatusCode.BadRequest);
            body[0].GetProperty("propertyName").GetString().Should().Be("Host");
            body[0].GetProperty("errorMessage").GetString().Should().Be($"Unable to connect to SABnzbd. {cleansed}");
            body[0].GetProperty("detailedDescription").GetString().Should().Be(cleansed);
            body[0].GetProperty("infoLink").GetString().Should().Be("https://wiki.servarr.com/radarr/settings#download-clients");
            body[0].GetProperty("isWarning").GetBoolean().Should().BeTrue();
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task should_leave_out_a_refused_text_value_and_keep_one_that_is_not_text()
        {
            var validator = new InlineValidator<IndexerUrl>();
            validator.RuleFor(c => c.BaseUrl).ValidRootUrl();
            validator.RuleFor(c => c.Priority).InclusiveBetween(1, 50);
            var failures = (await validator.ValidateAsync(new IndexerUrl { BaseUrl = $"indexer.example/api?apikey={ApiKey}", Priority = 51 })).Errors;

            var (status, body) = await ErrorAnswer.BodyFor(new ValidationException(failures));

            status.Should().Be(HttpStatusCode.BadRequest);
            body.GetRawText().Should().NotContain(ApiKey);
            body[0].TryGetProperty("attemptedValue", out _).Should().BeFalse();
            body[0].GetProperty("formattedMessagePlaceholderValues").GetProperty("propertyValue").ValueKind.Should().Be(JsonValueKind.Null);
            body[1].GetProperty("attemptedValue").GetInt32().Should().Be(51);
            body[1].GetProperty("formattedMessagePlaceholderValues").GetProperty("propertyValue").GetInt32().Should().Be(51);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public async Task should_leave_out_a_stored_password_the_settings_validator_refused()
        {
            const string password = "ordinary-secret";
            var settings = new QBittorrentSettings { ApiKey = "fakeApiKey0123456789", Password = password };

            var (status, body) = await ErrorAnswer.BodyFor(new ValidationException(settings.Validate().Errors));

            status.Should().Be(HttpStatusCode.BadRequest);
            body.GetRawText().Should().NotContain(password);
            body[0].GetProperty("propertyName").GetString().Should().Be("Password");
            body[0].GetProperty("errorMessage").GetString().Should().Be("Password must be empty when using API Key.");
            body[0].TryGetProperty("attemptedValue", out _).Should().BeFalse();
            ExceptionVerification.ExpectedWarns(1);
        }
    }
}
