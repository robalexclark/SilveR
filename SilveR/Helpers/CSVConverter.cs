using CsvHelper;
using System;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SilveR.Helpers
{
    public static class CSVConverter
    {
        public static DataTable CSVDataToDataTable(Stream stream, CultureInfo cultureInfo = null)
        {
            if (cultureInfo == null)
            {
                cultureInfo = CultureInfo.InvariantCulture;
            }
            else //check that its not invariant!
            {
                if (cultureInfo == CultureInfo.InvariantCulture)
                {
                    throw new ArgumentException("If cultureInfo is provided it must not be InvariantCulture");
                }
            }

            if (System.Threading.Thread.CurrentThread.CurrentCulture != CultureInfo.InvariantCulture)
            {
                throw new ArgumentException("This method can only be executed when the underlying thread is an InvariantCulture");
            }

            DataTable dataTable = new DataTable();

            using (TextReader textReader = new StreamReader(stream))
            using (CsvReader csvReader = CsvReader.Create(textReader, new CsvReaderOptions
            {
                Separator = cultureInfo.TextInfo.ListSeparator[0],
                MissingField = CsvMissingFieldHandling.Throw
            }))
            {
                foreach (string header in csvReader.Headers)
                {
                    dataTable.Columns.Add(new DataColumn(header, header == "SilveRSelected" ? typeof(bool) : typeof(string)));
                }

                while (csvReader.Read())
                {
                    DataRow row = dataTable.NewRow();
                    foreach (DataColumn column in dataTable.Columns)
                    {
                        string fieldValue = csvReader.GetString(column.ColumnName).Trim();
                        fieldValue = fieldValue.Replace(',', cultureInfo.NumberFormat.NumberDecimalSeparator.Single());
                        row[column.ColumnName] = fieldValue;
                    }
                    dataTable.Rows.Add(row);
                }
            }

            return dataTable;
        }
    }
}