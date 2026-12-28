using System.Net;
using System.Net.Http;
using System.Text;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Download.Clients.QBittorrent;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Download.DownloadClientTests.QBittorrentTests
{
    [TestFixture]
    public class QBittorrentProxyV2Fixture : CoreTest<QBittorrentProxyV2>
    {
        [Test]
        public void should_send_the_new_name_as_form_data()
        {
            HttpRequest sent = null;

            Mocker.GetMock<IHttpClient>()
                  .Setup(c => c.Execute(It.IsAny<HttpRequest>()))
                  .Callback<HttpRequest>(r => sent = r)
                  .Returns<HttpRequest>(r => new HttpResponse(r, new HttpHeader(), string.Empty, HttpStatusCode.OK));

            Subject.RenameTorrent("cbc2f069", "Droned 1998 1080p DD+5.1 & More-DRONE", new QBittorrentSettings { Host = "127.0.0.1", Port = 2222, ApiKey = "key" });

            sent.Method.Should().Be(HttpMethod.Post);
            sent.Url.FullUri.Should().Be("http://127.0.0.1:2222/api/v2/torrents/rename");
            Encoding.UTF8.GetString(sent.ContentData).Should().Be("hash=cbc2f069&name=Droned%201998%201080p%20DD%2B5.1%20%26%20More-DRONE");
        }
    }
}
