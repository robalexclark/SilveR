using CsvHelper;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Globalization;
using System.IO;
using System.Text;

namespace SilveR.Models
{
    public partial class Dataset : IDataset
    {
        public Dataset()
        {
            Analysis = new HashSet<Analysis>();
        }

        [Key]
        public int DatasetID { get; set; }

        [Required]
        [StringLength(50)]
        public string DatasetName { get; set; }

        public int VersionNo { get; set; }

        [Required]
        public string TheData { get; set; }

        public DateTime DateUpdated { get; set; }

        public ICollection<Analysis> Analysis { get; set; }

        [NotMapped]
        public string DatasetNameVersion
        {
            get
            {
                return this.DatasetName + " v" + this.VersionNo.ToString();
            }
        }


        public DataTable DatasetToDataTable()
        {
            DataTable dataTable = new DataTable();

            using (TextReader textReader = new StringReader(this.TheData))
            using (CsvReader csv = CsvReader.Create(textReader, new CsvReaderOptions { Separator = ',' , MissingField = CsvMissingFieldHandling.Throw }))
            {
                foreach (string header in csv.Headers)
                {
                    dataTable.Columns.Add(new DataColumn(header));
                }

                while (csv.Read())
                {
                    if (csv.GetString("SilveRSelected") == "True")
                    {
                        DataRow row = dataTable.NewRow();
                        foreach (DataColumn column in dataTable.Columns)
                        {
                            row[column.ColumnName] = csv.GetString(column.ColumnName);
                        }
                        dataTable.Rows.Add(row);
                    }
                }
            }

            return dataTable;
        }
    }
}