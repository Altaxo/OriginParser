using System;
using System.IO;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
    public class OriginOpjuParseTestFiles
    {
        public string TestFilePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"Serialization\Origin\TestFiles\4.3683");



        private static DateTime RoundToSecond(DateTime value, int decimals)
        {
            var ticksPerSecond = TimeSpan.TicksPerSecond;
            long scale = 1;
            for (int i = 0; i < decimals; ++i)
                scale *= 10;

            return new DateTime((ticksPerSecond / scale) * ((scale * value.Ticks + (ticksPerSecond / 2)) / ticksPerSecond), value.Kind);
        }

        private static TimeSpan RoundToSecond(TimeSpan value, int decimals)
        {
            var ticksPerSecond = TimeSpan.TicksPerSecond;
            long scale = 1;
            for (int i = 0; i < decimals; ++i)
                scale *= 10;

            return new TimeSpan((ticksPerSecond / scale) * ((scale * value.Ticks + (ticksPerSecond / 2)) / ticksPerSecond));
        }

        [Fact]
        public void TestDateTimeColumns()
        {
            var fileName = Path.Combine(TestFilePath, "DateTimeColumns.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Single(reader.Books);
            Assert.Empty(reader.Matrices);
            Assert.Empty(reader.Notes);

            var book = reader.Books[0];
            Assert.Equal("Book1", book.Name);
            Assert.Single(book.Sheets);
            var sheet = book.Sheets[0];
            Assert.Equal(4, sheet.Columns.Count);

            var c = sheet.Columns[0];
            Assert.Equal(ValueType.Time, c.ValueType);
            Assert.Equal(ValueTypeSpecification.Time_HH_MM, c.ValueTypeSpecification);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(1, c.EndRow);
            Assert.Equal(new TimeSpan(12, 34, 00), RoundToSecond(c.Data[0].AsTimeSpan().Value, 1));
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("Zeit HH:mm", c.Comment);

            c = sheet.Columns[1];
            Assert.Equal(ValueType.Date, c.ValueType);
            Assert.Equal(ValueTypeSpecification.Date_MM_DD_YYYY_HH_MM, c.ValueTypeSpecification);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(1, c.EndRow);
            Assert.Equal(new DateTime(2031, 6, 27, 14, 19, 0), RoundToSecond(c.Data[0].AsDateTime().Value, 1));
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("Date MM/DD/YYYY HH:mm", c.Comment);

            c = sheet.Columns[2];
            Assert.Equal(ValueType.Month, c.ValueType);
            Assert.Equal(ValueTypeSpecification.Month_MMM, c.ValueTypeSpecification);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(1, c.EndRow);
            Assert.Equal(3, c.Data[0].AsDouble());
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("Month", c.Comment);
            Assert.Equal(3, c.Data[0].AsDouble());

            c = sheet.Columns[3];
            Assert.Equal(ValueType.Day, c.ValueType);
            Assert.Equal(ValueTypeSpecification.Day_DDD, c.ValueTypeSpecification);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(1, c.EndRow);
            Assert.Equal(5, c.Data[0].AsDouble());
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("DayOfWeek\nMon", c.Comment);
            Assert.Equal(5, c.Data[0].AsDouble());
        }

        [Fact]
        public void TestMatrix137x179()
        {
            var fileName = Path.Combine(TestFilePath, "Matrix137x179.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Empty(reader.Books);
            Assert.Single(reader.Matrices);
            var matrix = reader.Matrices[0];
            Assert.Equal("MBook1", matrix.Name);
            Assert.Single(matrix.Sheets);
            var sheet = matrix.Sheets[0];
            Assert.Equal("MSheet1", sheet.Name);
            Assert.Equal(137, sheet.ColumnCount);
            Assert.Equal(179, sheet.RowCount);
            Assert.Equal(13, sheet.X1);
            Assert.Equal(21, sheet.X2);
            Assert.Equal(17, sheet.Y1);
            Assert.Equal(37, sheet.Y2);
            Assert.Equal(0, sheet[0, 0]);
            Assert.Equal(1, sheet[0, 1]);
            Assert.Equal(2, sheet[0, 2]);
            Assert.Equal(3, sheet[0, 3]);
            Assert.Equal(10, sheet[1, 0]);
            Assert.Equal(20, sheet[2, 0]);
            Assert.Equal(30, sheet[3, 0]);
        }

        [Fact]
        public void TestMatrix2x3OfDifferentTypes()
        {
            var fileName = Path.Combine(TestFilePath, "Matrix2x3OfDifferentTypes.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Empty(reader.Books);
            Assert.Equal(9, reader.Matrices.Count);

            foreach (var matrix in reader.Matrices)
            {
                var sheet = matrix.Sheets[0];
                Assert.Equal("MSheet1", sheet.Name);
                Assert.Equal(11, sheet[0, 0]);
                Assert.Equal(12, sheet[0, 1]);
                Assert.Equal(21, sheet[1, 0]);
                Assert.Equal(22, sheet[1, 1]);
                Assert.Equal(31, sheet[2, 0]);
                Assert.Equal(32, sheet[2, 1]);

                if (matrix.Name == "MComplex")
                {
                    Assert.Equal(0.11, sheet.ImaginaryPart(0, 0));
                    Assert.Equal(0.12, sheet.ImaginaryPart(0, 1));
                    Assert.Equal(0.21, sheet.ImaginaryPart(1, 0));
                    Assert.Equal(0.22, sheet.ImaginaryPart(1, 1));
                    Assert.Equal(0.31, sheet.ImaginaryPart(2, 0));
                    Assert.Equal(0.32, sheet.ImaginaryPart(2, 1));
                }

                switch (matrix.Name)
                {
                    case "MDouble":
                    case "MReal":
                    case "MShort":
                    case "MLong":
                    case "MChar":
                    case "MByte":
                    case "MUShort":
                    case "MULong":
                    case "MComplex":
                        break;
                    default:
                        Assert.Fail($"Unexpected name of matrix: {matrix.Name}");
                        break;
                }
            }
        }

        [Fact]
        public void TestMatrix71x29()
        {
            var fileName = Path.Combine(TestFilePath, "Matrix71x29.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Empty(reader.Books);
            Assert.Single(reader.Matrices);
            var matrix = reader.Matrices[0];
            Assert.Equal("MBook1", matrix.Name);
            Assert.Single(matrix.Sheets);
            var sheet = matrix.Sheets[0];
            Assert.Equal("MSheet1", sheet.Name);
            Assert.Equal(71, sheet.ColumnCount);
            Assert.Equal(29, sheet.RowCount);
            Assert.Equal(1, sheet[0, 0]);
            Assert.Equal(2, sheet[0, 1]);
            Assert.Equal(3, sheet[0, 2]);
            Assert.Equal(10, sheet[1, 0]);
            Assert.Equal(20, sheet[2, 0]);
            Assert.Equal(30, sheet[3, 0]);

            // test the coordinates
            Assert.Equal(5329, sheet.X1);
            Assert.Equal(9999, sheet.X2);
            Assert.Equal(731, sheet.Y1);
            Assert.Equal(999, sheet.Y2);
        }

        [Fact]
        public void TestOneWorksheet()
        {
            var fileName = Path.Combine(TestFilePath, "OneWorksheet.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Single(reader.Books);
            Assert.Empty(reader.Matrices);

            var book = reader.Books[0];
            Assert.Equal("Book1", book.Name);
            Assert.Single(book.Sheets);
            var spreadSheet = book.Sheets[0];
            Assert.Equal(2, spreadSheet.Columns.Count);

            var c = spreadSheet.Columns[0];
            Assert.Equal(ValueType.TextNumeric, c.ValueType);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(3, c.EndRow);
            Assert.Equal(1, c.Data[0].AsDouble());
            Assert.Equal(2, c.Data[1].AsDouble());
            Assert.Equal(3, c.Data[2].AsDouble());
            Assert.Equal("Leitfähigkeit", c.LongName);
            Assert.Equal("S", c.Unit);
            Assert.Empty(c.Comment);

            c = spreadSheet.Columns[1];
            Assert.Equal(ValueType.TextNumeric, c.ValueType);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(3, c.EndRow);
            Assert.Equal(4, c.Data[0].AsDouble());
            Assert.Equal(5, c.Data[1].AsDouble());
            Assert.Equal(6, c.Data[2].AsDouble());
            Assert.Equal("Temperatur", c.LongName);
            Assert.Equal("°C", c.Unit);
            Assert.Empty(c.Comment);
        }

        [Fact]
        public void TestOneWorksheetOneMatrix()
        {
            var fileName = Path.Combine(TestFilePath, "OneWorksheetOneMatrix.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Single(reader.Books);
            Assert.Single(reader.Matrices);
            var book = reader.Books[0];
            Assert.Equal("Book1", book.Name);
            Assert.Single(book.Sheets);
            var spreadSheet = book.Sheets[0];
            Assert.Equal(3, spreadSheet.Columns.Count);
            for (int c = 0; c < 3; ++c)
            {
                var column = spreadSheet.Columns[c];
                Assert.Equal(0, column.BeginRow);
                Assert.Equal(5, column.EndRow);
                for (int r = 0; r < 5; ++r)
                {
                    Assert.Equal(c + 1 + 3 * r, column.Data[r].AsDouble());
                }
            }

            var matrix = reader.Matrices[0];
            Assert.Equal("MBook1", matrix.Name);
            Assert.Single(matrix.Sheets);
            var matrixSheet = matrix.Sheets[0];
            Assert.Equal("MSheet1", matrixSheet.Name);
            Assert.Equal(3, matrixSheet.ColumnCount);
            Assert.Equal(5, matrixSheet.RowCount);

            for (int c = 0; c < 3; ++c)
            {
                for (int r = 0; r < 5; ++r)
                {
                    Assert.Equal(c + 1 + 3 * r, matrixSheet[r, c]);
                }
            }
            Assert.Equal(1, matrixSheet.X1);
            Assert.Equal(3, matrixSheet.X2);
            Assert.Equal(1, matrixSheet.Y1);
            Assert.Equal(5, matrixSheet.Y2);
        }


        [Fact]
        public void TestOneWorksheetWithTwoSheets()
        {
            var fileName = Path.Combine(TestFilePath, "OneWorksheetWithTwoSheets.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Empty(reader.Matrices);
            Assert.Single(reader.Books);

            var book = reader.Books[0];
            Assert.Equal("Book1", book.Name);
            Assert.Equal(2, book.Sheets.Count);

            var spreadSheet = book.Sheets[0];
            Assert.Equal(2, spreadSheet.Columns.Count);
            Assert.Equal("Sheet1", spreadSheet.Name);
            var c = spreadSheet.Columns[0];
            Assert.Equal("A", c.Name);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(3, c.EndRow);
            Assert.Equal(1, c.Data[0].AsDouble());
            Assert.Equal(2, c.Data[1].AsDouble());
            Assert.Equal(3, c.Data[2].AsDouble());
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Empty(c.Comment);

            c = spreadSheet.Columns[1];
            Assert.Equal("B", c.Name);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(3, c.EndRow);
            Assert.Equal(4, c.Data[0].AsDouble());
            Assert.Equal(5, c.Data[1].AsDouble());
            Assert.Equal(6, c.Data[2].AsDouble());
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Empty(c.Comment);

            spreadSheet = book.Sheets[1];
            Assert.Equal(2, spreadSheet.Columns.Count);
            Assert.Equal("Sheet2", spreadSheet.Name);

            c = spreadSheet.Columns[0];
            Assert.Equal("A", c.Name);
            Assert.True(c.BeginRow <= 4);
            Assert.Equal(7, c.EndRow);
            for (int r = c.BeginRow; r < 4; ++r)
            {
                var d = c.Data[r];
                Assert.True(d.IsDoubleOrNaN);
                Assert.True(double.IsNaN(d.AsDouble()));
            }
            Assert.Equal(7, c.Data[4 - c.BeginRow].AsDouble());
            Assert.Equal(8, c.Data[5 - c.BeginRow].AsDouble());
            Assert.Equal(9, c.Data[6 - c.BeginRow].AsDouble());
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Empty(c.Comment);

            c = spreadSheet.Columns[1];
            Assert.Equal("B", c.Name);
            Assert.True(c.BeginRow <= 4);
            Assert.Equal(7, c.EndRow);
            for (int r = c.BeginRow; r < 4; ++r)
            {
                var d = c.Data[r];
                Assert.True(d.IsDoubleOrNaN);
                Assert.True(double.IsNaN(d.AsDouble()));
            }
            Assert.Equal(10, c.Data[4 - c.BeginRow].AsDouble());
            Assert.Equal(11, c.Data[5 - c.BeginRow].AsDouble());
            Assert.Equal(12, c.Data[6 - c.BeginRow].AsDouble());
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Empty(c.Comment);
        }


        [Fact]
        public void TestRepresentationOfNaN()
        {
            var fileName = Path.Combine(TestFilePath, "RepresentationOfNaN.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Single(reader.Books);
            Assert.Empty(reader.Matrices);

            var book = reader.Books[0];
            Assert.Equal("Book1", book.Name);
            Assert.Single(book.Sheets);
            var spreadSheet = book.Sheets[0];
            Assert.Equal("Sheet1", spreadSheet.Name);
            Assert.Equal(9, spreadSheet.Columns.Count);

            for (int ic = 0; ic < 9; ++ic)
            {
                var c = spreadSheet.Columns[ic];

                var expectedDeserializedDataType = ic switch
                {
                    0 => DeserializedDataType.Double,
                    1 => DeserializedDataType.Single,
                    2 => DeserializedDataType.Int16,
                    3 => DeserializedDataType.Int32,
                    4 => DeserializedDataType.SByte,
                    5 => DeserializedDataType.Byte,
                    6 => DeserializedDataType.UInt16,
                    7 => DeserializedDataType.UInt32,
                    8 => DeserializedDataType.Complex,
                    _ => throw new NotImplementedException(),
                };

                Assert.Equal(expectedDeserializedDataType, c.DeserializedDataType);

                Assert.Equal(0, c.BeginRow);
                Assert.Equal(3, c.EndRow);
                Assert.Equal(1, c.Data[0].AsDouble());
                Assert.Equal(3, c.Data[2].AsDouble());
                Assert.Empty(c.LongName);
                Assert.Empty(c.Unit);


                var expectedComment = ic switch
                {
                    0 => "Double",
                    1 => "Single",
                    2 => "Int16",
                    3 => "Int32",
                    4 => "SByte",
                    5 => "Byte",
                    6 => "UInt16",
                    7 => "UInt32",
                    8 => "Complex",
                    _ => throw new NotImplementedException(),
                };
                Assert.Equal(expectedComment, c.Comment);


                if (ic == 0 || ic == 8)
                    Assert.True(double.IsNaN(c.Data[1].AsDouble()));
                else
                    Assert.Equal(0, c.Data[1].AsDouble());

                if (ic == 8)
                {
                    Assert.NotNull(c.ImaginaryData);
                    Assert.Equal(0, c.ImaginaryData[0]);
                    Assert.Equal(0, c.ImaginaryData[2]);
                }
            }
        }

        [Fact]
        public void TestTwoWorksheets()
        {
            var fileName = Path.Combine(TestFilePath, "TwoWorksheets.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Equal(2, reader.Books.Count);
            Assert.Empty(reader.Matrices);

            var book = reader.Books[0];
            Assert.Equal("Book1", book.Name);
            Assert.Single(book.Sheets);
            var spreadSheet = book.Sheets[0];
            Assert.Equal(2, spreadSheet.Columns.Count);

            var c = spreadSheet.Columns[0];
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(3, c.EndRow);
            Assert.Equal(1, c.Data[0].AsDouble());
            Assert.Equal(2, c.Data[1].AsDouble());
            Assert.Equal(3, c.Data[2].AsDouble());
            Assert.Equal("Leitfähigkeit", c.LongName);
            Assert.Equal("S", c.Unit);
            Assert.Empty(c.Comment);

            c = spreadSheet.Columns[1];
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(3, c.EndRow);
            Assert.Equal(4, c.Data[0].AsDouble());
            Assert.Equal(5, c.Data[1].AsDouble());
            Assert.Equal(6, c.Data[2].AsDouble());
            Assert.Equal("Temperatur", c.LongName);
            Assert.Equal("°C", c.Unit);
            Assert.Empty(c.Comment);

            book = reader.Books[1];
            Assert.Equal("Book2", book.Name);
            Assert.Single(book.Sheets);
            spreadSheet = book.Sheets[0];
            Assert.Equal(2, spreadSheet.Columns.Count);

            c = spreadSheet.Columns[0];
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(3, c.EndRow);
            Assert.Equal("1,1", c.Data[0].AsString());
            Assert.Equal("2,2", c.Data[1].AsString());
            Assert.Equal("3,3", c.Data[2].AsString());
            Assert.Equal("LN1", c.LongName);
            Assert.Equal("Siemens", c.Unit);
            Assert.Equal("Kommentar1", c.Comment);

            c = spreadSheet.Columns[1];
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(3, c.EndRow);
            Assert.Equal("4,4", c.Data[0].AsString());
            Assert.Equal(5.5, c.Data[1].AsDouble());
            Assert.Equal("6,6", c.Data[2].AsString());
            Assert.Equal("LN2", c.LongName);
            Assert.Equal("°C", c.Unit);
            Assert.Equal("Kommentar2", c.Comment);
        }

        [Fact]
        public void TestWksDifferentColumnTypes()
        {
            var fileName = Path.Combine(TestFilePath, "WksDifferentColumnTypes.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Single(reader.Books);
            Assert.Empty(reader.Matrices);
            var book = reader.Books[0];
            Assert.Equal("Book1", book.Name);
            Assert.Single(book.Sheets);
            var spreadSheet = book.Sheets[0];
            Assert.Equal("Sheet1", spreadSheet.Name);
            Assert.Equal(12, spreadSheet.Columns.Count);

            var c = spreadSheet.Columns[0];
            Assert.Equal("A", c.Name);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(2, c.EndRow);
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("T&N", c.Comment);
            Assert.Equal(1, c.Data[0].AsDouble());
            Assert.Equal("Text", c.Data[1].AsString());

            c = spreadSheet.Columns[1];
            Assert.Equal("B", c.Name);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(2, c.EndRow);
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("T&N", c.Comment);
            Assert.Equal(1, c.Data[0].AsDouble());
            Assert.Equal(2, c.Data[1].AsDouble());

            c = spreadSheet.Columns[2];
            Assert.Equal("C", c.Name);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(2, c.EndRow);
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("T&N", c.Comment);
            Assert.Equal(1.25, c.Data[0].AsDouble());
            Assert.Equal(1.75, c.Data[1].AsDouble());

            c = spreadSheet.Columns[3];
            Assert.Equal("D", c.Name);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(2, c.EndRow);
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("T&N", c.Comment);
            Assert.Equal(1, c.Data[0].AsDouble());
            Assert.Equal("Text", c.Data[1].AsString());

            c = spreadSheet.Columns[4];
            Assert.Equal("E", c.Name);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(2, c.EndRow);
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("T&N", c.Comment);
            Assert.Equal(1.25, c.Data[0].AsDouble());
            Assert.Equal("Text", c.Data[1].AsString());

            c = spreadSheet.Columns[5];
            Assert.Equal("F", c.Name);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(2, c.EndRow);
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("Text", c.Comment);
            Assert.Equal("1.25", c.Data[0].AsString());
            Assert.Equal("1.75", c.Data[1].AsString());

            c = spreadSheet.Columns[6];
            Assert.Equal("G", c.Name);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(2, c.EndRow);
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("Time HH:MM", c.Comment);
            Assert.Equal(new TimeSpan(20, 35, 0), RoundToSecond(c.Data[0].AsTimeSpan().Value, 2));
            Assert.Equal(new TimeSpan(11, 13, 0), RoundToSecond(c.Data[1].AsTimeSpan().Value, 2));

            c = spreadSheet.Columns[7];
            Assert.Equal("H", c.Name);
            Assert.Equal(0, c.BeginRow);
            Assert.Equal(2, c.EndRow);
            Assert.Empty(c.LongName);
            Assert.Empty(c.Unit);
            Assert.Equal("Date MM/DD/YYYY HH:MM", c.Comment);
            Assert.Equal(new DateTime(2021, 4, 27, 13, 14, 00), RoundToSecond(c.Data[0].AsDateTime().Value, 1));
            Assert.Equal(new DateTime(2001, 9, 13, 1, 24, 00), RoundToSecond(c.Data[1].AsDateTime().Value, 1));
        }

        [Fact]
        public void TestWksDifferentDiagramAssoc()
        {
            var fileName = Path.Combine(TestFilePath, "WksDifferentDiagramAssoc.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Equal(4, reader.Books.Count);
            Assert.Empty(reader.Matrices);



            for (int s = 0; s < 4; ++s)
            {
                var book = reader.Books[s];
                Assert.Single(book.Sheets);
                var spreadSheet = book.Sheets[0];
                Assert.Equal("Sheet1", spreadSheet.Name);
                Assert.Equal(9, spreadSheet.Columns.Count);

                for (int i = 0; i < 9; ++i)
                {
                    var c = spreadSheet.Columns[i];
                    Assert.Equal(((char)(('A') + i)).ToString(), c.Name);
                    Assert.Equal(0, c.BeginRow);
                    Assert.Equal(2, c.EndRow);
                    Assert.Empty(c.LongName);
                    Assert.Empty(c.Unit);
                    if (book.Name == "Numbers")
                    {
                        Assert.Equal(1, c.Data[0].AsDouble());
                        Assert.Equal(2.5, c.Data[1].AsDouble());
                    }
                    else if (book.Name == "TextAndNumber")
                    {
                        Assert.Equal("Hallo", c.Data[0].AsString());
                        Assert.Equal(1.25, c.Data[1].AsDouble());
                    }
                    else if (book.Name == "Text")
                    {
                        Assert.Equal("Hallo", c.Data[0].AsString());
                        Assert.Equal("Ola", c.Data[1].AsString());
                    }
                    else if (book.Name == "Dates")
                    {
                        Assert.Equal(new DateTime(1999, 3, 31, 7, 30, 00), RoundToSecond(c.Data[0].AsDateTime().Value, 1));
                        Assert.Equal(new DateTime(2020, 5, 5, 11, 11, 00), RoundToSecond(c.Data[1].AsDateTime().Value, 1));
                    }
                    else
                    {
                        Assert.Fail("Unexpected book name");
                    }
                }
                Assert.Equal(SpreadColumnType.X, spreadSheet.Columns[0].ColumnType);
                Assert.Equal("X", spreadSheet.Columns[0].Comment);

                Assert.Equal(SpreadColumnType.Y, spreadSheet.Columns[1].ColumnType);
                Assert.Equal("Y", spreadSheet.Columns[1].Comment);

                Assert.Equal(SpreadColumnType.Z, spreadSheet.Columns[2].ColumnType);
                Assert.Equal("Z", spreadSheet.Columns[2].Comment);

                Assert.Equal(SpreadColumnType.XErr, spreadSheet.Columns[3].ColumnType);
                Assert.Equal("xError", spreadSheet.Columns[3].Comment);

                Assert.Equal(SpreadColumnType.YErr, spreadSheet.Columns[4].ColumnType);
                Assert.Equal("yError", spreadSheet.Columns[4].Comment);

                Assert.Equal(SpreadColumnType.Label, spreadSheet.Columns[5].ColumnType);
                Assert.Equal("Label", spreadSheet.Columns[5].Comment);

                Assert.Equal(SpreadColumnType.Ignore, spreadSheet.Columns[6].ColumnType);
                Assert.Equal("Ignore", spreadSheet.Columns[6].Comment);

                Assert.Equal(SpreadColumnType.Group, spreadSheet.Columns[7].ColumnType);
                Assert.Equal("Group", spreadSheet.Columns[7].Comment);

                Assert.Equal(SpreadColumnType.Subject, spreadSheet.Columns[8].ColumnType);
                Assert.Equal("Subject", spreadSheet.Columns[8].Comment);
            }
        }

        [Fact]
        public void TestWksDifferentNumericColumns()
        {
            var fileName = Path.Combine(TestFilePath, "WksDifferentNumericColumns.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Single(reader.Books);
            var book = reader.Books[0];
            Assert.Equal("Book1", book.Name);
            Assert.Equal("Folder1", book.FolderName);
            Assert.Single(book.Sheets);
            var spreadSheet = book.Sheets[0];
            Assert.Equal("Sheet1", spreadSheet.Name);
            Assert.Equal(10, spreadSheet.Columns.Count);

            for (int i = 0; i < spreadSheet.Columns.Count; i++)
            {
                var c = spreadSheet.Columns[0];
                Assert.Equal(0, c.BeginRow);
                Assert.Equal(2, c.EndRow);
            }
            {
                // Column A, mixed text and numeric
                var c = spreadSheet.Columns[0];
                Assert.Equal(ValueType.TextNumeric, c.ValueType);
                Assert.Equal("A", c.Name);
                Assert.True(c.Data[0].IsString);
                Assert.Equal("Text", c.Data[0].AsString());
                Assert.True(c.Data[1].IsDouble);
                Assert.Equal(1.5, c.Data[1].AsDouble());
            }
            {
                // Column B (double)
                var c = spreadSheet.Columns[1];
                Assert.Equal(ValueType.Numeric, c.ValueType);
                Assert.Equal(DeserializedDataType.Double, c.DeserializedDataType);
                Assert.Equal("B", c.Name);
                Assert.True(c.Data[0].IsDouble);
                Assert.Equal(1.5, c.Data[0].AsDouble());
                Assert.True(c.Data[1].IsDouble);
                Assert.Equal(10000, c.Data[1].AsDouble());
            }
            {
                // Column C (float)
                var c = spreadSheet.Columns[2];
                Assert.Equal(ValueType.Numeric, c.ValueType);
                Assert.Equal(DeserializedDataType.Single, c.DeserializedDataType);
                Assert.Equal("C", c.Name);
                Assert.True(c.Data[0].IsDouble);
                Assert.Equal(1.5, c.Data[0].AsDouble());
                Assert.True(c.Data[1].IsDouble);
                Assert.Equal(10000, c.Data[1].AsDouble());
            }
            {
                // Column D (short)
                var c = spreadSheet.Columns[3];
                Assert.Equal(ValueType.Numeric, c.ValueType);
                Assert.Equal(DeserializedDataType.Int16, c.DeserializedDataType);
                Assert.Equal("D", c.Name);
                Assert.True(c.Data[0].IsDouble);
                Assert.Equal(1, c.Data[0].AsDouble());
                Assert.True(c.Data[1].IsDouble);
                Assert.Equal(-1, c.Data[1].AsDouble());
            }
            {
                // Column E (long)
                var c = spreadSheet.Columns[4];
                Assert.Equal(ValueType.Numeric, c.ValueType);
                Assert.Equal(DeserializedDataType.Int32, c.DeserializedDataType);
                Assert.Equal("E", c.Name);
                Assert.True(c.Data[0].IsDouble);
                Assert.Equal(1, c.Data[0].AsDouble());
                Assert.True(c.Data[1].IsDouble);
                Assert.Equal(-1, c.Data[1].AsDouble());
            }
            {
                // Column F (char)
                var c = spreadSheet.Columns[5];
                Assert.Equal(ValueType.Numeric, c.ValueType);
                Assert.Equal(DeserializedDataType.SByte, c.DeserializedDataType);
                Assert.Equal("F", c.Name);
                Assert.True(c.Data[0].IsDouble);
                Assert.Equal(1, c.Data[0].AsDouble());
                Assert.True(c.Data[1].IsDouble);
                Assert.Equal(-1, c.Data[1].AsDouble());
            }
            {
                // Column G (byte)
                var c = spreadSheet.Columns[6];
                Assert.Equal(ValueType.Numeric, c.ValueType);
                Assert.Equal(DeserializedDataType.Byte, c.DeserializedDataType);
                Assert.Equal("G", c.Name);
                Assert.True(c.Data[0].IsDouble);
                Assert.Equal(1, c.Data[0].AsDouble());
                Assert.True(c.Data[1].IsDouble);
                Assert.Equal(255, c.Data[1].AsDouble());
            }
            {
                // Column H (ushort)
                var c = spreadSheet.Columns[7];
                Assert.Equal(ValueType.Numeric, c.ValueType);
                Assert.Equal(DeserializedDataType.UInt16, c.DeserializedDataType);
                Assert.Equal("H", c.Name);
                Assert.True(c.Data[0].IsDouble);
                Assert.Equal(1, c.Data[0].AsDouble());
                Assert.True(c.Data[1].IsDouble);
                Assert.Equal(65535, c.Data[1].AsDouble());
            }
            {
                // Column I (ulong)
                var c = spreadSheet.Columns[8];
                Assert.Equal(ValueType.Numeric, c.ValueType);
                Assert.Equal(DeserializedDataType.UInt32, c.DeserializedDataType);
                Assert.Equal("I", c.Name);
                Assert.True(c.Data[0].IsDouble);
                Assert.Equal(1, c.Data[0].AsDouble());
                Assert.True(c.Data[1].IsDouble);
                Assert.Equal(uint.MaxValue, c.Data[1].AsDouble());
            }
            {
                // Column J (complex)
                var c = spreadSheet.Columns[9];
                Assert.Equal(ValueType.Numeric, c.ValueType);
                Assert.Equal(DeserializedDataType.Complex, c.DeserializedDataType);
                Assert.Equal("J", c.Name);
                Assert.True(c.Data[0].IsDouble);
                Assert.Equal(1.5, c.Data[0].AsDouble());
                Assert.True(c.Data[1].IsDouble);
                Assert.Equal(-1.5, c.Data[1].AsDouble());
                Assert.NotNull(c.ImaginaryData);
                Assert.Equal(0.5, c.ImaginaryData[0]);
                Assert.Equal(3.5, c.ImaginaryData[1]);
            }
        }

        [Fact]
        public void TestWksDifferentNumericFormattings()
        {
            var fileName = Path.Combine(TestFilePath, "WksDifferentNumericFormattings.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Single(reader.Books);
            var book = reader.Books[0];
            Assert.Equal("Book1", book.Name);
            Assert.Single(book.Sheets);
            var spreadSheet = book.Sheets[0];
            Assert.Equal(7, spreadSheet.Columns.Count);

            for (int i = 0; i < spreadSheet.Columns.Count; i++)
            {
                var c = spreadSheet.Columns[0];
                Assert.Equal(0, c.BeginRow);
                Assert.Equal(1, c.EndRow);
                Assert.Equal(ValueType.Numeric, c.ValueType);
                Assert.Equal(987654321, c.Data[0].AsDouble());
            }
            {
                // Column A (decimal)
                var c = spreadSheet.Columns[0];
                Assert.Equal(ValueTypeSpecification.Numeric_Decimal, c.ValueTypeSpecification);
            }
            {
                // Column B (scientific)
                var c = spreadSheet.Columns[1];
                Assert.Equal(ValueTypeSpecification.Numeric_Scientific, c.ValueTypeSpecification);
            }
            {
                // Column C (engineering)
                var c = spreadSheet.Columns[2];
                Assert.Equal(ValueTypeSpecification.Numeric_Engineering, c.ValueTypeSpecification);
            }
            {
                // Column D (with separators)
                var c = spreadSheet.Columns[3];
                Assert.Equal(ValueTypeSpecification.Numeric_DecimalWithMarks, c.ValueTypeSpecification);
            }
            {
                // Column E (user defined)
                var c = spreadSheet.Columns[4];
                Assert.Equal(ValueTypeSpecification.Numeric_UserDefined, c.ValueTypeSpecification);
            }
            {
                // Column F (user defined)
                var c = spreadSheet.Columns[5];
                Assert.Equal(ValueTypeSpecification.Numeric_UserDefined, c.ValueTypeSpecification);
            }
        }

        [Fact]
        public void TestWksThreeGroups()
        {
            var fileName = Path.Combine(TestFilePath, "WksThreeGroups.opju");
            using var str = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var reader = new OriginOpjuParser(str);

            Assert.Equal(4, reader.Books.Count);
            Assert.Empty(reader.Matrices);

            for (int s = 0; s < 4; ++s)
            {
                var book = reader.Books[s];
                Assert.Single(book.Sheets);
                var spreadSheet = book.Sheets[0];
                Assert.Equal("Sheet1", spreadSheet.Name);
                Assert.Equal(6, spreadSheet.Columns.Count);

                for (int i = 0; i < 6; ++i)
                {
                    var c = spreadSheet.Columns[i];
                    Assert.Equal(((char)(('A') + i)).ToString(), c.Name);
                    Assert.Equal(0, c.BeginRow);

                    if (book.Name != "TextAndNumber")
                        Assert.Equal(2, c.EndRow);
                    else
                        Assert.Equal(3, c.EndRow);

                    Assert.Empty(c.LongName);
                    Assert.Empty(c.Unit);
                    Assert.Empty(c.Comment);
                    if (book.Name == "Numbers")
                    {
                        Assert.Equal(1.5, c.Data[0].AsDouble());
                        Assert.Equal(7.25, c.Data[1].AsDouble());
                    }
                    else if (book.Name == "TextAndNumber")
                    {
                        Assert.Equal(1 + (i % 2) * 3, c.Data[0].AsDouble());
                        Assert.Equal(2 + (i % 2) * 3, c.Data[1].AsDouble());
                        Assert.Equal(3 + (i % 2) * 3, c.Data[2].AsDouble());
                    }
                    else if (book.Name == "Text")
                    {
                        Assert.Equal("Hallo", c.Data[0].AsString());
                        Assert.Equal("Ola", c.Data[1].AsString());
                    }
                    else if (book.Name == "Dates")
                    {
                        Assert.Equal(new DateTime(2021, 1, 1, 0, 0, 0), RoundToSecond(c.Data[0].AsDateTime().Value, 1));
                        Assert.Equal(new DateTime(2033, 3, 3, 9, 9, 00), RoundToSecond(c.Data[1].AsDateTime().Value, 1));
                    }
                    else
                    {
                        Assert.Fail("Unexpected spreadsheet name");
                    }
                }
                Assert.Equal(SpreadColumnType.X, spreadSheet.Columns[0].ColumnType);

                Assert.Equal(SpreadColumnType.Y, spreadSheet.Columns[1].ColumnType);

                Assert.Equal(SpreadColumnType.X, spreadSheet.Columns[2].ColumnType);

                Assert.Equal(SpreadColumnType.Y, spreadSheet.Columns[3].ColumnType);

                Assert.Equal(SpreadColumnType.X, spreadSheet.Columns[4].ColumnType);

                Assert.Equal(SpreadColumnType.Y, spreadSheet.Columns[5].ColumnType);
            }
        }
    }
}
