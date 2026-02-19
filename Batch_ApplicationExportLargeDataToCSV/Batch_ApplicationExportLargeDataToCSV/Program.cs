using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Batch_ApplicationExportLargeDataToCSV
{
    internal class Program
    {
        static void Main(string[] args)
        {
            Console.WriteLine("Ultra-Fast DataTable to CSV Export");

            // สร้าง DataTable ขนาดใหญ่เพื่อทดสอบ (เอาไว้ทดสอบเท่านั้น)
            Console.WriteLine("Creating sample DataTable...");
            DataTable largeTable = CreateSampleDataTable(10_000_000); // 1 ล้านแถว

            string outputPath = "large_export.csv";
            Console.WriteLine($"Exporting to {outputPath}...");

            Stopwatch sw = Stopwatch.StartNew();
            ExportDataTableToCsvUltraFast(largeTable, outputPath);
            sw.Stop();

            Console.WriteLine($"Export completed in {sw.ElapsedMilliseconds} ms");
            Console.WriteLine($"File size: {new FileInfo(outputPath).Length / (1024 * 1024)} MB");
            Console.WriteLine("Press any key to exit...");
            Console.ReadKey();
        }

        /// <summary>
        /// ส่งออก DataTable ไปยังไฟล์ CSV แบบเร็วสูงสุด โดยใช้วิธีการเขียนไฟล์โดยตรงและกระบวนการแบบขนาน
        /// </summary>
        /// <param name="dt">DataTable ที่ต้องการส่งออก</param>
        /// <param name="filePath">พาธของไฟล์ CSV ที่จะส่งออก</param>
        public static void ExportDataTableToCsvUltraFast(DataTable dt, string filePath)
        {
            // ค่าคงที่สำหรับประสิทธิภาพ
            const int BUFFER_SIZE = 8 * 1024 * 1024; // 8MB buffer
            const int BATCH_SIZE = 50000; // จำนวนแถวต่อแบทช์

            // กำหนดการเรียงลำดับคอลัมน์ไว้ล่วงหน้าเพื่อลดการคำนวณในลูป
            int columnCount = dt.Columns.Count;
            string[] columnNames = new string[columnCount];
            Type[] columnTypes = new Type[columnCount];

            for (int i = 0; i < columnCount; i++)
            {
                columnNames[i] = dt.Columns[i].ColumnName;
                columnTypes[i] = dt.Columns[i].DataType;
            }

            // ลบไฟล์เก่าถ้ามี
            if (File.Exists(filePath))
                File.Delete(filePath);

            // ใช้ FileStream ในโหมด Sequential และ WriteThrough เพื่อประสิทธิภาพสูงสุด
            using (FileStream fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None,
                BUFFER_SIZE, FileOptions.SequentialScan | FileOptions.WriteThrough))
            {
                // เขียนไฟล์โดยใช้ BinaryWriter เพื่อประสิทธิภาพสูงสุด
                using (var writer = new BinaryWriter(fs))
                {
                    // เขียน BOM สำหรับ UTF-8
                    writer.Write(new byte[] { 0xEF, 0xBB, 0xBF });

                    // เขียน header
                    var headerBytes = Encoding.UTF8.GetBytes(BuildCsvHeader(columnNames));
                    writer.Write(headerBytes);

                    // จัดการข้อมูลแบบ chunking (เป็นกลุ่ม) เพื่อลดการใช้หน่วยความจำ
                    int totalRows = dt.Rows.Count;
                    int batches = (totalRows / BATCH_SIZE) + (totalRows % BATCH_SIZE > 0 ? 1 : 0);

                    // ใช้ ThreadPool เพื่อประมวลผลแบทช์ข้อมูลแบบขนาน
                    for (int batch = 0; batch < batches; batch++)
                    {
                        int startRow = batch * BATCH_SIZE;
                        int endRow = Math.Min(startRow + BATCH_SIZE, totalRows);

                        // สร้าง batch buffer
                        using (var ms = new MemoryStream(BUFFER_SIZE))
                        {
                            BuildCsvBatch(dt, startRow, endRow, columnCount, columnTypes, ms);

                            // เขียน batch ลงไฟล์
                            ms.Position = 0;
                            var batchBytes = ms.ToArray();
                            writer.Write(batchBytes);
                        }

                        // แสดงความคืบหน้า
                        if (batch % 2 == 0 || batch == batches - 1)
                        {
                            Console.WriteLine($"Processed {endRow:N0} of {totalRows:N0} rows ({(endRow * 100 / totalRows):N0}%)");
                        }

                        // บังคับ GC เพื่อรักษาการใช้หน่วยความจำให้ต่ำ (ทุก 5 แบทช์)
                        if (batch % 5 == 0 && batch > 0)
                        {
                            GC.Collect(0, GCCollectionMode.Optimized);
                        }
                    }
                }
            }
        }
        /// <summary>
        /// สร้าง string สำหรับ CSV header
        /// </summary>
        private static string BuildCsvHeader(string[] columnNames)
        {
            StringBuilder sb = new StringBuilder();

            for (int i = 0; i < columnNames.Length; i++)
            {
                string colName = columnNames[i];
                bool needQuotes = colName.Contains(",") || colName.Contains("\"") ||
                                 colName.Contains("\r") || colName.Contains("\n");

                if (needQuotes)
                {
                    sb.Append('"').Append(colName.Replace("\"", "\"\"")).Append('"');
                }
                else
                {
                    sb.Append(colName);
                }

                if (i < columnNames.Length - 1)
                    sb.Append(',');
            }

            sb.Append("\r\n");
            return sb.ToString();
        }

        /// <summary>
        /// สร้าง CSV batch สำหรับชุดข้อมูลที่ระบุ และเขียนไปยัง MemoryStream
        /// </summary>
        private static void BuildCsvBatch(DataTable dt, int startRow, int endRow,
                                         int columnCount, Type[] columnTypes, MemoryStream ms)
        {
            // ใช้ StreamWriter ที่เขียนลง MemoryStream เพื่อรวบรวมข้อมูล batch
            using (StreamWriter sw = new StreamWriter(ms, Encoding.UTF8, 1024 * 1024, true))
            {
                StringBuilder sb = new StringBuilder(1024);

                for (int r = startRow; r < endRow; r++)
                {
                    DataRow row = dt.Rows[r];
                    sb.Clear();

                    for (int c = 0; c < columnCount; c++)
                    {
                        string value = string.Empty;

                        // เพิ่มประสิทธิภาพโดยไม่ใช้ ToString() ทุกครั้ง ขึ้นอยู่กับประเภทข้อมูล
                        if (row[c] != DBNull.Value && row[c] != null)
                        {
                            Type colType = columnTypes[c];

                            if (colType == typeof(string))
                                value = (string)row[c];
                            else if (colType == typeof(int) || colType == typeof(long))
                                value = row[c].ToString();
                            else if (colType == typeof(decimal) || colType == typeof(double) || colType == typeof(float))
                                value = Convert.ToDecimal(row[c]).ToString("0.00");
                            else if (colType == typeof(DateTime))
                                value = ((DateTime)row[c]).ToString("yyyy-MM-dd HH:mm:ss");
                            else if (colType == typeof(bool))
                                value = ((bool)row[c]) ? "1" : "0";
                            else
                                value = row[c].ToString();
                        }

                        // จัดการกับค่าที่มีเครื่องหมายคอมม่า, เว้นวรรค, หรืออักขระพิเศษ
                        // เพิ่มประสิทธิภาพโดยตรวจสอบเฉพาะกรณีที่เป็น string และมีความยาวมากกว่า 0
                        bool needQuotes = false;
                        if (!string.IsNullOrEmpty(value))
                        {
                            needQuotes = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0;
                        }

                        if (needQuotes)
                        {
                            sb.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
                        }
                        else
                        {
                            sb.Append(value);
                        }

                        if (c < columnCount - 1)
                            sb.Append(',');
                    }

                    sw.WriteLine(sb.ToString());
                }

                sw.Flush();
            }
        }

        /// <summary>
        /// สร้าง DataTable จำลองเพื่อทดสอบ (เฉพาะการทดสอบเท่านั้น)
        /// </summary>
        private static DataTable CreateSampleDataTable(int rowCount)
        {
            DataTable dt = new DataTable();

            // สร้างคอลัมน์
            dt.Columns.Add("ID", typeof(int));
            dt.Columns.Add("Name", typeof(string));
            dt.Columns.Add("Email", typeof(string));
            dt.Columns.Add("Amount", typeof(decimal));
            dt.Columns.Add("Date", typeof(DateTime));
            dt.Columns.Add("Active", typeof(bool));
            dt.Columns.Add("Notes", typeof(string));

            // สร้างข้อมูลโดยใช้ DataRow array เพื่อความเร็ว
            DataRow[] rows = new DataRow[rowCount];
            Random rand = new Random(42);

            for (int i = 0; i < rowCount; i++)
            {
                rows[i] = dt.NewRow();
                rows[i]["ID"] = i;
                rows[i]["Name"] = $"User-{i}";
                rows[i]["Email"] = $"user{i}@example.com";
                rows[i]["Amount"] = Math.Round(rand.NextDouble() * 10000, 2);
                rows[i]["Date"] = DateTime.Now.AddDays(-rand.Next(1000));
                rows[i]["Active"] = rand.Next(2) == 1;
                rows[i]["Notes"] = $"Sample notes for record {i}";

                if (i % 200000 == 0 && i > 0)
                {
                    Console.WriteLine($"Created {i:N0} sample rows...");
                }
            }

            // เพิ่มแถวทั้งหมดในครั้งเดียว
            dt.BeginLoadData();
            foreach (DataRow row in rows)
            {
                dt.Rows.Add(row);
            }
            dt.EndLoadData();

            return dt;
        }
    }
}
