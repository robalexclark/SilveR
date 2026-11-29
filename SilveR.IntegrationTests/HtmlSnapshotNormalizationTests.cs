using Xunit;

namespace SilveR.IntegrationTests
{
    public class HtmlSnapshotNormalizationTests
    {
        [Fact]
        public void WebRReportMatchesCrLfSnapshot()
        {
            const string fixture = "<h1>Report</h1>\r\n<p>Result</p>\r\n<h2>R references</h2>\r\n<p>Native R</p>";
            const string report = "<h1>Report</h1>\r\n<p>Result</p>\n<h2>R references</h2>\n<p>WebR</p>";

            const string expected = "<h1>Report</h1>\n<p>Result</p>\n";
            Assert.Equal(expected, Helpers.SanitizeHtml(fixture));
            Assert.Equal(expected, Helpers.SanitizeHtml(report));
        }
    }
}
