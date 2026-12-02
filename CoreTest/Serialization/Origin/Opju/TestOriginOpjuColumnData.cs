using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Altaxo.Serialization.Origin.Opju
{
    public class TestOriginOpjuColumnData
    {
        public static IEnumerable<object[]> FixtureFiles => Directory.EnumerateFiles(FixtureDirectory, "*.opju", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new object[] { Path.GetRelativePath(FixtureDirectory, path) });

        [Theory]
        [MemberData(nameof(FixtureFiles))]
        public void DatasetSectionsDecodeWithoutWindowMetadata(string relativePath)
        {
            var parser = ParseDatasetSection(File.ReadAllBytes(Path.Combine(FixtureDirectory, relativePath)));
            var blocks = parser.Records.OfType<OriginOpjuParser.ValueBlockRecord>().ToArray();
            var columns = parser.Books.SelectMany(book => book.Sheets).SelectMany(sheet => sheet.Columns)
                .Concat(parser.Matrices.SelectMany(matrix => matrix.Datasets)).ToArray();

            Assert.Equal(blocks.Length, columns.Length);
            for (int i = 0; i < blocks.Length; ++i)
            {
                Assert.Equal((int)blocks[i].ItemCount, columns[i].NumRows);
                Assert.InRange(columns[i].Data.Count, 0, columns[i].NumRows);
            }
        }

        [Fact]
        public void MatrixNumericValuesAreNotWorksheetPadding()
        {
            var parser = ParseDatasetSection(ReadFixture("Matrix2x3OfDifferentTypes.opju"));
            var numericTypes = new[] { DeserializedDataType.Byte, DeserializedDataType.SByte, DeserializedDataType.UInt16,
                DeserializedDataType.Int16, DeserializedDataType.UInt32, DeserializedDataType.Int32, DeserializedDataType.Single };
            var datasets = parser.Matrices.SelectMany(matrix => matrix.Datasets)
                .Where(column => numericTypes.Contains(column.DeserializedDataType)).ToArray();

            Assert.Equal(numericTypes.Length, datasets.Length);
            foreach (var column in datasets)
                Assert.Equal(new[] { 11.0, 12.0, 21.0, 22.0, 31.0, 32.0 }, column.Data.Select(value => value.AsDouble()));
        }

        [Fact]
        public void InvalidBlankComplexMarkerIsRejected()
        {
            var path = Path.Combine(FixtureDirectory, "SysVariations", "NumericComplexContent", "OneBookOneSheetOneColumn.opju");
            var data = File.ReadAllBytes(path);
            data[0x135] = 0x63;

            var error = Assert.Throws<InvalidDataException>(() => ParseDatasetSection(data));
            Assert.Contains("imaginary marker", error.Message);
        }

        [Fact]
        public void TruncatedComplexLiteralIsRejected()
        {
            byte[] data = [0x0A, 5, 1, 1, 0x0C, 0x77, 0];
            Assert.Throws<InvalidDataException>(() => DecodeComplexBlock(data));
        }

        [Fact]
        public void SingletonComplexRunCanUseCompactComponents()
        {
            byte[] data = [0x0A, 5, 1, 1, 0x1A, 0xF0, 0x3F, 0x1A, 0, 0x40];
            var (real, imaginary) = DecodeComplexBlock(data);
            Assert.Equal(1.0, Assert.Single(real).AsDouble());
            Assert.Equal(2.0, Assert.Single(imaginary));
        }

        [Fact]
        public void ComplexBlockRejectsTrailingBytes()
        {
            byte[] data = [0x0A, 5, 1, 2, 0x65, 0x64, 0];
            var error = Assert.Throws<InvalidDataException>(() => DecodeComplexBlock(data));
            Assert.Contains("trailing bytes", error.Message);
        }

        static (List<Variant>, List<double>) DecodeComplexBlock(byte[] data)
        {
            var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(OriginOpjuParser.ValueBlockItemType.Complex, 1, 0x52, 16, false);
            var block = new OriginOpjuParser.ValueBlockRecord(0, data.Length, data, descriptor, 1);
            var decode = typeof(OriginOpjuParser).GetMethod("DecodeComplexValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, (List<Variant>, List<double>)>>();
            return decode(block);
        }

        [Fact]
        public void SingletonStringsCanAlternateWithNumbersAndReferenceRuns()
        {
            var parser = ParseDatasetSection(ReadFixture("TwoWorksheets.opju"));
            var book = Assert.Single(parser.Books, book => book.Name == "Book2");
            var columns = Assert.Single(book.Sheets).Columns;

            Assert.Equal(new[] { "1,1", "2,2", "3,3" }, columns[0].Data.Select(value => value.AsString()));
            Assert.Equal(3, columns[1].Data.Count);
            Assert.Equal("4,4", columns[1].Data[0].AsString());
            Assert.Equal(5.5, columns[1].Data[1].AsDouble());
            Assert.Equal("6,6", columns[1].Data[2].AsString());
        }

        [Fact]
        public void StringReferenceRunsCanIncludeBlanks()
        {
            var parser = ParseDatasetSection(ReadFixture("WksThreeGroups.opju"));
            var book = Assert.Single(parser.Books, book => book.Name == "Text");
            var columns = Assert.Single(book.Sheets).Columns;

            foreach (var column in columns.Where(column => column.DeserializedDataType == DeserializedDataType.TextAndNumber))
            {
                Assert.Equal(new[] { "Hallo", "Ola" }, column.Data.Select(value => value.AsString()));
            }
            Assert.Equal(5, columns.Count(column => column.DeserializedDataType == DeserializedDataType.TextAndNumber));
        }

        [Fact]
        public void APoolCanContainOnlyOneString()
        {
            var parser = ParseDatasetSection(ReadFixture("WksDifferentNumericColumns.opju"));
            var column = Assert.Single(Assert.Single(parser.Books).Sheets).Columns[0];

            Assert.Equal(2, column.Data.Count);
            Assert.Equal("Text", column.Data[0].AsString());
            Assert.Equal(1.5, column.Data[1].AsDouble());
        }

        [Fact]
        public void ReferenceRunsCanRepeatStringsAndKeepInternalBlanks()
        {
            byte[] data = [0x0A, 0x04, 5, 0xFF, 0xFF, 4, 1, 4, 1, 3, 0, 5, 1, 0, 1, 0xCE, 0xFA];
            var values = DecodeTextNumericBlock(data, 5);

            Assert.Equal(5, values.Count);
            Assert.Equal("4,4", values[0].AsString());
            Assert.Equal("4,4", values[1].AsString());
            Assert.True(values[2].IsEmpty);
            Assert.Equal("6,6", values[3].AsString());
            Assert.Equal("4,4", values[4].AsString());
        }

        [Fact]
        public void LiteralReferenceCountsCanUseMultipleBytes()
        {
            byte[] data = [0x0A, 0x04, 65, 0xFF, 0xFF, 65, 1, 0x81, 1, .. Enumerable.Repeat((byte)1, 65), 0xCE, 0xFA];
            var values = DecodeTextNumericBlock(data, 65);

            Assert.Equal(65, values.Count);
            Assert.All(values, value => Assert.Equal("4,4", value.AsString()));
        }

        [Theory]
        [InlineData(0x2C0, 2, "invalid string offset")]
        [InlineData(0x2CA, 0, "run control")]
        [InlineData(0x2EB, 0x23, "LZ4")]
        [InlineData(0x2EE, 0xFF, "decompressed length")]
        [InlineData(0x302, 0, "LZ4 match")]
        [InlineData(0x305, 0xFF, "UTF-8")]
        [InlineData(0x311, 1, "terminator")]
        public void InvalidReferencesAndCompressedPoolsAreRejected(int offset, byte replacement, string diagnostic)
        {
            var data = ReadFixture("TwoWorksheets.opju");
            data[offset] = replacement;

            var error = Assert.Throws<InvalidDataException>(() => ParseDatasetSection(data));
            Assert.Contains(diagnostic, error.Message);
        }

        [Theory]
        [InlineData(OriginOpjuParser.ValueBlockItemType.Byte, 1)]
        [InlineData(OriginOpjuParser.ValueBlockItemType.SByte, 1)]
        [InlineData(OriginOpjuParser.ValueBlockItemType.UInt16, 2)]
        [InlineData(OriginOpjuParser.ValueBlockItemType.Int16, 2)]
        [InlineData(OriginOpjuParser.ValueBlockItemType.UInt32, 4)]
        [InlineData(OriginOpjuParser.ValueBlockItemType.Int32, 4)]
        public void IntegerZeroRunCanCrossPopulatedExtent(OriginOpjuParser.ValueBlockItemType type, int width)
        {
            var data = width == 2 ? new byte[] { 0x0A, 5, 4, 8, 0, 0 } : new byte[] { 0x0A, 5, 4, 8, 0 };
            var values = DecodeIntegerBlock(data, type, width, 2);

            Assert.Equal(4, values.Count);
            Assert.Equal(0, values[0].AsDouble());
            Assert.Equal(0, values[1].AsDouble());
            Assert.True(double.IsNaN(values[2].AsDouble()));
            Assert.True(double.IsNaN(values[3].AsDouble()));
        }

        [Fact]
        public void IntegerPaddingMustBeZeroWhenExtentIsKnown()
        {
            byte[] data = [0x0A, 5, 4, 8, 1];
            var error = Assert.Throws<InvalidDataException>(() => DecodeIntegerBlock(data, OriginOpjuParser.ValueBlockItemType.Byte, 1, 2));
            Assert.Contains("row 2", error.Message);
        }

        [Fact]
        public void IntegerValuesArePreservedWhenExtentIsUnknown()
        {
            byte[] data = [0x0A, 5, 4, 8, 1];
            var values = DecodeIntegerBlock(data, OriginOpjuParser.ValueBlockItemType.Byte, 1, -1);
            Assert.Equal(new[] { 1.0, 1.0, 1.0, 1.0 }, values.Select(value => value.AsDouble()));
        }

        static List<Variant> DecodeIntegerBlock(byte[] data, OriginOpjuParser.ValueBlockItemType type, int width, int populatedExtent)
        {
            var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(type, 0, 0, width, false) { PopulatedExtent = populatedExtent };
            var block = new OriginOpjuParser.ValueBlockRecord(0, data.Length, data, descriptor, 4);
            var decode = typeof(OriginOpjuParser).GetMethod("DecodeValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, ReadOnlyMemory<byte>, List<Variant>>>();
            return decode(block, ReadOnlyMemory<byte>.Empty);
        }

        static List<Variant> DecodeTextNumericBlock(byte[] data, uint rows)
        {
            var descriptor = new OriginOpjuParser.ValueBlockItemDescriptor(
                OriginOpjuParser.ValueBlockItemType.TextNumeric, 0x21, 0x61, 10, false);
            var walk = typeof(OriginOpjuParser).GetMethod("WalkValueBlockItems", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<byte[], int, uint, OriginOpjuParser.ValueBlockItemDescriptor, int, int>>();
            Assert.Equal(data.Length, walk(data, 3, rows, descriptor, 0));

            var block = new OriginOpjuParser.ValueBlockRecord(0, data.Length, data, descriptor, rows);
            var decode = typeof(OriginOpjuParser).GetMethod("DecodeValueBlock", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Func<OriginOpjuParser.ValueBlockRecord, ReadOnlyMemory<byte>, List<Variant>>>();
            var pool = ReadFixture("TwoWorksheets.opju").AsMemory(0x2D2, 0x40);
            return decode(block, pool);
        }

        // Isolate dataset decoding from the independently evolving window metadata reader.
        static OriginOpjuParser ParseDatasetSection(byte[] data)
        {
            Assert.Equal(new byte[] { 0, 0, 0, 0, 0x0A }, data[0xE0..0xE5]);
            var parser = new OriginOpjuParser();
            var read = typeof(OriginOpjuParser).GetMethod("ReadDataColumnSection", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Action<byte[], int>>(parser);
            read(data, 0xE5);
            return parser;
        }

        static byte[] ReadFixture(string name) => File.ReadAllBytes(Path.Combine(FixtureDirectory, name));

        static string FixtureDirectory => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Serialization", "Origin", "TestFiles", "4.3683");
    }
}
