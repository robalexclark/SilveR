using SilveR.Models;
using Xunit;

namespace SilveR.UnitTests.Models
{
    public class DatasetTests
    {
        [Fact]
        public void DatasetToDataTable_PreservesQuotedFieldsAndSelectedRows()
        {
            var dataset = new Dataset { TheData = "SilveRSelected,Name,Value\nTrue,\"Smith, Jane\",\nFalse,Other,2\n" };

            var result = dataset.DatasetToDataTable();

            Assert.Single(result.Rows);
            Assert.Equal("Smith, Jane", result.Rows[0]["Name"]);
            Assert.Equal("", result.Rows[0]["Value"]);
        }
    }
}
