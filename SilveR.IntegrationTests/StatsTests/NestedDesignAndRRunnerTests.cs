using SilveR.StatsModels;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace SilveR.IntegrationTests
{
    public class NestedDesignAndRRunnerTests : IClassFixture<SilveRTestWebApplicationFactory<Startup>>
    {
        private readonly SilveRTestWebApplicationFactory<Startup> factory;

        public NestedDesignAndRRunnerTests(SilveRTestWebApplicationFactory<Startup> factory)
        {
            this.factory = factory;
        }

        [Fact]
        public async Task NestedDesignPublishesVarianceComponents()
        {
            using HttpClient client = factory.CreateClient();
            NestedDesignAnalysisModel model = new NestedDesignAnalysisModel
            {
                DatasetID = factory.SheetNames.Single(x => x.Value == "Nested Design").Key,
                Response = "Response1",
                Treatments = new[] { "Treat1" },
                RandomFactor1 = "Random3",
                RandomFactor2 = "Random4",
                DesignOption1 = "2",
            };

            using FormUrlEncodedContent content = new FormUrlEncodedContent(model.ToKeyValue());
            StatsOutput result = await Helpers.SubmitAnalysis(client, "NestedDesignAnalysis", content);

            Assert.True(result.HtmlResults?.Contains("Table of estimated variance components") == true, result.LogText);
        }

        [Fact]
        public async Task RRunnerPublishesOutputFromCustomCode()
        {
            using HttpClient client = factory.CreateClient();
            RRunnerModel model = new RRunnerModel
            {
                DatasetID = factory.SheetNames.Single(x => x.Value == "Nested Design").Key,
                VariableA = new[] { "Response1" },
                CustomRCode = "stopifnot(is.numeric(statdata$Response1)); HTML('R-Runner fixture completed')"
            };

            using FormUrlEncodedContent content = new FormUrlEncodedContent(model.ToKeyValue());
            StatsOutput result = await Helpers.SubmitAnalysis(client, "RRunner", content);

            Assert.True(result.HtmlResults?.Contains("R-Runner fixture completed") == true, result.LogText);
        }
    }
}
